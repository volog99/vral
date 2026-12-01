using System.Buffers;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Cache;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Storage;
using CapabilityIds = Ryzhuk.Assistant.Core.Capabilities.Capabilities;

namespace Ryzhuk.Assistant.Core.Research;

/// <summary>
/// Downloads one public http(s) URL into the research quarantine (TASK-045a). The page is untrusted content: it is
/// stored under its SHA-256 as an opaque <c>.bin</c> file, never executed and never named after the remote file.
/// <list type="bullet">
/// <item>The <c>research.web</c> capability is checked before any I/O (off until the owner approves it, emergency stop honoured).</item>
/// <item>SSRF: the URL is validated by <see cref="SsrfGuard"/>, the host is resolved exactly once per hop, every answer must be
/// public, and the connection is made to that validated address by a <c>ConnectCallback</c>, so a second (rebinding) DNS
/// answer can never be used. No proxy, no cookies, no automatic redirects, no automatic decompression.</item>
/// <item>Redirects are followed by hand: each target goes through the same validation, https to http is refused.</item>
/// <item>Size and media type limits are enforced on the streamed bytes; a partial download is deleted.</item>
/// <item>One <c>research.fetch</c> audit entry per fetch with the reason code, the host and the byte count only.</item>
/// </list>
/// </summary>
// TODO(TASK-045 later): scan the quarantined file with Microsoft Defender before any consumer reads it.
public sealed class SafeWebFetcher : IWebFetcher
{
    /// <summary>Reason of the capability request the fetcher evaluates; the owner approval for <c>research.web</c> must carry it.</summary>
    public const string ApprovalReason = "Web research fetch";

    private const string AuditAction = "research.fetch";
    private const int BufferSize = 81920;

    private static readonly CapabilityDescriptor Descriptor =
        CapabilityCatalog.CreateDefaults().Single(d => d.Id == CapabilityIds.ResearchWeb);

    private readonly WebFetchOptions _options;
    private readonly SsrfGuard _guard;
    private readonly HashSet<string> _allowedContentTypes;
    private readonly ICapabilityPolicy _policy;
    private readonly CapabilityEmergencyStop _emergencyStop;
    private readonly AuditLedger _audit;
    private readonly string _quarantineDirectory;
    private readonly IWebHostResolver _resolver;
    private readonly ILocalAddressProvider _localAddresses;
    private readonly IWebConnector _connector;
    private readonly TimeProvider _time;
    private readonly CallCache? _cache;

    public SafeWebFetcher(
        WebFetchOptions options,
        ICapabilityPolicy policy,
        CapabilityEmergencyStop emergencyStop,
        AuditLedger audit,
        AssistantDataPaths paths,
        IWebHostResolver resolver,
        ILocalAddressProvider localAddresses,
        TimeProvider? time = null,
        CallCache? cache = null)
        : this(options, policy, emergencyStop, audit, paths, resolver, localAddresses, new TcpWebConnector(), time ?? TimeProvider.System, cache)
    {
    }

    /// <summary>Test seam: only a test can supply the connector, so no configuration can redirect where connections go.</summary>
    internal SafeWebFetcher(
        WebFetchOptions options,
        ICapabilityPolicy policy,
        CapabilityEmergencyStop emergencyStop,
        AuditLedger audit,
        AssistantDataPaths paths,
        IWebHostResolver resolver,
        ILocalAddressProvider localAddresses,
        IWebConnector connector,
        TimeProvider time,
        CallCache? cache = null)
    {
        _cache = cache;
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        _options = options;
        _guard = new SsrfGuard(options);
        _allowedContentTypes = new HashSet<string>(options.AllowedContentTypes.Select(t => t.Trim()), StringComparer.OrdinalIgnoreCase);
        _policy = policy;
        _emergencyStop = emergencyStop;
        _audit = audit;
        _quarantineDirectory = Path.Combine(paths.RootDirectory, "quarantine", "research");
        _resolver = resolver;
        _localAddresses = localAddresses;
        _connector = connector;
        _time = time;
    }

    /// <summary>Fetches <paramref name="url"/> into quarantine, or throws <see cref="WebFetchRefusedException"/> with a stable reason code.</summary>
    public async Task<WebFetchResult> FetchAsync(Uri url, string actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);

        var state = new FetchState(HostForAudit(url));
        try
        {
            EnsureCapabilityEnabled(actor);
            // OBS1c: a GET is idempotent; the same normalised URL within the owner's TTL is served from quarantine without touching the network.
            // The capability check above has passed; the URL is validated again and the page stays untrusted content.
            var cacheKey = _cache is { Enabled: true } ? CallCache.KeyFor("web_get", NormalizeForCache(url)) : null;
            if (cacheKey is not null && TryCached(cacheKey, url) is { } cached)
            {
                WriteAudit(actor, "allow", "cache_hit", state.Host, cached.Bytes);
                return cached;
            }

            var result = await FetchWithinBudgetAsync(url, actor, state, cancellationToken).ConfigureAwait(false);
            if (cacheKey is not null)
            {
                _cache!.Put(cacheKey, JsonSerializer.Serialize(result), TrustLabel.Untrusted);
            }

            WriteAudit(actor, "allow", "ok", state.Host, result.Bytes);
            return result;
        }
        catch (WebFetchRefusedException ex)
        {
            WriteAudit(actor, "deny", ex.Reason, state.Host, 0);
            throw;
        }
        catch (OperationCanceledException)
        {
            WriteAudit(actor, "deny", "cancelled", state.Host, 0);
            throw;
        }
        catch (Exception)
        {
            // Anything else (disk full, locked file, ...) can happen after the network request was made: the fetch is still
            // audited, with a fixed reason and no exception text (a message could carry a path or URL), then rethrown.
            WriteAudit(actor, "deny", WebFetchReasons.InternalError, state.Host, 0);
            throw;
        }
    }

    /// <summary>Scheme and host in lower case, default port and fragment dropped; path and query stay as sent (they decide the page).</summary>
    internal static string NormalizeForCache(Uri url)
    {
        var builder = new UriBuilder(url) { Fragment = "", UserName = "", Password = "" };
        builder.Scheme = builder.Scheme.ToLowerInvariant();
        builder.Host = builder.Host.ToLowerInvariant();
        if (builder.Uri.IsDefaultPort)
        {
            builder.Port = -1;
        }

        return builder.Uri.AbsoluteUri;
    }

    /// <summary>The earlier result when its quarantined body is still there, unchanged in size and inside the quarantine folder; else null (a miss).</summary>
    private WebFetchResult? TryCached(string key, Uri url)
    {
        try
        {
            _guard.ValidateUri(url);
            if (_cache!.TryGet(key, TrustLabel.Untrusted) is not { } hit
                || JsonSerializer.Deserialize<WebFetchResult>(hit.Value) is not { } result)
            {
                return null;
            }

            var directory = Path.GetDirectoryName(result.QuarantinePath);
            var file = new FileInfo(result.QuarantinePath);
            return string.Equals(directory, _quarantineDirectory, StringComparison.OrdinalIgnoreCase)
                && result.Sha256.Length == 64
                && string.Equals(file.Name, result.Sha256 + ".bin", StringComparison.Ordinal)
                && file.Exists
                && file.Length == result.Bytes
                    ? result
                    : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or WebFetchRefusedException or ArgumentException)
        {
            return null;
        }
    }

    private sealed class FetchState(string host)
    {
        public string Host { get; set; } = host;
    }

    /// <inheritdoc />
    public bool IsResearchAllowed(string actor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);
        return CapabilityRefusal(actor) is null;
    }

    private void EnsureCapabilityEnabled(string actor)
    {
        var refusal = CapabilityRefusal(actor);
        if (refusal is not null)
            throw new WebFetchRefusedException(WebFetchReasons.CapabilityDisabled, refusal);
    }

    /// <summary>The one capability check of web research (fetch and runner pre-check): the refusal message, or null when allowed.</summary>
    private string? CapabilityRefusal(string actor)
    {
        if (_emergencyStop.IsActive)
            return "Web research is blocked by the emergency stop.";

        CapabilityDecision decision;
        try
        {
            decision = _policy.Evaluate(ResearchWebSwitch.RequestFor(actor), Descriptor);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Fail closed: an unreadable approval state counts as "not approved".
            return "The research.web capability state could not be read.";
        }

        return decision.Kind == CapabilityDecisionKind.Allowed ? null : "The research.web capability is not enabled.";
    }

    private async Task<WebFetchResult> FetchWithinBudgetAsync(Uri url, string actor, FetchState state, CancellationToken cancellationToken)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(_options.Timeout);
        try
        {
            return await FollowAsync(url, actor, state, budget.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && budget.IsCancellationRequested)
        {
            throw new WebFetchRefusedException(WebFetchReasons.Timeout, "The fetch exceeded its time budget.");
        }
    }

    private async Task<WebFetchResult> FollowAsync(Uri firstUrl, string actor, FetchState state, CancellationToken cancellationToken)
    {
        var current = firstUrl;
        for (var redirects = 0; ; redirects++)
        {
            // The first hop was checked by FetchAsync; later hops re-check, so an emergency stop or a revoked approval
            // takes effect in the middle of a redirect chain.
            if (redirects > 0)
                EnsureCapabilityEnabled(actor);

            state.Host = HostForAudit(current);
            var pinned = await ValidateHopAsync(current, isRedirect: redirects > 0, cancellationToken).ConfigureAwait(false);

            using var client = CreateClient(pinned, current.Port);
            using var request = CreateRequest(current);
            HttpResponseMessage response;
            try
            {
                response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            }
            catch (HttpRequestException)
            {
                throw new WebFetchRefusedException(WebFetchReasons.NetworkError, $"The request to '{state.Host}' failed.");
            }

            using (response)
            {
                var status = (int)response.StatusCode;
                if (status is 301 or 302 or 303 or 307 or 308)
                {
                    if (redirects >= _options.MaxRedirects)
                        throw new WebFetchRefusedException(WebFetchReasons.RedirectLimit, $"More than {_options.MaxRedirects} redirects.");
                    current = ResolveRedirectTarget(current, response.Headers.Location);
                    continue;
                }

                if (status != 200)
                    throw new WebFetchRefusedException(WebFetchReasons.HttpStatus, $"The server answered HTTP {status}.");

                var contentType = response.Content.Headers.ContentType?.MediaType?.Trim().ToLowerInvariant();
                if (string.IsNullOrEmpty(contentType) || !_allowedContentTypes.Contains(contentType))
                    throw new WebFetchRefusedException(WebFetchReasons.ContentType, "The content type is missing or not allowed.");

                if (response.Content.Headers.ContentLength is { } declared && declared > _options.MaxBytes)
                    throw new WebFetchRefusedException(WebFetchReasons.TooLarge, $"The response declares {declared} bytes (limit {_options.MaxBytes}).");

                return await QuarantineAsync(firstUrl, current, status, contentType, response, actor, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Validates the URL, resolves its host once and returns the addresses the connection is pinned to.</summary>
    private async Task<IReadOnlyList<IPAddress>> ValidateHopAsync(Uri target, bool isRedirect, CancellationToken cancellationToken)
    {
        try
        {
            _guard.ValidateUri(target);
            return await ResolveAndValidateAsync(target, cancellationToken).ConfigureAwait(false);
        }
        catch (WebFetchRefusedException ex) when (isRedirect && ex.Reason != WebFetchReasons.DnsFailed)
        {
            throw new WebFetchRefusedException(WebFetchReasons.RedirectForbidden, $"The redirect target '{HostForAudit(target)}' was refused ({ex.Reason}).");
        }
    }

    private async Task<IReadOnlyList<IPAddress>> ResolveAndValidateAsync(Uri target, CancellationToken cancellationToken)
    {
        IReadOnlyList<IPAddress> addresses;
        if (IPAddress.TryParse(target.DnsSafeHost.TrimEnd('.'), out var literal))
        {
            addresses = [literal];
        }
        else
        {
            try
            {
                addresses = await _resolver.ResolveAsync(target.IdnHost, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw new WebFetchRefusedException(WebFetchReasons.DnsFailed, $"The host '{HostForAudit(target)}' could not be resolved.");
            }
        }

        if (addresses.Count == 0)
            throw new WebFetchRefusedException(WebFetchReasons.DnsFailed, $"The host '{HostForAudit(target)}' has no address.");

        // Every answer must be public: a host that also resolves to an internal address is refused as a whole.
        if (addresses.Any(SsrfGuard.IsForbidden))
            throw new WebFetchRefusedException(WebFetchReasons.ForbiddenAddress, $"The host '{HostForAudit(target)}' resolves to a forbidden address.");

        // A public-looking address that is assigned to one of this machine's own interfaces (the PC's global IPv6 address, an
        // address learned from a "what is my IP" redirect), or that sits inside one of its on-link prefixes (the router or another
        // device of the same global /64), reaches local services: refuse it too. The interface list is read per hop, so it is
        // never stale; a router's WAN address cannot be detected from here.
        var own = _localAddresses.GetLocalAddresses();
        if (addresses.Any(a => IsOnLink(a, own)))
            throw new WebFetchRefusedException(WebFetchReasons.ForbiddenAddress, $"The host '{HostForAudit(target)}' resolves to an address of this machine's network.");

        return addresses;
    }

    /// <summary>
    /// True when the address equals a local address or lies in its on-link prefix (same family, IPv4-mapped folded).
    /// A prefix shorter than /8 (IPv4) or /32 (IPv6) is treated as an exact-address match so a bogus value never blocks the internet.
    /// </summary>
    internal static bool IsOnLink(IPAddress candidate, IEnumerable<LocalAddress> locals)
    {
        var localList = locals as IReadOnlyCollection<LocalAddress> ?? [.. locals];
        if (IsOnLinkDirect(candidate, localList))
            return true;

        // A NAT64 (64:ff9b::/96) or 6to4 (2002::/16) address is translated by a gateway to the IPv4 address it embeds.
        return SsrfGuard.TryGetEmbeddedIPv4(Fold(candidate), out var embedded) && IsOnLinkDirect(embedded, localList);
    }

    private static bool IsOnLinkDirect(IPAddress candidate, IReadOnlyCollection<LocalAddress> locals)
    {
        var target = Fold(candidate).GetAddressBytes();
        foreach (var local in locals)
        {
            var own = Fold(local.Address).GetAddressBytes();
            if (own.Length != target.Length)
                continue;

            var maxPrefix = own.Length * 8;
            var minPrefix = own.Length == 4 ? 8 : 32;
            // A mapped IPv4 address reports a /96+n prefix as an IPv6 interface would; fold it back to the IPv4 length.
            var prefix = local.Address.IsIPv4MappedToIPv6 && local.PrefixLength > 96 ? local.PrefixLength - 96 : local.PrefixLength;
            if (prefix < minPrefix || prefix > maxPrefix)
                prefix = maxPrefix;

            if (SharesPrefix(own, target, prefix))
                return true;
        }

        return false;
    }

    private static bool SharesPrefix(byte[] left, byte[] right, int prefixBits)
    {
        var fullBytes = prefixBits / 8;
        for (var i = 0; i < fullBytes; i++)
        {
            if (left[i] != right[i])
                return false;
        }

        var remaining = prefixBits % 8;
        if (remaining == 0)
            return true;

        var mask = (byte)(0xFF << (8 - remaining));
        return (left[fullBytes] & mask) == (right[fullBytes] & mask);
    }

    /// <summary>IPv4-mapped IPv6 folded to IPv4; the IPv6 scope id does not take part in the byte comparison.</summary>
    private static IPAddress Fold(IPAddress address) => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    /// <summary>Resolves a Location header against the current URL; refuses a missing target and an https to http downgrade.</summary>
    internal static Uri ResolveRedirectTarget(Uri current, Uri? location)
    {
        if (location is null)
            throw new WebFetchRefusedException(WebFetchReasons.HttpStatus, "The redirect response has no Location header.");

        if (!Uri.TryCreate(current, location, out var next))
            throw new WebFetchRefusedException(WebFetchReasons.RedirectForbidden, "The redirect target is not a valid URL.");

        if (current.Scheme == Uri.UriSchemeHttps && next.Scheme == Uri.UriSchemeHttp)
            throw new WebFetchRefusedException(WebFetchReasons.RedirectForbidden, "A redirect from https to http is refused.");

        return next;
    }

    /// <summary>The handler settings of a fetch hop without the connect callback (a seam for tests). No W3C trace context goes to an untrusted host.</summary>
    internal static SocketsHttpHandler NewHandler() => new()
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.None,
        MaxResponseHeadersLength = 16,
        // OBS1 review fix: an ambient Activity (mission/turn span) must not leak traceparent/tracestate to a third-party host.
        ActivityHeadersPropagator = null,
    };

    private HttpClient CreateClient(IReadOnlyList<IPAddress> pinned, int port)
    {
        var handler = NewHandler();
        // The only way this handler reaches the network: the addresses validated for this hop, never a fresh DNS lookup.
        handler.ConnectCallback = (_, ct) => ConnectPinnedAsync(pinned, port, ct);
        // One handler per hop: no pooled connection can outlive the validation it was made under.
        return new HttpClient(handler, disposeHandler: true) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
    }

    private async ValueTask<Stream> ConnectPinnedAsync(IReadOnlyList<IPAddress> pinned, int port, CancellationToken cancellationToken)
    {
        Exception? last = null;
        foreach (var address in pinned)
        {
            try
            {
                return await _connector.ConnectAsync(new IPEndPoint(address, port), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is System.Net.Sockets.SocketException or IOException)
            {
                last = ex;
            }
        }

        throw new IOException("No validated address accepted the connection.", last);
    }

    private HttpRequestMessage CreateRequest(Uri target)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, target);
        request.Headers.TryAddWithoutValidation("User-Agent", _options.UserAgent);
        request.Headers.TryAddWithoutValidation("Accept", string.Join(", ", _allowedContentTypes));
        request.Headers.TryAddWithoutValidation("Accept-Encoding", "identity");
        return request;
    }

    private async Task<WebFetchResult> QuarantineAsync(
        Uri requestedUrl, Uri finalUrl, int status, string contentType, HttpResponseMessage response, string actor, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_quarantineDirectory);
        var temp = Path.Combine(_quarantineDirectory, Guid.NewGuid().ToString("N") + ".part");
        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            long total = 0;
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, FileOptions.Asynchronous))
            {
                Stream body;
                try
                {
                    body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (HttpRequestException)
                {
                    throw new WebFetchRefusedException(WebFetchReasons.NetworkError, "The response body could not be read.");
                }

                await using (body.ConfigureAwait(false))
                {
                    while (true)
                    {
                        int read;
                        try
                        {
                            read = await body.ReadAsync(buffer.AsMemory(0, BufferSize), cancellationToken).ConfigureAwait(false);
                        }
                        catch (Exception ex) when (ex is HttpRequestException or IOException)
                        {
                            throw new WebFetchRefusedException(WebFetchReasons.NetworkError, "The response body could not be read.");
                        }

                        if (read == 0)
                            break;

                        total += read;
                        if (total > _options.MaxBytes)
                            throw new WebFetchRefusedException(WebFetchReasons.TooLarge, $"The response body exceeds {_options.MaxBytes} bytes.");

                        hash.AppendData(buffer, 0, read);
                        await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    }
                }
            }

            // Last gate before anything becomes visible in quarantine: the stop may have been engaged during the download.
            EnsureCapabilityEnabled(actor);

            var sha256 = Convert.ToHexStringLower(hash.GetHashAndReset());
            var binPath = Path.Combine(_quarantineDirectory, sha256 + ".bin");
            File.Move(temp, binPath, overwrite: true);

            var requested = StripQuery(requestedUrl);
            var final = StripQuery(finalUrl);
            WriteMetadata(sha256, new QuarantineMetadata(requested.AbsoluteUri, final.AbsoluteUri, contentType, total, sha256, _time.GetUtcNow().ToString("O")));
            return new WebFetchResult(final, status, contentType, total, sha256, binPath);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
            TryDelete(temp);
        }
    }

    private void WriteMetadata(string sha256, QuarantineMetadata metadata)
    {
        var path = Path.Combine(_quarantineDirectory, sha256 + ".json");
        var temp = Path.Combine(_quarantineDirectory, Guid.NewGuid().ToString("N") + ".part");
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(metadata));
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            TryDelete(temp);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // Best effort: a leftover .part file is never read as quarantined content.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Scheme, host, port (if not the default) and path only: the query and the fragment may carry secrets.</summary>
    private static Uri StripQuery(Uri uri) => new(uri.GetLeftPart(UriPartial.Path));

    private static string HostForAudit(Uri uri)
    {
        if (!uri.IsAbsoluteUri)
            return string.Empty;
        var host = uri.DnsSafeHost;
        return host.Length <= 255 ? host : host[..255];
    }

    private void WriteAudit(string actor, string outcome, string reason, string host, long bytes) =>
        _audit.Write(actor, AuditAction, outcome, reason, CapabilityIds.ResearchWeb, Descriptor.Risk.ToString(), detail: $"host={host} bytes={bytes}");

    private sealed record QuarantineMetadata(
        [property: JsonPropertyName("url")] string Url,
        [property: JsonPropertyName("final_url")] string FinalUrl,
        [property: JsonPropertyName("content_type")] string ContentType,
        [property: JsonPropertyName("bytes")] long Bytes,
        [property: JsonPropertyName("sha256")] string Sha256,
        [property: JsonPropertyName("fetched_at")] string FetchedAt);
}
