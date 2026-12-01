using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Backup;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>TASK-032a: encrypted backup, verify and restore round trip, secret exclusion, size and path guards, preconditions.</summary>
[Trait("Category", "Slow")]
public sealed class BackupServiceTests : IDisposable
{
    private readonly BackupWorkspace _ws = new();

    public void Dispose() => _ws.Dispose();

    private BackupCreateResult Create() => _ws.Service().Create(_ws.Data, _ws.Target, BackupWorkspace.Passphrase);

    [Fact]
    public void Round_trip_restores_identical_files_and_a_consistent_database_despite_a_pending_write()
    {
        _ws.Populate();
        var expected = BackupWorkspace.Hashes(_ws.Data);
        foreach (var excluded in new[] { "assistant.db", "owner.token", "audit.key", "infrastructure-credentials.json", "peer_identity.json", "keys/deploy.pem", "local_model_profiles_cache.json", "missions/clone-1/readme.txt", "cache/page.html", "retention.json.tmp-0123" })
        {
            expected.Remove(excluded);
        }

        // A writer holds an uncommitted transaction (RESERVED lock) while the backup runs.
        using var writer = BackupWorkspace.Open(_ws.DatabasePath);
        using var pending = writer.BeginTransaction();
        BackupWorkspace.Execute(writer, "INSERT INTO t(v) VALUES ('uncommitted');", pending);

        var created = Create();
        var service = _ws.Service();

        Assert.StartsWith(Path.GetFullPath(_ws.Target), created.Path, StringComparison.Ordinal);
        Assert.Matches(@"ryzhuk-backup-20261015-120000\.rzb$", created.Path);
        Assert.Equal(new FileInfo(created.Path).Length, created.SizeBytes);
        Assert.Equal(expected.Count + 1, created.FileCount);

        var verified = service.Verify(created.Path, BackupWorkspace.Passphrase);
        Assert.Equal(created.FileCount, verified.FileCount);

        var restored = service.Restore(created.Path, _ws.Restored, BackupWorkspace.Passphrase);
        Assert.Equal(created.FileCount, restored.FileCount);

        var actual = BackupWorkspace.Hashes(_ws.Restored);
        Assert.True(actual.Remove("assistant.db"));
        Assert.Equal(expected, actual);

        using var copy = BackupWorkspace.Open(Path.Combine(_ws.Restored, "assistant.db"));
        Assert.Equal(100, BackupWorkspace.Scalar(copy, "SELECT COUNT(*) FROM t;"));
        using var integrity = copy.CreateCommand();
        integrity.CommandText = "PRAGMA integrity_check;";
        Assert.Equal("ok", integrity.ExecuteScalar());
    }

    [Fact]
    public void Wal_database_with_unchekpointed_commits_is_captured_without_its_sidecar_files()
    {
        _ws.Populate();
        File.Delete(_ws.DatabasePath);
        _ws.CreateDatabase(rows: 40, wal: true);

        using var writer = BackupWorkspace.Open(_ws.DatabasePath);
        BackupWorkspace.Execute(writer, "PRAGMA journal_mode=WAL;");
        BackupWorkspace.Execute(writer, "INSERT INTO t(v) VALUES ('in-wal');");
        Assert.True(File.Exists(_ws.DatabasePath + "-wal"));

        var created = Create();
        var entries = BackupWorkspace.DecryptEntries(created.Path);
        Assert.DoesNotContain(entries.Keys, name => name.EndsWith("-wal", StringComparison.Ordinal) || name.EndsWith("-shm", StringComparison.Ordinal));

        _ws.Service().Restore(created.Path, _ws.Restored, BackupWorkspace.Passphrase);
        using var copy = BackupWorkspace.Open(Path.Combine(_ws.Restored, "assistant.db"));
        Assert.Equal(41, BackupWorkspace.Scalar(copy, "SELECT COUNT(*) FROM t;"));
    }

    [Fact]
    public void Tokens_and_protected_secrets_are_not_in_the_archive_or_the_manifest()
    {
        _ws.Populate();
        var created = Create();
        var entries = BackupWorkspace.DecryptEntries(created.Path);

        foreach (var forbidden in new[] { "owner.token", "audit.key", "infrastructure-credentials.json", "peer_identity.json", "keys/deploy.pem", "backup-last.json" })
        {
            Assert.DoesNotContain(forbidden, entries.Keys);
        }

        Assert.DoesNotContain(entries.Keys, name => name.StartsWith("missions/", StringComparison.Ordinal) || name.StartsWith("cache/", StringComparison.Ordinal) || name.Contains(".tmp", StringComparison.Ordinal));
        foreach (var content in entries.Values)
        {
            var text = Encoding.UTF8.GetString(content);
            Assert.DoesNotContain(BackupWorkspace.TokenSentinel, text, StringComparison.Ordinal);
            Assert.DoesNotContain(BackupWorkspace.SecretSentinel, text, StringComparison.Ordinal);
        }

        var manifest = BackupManifest.TryParse(entries[BackupManifest.EntryName]);
        Assert.NotNull(manifest);
        Assert.DoesNotContain(manifest.Files, f => f.Path.Contains("token", StringComparison.OrdinalIgnoreCase) || f.Path.Contains("secret", StringComparison.OrdinalIgnoreCase));
        var categories = manifest.Excluded.ToDictionary(e => e.Category, e => e.Count);
        Assert.Equal(1, categories[BackupContentPolicy.OwnerToken]);
        Assert.Equal(4, categories[BackupContentPolicy.ProtectedSecrets]);
        Assert.Equal(1, categories[BackupContentPolicy.MissionWorkspaces]);
        Assert.Contains(BackupContentPolicy.Caches, categories.Keys);
        Assert.Contains(BackupContentPolicy.Temporary, categories.Keys);
        Assert.Contains("assistant.db", manifest.Files.Select(f => f.Path));
    }

    [Fact]
    public void Model_api_keys_are_cleared_in_the_snapshot_only_and_recorded_in_the_manifest()
    {
        _ws.Populate();
        File.Delete(_ws.DatabasePath);
        _ws.CreateDatabase(rows: 5, wal: true);
        using var live = BackupWorkspace.Open(_ws.DatabasePath);
        BackupWorkspace.Execute(live, "CREATE TABLE models (id TEXT PRIMARY KEY, api_key_protected BLOB);");
        BackupWorkspace.Execute(live, $"INSERT INTO models VALUES ('a', X'{Convert.ToHexString(Encoding.UTF8.GetBytes(BackupWorkspace.SecretSentinel))}'), ('b', NULL), ('c', X'0102');");

        var created = Create();
        var entries = BackupWorkspace.DecryptEntries(created.Path);

        var snapshotBytes = entries["assistant.db"];
        Assert.DoesNotContain(BackupWorkspace.SecretSentinel, Encoding.Latin1.GetString(snapshotBytes), StringComparison.Ordinal);
        var snapshotPath = Path.Combine(_ws.Area, "snapshot.db");
        File.WriteAllBytes(snapshotPath, snapshotBytes);
        using (var snapshot = BackupWorkspace.Open(snapshotPath))
        {
            Assert.Equal(3, BackupWorkspace.Scalar(snapshot, "SELECT COUNT(*) FROM models;"));
            Assert.Equal(0, BackupWorkspace.Scalar(snapshot, "SELECT COUNT(*) FROM models WHERE api_key_protected IS NOT NULL;"));
            Assert.Equal(5, BackupWorkspace.Scalar(snapshot, "SELECT COUNT(*) FROM t;"));
        }

        Assert.Equal(2, BackupWorkspace.Scalar(live, "SELECT COUNT(*) FROM models WHERE api_key_protected IS NOT NULL;"));
        var manifest = BackupManifest.TryParse(entries[BackupManifest.EntryName]);
        Assert.NotNull(manifest);
        Assert.Equal(2, manifest.Excluded.Single(e => e.Category == BackupContentPolicy.ModelApiKeys).Count);
    }

    [Fact]
    public void A_backup_with_the_production_kdf_parameters_round_trips()
    {
        _ws.Populate();
        var service = new BackupService(new BackupOptions { Clock = _ws.Clock });

        var created = service.Create(_ws.Data, _ws.Target, BackupWorkspace.Passphrase);

        Assert.True(service.Verify(created.Path, BackupWorkspace.Passphrase).FileCount > 0);
        Assert.Throws<BackupIntegrityException>(() => service.Verify(created.Path, "not the right passphrase"));
        Assert.Equal(BackupKdfParameters.Default, new BackupKdfParameters(64 * 1024, 3));
        Assert.True(BackupKdfParameters.Default.IsValid);
        Assert.Equal(1024u * 1024u, BackupKdfParameters.MaxMemoryKiB);
    }

    [Fact]
    public void A_symbolic_link_is_not_followed()
    {
        _ws.Populate();
        var outside = Path.Combine(_ws.Area, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "private.txt"), "do not copy");
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(_ws.Data, "linked"), outside);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return; // Creating links needs a privilege on some Windows setups; the rest of the suite covers the walk.
        }

        var entries = BackupWorkspace.DecryptEntries(Create().Path);

        Assert.DoesNotContain(entries.Keys, name => name.StartsWith("linked", StringComparison.Ordinal));
    }

    [Fact]
    public void Create_refuses_a_target_inside_or_equal_to_the_data_directory_and_writes_nothing()
    {
        _ws.Populate();
        var service = _ws.Service();

        Assert.Throws<BackupPreconditionException>(() => service.Create(_ws.Data, Path.Combine(_ws.Data, "backups"), BackupWorkspace.Passphrase));
        Assert.Throws<BackupPreconditionException>(() => service.Create(_ws.Data, _ws.Data + Path.DirectorySeparatorChar, BackupWorkspace.Passphrase));
        Assert.Throws<BackupPreconditionException>(() => service.Create(_ws.Data, Path.Combine(_ws.Data, "audit", "..", "backups"), BackupWorkspace.Passphrase));
        Assert.False(Directory.Exists(Path.Combine(_ws.Data, "backups")));
        Assert.Empty(Directory.GetFiles(_ws.Data, "*.rzb*", SearchOption.AllDirectories));
    }

    [Fact]
    public void A_sibling_folder_with_the_same_prefix_as_the_data_directory_is_allowed()
    {
        _ws.Populate();

        var created = _ws.Service().Create(_ws.Data, _ws.Data + "-backups", BackupWorkspace.Passphrase);

        Assert.True(File.Exists(created.Path));
        Directory.Delete(_ws.Data + "-backups", recursive: true);
    }

    [Theory]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("elevenchars")]
    public void A_short_passphrase_is_a_precondition_failure_for_every_command(string passphrase)
    {
        _ws.Populate();
        var service = _ws.Service();
        var existing = Create().Path;

        Assert.Throws<BackupPreconditionException>(() => service.Create(_ws.Data, _ws.Target, passphrase));
        Assert.Throws<BackupPreconditionException>(() => service.Verify(existing, passphrase));
        Assert.Throws<BackupPreconditionException>(() => service.Restore(existing, _ws.Restored, passphrase));
        Assert.False(Directory.Exists(_ws.Restored));
    }

    [Fact]
    public void Restore_refuses_a_non_empty_folder_and_accepts_an_empty_one()
    {
        _ws.Populate();
        var backup = Create().Path;
        var service = _ws.Service();
        Directory.CreateDirectory(_ws.Restored);
        File.WriteAllText(Path.Combine(_ws.Restored, "existing.txt"), "keep");

        Assert.Throws<BackupPreconditionException>(() => service.Restore(backup, _ws.Restored, BackupWorkspace.Passphrase));
        Assert.Equal(["existing.txt"], Directory.GetFileSystemEntries(_ws.Restored).Select(Path.GetFileName));

        File.Delete(Path.Combine(_ws.Restored, "existing.txt"));
        var restored = service.Restore(backup, _ws.Restored, BackupWorkspace.Passphrase);

        Assert.True(restored.FileCount > 0);
        Assert.True(File.Exists(Path.Combine(_ws.Restored, "retention.json")));
        Assert.Equal([_ws.Restored], Directory.GetFileSystemEntries(_ws.Area));
    }

    [Fact]
    public void Restore_creates_missing_parent_folders()
    {
        _ws.Populate();
        var backup = Create().Path;
        var deep = Path.Combine(_ws.Area, "a", "b", "restored");

        _ws.Service().Restore(backup, deep, BackupWorkspace.Passphrase);

        Assert.True(File.Exists(Path.Combine(deep, "hardware_profile.json")));
    }

    [Fact]
    public void Verify_and_restore_of_a_missing_file_are_precondition_failures()
    {
        var service = _ws.Service();
        var missing = Path.Combine(_ws.Target, "nope.rzb");

        Assert.Throws<BackupPreconditionException>(() => service.Verify(missing, BackupWorkspace.Passphrase));
        Assert.Throws<BackupPreconditionException>(() => service.Restore(missing, _ws.Restored, BackupWorkspace.Passphrase));
        Assert.False(Directory.Exists(_ws.Restored));
    }

    [Fact]
    public void A_second_backup_in_the_same_second_gets_a_distinct_name()
    {
        _ws.Populate();

        var first = Create();
        var second = Create();

        Assert.NotEqual(first.Path, second.Path);
        Assert.Equal(2, Directory.GetFiles(_ws.Target).Length);
    }

    [Fact]
    public void A_cancelled_backup_leaves_neither_a_file_nor_a_temp_file_in_the_target()
    {
        _ws.Populate();
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => _ws.Service().Create(_ws.Data, _ws.Target, BackupWorkspace.Passphrase, cancelled.Token));

        Assert.Empty(Directory.GetFileSystemEntries(_ws.Target));
        Assert.False(File.Exists(Path.Combine(_ws.Data, "backup-last.json")));
    }

    [Fact]
    public void The_record_of_the_last_backup_is_written_and_is_not_part_of_the_next_backup()
    {
        _ws.Populate();

        var created = Create();
        var record = BackupRecordStore.Read(_ws.Data);

        Assert.NotNull(record);
        Assert.Equal(BackupWorkspace.Now, record.CompletedUtc);
        Assert.Equal(created.Path, record.Path);
        Assert.Equal(created.SizeBytes, record.SizeBytes);
        Assert.DoesNotContain("backup-last.json", BackupWorkspace.DecryptEntries(Create().Path).Keys);
    }

    [Fact]
    public void An_unreadable_record_means_no_backup()
    {
        _ws.Populate();
        File.WriteAllText(Path.Combine(_ws.Data, "backup-last.json"), "{ not json");

        Assert.Null(BackupRecordStore.ReadLastCompletedUtc(_ws.Data));
    }

    // ---- hostile archives (crafted through the internal format API) ----

    [Theory]
    [InlineData("../evil.txt")]
    [InlineData("sub/../../evil.txt")]
    [InlineData("/abs/evil.txt")]
    [InlineData("C:/evil.txt")]
    [InlineData("..\\evil.txt")]
    [InlineData("a//b.txt")]
    [InlineData("dir/")]
    [InlineData("file.txt:stream")]
    [InlineData("nul")]
    [InlineData("COM1.txt")]
    public void Zip_slip_and_unsafe_paths_are_rejected_and_nothing_is_written(string hostileName)
    {
        var backup = _ws.SealCraftedBackup("slip", [("ok.txt", "fine"u8.ToArray()), (hostileName, "pwned"u8.ToArray())]);
        var service = _ws.Service();

        Assert.Throws<BackupIntegrityException>(() => service.Verify(backup, BackupWorkspace.Passphrase));
        Assert.Throws<BackupIntegrityException>(() => service.Restore(backup, _ws.Restored, BackupWorkspace.Passphrase));

        Assert.False(Directory.Exists(_ws.Restored));
        Assert.Empty(Directory.GetFileSystemEntries(_ws.Area));
        Assert.False(File.Exists(Path.Combine(_ws.Area, "evil.txt")));
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(_ws.Area)!, "evil.txt")));
    }

    [Fact]
    public void Total_size_above_the_cap_is_rejected_before_anything_is_extracted()
    {
        var big = new byte[3 * 1024 * 1024];
        var backup = _ws.SealCraftedBackup("bomb", [("zeros.bin", big)]);
        var service = _ws.Service(maxBytes: 1024 * 1024);

        Assert.Throws<BackupIntegrityException>(() => service.Verify(backup, BackupWorkspace.Passphrase));
        Assert.Throws<BackupIntegrityException>(() => service.Restore(backup, _ws.Restored, BackupWorkspace.Passphrase));
        Assert.False(Directory.Exists(_ws.Restored));
        Assert.Empty(Directory.GetFileSystemEntries(_ws.Area));
        Assert.Equal(3, _ws.Service().Verify(backup, BackupWorkspace.Passphrase).TotalBytes / (1024 * 1024));
    }

    [Fact]
    public void A_manifest_that_understates_an_entry_size_is_rejected()
    {
        var data = new byte[4096];
        var lie = new BackupManifestFile("zeros.bin", 100, Convert.ToHexStringLower(SHA256.HashData(data)));
        var backup = _ws.SealCraftedBackup("lie", [("zeros.bin", data)], [lie]);

        Assert.Throws<BackupIntegrityException>(() => _ws.Service().Verify(backup, BackupWorkspace.Passphrase));
        Assert.Throws<BackupIntegrityException>(() => _ws.Service().Restore(backup, _ws.Restored, BackupWorkspace.Passphrase));
        Assert.False(Directory.Exists(_ws.Restored));
    }

    [Fact]
    public void A_wrong_hash_in_the_manifest_fails_restore_and_leaves_no_partial_output()
    {
        var file = "payload"u8.ToArray();
        var wrong = new BackupManifestFile("a.txt", file.Length, new string('0', 64));
        var backup = _ws.SealCraftedBackup("hash", [("a.txt", file)], [wrong]);

        Assert.Throws<BackupIntegrityException>(() => _ws.Service().Restore(backup, _ws.Restored, BackupWorkspace.Passphrase));

        Assert.False(Directory.Exists(_ws.Restored));
        Assert.Empty(Directory.GetFileSystemEntries(_ws.Area));
    }

    [Fact]
    public void An_archive_entry_missing_from_the_manifest_is_rejected()
    {
        var one = "one"u8.ToArray();
        var manifestOnlyOne = new[] { new BackupManifestFile("one.txt", one.Length, Convert.ToHexStringLower(SHA256.HashData(one))) };
        var backup = _ws.SealCraftedBackup("extra", [("one.txt", one), ("two.txt", "two"u8.ToArray())], manifestOnlyOne);

        Assert.Throws<BackupIntegrityException>(() => _ws.Service().Verify(backup, BackupWorkspace.Passphrase));
    }

    [Fact]
    public void Too_many_files_for_the_configured_limit_are_rejected()
    {
        var backup = _ws.SealCraftedBackup("many", [("a.txt", "a"u8.ToArray()), ("b.txt", "b"u8.ToArray()), ("c.txt", "c"u8.ToArray())]);
        var service = new BackupService(new BackupOptions { MaxEntries = 2 });

        Assert.Throws<BackupIntegrityException>(() => service.Verify(backup, BackupWorkspace.Passphrase));
    }

    [Fact]
    public void A_payload_that_is_not_a_zip_is_an_integrity_failure_not_a_crash()
    {
        using var plain = new MemoryStream("this is not a zip archive"u8.ToArray());
        var path = Path.Combine(_ws.Target, "notzip.rzb");
        using (var output = File.Create(path))
        {
            BackupFormat.Seal(plain, output, BackupWorkspace.Passphrase, new BackupKdfParameters(1024, 1), 1024);
        }

        Assert.Throws<BackupIntegrityException>(() => _ws.Service().Verify(path, BackupWorkspace.Passphrase));
    }
}
