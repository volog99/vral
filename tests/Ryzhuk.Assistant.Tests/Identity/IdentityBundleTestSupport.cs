using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Identity.Import;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Identity;

/// <summary>Synthetic bundles in a unique temp root (no real data); the manifest format is the one the importer reads.</summary>
internal sealed class IdentityBundleFixture : IDisposable
{
    private readonly bool _ownsRoot;

    /// <param name="root">A data root another component owns (a host test); the fixture then never deletes it.</param>
    public IdentityBundleFixture(string? root = null)
    {
        _ownsRoot = root is null;
        Root = root ?? Path.Combine(Path.GetTempPath(), "ryzhuk-bundle-" + Guid.NewGuid().ToString("N"));
        Paths = new AssistantDataPaths(Root);
        Audit = new AuditLedger(Paths);
        Directory.CreateDirectory(Paths.IdentityImportDropDir);
        Directory.CreateDirectory(Paths.IdentityInboxDir);
        Intake = new IdentityBundleIntake(Paths, IdentityTestSupport.Redactor(), Audit);
    }

    public string Root { get; }

    public AssistantDataPaths Paths { get; }

    public AuditLedger Audit { get; }

    public IdentityBundleIntake Intake { get; }

    public string BundleDir(string name) => Path.Combine(Paths.IdentityImportDropDir, name);

    public static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>Writes <c>files/&lt;rel&gt;</c> (the core file at the bundle root) and a manifest listing every file with its real hash.</summary>
    public string Make(string name, IReadOnlyDictionary<string, string> files, string[]? skipped = null)
    {
        var listed = new Dictionary<string, string>();
        foreach (var (rel, text) in files)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            WriteFile(name, rel, bytes);
            listed[rel] = Sha(bytes);
        }

        WriteManifest(name, listed, skipped);
        return BundleDir(name);
    }

    public void WriteFile(string name, string rel, byte[] bytes)
    {
        var path = rel == IdentityBundleIntake.CoreFileName ? Path.Combine(BundleDir(name), rel) : Path.Combine(BundleDir(name), "files", rel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    public void WriteManifest(string name, IReadOnlyDictionary<string, string> listed, string[]? skipped = null) =>
        WriteManifestJson(name, JsonSerializer.Serialize(new { created = "2026-11-01", root = "synthetic", files = listed, skipped = skipped ?? [], repos = Array.Empty<string>() }));

    public void WriteManifestJson(string name, string json) => WriteManifestBytes(name, Encoding.UTF8.GetBytes(json));

    public void WriteManifestBytes(string name, byte[] bytes)
    {
        Directory.CreateDirectory(BundleDir(name));
        File.WriteAllBytes(Path.Combine(BundleDir(name), "MANIFEST.json"), bytes);
    }

    public IdentityBundleException Refusal(string name) => Assert.Throws<IdentityBundleException>(() => Intake.Receive(name, CancellationToken.None));

    public string[] InboxEntries() => Directory.Exists(Paths.IdentityInboxDir) ? Directory.GetFileSystemEntries(Paths.IdentityInboxDir) : [];

    public AuditRecord[] AuditFor(string actionPrefix) => Audit.ReadAll().Where(r => r.Action.StartsWith(actionPrefix, StringComparison.Ordinal)).ToArray();

    public void Dispose()
    {
        if (_ownsRoot)
        {
            TestDirectories.DeleteRecursive(Root);
        }
    }
}
