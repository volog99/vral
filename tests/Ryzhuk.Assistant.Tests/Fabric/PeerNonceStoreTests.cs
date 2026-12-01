using Ryzhuk.Assistant.Core.Fabric;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Fabric;

/// <summary>TASK-019b: persistent, bounded, atomic anti-replay memory.</summary>
public sealed class PeerNonceStoreTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 10, 15, 10, 0, 0, TimeSpan.Zero);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-assistant-peer-nonces-" + Guid.NewGuid().ToString("n"));
    private readonly MutableClock _clock = new(Start);

    public PeerNonceStoreTests() => Directory.CreateDirectory(_root);

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private SqlitePeerNonceStore NewStore(int perSender = 10_000, int global = 100_000)
        => new(new AssistantDataPaths(_root), perSender, global);

    private Task<PeerNonceOutcome> Record(SqlitePeerNonceStore store, string sender, string nonce, DateTimeOffset expiresAt)
        => store.TryRecordAsync(sender, nonce, expiresAt, _clock.GetUtcNow());

    private static string Sender(char c) => "sha256:" + new string(c, 64);

    [Fact]
    public async Task First_use_is_recorded_and_the_second_is_a_replay()
    {
        var store = NewStore();

        Assert.Equal(PeerNonceOutcome.Recorded, await Record(store, Sender('a'), "n1", Start.AddMinutes(1)));
        Assert.Equal(PeerNonceOutcome.Replayed, await Record(store, Sender('a'), "n1", Start.AddMinutes(1)));
        Assert.Equal(PeerNonceOutcome.Recorded, await Record(store, Sender('a'), "n2", Start.AddMinutes(1)));
    }

    [Fact]
    public async Task The_same_nonce_of_another_sender_is_a_different_nonce()
    {
        var store = NewStore();

        Assert.Equal(PeerNonceOutcome.Recorded, await Record(store, Sender('a'), "n1", Start.AddMinutes(1)));
        Assert.Equal(PeerNonceOutcome.Recorded, await Record(store, Sender('b'), "n1", Start.AddMinutes(1)));
    }

    [Fact]
    public async Task Recorded_nonces_survive_a_restart()
    {
        Assert.Equal(PeerNonceOutcome.Recorded, await Record(NewStore(), Sender('a'), "n1", Start.AddMinutes(1)));

        Assert.Equal(PeerNonceOutcome.Replayed, await Record(NewStore(), Sender('a'), "n1", Start.AddMinutes(1)));
    }

    [Fact]
    public async Task Per_sender_cap_refuses_new_nonces_without_evicting_and_other_senders_are_unaffected()
    {
        var store = NewStore(perSender: 3, global: 100);
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(PeerNonceOutcome.Recorded, await Record(store, Sender('a'), "n" + i, Start.AddMinutes(1)));
        }

        Assert.Equal(PeerNonceOutcome.CacheFull, await Record(store, Sender('a'), "n3", Start.AddMinutes(1)));
        Assert.Equal(PeerNonceOutcome.Replayed, await Record(store, Sender('a'), "n0", Start.AddMinutes(1)));
        Assert.Equal(PeerNonceOutcome.Recorded, await Record(store, Sender('b'), "n0", Start.AddMinutes(1)));
    }

    [Fact]
    public async Task Global_cap_refuses_new_nonces_of_any_sender()
    {
        var store = NewStore(perSender: 10, global: 4);
        Assert.Equal(PeerNonceOutcome.Recorded, await Record(store, Sender('a'), "n0", Start.AddMinutes(1)));
        Assert.Equal(PeerNonceOutcome.Recorded, await Record(store, Sender('a'), "n1", Start.AddMinutes(1)));
        Assert.Equal(PeerNonceOutcome.Recorded, await Record(store, Sender('b'), "n0", Start.AddMinutes(1)));
        Assert.Equal(PeerNonceOutcome.Recorded, await Record(store, Sender('b'), "n1", Start.AddMinutes(1)));

        Assert.Equal(PeerNonceOutcome.CacheFull, await Record(store, Sender('c'), "n0", Start.AddMinutes(1)));
        Assert.Equal(PeerNonceOutcome.Replayed, await Record(store, Sender('b'), "n1", Start.AddMinutes(1)));
    }

    [Fact]
    public async Task Rows_are_purged_only_after_expiry_plus_skew_plus_max_lifetime_and_free_room_for_new_nonces()
    {
        var store = NewStore(perSender: 2, global: 2);
        var expiresAt = Start.AddSeconds(10);
        Assert.Equal(PeerNonceOutcome.Recorded, await Record(store, Sender('a'), "n0", expiresAt));
        Assert.Equal(PeerNonceOutcome.Recorded, await Record(store, Sender('a'), "n1", expiresAt));

        // Far past expiry + skew (30 s) but inside the safety margin (+ 5 min): the row must stay.
        _clock.Set(expiresAt + TimeSpan.FromSeconds(30 + 299));
        Assert.Equal(PeerNonceOutcome.Replayed, await Record(store, Sender('a'), "n0", expiresAt));
        Assert.Equal(PeerNonceOutcome.CacheFull, await Record(store, Sender('a'), "n2", expiresAt + TimeSpan.FromMinutes(10)));

        _clock.Set(expiresAt + TimeSpan.FromSeconds(30 + 301));
        Assert.Equal(PeerNonceOutcome.Recorded, await Record(store, Sender('a'), "n2", expiresAt + TimeSpan.FromMinutes(10)));
        // The purged nonce is gone (its envelope is long expired, the verifier refuses it before it reaches the store).
        Assert.Equal(PeerNonceOutcome.Recorded, await Record(store, Sender('a'), "n0", expiresAt + TimeSpan.FromMinutes(10)));
    }

    [Fact]
    public async Task A_nonce_is_still_a_replay_at_the_exact_edge_of_the_freshness_window()
    {
        var store = NewStore();
        var expiresAt = Start.AddSeconds(60);
        Assert.Equal(PeerNonceOutcome.Recorded, await Record(store, Sender('a'), "n0", expiresAt));

        // The verifier considers the envelope fresh until expiresAt + skew; a store that reads a later time must not have dropped the row.
        var edge = expiresAt + Ryzhuk.Assistant.Contracts.PeerEnvelope12Contract.ClockSkew;
        Assert.Equal(PeerNonceOutcome.Replayed, await store.TryRecordAsync(Sender('a'), "n0", expiresAt, edge.AddMilliseconds(-1)));
        Assert.Equal(PeerNonceOutcome.Replayed, await store.TryRecordAsync(Sender('a'), "n0", expiresAt, edge.AddMilliseconds(1)));
    }

    [Fact]
    public async Task Concurrent_callers_with_the_same_nonce_record_it_exactly_once()
    {
        var store = NewStore();

        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(() => Record(store, Sender('a'), "same", Start.AddMinutes(1)))));

        Assert.Equal(1, results.Count(r => r == PeerNonceOutcome.Recorded));
        Assert.Equal(15, results.Count(r => r == PeerNonceOutcome.Replayed));
    }

    [Fact]
    public async Task Concurrent_callers_never_exceed_the_cap()
    {
        var store = NewStore(perSender: 5, global: 100);

        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(i => Task.Run(() => Record(store, Sender('a'), "n" + i, Start.AddMinutes(1)))));

        Assert.Equal(5, results.Count(r => r == PeerNonceOutcome.Recorded));
        Assert.Equal(11, results.Count(r => r == PeerNonceOutcome.CacheFull));
    }

    [Fact]
    public async Task An_unusable_database_fails_closed_as_unavailable()
    {
        var paths = new AssistantDataPaths(_root);
        Directory.CreateDirectory(paths.DatabasePath); // a directory where the database file should be
        var store = new SqlitePeerNonceStore(paths);

        Assert.Equal(PeerNonceOutcome.Unavailable, await Record(store, Sender('a'), "n1", Start.AddMinutes(1)));
    }

    private sealed class MutableClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public void Set(DateTimeOffset now) => _now = now;

        public override DateTimeOffset GetUtcNow() => _now;
    }
}
