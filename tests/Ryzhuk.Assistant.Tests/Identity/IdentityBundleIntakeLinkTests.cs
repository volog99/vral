using Ryzhuk.Assistant.Core.Identity;
using Ryzhuk.Assistant.Tests.CodingTasks;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Identity;

[Trait("Category", "Slow")]
public sealed class IdentityBundleIntakeLinkTests : IDisposable
{
    private readonly IdentityBundleFixture _f = new();

    public void Dispose() => _f.Dispose();

    [SkippableFact]
    public void Junction_IsRefused()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "directory junctions only exist on NTFS");
        _f.Make("b1", new Dictionary<string, string> { ["a.md"] = "one" });
        var target = Path.Combine(_f.Root, "outside");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "x.md"), "outside");
        LinkTestHelpers.CreateJunction(Path.Combine(_f.BundleDir("b1"), "files", "jn"), target);

        var ex = _f.Refusal("b1");

        Assert.Equal(IdentityBundleCodes.Symlink, ex.Code);
        Assert.Empty(_f.InboxEntries());
    }
}
