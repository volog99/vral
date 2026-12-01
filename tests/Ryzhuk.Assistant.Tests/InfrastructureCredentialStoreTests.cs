using Ryzhuk.Assistant.Core.Infrastructure;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

public sealed class InfrastructureCredentialStoreTests
{
    [Fact]
    public void Stores_and_loads_credentials_from_protected_local_file()
    {
        var root = Path.Combine(Path.GetTempPath(), "ryzhuk-credential-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var paths = new AssistantDataPaths(root);
            var store = new InfrastructureCredentialStore(paths);

            store.Set("github.token", "test-token");
            store.Set("ssh.user", "root");

            Assert.Equal("test-token", store.Get("github.token"));
            Assert.Equal("root", store.Get("ssh.user"));
            Assert.True(File.Exists(Path.Combine(root, "infrastructure-credentials.json")));

            var reloaded = new InfrastructureCredentialStore(paths);
            Assert.Equal("test-token", reloaded.Get("github.token"));
            Assert.True(reloaded.Has("ssh.user"));

            Assert.True(reloaded.Remove("github.token"));
            Assert.Null(reloaded.Get("github.token"));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }
}
