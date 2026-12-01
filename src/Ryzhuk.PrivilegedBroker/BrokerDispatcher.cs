using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.PrivilegedBroker;

namespace Ryzhuk.PrivilegedBroker;

/// <summary>Answer to one request: <see cref="Code"/> is a fixed reject code when <see cref="Ok"/> is false.</summary>
public sealed record BrokerReply(bool Ok, string Code);

/// <summary>The typed operations the Broker can run (B3/B4). A name outside <see cref="Names"/> is never run.</summary>
public interface IBrokerOperationRegistry
{
    IReadOnlyCollection<string> Names { get; }

    Task<BrokerReply> RunAsync(BrokerRequest request, CancellationToken cancellationToken);
}

/// <summary>The production registry until B3: no operation, so every valid request is <c>unknown_operation</c>.</summary>
public sealed class BrokerOperationRegistry : IBrokerOperationRegistry
{
    public static readonly BrokerOperationRegistry Empty = new();

    private BrokerOperationRegistry()
    {
    }

    public IReadOnlyCollection<string> Names { get; } = [];

    public Task<BrokerReply> RunAsync(BrokerRequest request, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("The empty registry runs nothing.");
}

/// <summary>
/// Reads one framed request from the pipe (4-byte little-endian length, then UTF-8 JSON), refuses hostile framing before
/// the validator sees it, hands the request to <see cref="BrokerRequestValidator"/> and runs it only when the validator and
/// the registry both accept the name. Framing refusals are audited as <c>broker.request.&lt;code&gt;</c>, validator refusals
/// as <c>broker.reject.&lt;reason&gt;</c>; one reply frame is written either way. Hostile input never throws out of here;
/// an audit write that fails does (fail closed: nothing runs and no reply is written, the caller drops the connection).
/// </summary>
public sealed class BrokerDispatcher
{
    /// <summary>
    /// Upper bound of a body, checked on the header before any body byte is read or allocated. The validator caps the
    /// arguments at 64 Ki chars; with UTF-8 and JSON escaping a legitimate request stays well below this.
    /// </summary>
    public const int MaxBodyBytes = 512 * 1024;

    public const string Oversize = "oversize";
    public const string Truncated = "truncated";
    public const string Malformed = "malformed";

    private const string AuditPrefix = "broker.request.";

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 4,
    };

    private readonly BrokerRequestValidator _validator;
    private readonly IBrokerOperationRegistry _registry;
    private readonly IAuditSink _audit;
    private readonly TimeProvider _clock;

    /// <param name="validator">Built with <see cref="IBrokerOperationRegistry.Names"/> as its catalog.</param>
    public BrokerDispatcher(BrokerRequestValidator validator, IBrokerOperationRegistry registry, IAuditSink audit, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(validator);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(clock);
        _validator = validator;
        _registry = registry;
        _audit = audit;
        _clock = clock;
    }

    public async Task<BrokerReply> DispatchAsync(Stream input, Stream output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        var reply = await HandleAsync(input, cancellationToken).ConfigureAwait(false);
        var body = JsonSerializer.SerializeToUtf8Bytes(reply, Json);
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, body.Length);
        await output.WriteAsync(header, cancellationToken).ConfigureAwait(false);
        await output.WriteAsync(body, cancellationToken).ConfigureAwait(false);
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        return reply;
    }

    private async Task<BrokerReply> HandleAsync(Stream input, CancellationToken cancellationToken)
    {
        var header = new byte[4];
        if (!await TryReadExactlyAsync(input, header, cancellationToken).ConfigureAwait(false))
        {
            return Refuse(Truncated);
        }

        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length > MaxBodyBytes)
        {
            return Refuse(Oversize);
        }

        if (length <= 0)
        {
            return Refuse(Malformed);
        }

        var body = new byte[length];
        if (!await TryReadExactlyAsync(input, body, cancellationToken).ConfigureAwait(false))
        {
            return Refuse(Truncated);
        }

        var request = Parse(body);
        if (request is null)
        {
            return Refuse(Malformed);
        }

        var validation = _validator.Validate(request, _clock.GetUtcNow());
        if (!validation.Ok)
        {
            return new BrokerReply(false, validation.Reason ?? Malformed);
        }

        // Defence in depth: the validator's catalog comes from the registry, but a name the registry lacks never runs.
        if (!_registry.Names.Contains(request.Operation, StringComparer.Ordinal))
        {
            return Refuse("unknown_operation");
        }

        return await _registry.RunAsync(request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Null for a NUL byte, invalid UTF-8, JSON that does not parse, extra or missing members.</summary>
    private static BrokerRequest? Parse(byte[] body)
    {
        if (Array.IndexOf(body, (byte)0) >= 0)
        {
            return null;
        }

        try
        {
            var text = StrictUtf8.GetString(body);
            return JsonSerializer.Deserialize<BrokerRequest>(text, Json);
        }
        catch (Exception ex) when (ex is JsonException or DecoderFallbackException or NotSupportedException)
        {
            return null;
        }
    }

    private static async Task<bool> TryReadExactlyAsync(Stream input, byte[] buffer, CancellationToken cancellationToken)
    {
        try
        {
            await input.ReadExactlyAsync(buffer, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (EndOfStreamException)
        {
            return false;
        }
        catch (IOException)
        {
            return false; // the client went away mid-frame
        }
    }

    private BrokerReply Refuse(string code)
    {
        // Code only: never body bytes, which may carry argument values.
        _audit.Write(AuditPrefix + code, "denied", "");
        return new BrokerReply(false, code);
    }
}
