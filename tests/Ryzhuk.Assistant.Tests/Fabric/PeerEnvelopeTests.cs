using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Fabric;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Fabric;

/// <summary>TASK-019b: signed peer envelope 1.2 with anti-replay (sign, verify, every refusal code, audit).</summary>
public sealed class PeerEnvelopeTests : IDisposable
{
    private const string Canary = "CANARY-9f3b2a71";
    private static readonly DateTimeOffset Start = new(2026, 10, 15, 10, 0, 0, TimeSpan.Zero);
    private static readonly string Recipient = "sha256:" + new string('b', 64);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-assistant-peer-envelope-" + Guid.NewGuid().ToString("n"));
    private readonly MutableClock _clock = new(Start);
    private readonly TestKeyResolver _resolver = new();
    private readonly AssistantDataPaths _paths;
    private readonly PeerIdentityStore _identity;
    private readonly AuditLedger _audit;
    private readonly PeerEnvelopeSigner _signer;
    private readonly PeerEnvelopeVerifier _verifier;

    public PeerEnvelopeTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _identity = new PeerIdentityStore(_paths, _clock);
        _audit = new AuditLedger(_paths);
        _signer = new PeerEnvelopeSigner(_identity, _audit, _clock);
        _resolver.Trust(_identity);
        _verifier = NewVerifier();
    }

    public void Dispose()
    {
        _identity.Dispose();
        TestDirectories.DeleteRecursive(_root);
    }

    private PeerEnvelopeVerifier NewVerifier(IPeerNonceStore? nonces = null, IPeerKeyResolver? resolver = null)
        => new(resolver ?? _resolver, nonces ?? new SqlitePeerNonceStore(_paths), _audit, _clock);

    private static JsonElement Payload(string json = """{"task":"build","count":3}""")
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private PeerEnvelope12 Sign(string? payload = null, TimeSpan? ttl = null, string messageType = "work-order.submit")
        => _signer.Create(Recipient, messageType, "work-order:submit", "corr-1", Payload(payload ?? """{"task":"build","count":3}"""), ttl);

    private string SignedJson(string? payload = null, TimeSpan? ttl = null) => PeerEnvelopeSigner.ToJson(Sign(payload, ttl));

    /// <summary>Edits the envelope JSON and signs the result again with our key, so only the edited rule can fail.</summary>
    private string Resign(string json, Action<JsonObject> mutate, PeerIdentityStore? signer = null)
    {
        var node = JsonNode.Parse(json)!.AsObject();
        mutate(node);
        node["signature"] = Base64Url.EncodeToString(new byte[64]);
        Assert.True(PeerCanonicalJson.TryParse(Encoding.UTF8.GetBytes(node.ToJsonString()), out var tree, out _));
        var read = PeerEnvelopeCodec.TryRead(tree);
        Assert.NotNull(read);
        node["signature"] = Base64Url.EncodeToString((signer ?? _identity).Sign(read.SigningBytes));
        return node.ToJsonString();
    }

    private static string Edit(string json, Action<JsonObject> mutate)
    {
        var node = JsonNode.Parse(json)!.AsObject();
        mutate(node);
        return node.ToJsonString();
    }

    private async Task<string?> Refusal(string json, string? recipient = null)
        => (await _verifier.VerifyAsync(json, recipient ?? Recipient)).RefusalCode;

    // ---- sign + verify ----------------------------------------------------------------------------------------------

    [Fact]
    public async Task Signed_envelope_verifies_and_carries_the_documented_fields()
    {
        var envelope = Sign();
        var identity = _identity.GetPublicIdentity();

        var result = await _verifier.VerifyAsync(PeerEnvelopeSigner.ToJson(envelope), Recipient);

        Assert.True(result.Accepted);
        Assert.Null(result.RefusalCode);
        Assert.NotNull(result.Envelope);
        Assert.Equal(envelope.MessageId, result.Envelope.MessageId);
        Assert.Equal("1.2", envelope.ProtocolVersion);
        Assert.Equal("1.0", envelope.SchemaVersion);
        Assert.Equal(identity.KeyFingerprint, envelope.KeyFingerprint);
        Assert.Equal(identity.KeyFingerprint, envelope.SenderPeerId);
        Assert.Equal(Recipient, envelope.RecipientPeerId);
        Assert.Equal("work-order.submit", envelope.MessageType);
        Assert.Equal("work-order:submit", envelope.Scope);
        Assert.Equal("corr-1", envelope.CorrelationId);
        Assert.Equal("2026-10-15T10:00:00.000Z", envelope.IssuedAt);
        Assert.Equal("2026-10-15T10:01:00.000Z", envelope.ExpiresAt);
        Assert.Equal(32, Base64Url.DecodeFromChars(envelope.Nonce).Length);
        Assert.Equal(64, Base64Url.DecodeFromChars(envelope.Signature).Length);
        Assert.Equal(3, result.Envelope.Payload.GetProperty("count").GetInt32());
        Assert.True(Guid.TryParse(envelope.MessageId, out _));
    }

    [Fact]
    public void Every_envelope_has_a_fresh_nonce_and_message_id()
    {
        var first = Sign();
        var second = Sign();

        Assert.NotEqual(first.Nonce, second.Nonce);
        Assert.NotEqual(first.MessageId, second.MessageId);
        Assert.NotEqual(first.Signature, second.Signature);
    }

    [Fact]
    public async Task Wire_json_is_canonical_and_survives_reformatting()
    {
        var envelope = Sign();
        var json = PeerEnvelopeSigner.ToJson(envelope);

        Assert.True(json.IndexOf("\"correlationId\"", StringComparison.Ordinal) < json.IndexOf("\"messageId\"", StringComparison.Ordinal));
        Assert.DoesNotContain(" ", json, StringComparison.Ordinal);

        var pretty = JsonNode.Parse(json)!.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        Assert.True((await _verifier.VerifyAsync(pretty, Recipient)).Accepted);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(60)]
    [InlineData(300)]
    public void Ttl_inside_the_bounds_sets_the_expiry(int seconds)
    {
        Assert.Equal(
            PeerEnvelopeCodec.FormatTimestamp(Start.AddSeconds(seconds)),
            Sign(ttl: TimeSpan.FromSeconds(seconds)).ExpiresAt);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(999)]
    [InlineData(300_001)]
    [InlineData(-5)]
    public void Ttl_outside_the_bounds_is_rejected(int milliseconds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Sign(ttl: TimeSpan.FromMilliseconds(milliseconds)));
    }

    [Fact]
    public void Create_rejects_bad_arguments_without_echoing_them()
    {
        var payload = Payload();
        var errors = new[]
        {
            Record.Exception(() => _signer.Create(Canary + " bad", "work-order.submit", "s", "c", payload)),
            Record.Exception(() => _signer.Create(Recipient, Canary, "s", "c", payload)),
            Record.Exception(() => _signer.Create(Recipient, "work-order.submit", Canary.ToUpperInvariant(), "c", payload)),
            Record.Exception(() => _signer.Create(Recipient, "work-order.submit", "s", Canary + "/", payload)),
            Record.Exception(() => _signer.Create(Recipient, "work-order.submit", "s", "c", Payload($$"""{"x":1.5,"y":"{{Canary}}"}"""))),
            Record.Exception(() => _signer.Create(Recipient, "work-order.submit", "s", "c", Payload("[1]"))),
        };

        Assert.All(errors, e =>
        {
            Assert.IsAssignableFrom<ArgumentException>(e);
            Assert.DoesNotContain(Canary, e!.Message, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public void Create_audits_type_recipient_and_id_but_not_the_payload()
    {
        var envelope = _signer.Create(Recipient, "approval.request", "approval:ask", "corr-1", Payload($$"""{"secret":"{{Canary}}"}"""));

        var record = Assert.Single(_audit.ReadAll(), r => r.Action == "peer_envelope_sign");
        Assert.Equal("signed", record.Outcome);
        Assert.Contains("type=approval.request", record.Detail, StringComparison.Ordinal);
        Assert.Contains("recipient=" + Recipient, record.Detail, StringComparison.Ordinal);
        Assert.Contains("id=" + envelope.MessageId, record.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(Canary, JsonSerializer.Serialize(_audit.ReadAll()), StringComparison.Ordinal);
        Assert.True(_audit.Verify().Ok);
    }

    // ---- refusal codes, in order ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"a":1} trailing""")]
    public async Task Garbage_is_malformed(string json)
    {
        Assert.Equal(PeerEnvelopeRefusal.Malformed, await Refusal(json));
    }

    [Fact]
    public async Task Lone_surrogate_and_invalid_utf16_are_malformed()
    {
        Assert.Equal(PeerEnvelopeRefusal.Malformed, await Refusal("\ud800"));
        Assert.Equal(PeerEnvelopeRefusal.Malformed, await Refusal(SignedJson().Replace("corr-1", "corr-\ud800", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Missing_extra_wrongly_typed_or_badly_formatted_members_are_malformed()
    {
        var json = SignedJson();

        foreach (var name in PeerEnvelopeCodec.FieldNames)
        {
            Assert.Equal(PeerEnvelopeRefusal.Malformed, await Refusal(Edit(json, n => n.Remove(name))));
        }

        Assert.Equal(PeerEnvelopeRefusal.Malformed, await Refusal(Edit(json, n => n["extra"] = "x")));
        Assert.Equal(PeerEnvelopeRefusal.Malformed, await Refusal(Edit(json, n => n["scope"] = 5)));
        Assert.Equal(PeerEnvelopeRefusal.Malformed, await Refusal(Edit(json, n => n["payload"] = "text")));
        Assert.Equal(PeerEnvelopeRefusal.Malformed, await Refusal(Edit(json, n => n["payload"] = new JsonArray())));
        Assert.Equal(PeerEnvelopeRefusal.Malformed, await Refusal(Edit(json, n => n["scope"] = "UPPER")));
        Assert.Equal(PeerEnvelopeRefusal.Malformed, await Refusal(Edit(json, n => n["scope"] = new string('a', 65))));
        Assert.Equal(PeerEnvelopeRefusal.Malformed, await Refusal(Edit(json, n => n["messageId"] = new string('a', 65))));
        Assert.Equal(PeerEnvelopeRefusal.Malformed, await Refusal(Edit(json, n => n["correlationId"] = "has space")));
        Assert.Equal(PeerEnvelopeRefusal.Malformed, await Refusal(Edit(json, n => n["issuedAt"] = "2026-10-15T10:00:00Z")));
        Assert.Equal(PeerEnvelopeRefusal.Malformed, await Refusal(Edit(json, n => n["expiresAt"] = "2026-10-15T10:01:00.000+00:00")));
        Assert.Equal(PeerEnvelopeRefusal.Malformed, await Refusal(Edit(json, n => n["nonce"] = "short")));
        Assert.Equal(PeerEnvelopeRefusal.Malformed, await Refusal(Edit(json, n => n["nonce"] = "not base64url!!!!!!!!!!!!!!!!")));
        Assert.Equal(PeerEnvelopeRefusal.Malformed, await Refusal(Edit(json, n => n["signature"] = "AAAA")));
        Assert.Equal(PeerEnvelopeRefusal.Malformed, await Refusal(Edit(json, n => n["signature"] = Convert.ToBase64String(new byte[64]))));
        Assert.Equal(PeerEnvelopeRefusal.Malformed, await Refusal(Edit(json, n => n["payloadSha256"] = "abc")));
    }

    [Fact]
    public async Task Fingerprints_must_be_prefixed_sha256_hex()
    {
        var bare = _identity.GetPublicIdentity().KeyFingerprint["sha256:".Length..];

        Assert.Equal(PeerEnvelopeRefusal.Malformed, await Refusal(Edit(SignedJson(), n => n["keyFingerprint"] = bare)));
        Assert.Equal(PeerEnvelopeRefusal.Malformed, await Refusal(Edit(SignedJson(), n => n["keyFingerprint"] = "ed25519:" + bare)));
        Assert.Equal(PeerEnvelopeRefusal.Malformed, await Refusal(Edit(SignedJson(), n => n["keyFingerprint"] = "sha256:" + bare[1..])));
    }

    [Fact]
    public async Task Uppercase_hex_in_the_fingerprint_is_accepted_and_normalised()
    {
        var upper = "sha256:" + _identity.GetPublicIdentity().KeyFingerprint["sha256:".Length..].ToUpperInvariant();
        var json = Resign(SignedJson(), n => n["keyFingerprint"] = upper);

        Assert.Null(await Refusal(json));
        // Same nonce, same sender: the replay memory is keyed on the normalised fingerprint.
        Assert.Equal(PeerEnvelopeRefusal.Replayed, await Refusal(json));
    }

    [Fact]
    public async Task Float_duplicate_key_deep_or_oversized_input_is_noncanonical()
    {
        var json = SignedJson();
        var floatPayload = Edit(json, n => n["payload"] = JsonNode.Parse("""{"n":1.5}"""));
        var exponent = json.Replace("\"count\":3", "\"count\":3e0", StringComparison.Ordinal);
        var negativeZero = json.Replace("\"count\":3", "\"count\":-0", StringComparison.Ordinal);
        var duplicate = "{\"scope\":\"a\"," + json[1..];
        var oddKey = Edit(json, n => n["payload"] = JsonNode.Parse("""{"a b":1}"""));
        var nested = new JsonObject { ["x"] = JsonNode.Parse(string.Concat(Enumerable.Repeat("[", 40)) + string.Concat(Enumerable.Repeat("]", 40))) };
        var deep = Edit(json, n => n["payload"] = nested);
        var oversized = json.Replace("\"count\":3", "\"count\":3,\"pad\":\"" + new string('x', 300 * 1024) + "\"", StringComparison.Ordinal);

        Assert.Contains("1.5", floatPayload, StringComparison.Ordinal);
        foreach (var input in new[] { floatPayload, exponent, negativeZero, duplicate, oddKey, deep, oversized })
        {
            Assert.Equal(PeerEnvelopeRefusal.Noncanonical, await Refusal(input));
        }
    }

    [Fact]
    public async Task Malformed_is_reported_before_noncanonical()
    {
        Assert.Equal(PeerEnvelopeRefusal.Malformed, await Refusal(Edit(SignedJson(), n =>
        {
            n["payload"] = JsonNode.Parse("""{"n":1.5}""");
            n.Remove("scope");
        })));
    }

    [Fact]
    public async Task Unsupported_version_and_unknown_type_are_refused()
    {
        var json = SignedJson();

        Assert.Equal(PeerEnvelopeRefusal.VersionUnsupported, await Refusal(Edit(json, n => n["protocolVersion"] = "1.0")));
        Assert.Equal(PeerEnvelopeRefusal.VersionUnsupported, await Refusal(Edit(json, n => n["protocolVersion"] = "1.3")));
        Assert.Equal(PeerEnvelopeRefusal.VersionUnsupported, await Refusal(Edit(json, n => n["schemaVersion"] = "2.0")));
        Assert.Equal(PeerEnvelopeRefusal.TypeUnknown, await Refusal(Edit(json, n => n["messageType"] = "shell.exec")));
    }

    [Fact]
    public async Task Payload_hash_must_match_the_canonical_payload()
    {
        var json = SignedJson();

        Assert.Equal(PeerEnvelopeRefusal.PayloadHashMismatch, await Refusal(Edit(json, n => n["payload"] = JsonNode.Parse("""{"task":"deploy","count":3}"""))));
        Assert.Equal(PeerEnvelopeRefusal.PayloadHashMismatch, await Refusal(Edit(json, n => n["payloadSha256"] = new string('0', 64))));
        Assert.Equal(PeerEnvelopeRefusal.PayloadHashMismatch, await Refusal(Edit(json, n => n["payloadSha256"] = n["payloadSha256"]!.GetValue<string>().ToUpperInvariant())));
    }

    [Fact]
    public async Task Envelope_for_another_recipient_is_refused()
    {
        Assert.Equal(PeerEnvelopeRefusal.RecipientMismatch, await Refusal(SignedJson(), recipient: "sha256:" + new string('c', 64)));
        Assert.Equal(PeerEnvelopeRefusal.RecipientMismatch, await Refusal(SignedJson(), recipient: Recipient.ToUpperInvariant()));
    }

    [Fact]
    public async Task Window_must_be_positive_and_at_most_five_minutes()
    {
        var json = SignedJson();

        Assert.Equal(PeerEnvelopeRefusal.WindowInvalid, await Refusal(Resign(json, n => n["expiresAt"] = n["issuedAt"]!.GetValue<string>())));
        Assert.Equal(PeerEnvelopeRefusal.WindowInvalid, await Refusal(Resign(json, n => n["expiresAt"] = "2026-10-15T09:59:59.000Z")));
        Assert.Equal(PeerEnvelopeRefusal.WindowInvalid, await Refusal(Resign(json, n => n["expiresAt"] = "2026-10-15T10:05:00.001Z")));
        Assert.Equal(PeerEnvelopeRefusal.WindowInvalid, await Refusal(Resign(json, n => n["expiresAt"] = "2027-10-15T10:00:00.000Z")));
        Assert.Null(await Refusal(Resign(json, n => n["expiresAt"] = "2026-10-15T10:05:00.000Z")));
    }

    [Fact]
    public async Task Expired_envelope_is_refused_after_the_clock_skew()
    {
        var json = SignedJson(); // valid 10:00:00 - 10:01:00

        _clock.Set(Start.AddSeconds(60 + 29));
        Assert.Null(await Refusal(SignedJsonAt(Start)));

        _clock.Set(Start.AddSeconds(60 + 30));
        Assert.Equal(PeerEnvelopeRefusal.Expired, await Refusal(json));

        _clock.Set(Start.AddHours(2));
        Assert.Equal(PeerEnvelopeRefusal.Expired, await Refusal(json));
    }

    [Fact]
    public async Task Envelope_from_the_future_is_refused_beyond_the_clock_skew()
    {
        _clock.Set(Start.AddSeconds(100));
        var json = SignedJson();

        _clock.Set(Start.AddSeconds(100 - 30));
        Assert.Null(await Refusal(json));

        _clock.Set(Start.AddSeconds(100 - 31));
        Assert.Equal(PeerEnvelopeRefusal.NotYetValid, await Refusal(SignedJsonAt(Start.AddSeconds(100))));
    }

    private string SignedJsonAt(DateTimeOffset issuedAt)
    {
        var real = _clock.GetUtcNow();
        _clock.Set(issuedAt);
        try
        {
            return SignedJson();
        }
        finally
        {
            _clock.Set(real);
        }
    }

    [Fact]
    public async Task Unknown_key_is_refused_and_the_default_resolver_trusts_nobody()
    {
        var json = SignedJson();
        var other = "sha256:" + new string('d', 64);

        Assert.Equal(PeerEnvelopeRefusal.KeyUnknown, await Refusal(Resign(json, n => n["keyFingerprint"] = other)));

        var strict = NewVerifier(resolver: new EmptyPeerKeyResolver());
        Assert.Equal(PeerEnvelopeRefusal.KeyUnknown, (await strict.VerifyAsync(json, Recipient)).RefusalCode);

        var throwing = NewVerifier(resolver: new ThrowingResolver());
        Assert.Equal(PeerEnvelopeRefusal.KeyUnknown, (await throwing.VerifyAsync(json, Recipient)).RefusalCode);
    }

    [Fact]
    public async Task Resolver_key_whose_fingerprint_differs_from_the_claim_is_refused()
    {
        var json = SignedJson();
        var fingerprint = _identity.GetPublicIdentity().KeyFingerprint;
        using var stranger = new PeerIdentityStore(new AssistantDataPaths(Path.Combine(_root, "stranger")));
        var resolver = new TestKeyResolver();
        resolver.Map(fingerprint, Base64Url.DecodeFromChars(stranger.GetPublicIdentity().PublicKey));

        Assert.Equal(PeerEnvelopeRefusal.FingerprintMismatch, (await NewVerifier(resolver: resolver).VerifyAsync(json, Recipient)).RefusalCode);
    }

    [Fact]
    public async Task Signature_by_another_key_is_invalid()
    {
        var json = SignedJson();
        using var stranger = new PeerIdentityStore(new AssistantDataPaths(Path.Combine(_root, "stranger")));
        var forged = Resign(json, _ => { }, stranger);

        Assert.Equal(PeerEnvelopeRefusal.SignatureInvalid, await Refusal(forged));
    }

    [Theory]
    [InlineData("nonce")]
    [InlineData("expiresAt")]
    [InlineData("issuedAt")]
    [InlineData("scope")]
    [InlineData("messageType")]
    [InlineData("messageId")]
    [InlineData("correlationId")]
    [InlineData("senderPeerId")]
    [InlineData("keyFingerprint")]
    [InlineData("payload")]
    [InlineData("recipientPeerId")]
    public async Task Tampering_with_any_signed_field_is_refused(string field)
    {
        var json = SignedJson();
        var tampered = Edit(json, n =>
        {
            switch (field)
            {
                case "nonce": n[field] = Base64Url.EncodeToString(new byte[32]); break;
                case "expiresAt": n[field] = "2026-10-15T10:02:00.000Z"; break;
                case "issuedAt": n[field] = "2026-10-15T09:59:59.000Z"; break;
                case "scope": n[field] = "admin:all"; break;
                case "messageType": n[field] = "approval.decision"; break;
                case "messageId": n[field] = "other-id"; break;
                case "correlationId": n[field] = "corr-2"; break;
                case "senderPeerId": n[field] = "someone-else"; break;
                case "keyFingerprint": n[field] = n[field]!.GetValue<string>().ToUpperInvariant().Replace("SHA256:", "sha256:", StringComparison.Ordinal); break;
                case "payload": n[field] = JsonNode.Parse("""{"task":"deploy","count":3}"""); break;
                case "recipientPeerId": n[field] = Recipient + "x"; break;
            }
        });

        var recipient = field == "recipientPeerId" ? Recipient + "x" : Recipient;
        var code = await Refusal(tampered, recipient);

        Assert.Contains(code, new[] { PeerEnvelopeRefusal.SignatureInvalid, PeerEnvelopeRefusal.PayloadHashMismatch, PeerEnvelopeRefusal.SenderMismatch });
        Assert.Equal(
            field switch
            {
                "payload" => PeerEnvelopeRefusal.PayloadHashMismatch,
                "senderPeerId" => PeerEnvelopeRefusal.SenderMismatch,
                _ => PeerEnvelopeRefusal.SignatureInvalid,
            },
            code);
    }

    [Fact]
    public async Task A_trusted_peer_cannot_claim_another_sender_id()
    {
        var other = "sha256:" + new string('e', 64);
        // Correctly signed by the trusted key, but senderPeerId names someone else.
        var forged = Resign(SignedJson(), n => n["senderPeerId"] = other);

        Assert.Equal(PeerEnvelopeRefusal.SenderMismatch, await Refusal(forged));
        // Refused before the nonce was recorded: the genuine envelope with the same nonce space is unaffected.
        Assert.True((await _verifier.VerifyAsync(SignedJson(), Recipient)).Accepted);
    }

    [Fact]
    public async Task Sender_mismatch_does_not_consume_the_nonce()
    {
        var store = new CountingNonceStore();
        var verifier = NewVerifier(store);

        await verifier.VerifyAsync(Resign(SignedJson(), n => n["senderPeerId"] = "sha256:" + new string('e', 64)), Recipient);

        Assert.Equal(0, store.Calls);
    }

    [Fact]
    public async Task Replay_is_refused_when_the_clock_reaches_the_freshness_edge_between_two_deliveries()
    {
        var json = SignedJson(); // expires at Start + 60 s
        Assert.True((await _verifier.VerifyAsync(json, Recipient)).Accepted);

        // Last millisecond in which the verifier still treats the envelope as fresh (expiresAt + skew - 1 ms).
        _clock.Set(Start.AddSeconds(60 + 30).AddMilliseconds(-1));
        Assert.Equal(PeerEnvelopeRefusal.Replayed, await Refusal(json));

        // One millisecond later the envelope is simply expired; never accepted again.
        _clock.Set(Start.AddSeconds(60 + 30).AddMilliseconds(1));
        Assert.Equal(PeerEnvelopeRefusal.Expired, await Refusal(json));
    }

    [Fact]
    public async Task The_nonce_store_receives_the_verifiers_clock_reading()
    {
        var store = new CountingNonceStore();
        var verifier = NewVerifier(store);
        _clock.Set(Start.AddSeconds(5));

        await verifier.VerifyAsync(SignedJson(), Recipient);

        Assert.Equal(Start.AddSeconds(5), store.LastNow);
    }

    [Theory]
    [InlineData("9999-12-31T23:59:58.000Z", "9999-12-31T23:59:59.999Z", PeerEnvelopeRefusal.NotYetValid)]
    [InlineData("0001-01-01T00:00:00.000Z", "0001-01-01T00:00:01.000Z", PeerEnvelopeRefusal.Expired)]
    [InlineData("0001-01-01T00:00:00.000Z", "9999-12-31T23:59:59.999Z", PeerEnvelopeRefusal.WindowInvalid)]
    public async Task Timestamps_at_the_edges_of_the_date_range_are_refused_without_throwing(string issuedAt, string expiresAt, string expected)
    {
        var json = Resign(SignedJson(), n =>
        {
            n["issuedAt"] = issuedAt;
            n["expiresAt"] = expiresAt;
        });

        var result = await _verifier.VerifyAsync(json, Recipient);

        Assert.Equal(expected, result.RefusalCode);
        var record = Assert.Single(_audit.ReadAll(), r => r.Action == "peer_envelope_verify" && r.Reason == expected);
        Assert.Equal("refused", record.Outcome);
    }

    [Fact]
    public async Task An_unexpected_exception_inside_verification_becomes_an_audited_malformed_refusal()
    {
        var verifier = NewVerifier(new ThrowingNonceStore());

        var result = await verifier.VerifyAsync(SignedJson(), Recipient);

        Assert.False(result.Accepted);
        Assert.Equal(PeerEnvelopeRefusal.Malformed, result.RefusalCode);
        var record = Assert.Single(_audit.ReadAll(), r => r.Action == "peer_envelope_verify");
        Assert.Equal(PeerEnvelopeRefusal.Malformed, record.Reason);
        Assert.DoesNotContain(Canary, JsonSerializer.Serialize(_audit.ReadAll()), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Payload_and_hash_edited_together_still_fail_the_signature()
    {
        var tampered = Edit(SignedJson(), n =>
        {
            var payload = """{"task":"deploy","count":3}""";
            n["payload"] = JsonNode.Parse(payload);
            n["payloadSha256"] = PeerEnvelopeCodec.Sha256Hex(PeerEnvelopeCodec.CanonicalPayloadBytes(Payload(payload)));
        });

        Assert.Equal(PeerEnvelopeRefusal.SignatureInvalid, await Refusal(tampered));
    }

    [Fact]
    public async Task Flipped_signature_bits_are_invalid()
    {
        var json = SignedJson();
        var signature = Base64Url.DecodeFromChars(JsonNode.Parse(json)!["signature"]!.GetValue<string>());
        signature[10] ^= 0x01;

        Assert.Equal(PeerEnvelopeRefusal.SignatureInvalid, await Refusal(Edit(json, n => n["signature"] = Base64Url.EncodeToString(signature))));
    }

    // ---- replay ---------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Second_delivery_of_the_same_envelope_is_a_replay()
    {
        var json = SignedJson();

        Assert.True((await _verifier.VerifyAsync(json, Recipient)).Accepted);
        Assert.Equal(PeerEnvelopeRefusal.Replayed, await Refusal(json));
        Assert.Equal(PeerEnvelopeRefusal.Replayed, await Refusal(JsonNode.Parse(json)!.ToJsonString(new JsonSerializerOptions { WriteIndented = true })));
    }

    [Fact]
    public async Task Replay_is_still_refused_by_a_new_store_on_the_same_database_after_a_restart()
    {
        var json = SignedJson();
        Assert.True((await _verifier.VerifyAsync(json, Recipient)).Accepted);

        var restarted = NewVerifier();

        Assert.Equal(PeerEnvelopeRefusal.Replayed, (await restarted.VerifyAsync(json, Recipient)).RefusalCode);
    }

    [Fact]
    public async Task A_refused_envelope_does_not_consume_its_nonce()
    {
        var genuine = SignedJson();
        var badSignature = Edit(genuine, n =>
        {
            var signature = Base64Url.DecodeFromChars(n["signature"]!.GetValue<string>());
            signature[0] ^= 0x80;
            n["signature"] = Base64Url.EncodeToString(signature);
        });
        var wrongRecipient = Recipient + "x";

        Assert.Equal(PeerEnvelopeRefusal.SignatureInvalid, await Refusal(badSignature));
        Assert.Equal(PeerEnvelopeRefusal.RecipientMismatch, await Refusal(genuine, wrongRecipient));
        Assert.True((await _verifier.VerifyAsync(genuine, Recipient)).Accepted);
    }

    [Fact]
    public async Task Sixteen_parallel_deliveries_of_one_envelope_are_accepted_exactly_once()
    {
        var json = SignedJson();

        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(() => _verifier.VerifyAsync(json, Recipient))));

        Assert.Equal(1, results.Count(r => r.Accepted));
        Assert.Equal(15, results.Count(r => r.RefusalCode == PeerEnvelopeRefusal.Replayed));
    }

    [Fact]
    public async Task Full_replay_cache_refuses_new_envelopes_fail_closed()
    {
        var verifier = NewVerifier(new SqlitePeerNonceStore(_paths, maxRowsPerSender: 2, maxRows: 100));

        Assert.True((await verifier.VerifyAsync(SignedJson(), Recipient)).Accepted);
        Assert.True((await verifier.VerifyAsync(SignedJson(), Recipient)).Accepted);
        var third = SignedJson();

        Assert.Equal(PeerEnvelopeRefusal.ReplayCacheFull, (await verifier.VerifyAsync(third, Recipient)).RefusalCode);
        _clock.Set(Start.AddSeconds(60 + 30 + 301)); // the first two rows have left skew window plus safety margin
        Assert.Equal(PeerEnvelopeRefusal.Expired, (await verifier.VerifyAsync(third, Recipient)).RefusalCode);
        Assert.True((await verifier.VerifyAsync(SignedJson(), Recipient)).Accepted);
    }

    [Fact]
    public async Task Unavailable_replay_store_refuses_fail_closed()
    {
        var verifier = NewVerifier(new FixedNonceStore(PeerNonceOutcome.Unavailable));

        var result = await verifier.VerifyAsync(SignedJson(), Recipient);

        Assert.False(result.Accepted);
        Assert.Null(result.Envelope);
        Assert.Equal(PeerEnvelopeRefusal.ReplayStoreUnavailable, result.RefusalCode);
    }

    [Fact]
    public async Task Nonce_is_not_recorded_before_the_signature_is_verified()
    {
        var store = new CountingNonceStore();
        var verifier = NewVerifier(store);
        var json = SignedJson();

        await verifier.VerifyAsync(Edit(json, n => n["scope"] = "other"), Recipient);
        await verifier.VerifyAsync(json, Recipient, CancellationToken.None);

        Assert.Equal(1, store.Calls);
    }

    // ---- refusals leak nothing, everything is audited ---------------------------------------------------------------------

    [Fact]
    public async Task Refusal_codes_are_fixed_and_never_echo_the_input()
    {
        var inputs = new[]
        {
            Canary,
            "{\"" + Canary + "\":1}",
            "{\"messageId\":\"" + Canary + " x\"}",
            Edit(SignedJson(), n => n["correlationId"] = Canary),
            Edit(SignedJson(), n => n["messageType"] = Canary),
            Edit(SignedJson(), n => n["protocolVersion"] = Canary),
            Edit(SignedJson(), n => n["payload"] = JsonNode.Parse("{\"" + Canary + "\":1.5}")),
            Edit(SignedJson(), n => n["payload"] = JsonNode.Parse("{\"k\":\"" + Canary + "\"}")),
            Edit(SignedJson(), n => n["scope"] = Canary.ToLowerInvariant()),
        };
        var known = typeof(PeerEnvelopeRefusal).GetFields().Select(f => (string)f.GetRawConstantValue()!).ToHashSet();

        foreach (var input in inputs)
        {
            var result = await _verifier.VerifyAsync(input, Recipient);
            Assert.False(result.Accepted);
            Assert.Contains(result.RefusalCode!, known);
            Assert.DoesNotContain(Canary, result.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        Assert.DoesNotContain(Canary, JsonSerializer.Serialize(_audit.ReadAll()), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Every_outcome_is_audited_without_the_payload()
    {
        var accepted = Sign($$"""{"secret":"{{Canary}}"}""");
        var json = PeerEnvelopeSigner.ToJson(accepted);

        await _verifier.VerifyAsync(json, Recipient);
        await _verifier.VerifyAsync(json, Recipient);
        await _verifier.VerifyAsync("garbage " + Canary, Recipient);
        await _verifier.VerifyAsync(Edit(json, n => n["scope"] = "x"), Recipient);

        var records = _audit.ReadAll().Where(r => r.Action == "peer_envelope_verify").ToList();
        Assert.Equal(4, records.Count);
        Assert.Equal(new[] { "accepted", "refused", "refused", "refused" }, records.Select(r => r.Outcome).ToArray());
        Assert.Equal(new[] { "", PeerEnvelopeRefusal.Replayed, PeerEnvelopeRefusal.Malformed, PeerEnvelopeRefusal.SignatureInvalid }, records.Select(r => r.Reason).ToArray());
        var fingerprint = _identity.GetPublicIdentity().KeyFingerprint;
        Assert.Equal($"sender={fingerprint} type=work-order.submit id={accepted.MessageId}", records[0].Detail);
        Assert.Equal($"sender={fingerprint} type=work-order.submit id={accepted.MessageId}", records[1].Detail);
        Assert.Equal("sender=- type=- id=-", records[2].Detail);
        Assert.DoesNotContain(Canary, JsonSerializer.Serialize(_audit.ReadAll()), StringComparison.Ordinal);
        Assert.True(_audit.Verify().Ok);
    }

    [Fact]
    public async Task Audit_lines_only_carry_syntactically_valid_identifiers()
    {
        var json = SignedJson();

        await _verifier.VerifyAsync(Edit(json, n =>
        {
            n["messageId"] = Canary + " with spaces";
            n["messageType"] = Canary;
            n["keyFingerprint"] = Canary;
        }), Recipient);

        var record = Assert.Single(_audit.ReadAll(), r => r.Action == "peer_envelope_verify");
        Assert.Equal("sender=- type=- id=-", record.Detail);
        Assert.Equal(PeerEnvelopeRefusal.Malformed, record.Reason);
    }

    // ---- helpers ----------------------------------------------------------------------------------------------------------

    private sealed class MutableClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public void Set(DateTimeOffset now) => _now = now;

        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class TestKeyResolver : IPeerKeyResolver
    {
        private readonly Dictionary<string, byte[]> _keys = new(StringComparer.Ordinal);

        public void Trust(PeerIdentityStore identity)
        {
            var info = identity.GetPublicIdentity();
            _keys[info.KeyFingerprint] = Base64Url.DecodeFromChars(info.PublicKey);
        }

        public void Map(string fingerprint, byte[] publicKey) => _keys[fingerprint] = publicKey;

        public bool TryResolve(string fingerprint, [NotNullWhen(true)] out byte[]? publicKey) => _keys.TryGetValue(fingerprint, out publicKey);
    }

    private sealed class ThrowingResolver : IPeerKeyResolver
    {
        public bool TryResolve(string fingerprint, [NotNullWhen(true)] out byte[]? publicKey) => throw new InvalidOperationException(Canary);
    }

    private sealed class FixedNonceStore(PeerNonceOutcome outcome) : IPeerNonceStore
    {
        public Task<PeerNonceOutcome> TryRecordAsync(string senderFingerprint, string nonce, DateTimeOffset expiresAt, DateTimeOffset now, CancellationToken cancellationToken = default)
            => Task.FromResult(outcome);
    }

    private sealed class ThrowingNonceStore : IPeerNonceStore
    {
        public Task<PeerNonceOutcome> TryRecordAsync(string senderFingerprint, string nonce, DateTimeOffset expiresAt, DateTimeOffset now, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException(Canary);
    }

    private sealed class CountingNonceStore : IPeerNonceStore
    {
        public int Calls { get; private set; }

        public DateTimeOffset LastNow { get; private set; }

        public Task<PeerNonceOutcome> TryRecordAsync(string senderFingerprint, string nonce, DateTimeOffset expiresAt, DateTimeOffset now, CancellationToken cancellationToken = default)
        {
            Calls++;
            LastNow = now;
            return Task.FromResult(PeerNonceOutcome.Recorded);
        }
    }
}
