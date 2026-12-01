using Microsoft.Win32.SafeHandles;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.PrivilegedBroker;

namespace Ryzhuk.Assistant.Tests.PrivilegedBroker;

public sealed class BrokerServerCheckTests
{
    private const string UserSid = "S-1-5-21-1004336348-1177238915-682003330-1001";
    // A fixed rooted path, never TEMP: the decision is lexical and a TEMP with an 8.3 segment (RYZHUK~1) would be refused.
    private static readonly string Install = OperatingSystem.IsWindows() ? @"C:\RzTest\RyzhukBroker" : "/rz-test/RyzhukBroker";
    private static readonly string Image = Path.Combine(Install, "Ryzhuk.Broker.exe");

    /// <summary>Fake identity: supplies the facts a real pipe query would read and lets the production decision judge them.</summary>
    private sealed class FakeIdentity(string? sid, string? imagePath, bool exited = false, string? installDir = null, bool unreadable = false) : IPipePeerIdentity
    {
        public BrokerPeerCheck CheckServer(SafePipeHandle pipe) =>
            unreadable ? throw new IOException("token query failed") : BrokerServerPolicy.Decide(sid, imagePath, exited, installDir ?? Install);
    }

    private static (BrokerPeerCheck Check, int Sent) Send(IPipePeerIdentity identity)
    {
        var sent = 0;
        using var pipe = new SafePipeHandle(IntPtr.Zero, ownsHandle: false);
        var check = BrokerServerGate.SendIfTrusted(identity, pipe, () => sent++);
        return (check, sent);
    }

    private static void AssertRefused(IPipePeerIdentity identity, string reason)
    {
        var (check, sent) = Send(identity);
        Assert.False(check.Ok);
        Assert.Equal(reason, check.Reason);
        Assert.Equal(0, sent);
    }

    [Fact]
    public void SystemServer_InsideInstallFolder_IsTrusted_AndTheRequestIsSent()
    {
        var (check, sent) = Send(new FakeIdentity(BrokerServerPolicy.LocalSystemSid, Image));
        Assert.True(check.Ok, check.Reason);
        Assert.Equal(1, sent);
    }

    [Fact]
    public void InstallFolder_ComparedIgnoringCase_WithOrWithoutTrailingSeparator()
    {
        Assert.True(BrokerServerPolicy.Decide(BrokerServerPolicy.LocalSystemSid, Image.ToUpperInvariant(), false, Install + Path.DirectorySeparatorChar).Ok);
        Assert.True(BrokerServerPolicy.Decide(BrokerServerPolicy.LocalSystemSid, Path.Combine(Install, "bin", "x.exe"), false, Install).Ok);
    }

    [Fact]
    public void UserSid_IsServerNotSystem() => AssertRefused(new FakeIdentity(UserSid, Image), "server_not_system");

    [Theory]
    [InlineData("S-1-5-18-1")]
    [InlineData("s-1-5-18 ")]
    [InlineData("S-1-5-19")]
    public void SidThatOnlyLooksLikeSystem_IsServerNotSystem(string sid) => AssertRefused(new FakeIdentity(sid, Image), "server_not_system");

    [Fact]
    public void ImageOutsideInstallFolder_IsWrongImage() =>
        AssertRefused(new FakeIdentity(BrokerServerPolicy.LocalSystemSid, Path.Combine(Path.GetTempPath(), "evil.exe")), "server_wrong_image");

    [Fact]
    public void SiblingFolderWithSamePrefix_IsWrongImage() =>
        AssertRefused(new FakeIdentity(BrokerServerPolicy.LocalSystemSid, Path.Combine(Install + "Evil", "Ryzhuk.Broker.exe")), "server_wrong_image");

    [Fact]
    public void DotDotEscape_IsWrongImage() =>
        AssertRefused(new FakeIdentity(BrokerServerPolicy.LocalSystemSid, Install + Path.DirectorySeparatorChar + ".." + Path.DirectorySeparatorChar + "evil.exe"), "server_wrong_image");

    [Fact]
    public void TheInstallFolderItself_IsWrongImage() =>
        AssertRefused(new FakeIdentity(BrokerServerPolicy.LocalSystemSid, Install), "server_wrong_image");

    [Theory]
    [InlineData("relative/Ryzhuk.Broker.exe")]
    [InlineData("\\\\?\\C:\\x\\Ryzhuk.Broker.exe")]
    [InlineData("\\\\server\\share\\Ryzhuk.Broker.exe")]
    public void NotAPlainAbsolutePath_IsWrongImage(string image) =>
        AssertRefused(new FakeIdentity(BrokerServerPolicy.LocalSystemSid, image), "server_wrong_image");

    [Fact]
    public void ImageWithNulOrStreamSyntax_IsWrongImage()
    {
        AssertRefused(new FakeIdentity(BrokerServerPolicy.LocalSystemSid, Image + "\0.txt"), "server_wrong_image");
        AssertRefused(new FakeIdentity(BrokerServerPolicy.LocalSystemSid, Image + ":stream"), "server_wrong_image");
    }

    [Fact]
    public void ImageWithShortNameSegment_IsWrongImage() =>
        AssertRefused(new FakeIdentity(BrokerServerPolicy.LocalSystemSid, Path.Combine(Install, "RYZHUK~1", "x.exe")), "server_wrong_image");

    [Fact]
    public void ExitedServer_IsServerGone() =>
        AssertRefused(new FakeIdentity(BrokerServerPolicy.LocalSystemSid, Image, exited: true), "server_gone");

    [Theory]
    [InlineData(null, "img")]
    [InlineData("", "img")]
    [InlineData("S-1-5-18", null)]
    [InlineData("S-1-5-18", "")]
    public void MissingSidOrImage_IsServerGone(string? sid, string? image) =>
        AssertRefused(new FakeIdentity(sid, image is "img" ? Image : image), "server_gone");

    [Fact]
    public void MissingInstallFolder_IsServerGone() =>
        Assert.Equal("server_gone", BrokerServerPolicy.Decide(BrokerServerPolicy.LocalSystemSid, Image, false, null).Reason);

    [Fact]
    public void UnreadableIdentity_FailsClosed_AsServerGone() =>
        AssertRefused(new FakeIdentity(BrokerServerPolicy.LocalSystemSid, Image, unreadable: true), "server_gone");

    [Fact]
    public void NullCheck_FailsClosed_AsServerGone() => AssertRefused(new NullIdentity(), "server_gone");

    private sealed class NullIdentity : IPipePeerIdentity
    {
        public BrokerPeerCheck CheckServer(SafePipeHandle pipe) => null!;
    }
}
