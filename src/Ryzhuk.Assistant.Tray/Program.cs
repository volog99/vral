using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tray;

internal static class Program
{
    // "Local\" is per logon session, i.e. per interactive user.
    private const string SingleInstanceMutexName = @"Local\RyzhukAssistantTray";

    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var createdNew);
        if (!createdNew)
        {
            return;
        }

        ApplicationConfiguration.Initialize();
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exePath))
        {
            return;
        }

        // Autostart stays whatever the owner set in the menu: nothing is registered here.
        var audit = new AuditLedger(new AssistantDataPaths());
        using var context = new TrayApplicationContext(TrayComposition.CreateAutostart(new WindowsAutostartRegistration(exePath), audit));
        Application.Run(context);
    }
}
