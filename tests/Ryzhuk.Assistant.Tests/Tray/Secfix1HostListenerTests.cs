using System.Net;
using System.Net.Sockets;
using System.Text;
using Ryzhuk.Assistant.Tray;

namespace Ryzhuk.Assistant.Tests.Tray;

/// <summary>Verifier fake: answers a fixed value (or throws) and records every port it was asked about.</summary>
internal sealed class FakeHostListenerVerifier : IHostListenerVerifier
{
    public bool Answer { get; set; }

    public Exception? Throw { get; set; }

    public Action<int>? OnCall { get; set; }

    public List<int> Ports { get; } = [];

    public bool IsOurHost(int port)
    {
        Ports.Add(port);
        OnCall?.Invoke(Ports.Count);
        if (Throw is not null)
        {
            throw Throw;
        }

        return Answer;
    }

    public static FakeHostListenerVerifier Ours() => new() { Answer = true };

    public static FakeHostListenerVerifier Foreign() => new() { Answer = false };
}

/// <summary>A real loopback TCP listener that records every raw request (a stand-in for a hostile local process).</summary>
internal sealed class RecordingLoopbackListener : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();
    private readonly List<string> _requests = [];
    private int _connections;

    public RecordingLoopbackListener()
    {
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = Task.Run(AcceptLoopAsync);
    }

    public int Port { get; }

    public Uri BaseUri => new($"http://127.0.0.1:{Port}/v1/assistant");

    /// <summary>Called (on a background thread) after a request was recorded.</summary>
    public Action? OnRequest { get; set; }

    public int Connections => Volatile.Read(ref _connections);

    public string[] Requests
    {
        get
        {
            lock (_gate)
            {
                return [.. _requests];
            }
        }
    }

    public bool SawAuthorization => Requests.Any(r => r.Contains("authorization:", StringComparison.OrdinalIgnoreCase));

    public bool SawCanary => Requests.Any(r => r.Contains(Canary.Token, StringComparison.Ordinal));

    private async Task AcceptLoopAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
                Interlocked.Increment(ref _connections);
                _ = Task.Run(() => ServeAsync(client));
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
        {
            // Test over.
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                var buffer = new byte[8192];
                var received = new StringBuilder();
                while (!received.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
                {
                    var read = await stream.ReadAsync(buffer, _stop.Token).ConfigureAwait(false);
                    if (read == 0)
                    {
                        return;
                    }

                    received.Append(Encoding.ASCII.GetString(buffer, 0, read));
                }

                lock (_gate)
                {
                    _requests.Add(received.ToString());
                }

                var reply = Encoding.ASCII.GetBytes("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(reply, _stop.Token).ConfigureAwait(false);
                OnRequest?.Invoke();
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or SocketException)
            {
                // Peer went away.
            }
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        _stop.Dispose();
    }
}

/// <summary>SECFIX1 slice 2 (F3): the tray never sends the owner bearer to a loopback listener it has not verified as our host.</summary>
[Trait("Category", "Slow")]
public sealed class Secfix1HostListenerTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private static HttpClient ControlClient() => TrayHttpClientFactory.CreateControlClient();

    // ---- the three call sites against a real foreign listener ----

    [Fact]
    public async Task Foreign_listener_never_receives_Authorization_controller_refresh_and_actions()
    {
        using var listener = new RecordingLoopbackListener();
        var verifier = FakeHostListenerVerifier.Foreign();
        var tokens = new FixedTokenSource(Canary.Token);
        var controller = new TrayController(ControlClient(), listener.BaseUri, tokens, verifier);

        var state = await controller.RefreshAsync();
        var stop = await controller.StopAsync();
        var resume = await controller.ResumeAsync(confirmed: true);

        Assert.Equal(TrayHealth.ListenerNotVerified, state.Health);
        Assert.Equal("listener_not_verified", TrayHealthLabels.Label(state.Health));
        Assert.False(stop.Success);
        Assert.False(resume.Success);
        Assert.Equal(0, listener.Connections);
        Assert.False(listener.SawAuthorization);
        Assert.Equal(0, tokens.Reads);
        Assert.All(verifier.Ports, port => Assert.Equal(listener.Port, port));
        Assert.NotEmpty(verifier.Ports);
        Assert.DoesNotContain(Canary.Token, state.Tooltip + stop.Message + resume.Message + state);
    }

    [Fact]
    public async Task Foreign_listener_never_receives_Authorization_login_client()
    {
        using var listener = new RecordingLoopbackListener();
        var tokens = new FixedTokenSource(Canary.Token);
        var client = new PanelLoginClient(ControlClient(), listener.BaseUri, tokens, FakeHostListenerVerifier.Foreign());

        var result = await client.RequestLoginLinkAsync();

        Assert.False(result.Success);
        Assert.Null(result.Url);
        Assert.Equal(0, listener.Connections);
        Assert.False(listener.SawAuthorization);
        Assert.Equal(0, tokens.Reads);
        Assert.DoesNotContain(Canary.Token, result.Message);
    }

    [Fact]
    public async Task Foreign_listener_never_receives_Authorization_event_stream_and_every_reconnect_reverifies()
    {
        using var listener = new RecordingLoopbackListener();
        using var cts = new CancellationTokenSource(Patience);
        var verifier = FakeHostListenerVerifier.Foreign();
        verifier.OnCall = calls => { if (calls >= 4) { cts.Cancel(); } };
        var tokens = new FixedTokenSource(Canary.Token);
        var stream = new TrayEventStream(TrayHttpClientFactory.CreateStreamClient(), listener.BaseUri, tokens, verifier, new ImmediateTimeProvider());

        await stream.RunAsync(_ => { }, cts.Token);

        Assert.True(verifier.Ports.Count >= 4);
        Assert.Equal(0, listener.Connections);
        Assert.False(listener.SawAuthorization);
        Assert.Equal(0, tokens.Reads);
    }

    [Fact]
    public async Task Verified_listener_still_gets_the_bearer()
    {
        using var listener = new RecordingLoopbackListener();
        var verifier = FakeHostListenerVerifier.Ours();
        var controller = new TrayController(ControlClient(), listener.BaseUri, new FixedTokenSource(Canary.Token), verifier);
        var login = new PanelLoginClient(ControlClient(), listener.BaseUri, new FixedTokenSource(Canary.Token), verifier);

        await controller.RefreshAsync();
        Assert.Contains(listener.Requests, r => r.StartsWith("GET /v1/assistant/status", StringComparison.Ordinal) && r.Contains($"Bearer {Canary.Token}", StringComparison.Ordinal));

        await login.RequestLoginLinkAsync();
        Assert.Contains(listener.Requests, r => r.StartsWith("POST /v1/assistant/panel/login-code", StringComparison.Ordinal) && r.Contains($"Bearer {Canary.Token}", StringComparison.Ordinal));

        using var cts = new CancellationTokenSource(Patience);
        listener.OnRequest = () =>
        {
            if (listener.Requests.Any(r => r.StartsWith("GET /v1/assistant/events", StringComparison.Ordinal)))
            {
                cts.Cancel();
            }
        };
        var stream = new TrayEventStream(TrayHttpClientFactory.CreateStreamClient(), listener.BaseUri, new FixedTokenSource(Canary.Token), verifier, new ImmediateTimeProvider());
        await stream.RunAsync(_ => { }, cts.Token);
        Assert.Contains(listener.Requests, r => r.StartsWith("GET /v1/assistant/events", StringComparison.Ordinal) && r.Contains($"Bearer {Canary.Token}", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Verification_runs_on_every_request_and_every_login_link_not_once()
    {
        using var listener = new RecordingLoopbackListener();
        var verifier = FakeHostListenerVerifier.Ours();
        var controller = new TrayController(ControlClient(), listener.BaseUri, new FixedTokenSource(Canary.Token), verifier);
        var login = new PanelLoginClient(ControlClient(), listener.BaseUri, new FixedTokenSource(Canary.Token), verifier);

        await controller.RefreshAsync();
        var afterRefresh = verifier.Ports.Count;
        await controller.RefreshAsync();
        var afterSecondRefresh = verifier.Ports.Count;
        await login.RequestLoginLinkAsync();
        await login.RequestLoginLinkAsync();

        Assert.True(afterRefresh >= 1);
        Assert.True(afterSecondRefresh > afterRefresh);
        Assert.True(verifier.Ports.Count >= afterSecondRefresh + 2);
    }

    [Fact]
    public async Task Verifier_flips_to_foreign_between_calls_and_the_next_call_sends_nothing()
    {
        using var listener = new RecordingLoopbackListener();
        var verifier = FakeHostListenerVerifier.Ours();
        var login = new PanelLoginClient(ControlClient(), listener.BaseUri, new FixedTokenSource(Canary.Token), verifier);

        await login.RequestLoginLinkAsync();
        var connectionsWhileOurs = listener.Connections;
        verifier.Answer = false;
        var result = await login.RequestLoginLinkAsync();

        Assert.True(connectionsWhileOurs >= 1);
        Assert.False(result.Success);
        Assert.Equal(connectionsWhileOurs, listener.Connections);
    }

    [Fact]
    public async Task Verifier_flips_to_foreign_between_two_requests_of_one_refresh_and_the_second_carries_no_Authorization()
    {
        var handler = new FakeApiHandler().Route("GET /v1/assistant/status", HttpStatusCode.OK, Json.Status("online", "supervised"));
        // Calls: 1 = the early check, 2 = the status request, 3 = the config request (the host died, a foreign process took the port).
        var verifier = new FakeHostListenerVerifier { Answer = true };
        verifier.OnCall = calls => verifier.Answer = calls <= 2;
        var controller = new TrayController(new HttpClient(handler), new Uri("http://127.0.0.1:8802/v1/assistant"), new FixedTokenSource(Canary.Token), verifier);

        var state = await controller.RefreshAsync();

        Assert.Equal(TrayHealth.ListenerNotVerified, state.Health);
        Assert.Contains(handler.Requests, r => r.Path.EndsWith("/status", StringComparison.Ordinal) && r.Authorization is not null);
        Assert.DoesNotContain(handler.Requests, r => r.Path.EndsWith("/config", StringComparison.Ordinal));
        Assert.DoesNotContain(handler.Requests.Skip(1), r => r.Authorization is not null);
    }

    // ---- verifier failure fails closed ----

    [Fact]
    public async Task Verifier_exception_fails_closed_for_all_three_clients_without_leaking_text()
    {
        using var listener = new RecordingLoopbackListener();
        var verifier = new FakeHostListenerVerifier { Throw = new InvalidOperationException($"boom {Canary.Token}") };
        var tokens = new FixedTokenSource(Canary.Token);
        var controller = new TrayController(ControlClient(), listener.BaseUri, tokens, verifier);
        var login = new PanelLoginClient(ControlClient(), listener.BaseUri, tokens, verifier);

        var state = await controller.RefreshAsync();
        var stop = await controller.StopAsync();
        var link = await login.RequestLoginLinkAsync();

        using var cts = new CancellationTokenSource(Patience);
        verifier.OnCall = calls => { if (calls >= 3) { cts.Cancel(); } };
        var stream = new TrayEventStream(TrayHttpClientFactory.CreateStreamClient(), listener.BaseUri, tokens, verifier, new ImmediateTimeProvider());
        await stream.RunAsync(_ => { }, cts.Token);

        Assert.Equal(TrayHealth.ListenerNotVerified, state.Health);
        Assert.False(stop.Success);
        Assert.False(link.Success);
        Assert.Equal(0, listener.Connections);
        Assert.False(listener.SawAuthorization);
        Assert.Equal(0, tokens.Reads);
        Assert.DoesNotContain(Canary.Token, state.Tooltip + stop.Message + link.Message + state + link);
    }

    // ---- verifier logic (cross-platform, fakes) ----

    private const string Root = @"C:\Users\x\AppData\Local\RyzhukAssistantApp";
    private const string HostDir = Root + @"\da7980b\host";

    [Theory]
    [InlineData(@"C:\Users\x\AppData\Local\RyzhukAssistantApp\da7980b\host\Ryzhuk.Assistant.Host.exe", true)]
    [InlineData(@"c:\users\X\appdata\local\ryzhukassistantapp\DA7980B\HOST\ryzhuk.assistant.host.exe", true)]
    [InlineData(@"C:\Users\x\AppData\Local\RyzhukAssistantApp\old1234\host\Ryzhuk.Assistant.Host.exe", false)]
    [InlineData(@"C:\Users\x\AppData\Local\RyzhukAssistantApp\da7980b.tmp\host\Ryzhuk.Assistant.Host.exe", false)]
    [InlineData(@"C:\Users\x\AppData\Local\RyzhukAssistantApp\da7980b\tray\Ryzhuk.Assistant.Tray.exe", false)]
    [InlineData(@"C:\Users\x\AppData\Local\RyzhukAssistantApp\da7980b\host\Other.exe", false)]
    [InlineData(@"C:\Users\x\AppData\Local\RyzhukAssistantApp\da7980b\host\sub\Ryzhuk.Assistant.Host.exe", false)]
    [InlineData(@"C:\Users\x\AppData\Local\RyzhukAssistantApp\host\Ryzhuk.Assistant.Host.exe", false)]
    [InlineData(@"C:\Users\x\AppData\Local\RyzhukAssistantApp\da7980b\..\..\evil\host\Ryzhuk.Assistant.Host.exe", false)]
    [InlineData(@"C:\Users\x\AppData\Local\RyzhukAssistantApp\da7980b\..\old1234\host\Ryzhuk.Assistant.Host.exe", false)]
    [InlineData(@"C:\Users\x\AppData\Local\RyzhukAssistantApp2\da7980b\host\Ryzhuk.Assistant.Host.exe", false)]
    [InlineData(@"C:\Temp\Ryzhuk.Assistant.Host.exe", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Host_image_must_be_exactly_the_own_version_host_exe(string? path, bool expected)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.Equal(expected, HostImagePath.IsHostImage(path, HostDir));
    }

    [Fact]
    public void Host_image_without_a_host_directory_is_never_accepted()
    {
        Assert.False(HostImagePath.IsHostImage(@"C:\a\b\host\Ryzhuk.Assistant.Host.exe", null));
        Assert.False(HostImagePath.IsHostImage(@"C:\a\b\host\Ryzhuk.Assistant.Host.exe", ""));
    }

    private static ListenerOwnerVerifier Verifier(Func<int, IReadOnlyList<int>> owners, Func<int, string?> image) =>
        new(owners, image, HostDir);

    private static readonly string OurExe = Path.Combine(HostDir, "Ryzhuk.Assistant.Host.exe");

    [Fact]
    public void Single_owner_that_is_our_host_is_accepted()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.True(Verifier(_ => [100], pid => pid == 100 ? OurExe : null).IsOurHost(8802));
    }

    [Fact]
    public void A_host_of_another_version_folder_is_rejected_even_under_the_same_app_root()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var stale = Path.Combine(Root, "old1234", "host", "Ryzhuk.Assistant.Host.exe");
        var staging = Path.Combine(Root, "da7980b.tmp", "host", "Ryzhuk.Assistant.Host.exe");

        Assert.False(Verifier(_ => [100], _ => stale).IsOurHost(8802));
        Assert.False(Verifier(_ => [100], _ => staging).IsOurHost(8802));
    }

    [Fact]
    public void Any_foreign_owner_rejects_even_when_another_owner_is_ours()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.False(Verifier(_ => [100, 200], pid => pid == 100 ? OurExe : @"C:\Temp\evil.exe").IsOurHost(8802));
    }

    [Fact]
    public void No_listener_unreadable_path_and_enumeration_failure_are_all_rejected()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.False(Verifier(_ => [], _ => OurExe).IsOurHost(8802));
        Assert.False(Verifier(_ => [100], _ => null).IsOurHost(8802));
        Assert.False(Verifier(_ => throw new InvalidOperationException("table"), _ => OurExe).IsOurHost(8802));
        Assert.False(Verifier(_ => [100], _ => throw new UnauthorizedAccessException("denied")).IsOurHost(8802));
        Assert.False(Verifier(_ => [100], _ => OurExe).IsOurHost(0));
        Assert.False(Verifier(_ => [100], _ => OurExe).IsOurHost(70000));
        Assert.False(new ListenerOwnerVerifier(_ => [100], _ => OurExe, null).IsOurHost(8802));
    }

    [Theory]
    [InlineData(@"C:\Users\x\AppData\Local\RyzhukAssistantApp\da7980b\tray\", HostDir)]
    [InlineData(@"C:\Users\x\AppData\Local\RyzhukAssistantApp\da7980b\tray", HostDir)]
    [InlineData(@"C:\Users\x\AppData\Local\RyzhukAssistantApp\da7980b\TRAY\", HostDir)]
    [InlineData(@"C:\repo\src\Ryzhuk.Assistant.Tray\bin\Release\net10.0-windows\", null)]
    [InlineData(@"C:\v\tray\", null)]
    [InlineData(@"C:\v\tray", null)]
    [InlineData(@"C:\tray\", null)]
    [InlineData("", null)]
    public void Host_directory_is_the_sibling_of_the_own_published_tray_folder_only(string baseDirectory, string? expected)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.Equal(expected, HostListenerVerifiers.ResolveHostDirectory(baseDirectory));
    }

    // ---- real Windows implementation against this very process ----

    [Fact]
    public void Real_table_reports_this_process_as_owner_of_its_own_listener()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var listener = new RecordingLoopbackListener();

        var owners = WindowsTcpListeners.GetOwningProcessIds(listener.Port);

        Assert.Contains(Environment.ProcessId, owners);
        Assert.Equal(Environment.ProcessPath, WindowsTcpListeners.TryGetImagePath(Environment.ProcessId));
    }

    [Fact]
    public void Real_verifier_rejects_a_listener_that_is_not_the_host_exe()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var listener = new RecordingLoopbackListener();
        // The test host (this process) owns the port and is not <AppRoot>\<version>\host\Ryzhuk.Assistant.Host.exe.
        var verifier = HostListenerVerifiers.Create(Path.Combine(Path.GetTempPath(), "app", "ver", "tray"));

        Assert.False(verifier.IsOurHost(listener.Port));
    }

    [SkippableFact]
    public void Real_table_sees_and_rejects_a_foreign_listener_on_IPv6_loopback()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Skip.IfNot(Socket.OSSupportsIPv6, "IPv6 loopback is not available here.");

        TcpListener v6;
        try
        {
            v6 = new TcpListener(IPAddress.IPv6Loopback, 0);
            v6.Start();
        }
        catch (SocketException)
        {
            Skip.If(true, "IPv6 loopback cannot be bound here.");
            return;
        }

        try
        {
            var port = ((IPEndPoint)v6.LocalEndpoint).Port;

            // The IPv6 table is really read (this process owns the port), and a non-host owner is rejected.
            Assert.Contains(Environment.ProcessId, WindowsTcpListeners.GetOwningProcessIds(port));
            Assert.False(HostListenerVerifiers.Create(Path.Combine(Path.GetTempPath(), "app", "ver", "tray")).IsOurHost(port));
        }
        finally
        {
            v6.Stop();
        }
    }

    [Fact]
    public void Real_verifier_rejects_a_port_nobody_listens_on()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var free = new TcpListener(IPAddress.Loopback, 0);
        free.Start();
        var port = ((IPEndPoint)free.LocalEndpoint).Port;
        free.Stop();

        Assert.False(HostListenerVerifiers.Create(Path.Combine(Path.GetTempPath(), "app", "ver", "tray")).IsOurHost(port));
    }

    [Fact]
    public void Production_default_verifier_in_a_non_published_layout_rejects_everything()
    {
        using var listener = new RecordingLoopbackListener();

        // AppContext.BaseDirectory of the test run is not <AppRoot>\<version>\tray: no app root, so nothing is "our host".
        var verifier = HostListenerVerifiers.CreateForCurrentProcess();

        Assert.False(verifier.IsOurHost(listener.Port));
        Assert.False(verifier.IsOurHost(8802));
    }

    [Fact]
    public void Non_windows_style_deny_all_verifier_always_rejects()
    {
        Assert.False(HostListenerVerifiers.DenyAll.IsOurHost(8802));
    }
}
