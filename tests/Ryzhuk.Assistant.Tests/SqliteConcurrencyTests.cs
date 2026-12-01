using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// T-016, revisione del Direttore, requisito 4: SQLite in WAL con busy_timeout 5000ms
/// e foreign_keys attive (SqliteConnectionFactory), cosi' N scritture parallele da
/// connessioni diverse (una per chiamata, come fa ogni Store) attendono il proprio
/// turno entro la finestra di busy_timeout invece di fallire subito con SQLITE_BUSY.
/// </summary>
public sealed class SqliteConcurrencyTests : IDisposable
{
    private readonly string _dataRoot;

    public SqliteConcurrencyTests()
    {
        _dataRoot = Path.Combine(Path.GetTempPath(), "rz-sqlite-conc-" + Guid.NewGuid().ToString("n"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_dataRoot))
        {
            TestDirectories.DeleteRecursive(_dataRoot);
        }
    }

    [Fact]
    public async Task N_scritture_parallele_su_store_diversi_non_falliscono_con_SQLITE_BUSY()
    {
        var paths = new AssistantDataPaths(_dataRoot);
        var tools = new ToolStore(paths);
        var models = new ModelStore(paths);
        var mcpServers = new McpServerStore(paths);

        const int perStore = 15;

        var toolWrites = Enumerable.Range(0, perStore).Select(i => Task.Run(() => tools.Upsert(new ToolDescriptor
        {
            Id = $"conc-tool-{i}",
            Name = $"conc-tool-{i}",
            Provider = ToolProvider.Local,
            Risk = ToolRiskLevel.Low,
            State = PermissionToggle.On,
            CreatedAt = DateTimeOffset.UtcNow.ToString("O"),
        })));

        var modelWrites = Enumerable.Range(0, perStore).Select(i => Task.Run(() => models.Upsert(new ModelRow
        {
            Id = $"conc-model-{i}",
            Provider = ModelProvider.Ollama,
            Role = ModelRole.Coder,
            Status = ModelStatus.Experimental,
            IsPrimaryForRole = false,
            IsFallbackForRole = false,
            BaseUrl = "http://127.0.0.1:1",
            CreatedAt = DateTimeOffset.UtcNow.ToString("O"),
            UpdatedAt = DateTimeOffset.UtcNow.ToString("O"),
        })));

        var mcpWrites = Enumerable.Range(0, perStore).Select(i => Task.Run(() => mcpServers.Upsert(new McpServerDescriptor
        {
            Id = $"conc-mcp-{i}",
            Name = $"conc-mcp-{i}",
            Transport = McpTransportKind.Http,
            Url = "http://127.0.0.1:1",
            CreatedAt = DateTimeOffset.UtcNow.ToString("O"),
        })));

        // Nessuna eccezione (SqliteException "database is locked"/SQLITE_BUSY) deve
        // uscire da nessuno dei tre store, tutti concorrenti sullo stesso file.
        await Task.WhenAll(toolWrites.Concat(modelWrites).Concat(mcpWrites));

        Assert.Equal(perStore, tools.ListAll().Count(t => t.Id.StartsWith("conc-tool-", StringComparison.Ordinal)));
        Assert.Equal(perStore, models.ListAll().Count(m => m.Id.StartsWith("conc-model-", StringComparison.Ordinal)));
        Assert.Equal(perStore, mcpServers.ListAll().Count(s => s.Id.StartsWith("conc-mcp-", StringComparison.Ordinal)));
    }

    [Fact]
    public void SqliteConnectionFactory_apre_con_WAL_busy_timeout_e_foreign_keys()
    {
        Directory.CreateDirectory(_dataRoot);
        using var connection = SqliteConnectionFactory.Open(
            new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = Path.Combine(_dataRoot, "pragma-check.db") }.ToString());

        using var journalMode = connection.CreateCommand();
        journalMode.CommandText = "PRAGMA journal_mode;";
        Assert.Equal("wal", Convert.ToString(journalMode.ExecuteScalar())!.ToLowerInvariant());

        using var busyTimeout = connection.CreateCommand();
        busyTimeout.CommandText = "PRAGMA busy_timeout;";
        Assert.Equal(5000L, Convert.ToInt64(busyTimeout.ExecuteScalar()));

        using var foreignKeys = connection.CreateCommand();
        foreignKeys.CommandText = "PRAGMA foreign_keys;";
        Assert.Equal(1L, Convert.ToInt64(foreignKeys.ExecuteScalar()));
    }
}
