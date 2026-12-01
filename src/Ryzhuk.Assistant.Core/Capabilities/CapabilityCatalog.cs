namespace Ryzhuk.Assistant.Core.Capabilities;

public static class CapabilityCatalog
{
    public static IReadOnlyList<CapabilityDescriptor> CreateDefaults() =>
    [
        new(Capabilities.ReadSystemStatus, "System status", CapabilityRisk.Safe, false, "Read basic local system status."),
        new(Capabilities.FilesRead, "Read files", CapabilityRisk.Safe, false, "Read permitted files."),
        new(Capabilities.FilesWrite, "Write files", CapabilityRisk.Sensitive, true, "Create or modify permitted files."),
        new(Capabilities.ProcessStart, "Start process", CapabilityRisk.Sensitive, true, "Run an allowed application or process (owner approval required)."),
        new(Capabilities.ProcessStop, "Stop process", CapabilityRisk.Sensitive, true, "Stop an application or process."),
        new(Capabilities.TerminalExecute, "Execute terminal command", CapabilityRisk.Critical, true, "Execute a local shell command."),
        new(Capabilities.BrowserControl, "Control browser", CapabilityRisk.Sensitive, true, "Interact with a browser."),
        new(Capabilities.InputControl, "Control input", CapabilityRisk.Critical, true, "Control mouse and keyboard."),
        new(Capabilities.ScreenCapture, "Capture screen", CapabilityRisk.Sensitive, true, "Capture the local screen."),
        new(Capabilities.GitOperate, "Operate Git", CapabilityRisk.Sensitive, true, "Perform Git operations in authorized workspaces."),
        new(Capabilities.ResearchWeb, "Web research and downloads", CapabilityRisk.Sensitive, true, "Download public web pages and files into quarantine."),
        new(Capabilities.VoiceMicrophone, "Voice microphone", CapabilityRisk.Sensitive, true, "Capture owner speech from the microphone for push-to-talk voice turns."),
        new(Capabilities.PerceptionProcesses, "Process perception", CapabilityRisk.Sensitive, true, "List the names of running processes (untrusted data, redacted)."),
        new(Capabilities.PerceptionWindows, "Window perception", CapabilityRisk.Sensitive, true, "List the titles of open windows (untrusted data, redacted)."),
        new(Capabilities.Broker, "Privileged broker", CapabilityRisk.Critical, true, "Run privileged maintenance and install steps through the broker service."),
        new(Capabilities.UiAutomation, "UI automation", CapabilityRisk.Critical, true, "Operate other applications through UI Automation."),
        new(Capabilities.UiVision, "UI vision", CapabilityRisk.Sensitive, true, "Read the screen to drive UI Automation.")
    ];
}
