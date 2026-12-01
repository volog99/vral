using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NSec.Cryptography;
using Ryzhuk.Assistant.Core.Fabric;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Fabric;

/// <summary>TASK-019a: Ed25519 peer identity generated once, private seed protected by LocalSecretBox, fail closed when the file is not trustworthy.</summary>
public sealed class PeerIdentityStoreTests : IDisposable
{
    // RFC 8032 section 7.1 TEST 1 (public vector, not a secret): seed, public key, signature of the empty message.
    private const string Rfc8032SeedHex = "9d61b19deffd5a60ba844af492ec2cc44449c5697b326919703bac031cae7f60";
    private const string Rfc8032PublicHex = "d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a";
    private const string Rfc8032SignatureHex =
        "e5564300c360ac729086e2cc806e828a84877f1eb8e5d974d873e065224901555fb8821590a33bacc61e39701cf9b46bd25bf5f0595bbe24655141438e7a100b";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-peer-identity-" + Guid.NewGuid().ToString("n"));

    public PeerIdentityStoreTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose() => TestDirectories.DeleteRecursive(_dataRoot);

    private AssistantDataPaths Paths => new(_dataRoot);

    private string IdentityFile => Paths.PeerIdentityPath;

    private PeerIdentityStore NewStore() => new(Paths);

    private static void WriteIdentityFile(string path, byte[] seed, byte[] publicKey, string? protectedOverride = null)
    {
        var document = new Dictionary<string, string>
        {
            ["schema_version"] = "1.0",
            ["key_type"] = "ed25519",
            ["public_key"] = Base64Url.EncodeToString(publicKey),
            ["private_key_protected"] = protectedOverride ?? Convert.ToBase64String(LocalSecretBox.Protect(seed)),
            ["created_at"] = "2026-10-15T08:00:00.0000000Z",
        };
        File.WriteAllText(path, JsonSerializer.Serialize(document));
    }

    [Fact]
    public void Identity_is_generated_once_and_a_second_store_on_the_same_dir_loads_the_same_key()
    {
        using var first = NewStore();
        var created = first.GetPublicIdentity();
        var signature = first.Sign("hello"u8);

        using var second = NewStore();
        var loaded = second.GetPublicIdentity();

        Assert.Equal(created, loaded);
        Assert.Equal(created.KeyFingerprint, loaded.KeyFingerprint);
        Assert.True(PeerIdentityStore.Verify(Base64Url.DecodeFromChars(loaded.PublicKey), "hello"u8, signature));
        Assert.Equal(DateTimeKind.Utc, loaded.CreatedAt.UtcDateTime.Kind);
        Assert.Equal(TimeSpan.Zero, loaded.CreatedAt.Offset);
        Assert.Single(Directory.GetFiles(_dataRoot, "peer_identity*"));
    }

    [Fact]
    public void File_has_the_documented_shape()
    {
        using var store = NewStore();
        var identity = store.GetPublicIdentity();

        using var document = JsonDocument.Parse(File.ReadAllBytes(IdentityFile));
        var root = document.RootElement;
        Assert.Equal(
            ["created_at", "key_type", "private_key_protected", "public_key", "schema_version"],
            root.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal("1.0", root.GetProperty("schema_version").GetString());
        Assert.Equal("ed25519", root.GetProperty("key_type").GetString());
        Assert.Equal(identity.PublicKey, root.GetProperty("public_key").GetString());
        Assert.Equal(32, Base64Url.DecodeFromChars(identity.PublicKey).Length);
        Assert.DoesNotContain('=', identity.PublicKey);
    }

    [SkippableFact]
    public void Private_seed_is_never_stored_in_clear_when_the_platform_protects_it()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "LocalSecretBox only encrypts (DPAPI) on Windows; elsewhere it is a 0600 file.");
        using var store = NewStore();
        store.GetPublicIdentity();

        var text = File.ReadAllText(IdentityFile);
        using var document = JsonDocument.Parse(text);
        var protectedBytes = Convert.FromBase64String(document.RootElement.GetProperty("private_key_protected").GetString()!);
        var seed = LocalSecretBox.Unprotect(protectedBytes);

        Assert.Equal(32, seed.Length);
        Assert.NotEqual(seed, protectedBytes);
        Assert.DoesNotContain(Convert.ToBase64String(seed), text, StringComparison.Ordinal);
        Assert.DoesNotContain(Base64Url.EncodeToString(seed), text, StringComparison.Ordinal);
        Assert.DoesNotContain(Convert.ToHexStringLower(seed), text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Sign_and_verify_roundtrip_and_every_tamper_is_rejected()
    {
        using var store = NewStore();
        var publicKey = Base64Url.DecodeFromChars(store.GetPublicIdentity().PublicKey);
        var data = Encoding.UTF8.GetBytes("ryzhuk.peer.envelope body");
        var signature = store.Sign(data);

        Assert.Equal(64, signature.Length);
        Assert.True(PeerIdentityStore.Verify(publicKey, data, signature));

        var tamperedData = (byte[])data.Clone();
        tamperedData[0] ^= 1;
        Assert.False(PeerIdentityStore.Verify(publicKey, tamperedData, signature));

        var tamperedSignature = (byte[])signature.Clone();
        tamperedSignature[10] ^= 1;
        Assert.False(PeerIdentityStore.Verify(publicKey, data, tamperedSignature));

        using var other = new PeerIdentityStore(new AssistantDataPaths(_dataRoot + "-other"));
        try
        {
            var otherKey = Base64Url.DecodeFromChars(other.GetPublicIdentity().PublicKey);
            Assert.NotEqual(publicKey, otherKey);
            Assert.False(PeerIdentityStore.Verify(otherKey, data, signature));
        }
        finally
        {
            TestDirectories.DeleteRecursive(_dataRoot + "-other");
        }

        Assert.False(PeerIdentityStore.Verify(publicKey[..31], data, signature));
        Assert.False(PeerIdentityStore.Verify(publicKey, data, signature[..63]));
        Assert.False(PeerIdentityStore.Verify([], data, []));
    }

    [Fact]
    public void Rfc8032_vector_proves_the_key_derivation_and_the_signature()
    {
        var seed = Convert.FromHexString(Rfc8032SeedHex);
        var publicKey = Convert.FromHexString(Rfc8032PublicHex);
        WriteIdentityFile(IdentityFile, seed, publicKey);

        using var store = NewStore();
        var identity = store.GetPublicIdentity();

        Assert.Equal(Base64Url.EncodeToString(publicKey), identity.PublicKey);
        Assert.Equal(Rfc8032SignatureHex, Convert.ToHexStringLower(store.Sign([])));
        Assert.True(PeerIdentityStore.Verify(publicKey, [], Convert.FromHexString(Rfc8032SignatureHex)));
        Assert.Equal(new DateTimeOffset(2026, 10, 15, 8, 0, 0, TimeSpan.Zero), identity.CreatedAt);
    }

    [Fact]
    public void Fingerprint_is_sha256_prefix_plus_lowercase_hex_sha256_of_the_raw_public_key()
    {
        // SHA-256 of 32 zero bytes (independent test vector).
        Assert.Equal(
            "sha256:66687aadf862bd776c8fc18b8e9f8e20089714856ee233b3902a591d0d5f2925",
            PeerIdentityStore.ComputeFingerprint(new byte[32]));

        using var store = NewStore();
        var identity = store.GetPublicIdentity();
        var expected = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Base64Url.DecodeFromChars(identity.PublicKey)));
        Assert.Equal(expected, identity.KeyFingerprint);
    }

    public static TheoryData<string> CorruptFiles() => new()
    {
        "empty",
        "garbage",
        "json_array",
        "wrong_schema",
        "wrong_key_type",
        "missing_private",
        "private_not_base64",
        "private_wrong_content",
        "public_not_derived_from_private",
        "public_wrong_length",
        "bad_created_at",
    };

    [Theory]
    [MemberData(nameof(CorruptFiles))]
    public void A_file_that_cannot_be_fully_validated_is_unavailable_and_never_overwritten(string scenario)
    {
        // Start from a valid file, then break exactly one thing.
        using (var seedStore = NewStore())
        {
            _ = seedStore.GetPublicIdentity();
        }

        var valid = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(IdentityFile))!;
        var otherPublic = Base64Url.EncodeToString(Convert.FromHexString(Rfc8032PublicHex));
        string content = scenario switch
        {
            "empty" => "",
            "garbage" => "not json \u0000\u0001",
            "json_array" => "[1,2,3]",
            "wrong_schema" => Mutate(valid, "schema_version", "2.0"),
            "wrong_key_type" => Mutate(valid, "key_type", "rsa"),
            "missing_private" => Remove(valid, "private_key_protected"),
            "private_not_base64" => Mutate(valid, "private_key_protected", "***not base64***"),
            // 48 random bytes: DPAPI cannot decrypt them on Windows, and they are not a 32-byte seed elsewhere.
            "private_wrong_content" => Mutate(valid, "private_key_protected", Convert.ToBase64String(RandomNumberGenerator.GetBytes(48))),
            "public_not_derived_from_private" => Mutate(valid, "public_key", otherPublic),
            "public_wrong_length" => Mutate(valid, "public_key", Base64Url.EncodeToString(new byte[31])),
            "bad_created_at" => Mutate(valid, "created_at", "yesterday-ish"),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
        };
        File.WriteAllText(IdentityFile, content);
        var before = File.ReadAllBytes(IdentityFile);

        using var store = NewStore();
        var thrown = Assert.Throws<PeerIdentityUnavailableException>(() => store.GetPublicIdentity());
        Assert.Throws<PeerIdentityUnavailableException>(() => store.Sign("x"u8));

        Assert.Equal("peer_identity_unavailable", thrown.Message);
        Assert.DoesNotContain(_dataRoot, thrown.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Null(thrown.InnerException);
        Assert.Equal(before, File.ReadAllBytes(IdentityFile));
        Assert.Single(Directory.GetFiles(_dataRoot, "peer_identity*"));
    }

    private static string Mutate(Dictionary<string, string> document, string key, string value)
    {
        var copy = new Dictionary<string, string>(document) { [key] = value };
        return JsonSerializer.Serialize(copy);
    }

    private static string Remove(Dictionary<string, string> document, string key)
    {
        var copy = new Dictionary<string, string>(document);
        copy.Remove(key);
        return JsonSerializer.Serialize(copy);
    }

    [SkippableFact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void Unix_published_identity_file_is_owner_only_and_leaves_no_temporary()
    {
        Skip.If(OperatingSystem.IsWindows(), "Unix file modes");
        using var store = NewStore();
        store.GetPublicIdentity();

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(IdentityFile));
        Assert.Single(Directory.GetFiles(_dataRoot, "peer_identity*"));
    }

    [SkippableFact]
    public void Unix_stale_temporary_is_removed_at_startup_but_a_fresh_one_and_other_names_are_kept()
    {
        Skip.If(OperatingSystem.IsWindows(), "Unix file modes");
        Directory.CreateDirectory(_dataRoot);
        var stale = IdentityFile + "." + new string('a', 32) + ".tmp";
        var fresh = IdentityFile + "." + new string('b', 32) + ".tmp";
        var other = IdentityFile + ".backup.tmp";
        foreach (var path in new[] { stale, fresh, other })
        {
            File.WriteAllText(path, "x");
        }

        File.SetLastWriteTimeUtc(stale, DateTime.UtcNow.AddHours(-2));
        File.SetLastWriteTimeUtc(other, DateTime.UtcNow.AddHours(-2));

        using var store = NewStore();
        store.GetPublicIdentity();

        Assert.False(File.Exists(stale));
        Assert.True(File.Exists(fresh));
        Assert.True(File.Exists(other));
    }

    [Fact]
    public async Task Concurrent_first_creation_yields_a_single_identity()
    {
        const int Workers = 16;
        using var gate = new Barrier(Workers);
        // Dedicated threads: the barrier needs all 16 workers running at once, which a starved thread pool (parallel gate) does not guarantee.
        var tasks = Enumerable.Range(0, Workers).Select(_ => Task.Factory.StartNew(() =>
        {
            using var store = NewStore();
            gate.SignalAndWait();
            var identity = store.GetPublicIdentity();
            var signature = store.Sign("race"u8);
            return (identity, signature);
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();

        var results = await Task.WhenAll(tasks);

        Assert.Single(results.Select(r => r.identity.KeyFingerprint).Distinct());
        var publicKey = Base64Url.DecodeFromChars(results[0].identity.PublicKey);
        Assert.All(results, r => Assert.True(PeerIdentityStore.Verify(publicKey, "race"u8, r.signature)));
        Assert.Single(Directory.GetFiles(_dataRoot, "peer_identity*"));
        using var reloaded = NewStore();
        Assert.Equal(results[0].identity, reloaded.GetPublicIdentity());
    }

    private string CreateIdentityFile()
    {
        using (var seedStore = NewStore())
        {
            _ = seedStore.GetPublicIdentity();
        }

        return IdentityFile;
    }

    [SkippableFact]
    public void A_file_held_without_sharing_for_a_short_time_is_read_once_released()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "sharing violations are a Windows condition");
        var path = CreateIdentityFile();
        PeerPublicIdentity expected;
        using (var reference = NewStore())
        {
            expected = reference.GetPublicIdentity();
        }

        using var holding = new ManualResetEventSlim();
        var holder = Task.Run(() =>
        {
            using var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            holding.Set();
            Thread.Sleep(150);
        });
        holding.Wait();

        using var store = NewStore();
        Assert.Equal(expected, store.GetPublicIdentity());
        holder.Wait();
    }

    [SkippableFact]
    public void A_file_held_without_sharing_until_the_k_th_retry_is_read_with_exactly_that_many_waits()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "sharing violations are a Windows condition");
        var path = CreateIdentityFile();
        var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        var waits = new List<TimeSpan>();
        void Delay(TimeSpan delay)
        {
            waits.Add(delay);
            if (waits.Count == 3)
            {
                held.Dispose();
            }
        }

        try
        {
            using var store = new PeerIdentityStore(Paths, timeProvider: null, algorithmFactory: null, readDelay: Delay);
            _ = store.GetPublicIdentity();
        }
        finally
        {
            held.Dispose();
        }

        Assert.Equal(3, waits.Count);
        Assert.Equal(waits.OrderBy(w => w), waits);
    }

    [SkippableFact]
    public void A_file_held_longer_than_the_retry_budget_is_unavailable_without_leaking_the_path()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "sharing violations are a Windows condition");
        var path = CreateIdentityFile();
        using var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        var waits = new List<TimeSpan>();
        using var store = new PeerIdentityStore(Paths, timeProvider: null, algorithmFactory: null, readDelay: waits.Add);

        var thrown = Assert.Throws<PeerIdentityUnavailableException>(() => store.GetPublicIdentity());

        Assert.Equal(5, waits.Count); // 6 attempts, bounded
        Assert.True(waits.Sum(w => w.TotalMilliseconds) <= 500);
        Assert.Equal("peer_identity_unavailable", thrown.Message);
        Assert.DoesNotContain(_dataRoot, thrown.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Null(thrown.InnerException);
    }

    [Fact]
    public void A_corrupt_file_fails_immediately_without_any_retry_wait()
    {
        var path = CreateIdentityFile();
        File.WriteAllText(path, "not json");
        var waits = new List<TimeSpan>();
        using var store = new PeerIdentityStore(Paths, timeProvider: null, algorithmFactory: null, readDelay: waits.Add);

        Assert.Throws<PeerIdentityUnavailableException>(() => store.GetPublicIdentity());

        Assert.Empty(waits);
        Assert.Equal("not json", File.ReadAllText(path));
    }

    [Fact]
    public void An_oversized_file_is_unavailable_untouched_and_without_retry_wait()
    {
        var path = CreateIdentityFile();
        File.WriteAllBytes(path, new byte[64 * 1024 + 1]);
        var waits = new List<TimeSpan>();
        using var store = new PeerIdentityStore(Paths, timeProvider: null, algorithmFactory: null, readDelay: waits.Add);

        var thrown = Assert.Throws<PeerIdentityUnavailableException>(() => store.GetPublicIdentity());

        Assert.Empty(waits);
        Assert.Equal("peer_identity_unavailable", thrown.Message);
        Assert.Equal(64 * 1024 + 1, new FileInfo(path).Length);
        Assert.Single(Directory.GetFiles(_dataRoot, "peer_identity*"));
    }

    [Fact]
    public void Uncreatable_location_is_unavailable_without_leaking_the_path()
    {
        // A directory squats on the identity file name: the file can be neither read nor created.
        Directory.CreateDirectory(IdentityFile);
        using var store = NewStore();

        var thrown = Assert.Throws<PeerIdentityUnavailableException>(() => store.GetPublicIdentity());

        Assert.DoesNotContain(_dataRoot, thrown.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.GetFiles(_dataRoot, "peer_identity*.tmp"));
    }

    public static TheoryData<string> NativeFailures() => new()
    {
        nameof(DllNotFoundException),
        nameof(TypeInitializationException),
        nameof(BadImageFormatException),
        nameof(EntryPointNotFoundException),
        nameof(InvalidOperationException),
    };

    [Theory]
    [MemberData(nameof(NativeFailures))]
    public void A_native_library_failure_is_unavailable_and_creates_no_file(string failure)
    {
        SignatureAlgorithm Broken() => throw (failure switch
        {
            nameof(DllNotFoundException) => new DllNotFoundException("libsodium"),
            nameof(TypeInitializationException) => new TypeInitializationException("NSec", null),
            nameof(BadImageFormatException) => new BadImageFormatException("libsodium"),
            nameof(EntryPointNotFoundException) => new EntryPointNotFoundException("crypto_sign"),
            _ => (Exception)new InvalidOperationException("init"),
        });
        using var store = new PeerIdentityStore(Paths, timeProvider: null, algorithmFactory: Broken);

        var thrown = Assert.Throws<PeerIdentityUnavailableException>(() => store.GetPublicIdentity());
        Assert.Throws<PeerIdentityUnavailableException>(() => store.Sign("x"u8));

        Assert.Equal("peer_identity_unavailable", thrown.Message);
        Assert.Null(thrown.InnerException);
        Assert.Empty(Directory.GetFiles(_dataRoot, "peer_identity*"));
    }
}
