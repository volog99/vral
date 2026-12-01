namespace Ryzhuk.Assistant.Core.Capabilities;

public static class Capabilities
{
    public const string ReadSystemStatus = "system.status.read";
    public const string FilesRead = "filesystem.read";
    public const string FilesWrite = "filesystem.write";
    public const string ProcessStart = "process.start";
    public const string ProcessStop = "process.stop";
    public const string TerminalExecute = "terminal.execute";
    public const string BrowserControl = "browser.control";
    public const string InputControl = "input.control";
    public const string ScreenCapture = "screen.capture";
    public const string GitOperate = "git.operate";
    /// <summary>Web research and downloads (TASK-045a): off until the owner approves it; see <c>SafeWebFetcher</c>.</summary>
    public const string ResearchWeb = "research.web";
    /// <summary>Push-to-talk microphone capture (TASK-024): off until the owner turns it on; see <c>VoiceMicrophoneSwitch</c>.</summary>
    public const string VoiceMicrophone = "voice.microphone";
    /// <summary>Listing running processes (TASK-025): off until the owner turns it on; see <c>PerceptionSwitch</c>.</summary>
    public const string PerceptionProcesses = "perception.processes";
    /// <summary>Listing window titles (TASK-025): off until the owner turns it on; see <c>PerceptionSwitch</c>.</summary>
    public const string PerceptionWindows = "perception.windows";
    /// <summary>Privileged broker service (PrivilegedBroker plan T1): off until the owner turns it on; see <c>AutonomyGuard</c>.</summary>
    public const string Broker = "broker";
    /// <summary>UI Automation of other apps (PrivilegedBroker plan T1): off until the owner turns it on; see <c>AutonomyGuard</c>.</summary>
    public const string UiAutomation = "ui_automation";
    /// <summary>Screen vision for UI Automation (PrivilegedBroker plan T1): off until the owner turns it on; see <c>AutonomyGuard</c>.</summary>
    public const string UiVision = "ui_vision";
}
