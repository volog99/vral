using System.Text.Json;
using System.Text.Json.Serialization;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Infrastructure;

/// <summary>
/// Local-only infrastructure credentials. Values are persisted through LocalSecretBox
/// and never exposed through logs or the HTTP API.
/// </summary>
public sealed class InfrastructureCredentialStore
{
    private readonly string _path;
    private readonly Lock _lock = new();

    public InfrastructureCredentialStore(AssistantDataPaths paths)
    {
        _path = Path.Combine(paths.RootDirectory, "infrastructure-credentials.json");
    }

    public void Set(string name, string value)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Credential name is required.", nameof(name));
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("Credential value is required.", nameof(value));

        lock (_lock)
        {
            var state = Load();
            state[name] = value;
            Persist(state);
        }
    }

    public string? Get(string name)
    {
        lock (_lock)
        {
            var state = Load();
            return state.TryGetValue(name, out var value) ? value : null;
        }
    }

    public bool Remove(string name)
    {
        lock (_lock)
        {
            var state = Load();
            if (!state.Remove(name))
                return false;
            Persist(state);
            return true;
        }
    }

    /// <summary>Every stored value, for a check that no text about to leave the machine contains one. Never log or return it.</summary>
    public IReadOnlyList<string> Values()
    {
        lock (_lock)
        {
            return [.. Load().Values.Where(v => !string.IsNullOrEmpty(v))];
        }
    }

    public bool Has(string name) => Get(name) is not null;

    private Dictionary<string, string> Load()
    {
        if (!File.Exists(_path))
            return new(StringComparer.Ordinal);

        var stored = File.ReadAllBytes(_path);
        var plaintext = Security.LocalSecretBox.Unprotect(stored);
        return JsonSerializer.Deserialize<Dictionary<string, string>>(plaintext)
               ?? new(StringComparer.Ordinal);
    }

    private void Persist(Dictionary<string, string> state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var json = JsonSerializer.SerializeToUtf8Bytes(state, new JsonSerializerOptions
        {
            WriteIndented = false,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never
        });
        File.WriteAllBytes(_path, Security.LocalSecretBox.Protect(json));
        Security.LocalSecretBox.RestrictToOwner(_path);
    }
}
