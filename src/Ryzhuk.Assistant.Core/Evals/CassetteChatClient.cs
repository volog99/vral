using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Ryzhuk.Assistant.Core.Broker;

namespace Ryzhuk.Assistant.Core.Evals;

public enum CassetteMode
{
    /// <summary>Answer only from the cassette file; the inner client is never called.</summary>
    Replay = 0,

    /// <summary>Call the inner client and append its answers to the cassette file.</summary>
    Record = 1,
}

/// <summary>A replayed request has no recorded answer. Carries the hash prefix only, never the request text.</summary>
public sealed class CassetteMissException(string requestHash) : Exception($"no cassette entry for request {requestHash[..Math.Min(12, requestHash.Length)]}");

/// <summary>
/// Record/replay <see cref="IChatClient"/> for evals: in <see cref="CassetteMode.Replay"/> (default) every answer comes from the
/// cassette file {"version":1,"entries":[{"requestHash","text"}]} and a miss throws, so no real model is ever reached.
/// <see cref="CassetteMode.Record"/> (explicit, a later Live switch) wraps an inner client and stores its answers, secrets redacted.
/// </summary>
public sealed class CassetteChatClient : IChatClient
{
    private sealed record Cassette(int Version, List<CassetteEntry>? Entries);

    private sealed record CassetteEntry(string RequestHash, string Text);

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly string _path;
    private readonly IChatClient? _inner;
    private readonly SecretRedactor? _redactor;
    private readonly Lock _lock = new();
    private Dictionary<string, string>? _entries;

    public CassetteChatClient(string path, CassetteMode mode = CassetteMode.Replay, IChatClient? inner = null, SecretRedactor? redactor = null, string? secretPatternsPath = null)
    {
        if (mode == CassetteMode.Record && inner is null)
        {
            throw new ArgumentException("record mode needs an inner client", nameof(inner));
        }

        _path = path;
        Mode = mode;
        _inner = inner;
        _redactor = redactor ?? DefaultRedactor(secretPatternsPath);
        if (mode == CassetteMode.Record && _redactor is null)
        {
            // Fail closed before any model call: without the patterns an answer could not be stored safely.
            throw new EvalLoadException("secret-patterns.json is missing: Record cannot redact secrets");
        }
    }

    /// <summary>What a dropped redaction used to be stored as; an answer equal to it fails the Record run and is never stored.</summary>
    public const string UnredactedMarker = "[UNREDACTED-DROPPED]";

    public CassetteMode Mode { get; }

    /// <summary>
    /// Hash of the whole request: the message count, then every message in order as (role, text), then the model id. Every field is
    /// length-prefixed, so no text can shift a boundary (no delimiter ambiguity), and assistant/tool turns and their order count.
    /// </summary>
    public static string ComputeRequestHash(IEnumerable<ChatMessage> messages, string? modelId)
    {
        var list = messages.ToList();
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(list.Count);
            foreach (var message in list)
            {
                WriteField(writer, message.Role.Value);
                WriteField(writer, message.Text ?? "");
            }

            WriteField(writer, modelId ?? "");
        }

        return Convert.ToHexStringLower(SHA256.HashData(stream.ToArray()));
    }

    private static void WriteField(BinaryWriter writer, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        writer.Write(bytes.Length);
        writer.Write(bytes);
    }

    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var list = messages.ToList();
        var hash = ComputeRequestHash(list, options?.ModelId);
        if (Mode == CassetteMode.Replay)
        {
            lock (_lock)
            {
                if (Load().TryGetValue(hash, out var recorded))
                {
                    return Reply(recorded);
                }
            }

            throw new CassetteMissException(hash);
        }

        var response = await _inner!.GetResponseAsync(list, options, cancellationToken).ConfigureAwait(false);
        var text = _redactor!.Redact(response.Text ?? "");
        if (string.Equals(text, UnredactedMarker, StringComparison.Ordinal))
        {
            // The marker is what a dropped/failed redaction looks like: it is never stored, and the run fails.
            throw new EvalLoadException("Record refuses an answer that equals the unredacted marker");
        }

        lock (_lock)
        {
            var entries = Load();
            if (entries.TryAdd(hash, text))
            {
                Save(entries);
            }
        }

        return response;
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }

    private static ChatResponse Reply(string text) => new(new ChatMessage(ChatRole.Assistant, text));

    private Dictionary<string, string> Load()
    {
        if (_entries is not null)
        {
            return _entries;
        }

        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
        if (File.Exists(_path))
        {
            Cassette? cassette;
            try
            {
                cassette = JsonSerializer.Deserialize<Cassette>(File.ReadAllText(_path), Options);
            }
            catch (JsonException)
            {
                throw new EvalLoadException("cassette is malformed");
            }

            if (cassette is null || cassette.Version != EvalCaseLoader.SupportedVersion)
            {
                throw new EvalLoadException("cassette has an unsupported version");
            }

            foreach (var entry in cassette.Entries ?? [])
            {
                entries[entry.RequestHash] = entry.Text;
            }
        }

        return _entries = entries;
    }

    private void Save(Dictionary<string, string> entries)
    {
        var cassette = new Cassette(EvalCaseLoader.SupportedVersion, entries.Select(e => new CassetteEntry(e.Key, e.Value)).ToList());
        EvalFiles.WriteAtomic(_path, JsonSerializer.Serialize(cassette, Options));
    }

    internal static SecretRedactor? DefaultRedactor(string? patternsPath = null)
    {
        var patterns = patternsPath ?? Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json");
        return File.Exists(patterns) ? SecretRedactor.FromFile(patterns) : null;
    }
}

/// <summary>Atomic text file write (temp file in the same directory, then move).</summary>
internal static class EvalFiles
{
    public static void WriteAtomic(string path, string text)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, Path.GetFileName(path) + "." + Guid.NewGuid().ToString("n") + ".tmp");
        try
        {
            File.WriteAllText(temporary, text, new UTF8Encoding(false));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }
}
