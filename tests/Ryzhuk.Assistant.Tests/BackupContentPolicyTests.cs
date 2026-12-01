using Ryzhuk.Assistant.Core.Backup;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>TASK-032a: what stays out of a backup, and which archive paths are acceptable at restore.</summary>
public sealed class BackupContentPolicyTests
{
    [Theory]
    [InlineData("owner.token", false, BackupContentPolicy.OwnerToken)]
    [InlineData("owner.token.bak", false, BackupContentPolicy.OwnerToken)]
    [InlineData("audit.key", false, BackupContentPolicy.ProtectedSecrets)]
    [InlineData("infrastructure-credentials.json", false, BackupContentPolicy.ProtectedSecrets)]
    [InlineData("peer_identity.json", false, BackupContentPolicy.ProtectedSecrets)]
    [InlineData("nested/server.pem", false, BackupContentPolicy.ProtectedSecrets)]
    [InlineData("nested/anything.key", false, BackupContentPolicy.ProtectedSecrets)]
    [InlineData("backup-last.json", false, BackupContentPolicy.BackupState)]
    [InlineData("run.marker.json", false, BackupContentPolicy.RunState)]
    [InlineData("recovery-state.json", false, BackupContentPolicy.RunState)]
    [InlineData("old/ryzhuk-backup-20260101-000000.rzb", false, BackupContentPolicy.BackupArchives)]
    [InlineData("ryzhuk-backup-20260101-000000.rzb.tmp-abc", false, BackupContentPolicy.BackupArchives)]
    [InlineData("local_model_profiles_cache.json", false, BackupContentPolicy.Caches)]
    [InlineData("missions", true, BackupContentPolicy.MissionWorkspaces)]
    [InlineData("Cache", true, BackupContentPolicy.Caches)]
    [InlineData("tmp", true, BackupContentPolicy.Caches)]
    [InlineData("retention.json.tmp-1234", false, BackupContentPolicy.Temporary)]
    [InlineData("x/y.tmp", false, BackupContentPolicy.Temporary)]
    [InlineData(".ryzhuk-restore-abc", true, BackupContentPolicy.Temporary)]
    public void Excluded_items_get_their_category(string path, bool isDirectory, string category)
    {
        Assert.Equal(category, BackupContentPolicy.Classify(path, isDirectory));
    }

    [Theory]
    [InlineData("assistant.db", false)]
    [InlineData("audit", true)]
    [InlineData("audit/audit.jsonl", false)]
    [InlineData("events/events-20261014.jsonl", false)]
    [InlineData("model_proposals/pending/p1.json", false)]
    [InlineData("retention.json", false)]
    [InlineData("deep/missions/notes.txt", false)]
    [InlineData("deep/cache", true)]
    public void Everything_else_is_included(string path, bool isDirectory)
    {
        Assert.Null(BackupContentPolicy.Classify(path, isDirectory));
    }

    [Theory]
    [InlineData("a.txt", true)]
    [InlineData("dir/sub/a.txt", true)]
    [InlineData("events/events-20261014.jsonl", true)]
    [InlineData("", false)]
    [InlineData("/a.txt", false)]
    [InlineData("a/", false)]
    [InlineData("../a.txt", false)]
    [InlineData("a/../b.txt", false)]
    [InlineData("./a.txt", false)]
    [InlineData("a//b", false)]
    [InlineData("a\\b", false)]
    [InlineData("C:/a.txt", false)]
    [InlineData("a:stream", false)]
    [InlineData("bad?.txt", false)]
    [InlineData("trailing.", false)]
    [InlineData("trailing /a", false)]
    [InlineData("CON", false)]
    [InlineData("dir/aux.txt", false)]
    [InlineData("LPT3", false)]
    [InlineData("console.txt", true)]
    [InlineData("com10.txt", true)]
    public void Archive_paths_are_checked_for_traversal_and_platform_traps(string path, bool safe)
    {
        Assert.Equal(safe, BackupContentPolicy.IsSafeRelativePath(path));
    }

    [Fact]
    public void Control_characters_and_overlong_paths_are_unsafe()
    {
        Assert.False(BackupContentPolicy.IsSafeRelativePath("a\0b"));
        Assert.False(BackupContentPolicy.IsSafeRelativePath("a\nb"));
        Assert.False(BackupContentPolicy.IsSafeRelativePath(new string('a', 1025)));
    }
}
