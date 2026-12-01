using System.Diagnostics;
using Ryzhuk.Assistant.Core.Identity;
using Ryzhuk.Assistant.Core.Identity.Import;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Identity;

/// <summary>A named pipe in a bundle must be refused before it is ever opened (an open would block forever). Linux only: mkfifo.</summary>
[Trait("Category", "Slow")]
public sealed class IdentityBundleIntakeFifoTests : IDisposable
{
    private static readonly TimeSpan Ceiling = TimeSpan.FromSeconds(30);
    private readonly IdentityBundleFixture _f = new();

    public void Dispose() => _f.Dispose();

    private static void MakeFifo(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var psi = new ProcessStartInfo("mkfifo") { UseShellExecute = false, RedirectStandardError = true };
        psi.ArgumentList.Add(path);
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("mkfifo did not start");
        Assert.True(process.WaitForExit((int)Ceiling.TotalMilliseconds), "mkfifo did not finish");
        Assert.Equal(0, process.ExitCode);
    }

    /// <summary>Runs the intake on a worker: a regression that opens the pipe would hang it, and the test then fails instead of hanging the run.</summary>
    private IdentityBundleException RefusalWithoutHanging(string name)
    {
        var work = Task.Run(() => Record.Exception(() => _f.Intake.Receive(name, CancellationToken.None)));
        Assert.True(work.Wait(Ceiling), "the intake blocked on a named pipe (it was opened)");
        return Assert.IsType<IdentityBundleException>(work.Result);
    }

    [SkippableFact]
    public void ListedNamedPipe_IsRefusedBeforeItIsOpened()
    {
        Skip.IfNot(OperatingSystem.IsLinux(), "mkfifo exists only on Linux");
        _f.Make("b1", new Dictionary<string, string> { ["a.md"] = "one" });
        var pipe = Path.Combine(_f.BundleDir("b1"), "files", "p.md");
        MakeFifo(pipe);
        _f.WriteManifest("b1", new Dictionary<string, string> { ["a.md"] = IdentityBundleFixture.Sha("one"u8.ToArray()), ["p.md"] = new string('0', 64) });

        var ex = RefusalWithoutHanging("b1");

        Assert.Equal(IdentityBundleCodes.BadPath, ex.Code);
        Assert.Empty(_f.InboxEntries());
    }

    [SkippableFact]
    public void UnlistedNamedPipe_IsRefusedBeforeItIsOpened()
    {
        Skip.IfNot(OperatingSystem.IsLinux(), "mkfifo exists only on Linux");
        _f.Make("b1", new Dictionary<string, string> { ["a.md"] = "one" });
        MakeFifo(Path.Combine(_f.BundleDir("b1"), "files", "sub", "p.md"));

        var ex = RefusalWithoutHanging("b1");

        Assert.Equal(IdentityBundleCodes.BadPath, ex.Code);
        Assert.Empty(_f.InboxEntries());
    }

    [SkippableFact]
    public void NamedPipeAsManifest_IsRefusedBeforeItIsOpened()
    {
        Skip.IfNot(OperatingSystem.IsLinux(), "mkfifo exists only on Linux");
        _f.Make("b1", new Dictionary<string, string> { ["a.md"] = "one" });
        var manifest = Path.Combine(_f.BundleDir("b1"), "MANIFEST.json");
        File.Delete(manifest);
        MakeFifo(manifest);

        var ex = RefusalWithoutHanging("b1");

        Assert.Equal(IdentityBundleCodes.BadPath, ex.Code);
        Assert.Empty(_f.InboxEntries());
    }
}
