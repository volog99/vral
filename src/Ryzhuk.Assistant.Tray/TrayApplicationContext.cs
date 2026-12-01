namespace Ryzhuk.Assistant.Tray;

/// <summary>
/// Thin WinForms shell: NotifyIcon + ContextMenuStrip wired to the Tray.Core logic. No decision is taken here beyond showing
/// dialogs; the host process is never started, stopped or killed from this app.
/// </summary>
internal sealed class TrayApplicationContext : ApplicationContext, ITrayNotificationSink
{
    private readonly NotifyIcon _icon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _statusItem = new() { Enabled = false };
    private readonly ToolStripMenuItem _modelItem = new() { Enabled = false };
    private readonly ToolStripMenuItem _openPanelItem = new("Apri pannello");
    private readonly ToolStripMenuItem _stopItem = new("Stop di emergenza");
    private readonly ToolStripMenuItem _resumeItem = new("Riprendi...");
    private readonly ToolStripMenuItem _checkUpdatesItem = new("Controlla aggiornamenti");
    private readonly ToolStripMenuItem _autostartItem = new("Avvia con Windows");
    private readonly ToolStripMenuItem _exitItem = new("Esci");
    private readonly TrayController _controller;
    private readonly PanelLoginClient _panelLogin;
    private readonly TrayEventStream _events;
    private readonly TrayNotificationService _notifications;
    private readonly AutostartToggle _autostart;
    private readonly System.Windows.Forms.Timer _flushTimer = new() { Interval = 5000 };
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Task _controllerLoop;
    private readonly Task _eventsLoop;
    private readonly HttpClient _controlHttp = TrayHttpClientFactory.CreateControlClient();
    private readonly HttpClient _streamHttp = TrayHttpClientFactory.CreateStreamClient();

    public TrayApplicationContext(IAutostartRegistration autostartRegistration)
    {
        var baseUri = TrayEndpoint.FromEnvironment();
        var tokens = OwnerTokenFileSource.FromEnvironment();
        // SECFIX1 F3: the bearer only goes to a listener whose process image is <AppRoot>\<version>\host\<host exe>.
        var verifier = HostListenerVerifiers.CreateForCurrentProcess();
        _controller = new TrayController(_controlHttp, baseUri, tokens, verifier);
        _panelLogin = new PanelLoginClient(_controlHttp, baseUri, tokens, verifier);
        _events = new TrayEventStream(_streamHttp, baseUri, tokens, verifier);
        _notifications = new TrayNotificationService(this, () => _controller.State.PresenceMode);
        _autostart = new AutostartToggle(autostartRegistration);

        _menu = new ContextMenuStrip();
        _menu.Items.AddRange([_statusItem, _modelItem, new ToolStripSeparator(), _openPanelItem, _stopItem, _resumeItem, _checkUpdatesItem, new ToolStripSeparator(), _autostartItem, _exitItem]);
        _menu.Opening += (_, _) => RefreshAutostartCheck();
        _ = _menu.Handle; // creates the handle now so BeginInvoke works from background threads

        _icon = new NotifyIcon
        {
            ContextMenuStrip = _menu,
            Icon = TrayIcons.For(TrayHealth.Unreachable),
            Text = TrayViewState.Initial.Tooltip,
            Visible = true,
        };

        _openPanelItem.Click += async (_, _) => await OpenPanelAsync();
        _stopItem.Click += async (_, _) => await RunActionAsync(onResult => _controller.StopAsync(onResult, _shutdown.Token));
        _resumeItem.Click += async (_, _) => await ResumeAsync();
        _checkUpdatesItem.Click += async (_, _) => await RunActionAsync(onResult => _controller.CheckUpdatesAsync(onResult, _shutdown.Token));
        _autostartItem.Click += (_, _) => ToggleAutostart();
        _exitItem.Click += (_, _) => Shutdown();

        _controller.StateChanged += state => PostToUi(() => Apply(state));
        _flushTimer.Tick += (_, _) => _notifications.Flush();
        _flushTimer.Start();
        Apply(_controller.State);

        // QUALFIX1-S4 (audit R13): supervised loops whose tasks are held (never faulted), not fire-and-forget Task.Run.
        _controllerLoop = TrayBackgroundLoops.StartController(_controller, ReportLoopError, _shutdown.Token);
        _eventsLoop = TrayBackgroundLoops.StartEvents(_events, OnEvent, ReportLoopError, _shutdown.Token);
    }

    /// <summary>Exception TYPE only: exception text could carry the token or a path (same rule as the rest of the tray).</summary>
    private static void ReportLoopError(string name, Exception ex) =>
        System.Diagnostics.Trace.TraceError($"Ryzhuk tray loop '{name}' failed: {ex.GetType().Name}");

    public void Show(string text) => PostToUi(() => _icon.ShowBalloonTip(8000, "Ryzhuk Assistant", text, ToolTipIcon.Info));

    private void OnEvent(SseEvent evt)
    {
        try
        {
            _notifications.OnEvent(evt);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            // The UI is shutting down; nothing to notify.
        }
    }

    private void Apply(TrayViewState state)
    {
        _icon.Icon = TrayIcons.For(state.Health);
        _icon.Text = state.Tooltip;
        _statusItem.Text = state.Tooltip.Length > 80 ? state.Tooltip[..80] : state.Tooltip;
        _modelItem.Text = $"Modello attivo: {state.ActiveModel}";
        var connected = state.Health is TrayHealth.Ok or TrayHealth.Stopped or TrayHealth.Paused;
        // Stop stays available after a failed poll (the host may be reachable even if one status call was not);
        // without a token no call can succeed, so it is pointless then.
        _stopItem.Enabled = state.Health != TrayHealth.TokenUnavailable;
        _openPanelItem.Enabled = state.Health != TrayHealth.TokenUnavailable;
        _resumeItem.Enabled = connected;
        _checkUpdatesItem.Enabled = connected;
    }

    private void RefreshAutostartCheck()
    {
        try
        {
            _autostartItem.Checked = _autostart.IsEnabled;
        }
        catch (Exception ex) when (IsRegistryFailure(ex))
        {
            _autostartItem.Checked = false;
        }
    }

    private static bool IsRegistryFailure(Exception ex) =>
        ex is UnauthorizedAccessException or System.Security.SecurityException or IOException;

    private async Task ResumeAsync()
    {
        if (_controller.ResumeRequiresConfirmation
            && MessageBox.Show("Riprendere l'assistente?", "Ryzhuk Assistant", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
        {
            return;
        }

        await RunActionAsync(onResult => _controller.ResumeAsync(confirmed: true, onResult, _shutdown.Token));
    }

    /// <summary>
    /// "Apri pannello": asks the host for a one-time login code and opens the loopback login link in the default browser (the
    /// browser gets the cookie session, the owner never types the token). The link holds the code, so it is never shown or logged;
    /// only a validated loopback http URL is handed to the shell.
    /// </summary>
    private async Task OpenPanelAsync()
    {
        try
        {
            var result = await _panelLogin.RequestLoginLinkAsync(_shutdown.Token);
            if (!result.Success || result.Url is not { Scheme: "http" } url || !LoginLinkBuilder.IsLoopbackHost(url.Host))
            {
                ShowBalloon(result.Success ? "Collegamento del pannello non valido." : result.Message, ToolTipIcon.Warning);
                return;
            }

            using var browser = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });
        }
        catch (OperationCanceledException)
        {
            // Exiting.
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or ObjectDisposedException)
        {
            // Async-void click handler: nothing may escape. No exception text: it could echo the URL.
            ShowBalloon("Impossibile aprire il browser.", ToolTipIcon.Warning);
        }
    }

    /// <summary>Runs an owner action; its outcome is shown as soon as it is known, before the controller's follow-up refresh.</summary>
    private async Task RunActionAsync(Func<Action<TrayActionResult>, Task<TrayActionResult>> action)
    {
        try
        {
            await action(result => PostToUi(() => ShowBalloon(result.Message, result.Success ? ToolTipIcon.Info : ToolTipIcon.Warning)));
        }
        catch (OperationCanceledException)
        {
            // Exiting.
        }
        catch (Exception ex) when (ex is HttpRequestException or ObjectDisposedException or IOException)
        {
            // Async-void click handler: nothing may escape. The controller already reports request failures as results.
            PostToUi(() => ShowBalloon("Comando non completato.", ToolTipIcon.Warning));
        }
    }

    private void ShowBalloon(string text, ToolTipIcon icon) => _icon.ShowBalloonTip(5000, "Ryzhuk Assistant", text, icon);

    private void ToggleAutostart()
    {
        bool enabling;
        try
        {
            enabling = !_autostart.IsEnabled;
        }
        catch (Exception ex) when (IsRegistryFailure(ex))
        {
            // Unknown current state: change nothing rather than guess.
            ShowBalloon("Impossibile leggere l'impostazione di avvio automatico: non modificata.", ToolTipIcon.Warning);
            RefreshAutostartCheck();
            return;
        }

        var question = enabling
            ? "Avviare Ryzhuk Assistant (tray) automaticamente all'accesso a Windows?"
            : "Disattivare l'avvio automatico dell'app nella tray?";
        var confirmed = MessageBox.Show(question, "Ryzhuk Assistant", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        try
        {
            _autostart.Toggle(confirmed);
        }
        catch (Exception ex) when (IsRegistryFailure(ex))
        {
            ShowBalloon("Impostazione di avvio non modificata: accesso negato.", ToolTipIcon.Warning);
        }

        RefreshAutostartCheck();
    }

    private void PostToUi(Action action)
    {
        if (_menu.IsDisposed)
        {
            return;
        }

        try
        {
            _menu.BeginInvoke(action);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            // Shutting down.
        }
    }

    private void Shutdown()
    {
        _flushTimer.Stop();
        _shutdown.Cancel();
        _icon.Visible = false;
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _shutdown.Cancel();
            // Best-effort: let the loops observe the cancellation before their HTTP clients and token source go away (they never fault).
            Task.WaitAll([_controllerLoop, _eventsLoop], TimeSpan.FromSeconds(2));
            _flushTimer.Dispose();
            _icon.Dispose();
            _menu.Dispose();
            _controlHttp.Dispose();
            _streamHttp.Dispose();
            _shutdown.Dispose();
        }

        base.Dispose(disposing);
    }
}
