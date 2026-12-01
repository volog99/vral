using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tray;

namespace Ryzhuk.Assistant.Tests.Tray;

public sealed class AutostartTests
{
    private sealed class FakeRegistration : IAutostartRegistration
    {
        public bool Registered { get; set; }

        public List<string> Calls { get; } = [];

        public bool IsRegistered() => Registered;

        public void Register()
        {
            Calls.Add("register");
            Registered = true;
        }

        public void Unregister()
        {
            Calls.Add("unregister");
            Registered = false;
        }
    }

    [Fact]
    public void Default_IsOff_AndConstructionRegistersNothing()
    {
        var registration = new FakeRegistration();

        var toggle = new AutostartToggle(registration);

        Assert.False(toggle.IsEnabled);
        Assert.True(toggle.RequiresConfirmation);
        Assert.Empty(registration.Calls);
    }

    [Fact]
    public void Toggle_WithoutConfirmation_ChangesNothing()
    {
        var registration = new FakeRegistration();
        var toggle = new AutostartToggle(registration);

        Assert.False(toggle.Toggle(confirmed: false));

        Assert.Empty(registration.Calls);
        Assert.False(registration.Registered);
    }

    [Fact]
    public void Toggle_Confirmed_RegistersThenUnregisters()
    {
        var registration = new FakeRegistration();
        var toggle = new AutostartToggle(registration);

        Assert.True(toggle.Toggle(confirmed: true));
        Assert.True(toggle.IsEnabled);
        Assert.False(toggle.Toggle(confirmed: true));
        Assert.False(toggle.IsEnabled);

        Assert.Equal(["register", "unregister"], registration.Calls);
    }

    [Fact]
    public void Toggle_ReflectsTheRealStateWhenItWasChangedElsewhere()
    {
        var registration = new FakeRegistration { Registered = true };
        var toggle = new AutostartToggle(registration);

        Assert.True(toggle.IsEnabled);
        Assert.False(toggle.Toggle(confirmed: true));
        Assert.Equal(["unregister"], registration.Calls);
    }

    [Fact]
    public void Quote_WrapsAbsolutePathInDoubleQuotes()
    {
        var path = Path.Combine(Path.GetTempPath(), "dir with spaces", "Ryzhuk.Assistant.Tray.exe");

        Assert.Equal($"\"{path}\"", AutostartCommand.Quote(path));
        Assert.Equal("RyzhukAssistantTray", AutostartCommand.ValueName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("relative\\tray.exe")]
    [InlineData("tray.exe")]
    public void Quote_RejectsEmptyOrRelativePaths(string path)
    {
        Assert.ThrowsAny<ArgumentException>(() => AutostartCommand.Quote(path));
    }

    [Fact]
    public void Quote_RejectsQuotesAndControlCharacters()
    {
        var root = Path.GetTempPath();

        Assert.Throws<ArgumentException>(() => AutostartCommand.Quote(Path.Combine(root, "a\"b.exe")));
        Assert.Throws<ArgumentException>(() => AutostartCommand.Quote(Path.Combine(root, "a\nb.exe")));
    }
}

public sealed class TrayTokenTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rz-tray-" + Guid.NewGuid().ToString("n"));

    public TrayTokenTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void TryReadToken_MissingFile_ReturnsNull_AndCreatesNothing()
    {
        var path = Path.Combine(_dir, AssistantDataPaths.OwnerTokenFileName);

        Assert.Null(OwnerTokenStore.TryReadToken(path));
        Assert.False(File.Exists(path));
        Assert.Empty(Directory.GetFileSystemEntries(_dir));
    }

    [Theory]
    [InlineData("not-a-token")]
    [InlineData("QUJD")] // valid base64url but only 3 bytes
    public void TryReadToken_GarbageFile_ReturnsNull_AndLeavesFileUntouched(string content)
    {
        var path = Path.Combine(_dir, AssistantDataPaths.OwnerTokenFileName);
        var bytes = LocalSecretBox.Protect(System.Text.Encoding.UTF8.GetBytes(content));
        File.WriteAllBytes(path, bytes);

        Assert.Null(OwnerTokenStore.TryReadToken(path));
        Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    [Fact]
    public void TryReadToken_ReturnsTheStoredToken_SameAsTheHostWrote()
    {
        var paths = new AssistantDataPaths(_dir);
        var token = new OwnerTokenStore(paths).EnsureToken();

        Assert.Equal(token, OwnerTokenStore.TryReadToken(paths.OwnerTokenPath));
    }

    [Fact]
    public void ResolveRootDirectory_HonoursExplicitRoot_WithoutCreatingFolders()
    {
        var root = Path.Combine(_dir, "not-created");

        Assert.Equal(root, AssistantDataPaths.ResolveRootDirectory(root));
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public async Task Canary_TokenNeverAppearsInStateOrMessages()
    {
        var handler = new FakeApiHandler { ThrowOnSend = new HttpRequestException(Canary.Token) };
        var controller = new TrayController(new HttpClient(handler), new Uri("http://127.0.0.1:8802/v1/assistant"), new FixedTokenSource(Canary.Token), FakeHostListenerVerifier.Ours());
        var captured = new List<string>();
        controller.StateChanged += state => captured.AddRange([state.Tooltip, state.ActiveModel, state.AutonomyMode ?? "", state.PresenceMode ?? "", state.ToString()]);

        await controller.RefreshAsync();
        var stop = await controller.StopAsync();
        var resume = await controller.ResumeAsync(confirmed: true);
        captured.AddRange([stop.Message, resume.Message, controller.State.ToString()]);

        Assert.NotEmpty(captured);
        Assert.All(captured, text => Assert.DoesNotContain(Canary.Token, text));
    }
}
