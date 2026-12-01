using System.Globalization;
using System.Text;
using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// TASK-005 step 4: the persistent event log behind GET /events/history. Everything runs on a temp directory with a
/// fake clock; nothing touches the real data dir.
/// </summary>
public sealed class EventLogStoreTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 10, 14, 12, 0, 0, TimeSpan.Zero);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rz-event-log-" + Guid.NewGuid().ToString("n"));
    private readonly SecretRedactor _redactor = SecretRedactor.FromFile(Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json"));
    private readonly FakeClock _clock = new(Now);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void Publish_writes_one_line_per_event_and_history_survives_a_restart()
    {
        var bus = NewBus(out _);
        var published = Enumerable.Range(0, 5)
            .Select(i => Make($"id-{i}", "rz.test.one", At(i), data: new { n = i }))
            .ToList();
        foreach (var e in published) bus.Publish(e);

        Assert.Equal(5, ReadAllLines().Length);

        // "Restart": new store and new (empty) bus over the same directory.
        var restarted = NewBus(out _);
        var history = restarted.Query(new EventQuery());

        Assert.Equal(published.Select(e => e.Id), history.Select(e => e.Id));
        Assert.Empty(restarted.GetRecent());
    }

    [Fact]
    public void Memory_and_disk_overlap_is_deduplicated_by_event_id()
    {
        var bus = NewBus(out _);
        foreach (var i in Enumerable.Range(0, 3)) bus.Publish(Make($"id-{i}", "rz.test.one", At(i)));

        Assert.Equal(["id-0", "id-1", "id-2"], bus.Query(new EventQuery { Limit = 10 }).Select(e => e.Id));
    }

    [Fact]
    public void Disk_is_consulted_when_memory_has_fewer_matches_than_the_limit()
    {
        var first = NewBus(out _);
        first.Publish(Make("old-1", "rz.test.one", At(1)));
        first.Publish(Make("old-2", "rz.test.one", At(2)));

        var second = NewBus(out _);
        second.Publish(Make("new-1", "rz.test.one", At(3)));

        Assert.Equal(["old-1", "old-2", "new-1"], second.Query(new EventQuery { Limit = 10 }).Select(e => e.Id));
        // Memory alone satisfies a limit of 1: still the newest event.
        Assert.Equal(["new-1"], second.Query(new EventQuery { Limit = 1 }).Select(e => e.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Filters_apply_to_memory_and_to_disk(bool fromDisk)
    {
        var writer = NewBus(out _);
        writer.Publish(Make("a", "rz.assistant.status_changed", At(0), corr: "c1", actor: "owner"));
        writer.Publish(Make("b", "rz.assistant.approval_created", At(10), corr: "c2", actor: "system"));
        writer.Publish(Make("c", "rz.mission.finished", At(20), corr: "c1", actor: "system"));
        writer.Publish(Make("d", "rz.mission.finished", At(30), corr: "c3", actor: "owner"));
        var bus = fromDisk ? NewBus(out _) : writer;

        string[] Ids(EventQuery q) => bus.Query(q).Select(e => e.Id).ToArray();

        Assert.Equal(["c", "d"], Ids(new EventQuery { Type = "rz.mission.finished" }));
        Assert.Equal(["a", "b"], Ids(new EventQuery { Type = "rz.assistant.*" }));
        Assert.Empty(Ids(new EventQuery { Type = "rz.assistant" }));
        Assert.Equal(["b", "c"], Ids(new EventQuery { Since = Now.AddSeconds(10), Until = Now.AddSeconds(20) }));
        Assert.Equal(["c", "d"], Ids(new EventQuery { Since = Now.AddSeconds(15) }));
        Assert.Equal(["a", "b"], Ids(new EventQuery { Until = Now.AddSeconds(10) }));
        Assert.Equal(["a", "c"], Ids(new EventQuery { CorrelationId = "c1" }));
        Assert.Equal(["b", "c"], Ids(new EventQuery { ActorId = "system" }));
        Assert.Equal(["c"], Ids(new EventQuery { ActorId = "system", CorrelationId = "c1" }));
        Assert.Equal(["c", "d"], Ids(new EventQuery { Limit = 2 }));
        Assert.Equal(["d"], Ids(new EventQuery { Limit = 1, Type = "rz.mission.*" }));
    }

    [Fact]
    public void Results_are_ordered_by_event_time_not_by_arrival()
    {
        var bus = NewBus(out _);
        bus.Publish(Make("late", "rz.test.one", At(30)));
        bus.Publish(Make("early", "rz.test.one", At(10)));

        Assert.Equal(["early", "late"], bus.Query(new EventQuery()).Select(e => e.Id));
        Assert.Equal(["early", "late"], NewBus(out _).Query(new EventQuery()).Select(e => e.Id));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("1001")]
    [InlineData("abc")]
    [InlineData("1.5")]
    [InlineData("99999999999")]
    public void Invalid_limit_is_rejected(string limit)
    {
        Assert.False(EventQuery.TryParse(limit, null, null, null, null, null, out var query, out var error));
        Assert.Null(query);
        Assert.Contains("limit", error);
    }

    [Theory]
    [InlineData("rz.*.x")]
    [InlineData("rz.a b")]
    [InlineData("rz.a;drop")]
    [InlineData("**")]
    public void Invalid_type_is_rejected(string type)
    {
        Assert.False(EventQuery.TryParse(null, type, null, null, null, null, out _, out var error));
        Assert.Contains("type", error);
    }

    [Theory]
    [InlineData("yesterday")]
    [InlineData("March 5 2026")]
    [InlineData("2026-13-40T00:00:00Z")]
    [InlineData("2026-10-14T99:00:00Z")]
    [InlineData("12345")]
    public void Invalid_time_bound_is_rejected(string value)
    {
        Assert.False(EventQuery.TryParse(null, null, value, null, null, null, out _, out var sinceError));
        Assert.Contains("since", sinceError);
        Assert.False(EventQuery.TryParse(null, null, null, value, null, null, out _, out var untilError));
        Assert.Contains("until", untilError);
    }

    [Fact]
    public void Since_after_until_is_rejected()
    {
        Assert.False(EventQuery.TryParse(null, null, "2026-10-14T10:00:00Z", "2026-10-14T09:00:00Z", null, null, out _, out var error));
        Assert.Contains("since", error);
    }

    [Fact]
    public void Oversized_or_control_character_ids_are_rejected()
    {
        Assert.False(EventQuery.TryParse(null, null, null, null, new string('x', 201), null, out _, out var corrError));
        Assert.Contains("correlation_id", corrError);
        Assert.False(EventQuery.TryParse(null, null, null, null, null, "a\nb", out _, out var actorError));
        Assert.Contains("actor_id", actorError);
    }

    [Fact]
    public void Valid_filters_are_parsed_and_defaults_apply()
    {
        Assert.True(EventQuery.TryParse(null, null, null, null, null, null, out var defaults, out _));
        Assert.Equal(100, defaults.Limit);

        Assert.True(EventQuery.TryParse("1000", "rz.a.*", "2026-10-14T09:30:00Z", "2026-10-15", "corr", "owner", out var q, out _));
        Assert.Equal(1000, q.Limit);
        Assert.Equal("rz.a.*", q.Type);
        Assert.Equal(new DateTimeOffset(2026, 10, 14, 9, 30, 0, TimeSpan.Zero), q.Since);
        Assert.Equal(new DateTimeOffset(2026, 10, 15, 0, 0, 0, TimeSpan.Zero), q.Until);
        Assert.Equal("corr", q.CorrelationId);
        Assert.Equal("owner", q.ActorId);
    }

    [Fact]
    public void Retention_deletes_files_older_than_thirty_days_at_startup()
    {
        var today = DateOnly.FromDateTime(Now.UtcDateTime);
        WriteDayFile(today.AddDays(-31), 10);
        WriteDayFile(today.AddDays(-30), 10);
        WriteDayFile(today.AddDays(-1), 10);
        File.WriteAllText(Path.Combine(_dir, "events-notadate.jsonl"), "keep");
        File.WriteAllText(Path.Combine(_dir, "other.txt"), "keep");

        _ = new EventLogStore(_dir, _redactor, clock: _clock);

        Assert.False(File.Exists(DayPath(today.AddDays(-31))));
        Assert.True(File.Exists(DayPath(today.AddDays(-30))));
        Assert.True(File.Exists(DayPath(today.AddDays(-1))));
        Assert.True(File.Exists(Path.Combine(_dir, "events-notadate.jsonl")));
        Assert.True(File.Exists(Path.Combine(_dir, "other.txt")));
    }

    [Fact]
    public void Retention_runs_again_at_day_rollover()
    {
        var today = DateOnly.FromDateTime(Now.UtcDateTime);
        WriteDayFile(today.AddDays(-30), 10);
        var store = new EventLogStore(_dir, _redactor, clock: _clock);
        Assert.True(File.Exists(DayPath(today.AddDays(-30))));

        _clock.Set(Now.AddDays(1));
        store.Append(Make("next-day", "rz.test.one", At(0)));

        Assert.False(File.Exists(DayPath(today.AddDays(-30))));
        Assert.True(File.Exists(DayPath(today.AddDays(1))));
    }

    [Fact]
    public void Size_cap_deletes_oldest_files_first_and_keeps_the_current_day()
    {
        var today = DateOnly.FromDateTime(Now.UtcDateTime);
        WriteDayFile(today.AddDays(-3), 100);
        WriteDayFile(today.AddDays(-2), 100);
        WriteDayFile(today.AddDays(-1), 100);
        WriteDayFile(today, 100);

        _ = new EventLogStore(_dir, _redactor, new EventLogOptions { MaxTotalBytes = 250 }, _clock);

        Assert.False(File.Exists(DayPath(today.AddDays(-3))));
        Assert.False(File.Exists(DayPath(today.AddDays(-2))));
        Assert.True(File.Exists(DayPath(today.AddDays(-1))));
        Assert.True(File.Exists(DayPath(today)));
    }

    [Fact]
    public void Size_cap_is_enforced_while_appending()
    {
        var today = DateOnly.FromDateTime(Now.UtcDateTime);
        WriteDayFile(today.AddDays(-1), 400);
        var store = new EventLogStore(_dir, _redactor, new EventLogOptions { MaxTotalBytes = 1000 }, _clock);

        for (var i = 0; i < 20; i++) store.Append(Make($"id-{i}", "rz.test.one", At(i)));

        var total = Directory.GetFiles(_dir).Sum(f => new FileInfo(f).Length);
        Assert.True(total <= 1000, $"total {total} exceeds the cap");
        Assert.False(File.Exists(DayPath(today.AddDays(-1))), "the older day file must go before the current one stops growing");
        Assert.True(File.Exists(DayPath(today)));
    }

    [Fact]
    public void Io_failure_does_not_break_publish_and_sets_the_degraded_flag()
    {
        // The events "directory" is a regular file: every write fails with an IOException.
        File.WriteAllText(_dir, "not a directory");
        try
        {
            var store = new EventLogStore(_dir, _redactor, clock: _clock);
            var bus = new AssistantEventBus(store);
            using var subscription = bus.Subscribe(out var reader);

            bus.Publish(Make("id-1", "rz.test.one", At(0)));

            Assert.True(store.IsDegraded);
            Assert.Equal(1, store.DroppedCount);
            Assert.NotNull(store.LastError);
            Assert.Single(bus.GetRecent());
            Assert.True(reader.TryRead(out var delivered));
            Assert.Equal("id-1", delivered.Id);
            Assert.Equal(["id-1"], bus.Query(new EventQuery()).Select(e => e.Id));
        }
        finally
        {
            File.Delete(_dir);
        }
    }

    [Fact]
    public void Degraded_flag_clears_after_a_successful_write()
    {
        File.WriteAllText(_dir, "not a directory");
        var store = new EventLogStore(_dir, _redactor, clock: _clock);
        store.Append(Make("id-1", "rz.test.one", At(0)));
        Assert.True(store.IsDegraded);

        File.Delete(_dir);
        store.Append(Make("id-2", "rz.test.one", At(1)));

        Assert.False(store.IsDegraded);
        Assert.Single(ReadAllLines());
    }

    [Fact]
    public void Oversized_payload_is_truncated_and_the_line_stays_valid_json()
    {
        var bus = NewBus(out _);
        var huge = new string('x', 100_000) + "è😀";
        bus.Publish(Make("big", "rz.test.one", At(0), data: new { text = huge }));
        bus.Publish(Make("small", "rz.test.one", At(1)));

        var lines = ReadAllLines();
        Assert.Equal(2, lines.Length);
        Assert.All(lines, l => Assert.True(Encoding.UTF8.GetByteCount(l) <= 16 * 1024));
        using var doc = JsonDocument.Parse(lines[0]);
        var data = doc.RootElement.GetProperty("data");
        Assert.True(data.GetProperty("truncated").GetBoolean());
        Assert.True(data.GetProperty("original_bytes").GetInt32() > 100_000);
        Assert.StartsWith("{\"text\":\"xxx", data.GetProperty("preview").GetString());
        Assert.Equal("big", doc.RootElement.GetProperty("id").GetString());

        // The truncated event is readable back through the query path.
        Assert.Equal(["big", "small"], NewBus(out _).Query(new EventQuery()).Select(e => e.Id));
    }

    [Fact]
    public void A_payload_just_under_the_limit_is_stored_untouched()
    {
        var bus = NewBus(out _);
        bus.Publish(Make("fits", "rz.test.one", At(0), data: new { text = new string('y', 15_000) }));

        using var doc = JsonDocument.Parse(ReadAllLines().Single());
        Assert.False(doc.RootElement.GetProperty("data").TryGetProperty("truncated", out _));
    }

    [Fact]
    public void Secret_like_strings_are_redacted_and_no_credential_headers_enter_the_log()
    {
        const string fakeKey = "sk-FAKEFAKEFAKEFAKEFAKEFAKEFAKE0123456789";
        const string fakeJwt = "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJ4In0.c2lnbmF0dXJl";
        var bus = NewBus(out _);
        bus.Publish(Make(
            "secret",
            "rz.test.one",
            At(0),
            data: new
            {
                note = $"Authorization: Bearer {fakeKey}",
                bundle = fakeJwt,
                password = "hunter2hunter2hunter2",
                comment = "retry with token='plusvalue+abc/def12345' later",
                api_key = "plus+slash/value1234567",
                auth = new { access_token = "nestedaccesstoken123456" },
                headers = new[] { new { clientSecret = "arraysecretvalue12345" } },
                payload = "{\"password\":\"innerpassword1234567\"}",
                harmless = "plain text",
            },
            subject: $"subject {fakeKey}"));

        var text = File.ReadAllText(Directory.GetFiles(_dir).Single());
        Assert.DoesNotContain(fakeKey, text);
        Assert.DoesNotContain(fakeJwt, text);
        Assert.Contains("[REDACTED:openai-secret-key]", text);
        Assert.Contains("[REDACTED:jwt]", text);
        Assert.Contains("\"harmless\":\"plain text\"", text);

        // Values behind credential-like property names (whole value, any depth, also inside a serialized JSON string)
        // and token assignments containing '+' or quotes: neither the raw nor the JSON-escaped form may be on disk.
        foreach (var secret in new[]
                 {
                     "hunter2hunter2hunter2", "plusvalue", "abc/def12345", "plus+slash", "plus\u002Bslash", "value1234567",
                     "nestedaccesstoken123456", "arraysecretvalue12345", "innerpassword1234567",
                 })
        {
            Assert.DoesNotContain(secret, text);
        }

        // Only envelope fields are written: no request headers or other raw fields are ever added to a line.
        string[] envelopeFields =
        [
            "specversion", "id", "source", "type", "time", "subject", "datacontenttype", "dataschema", "data",
            "correlationid", "causationid", "rzactortype", "rzactorid", "rzvisibility", "rzrisk", "rzproject", "rzdivision", "rzschemaversion",
        ];
        using var line = JsonDocument.Parse(text.TrimEnd());
        Assert.All(line.RootElement.EnumerateObject(), p => Assert.Contains(p.Name, envelopeFields));

        // The persisted copy is what history returns after a restart.
        var restored = Assert.Single(NewBus(out _).Query(new EventQuery()));
        Assert.DoesNotContain(fakeKey, JsonSerializer.Serialize(restored, RyzhukJson.Options));
    }

    [Fact]
    public void An_event_whose_redaction_cannot_complete_is_dropped_not_stored()
    {
        // A catastrophic-backtracking pattern times out (1 s) on the subject: the result cannot be trusted, so nothing is written.
        var slow = SecretRedactor.FromJson("""{"patterns":[{"name":"slow","regex":"^(a+)+$"}]}""");
        var store = new EventLogStore(_dir, slow, clock: _clock);

        store.Append(Make("slow", "rz.test.one", At(0), subject: new string('a', 45) + "!"));
        store.Append(Make("fine", "rz.test.one", At(1)));

        Assert.Equal(1, store.DroppedCount);
        Assert.False(store.IsDegraded);
        var line = Assert.Single(ReadAllLines());
        Assert.Contains("\"id\":\"fine\"", line);
    }

    [Fact]
    public void A_property_name_that_matches_a_secret_pattern_is_replaced_and_distinct_keys_stay_distinct()
    {
        var keyOne = "sk-" + new string('k', 24);
        var keyTwo = "gh" + "p_" + new string('m', 34);
        var bus = NewBus(out _);
        bus.Publish(Make(
            "keys",
            "rz.test.one",
            At(0),
            data: new Dictionary<string, object?>
            {
                [keyOne] = "first value",
                ["harmless"] = "plain text",
                [keyTwo] = "second value",
                ["[REDACTED_KEY_1]"] = "pre-existing look-alike",
            }));

        var text = File.ReadAllText(Directory.GetFiles(_dir).Single());
        Assert.DoesNotContain(keyOne, text);
        Assert.DoesNotContain(keyTwo, text);

        using var doc = JsonDocument.Parse(text.TrimEnd());
        var data = doc.RootElement.GetProperty("data");
        // Order is preserved; generated names skip the one already taken by a real property; secret-named values are redacted too.
        Assert.Equal(["[REDACTED_KEY_2]", "harmless", "[REDACTED_KEY_3]", "[REDACTED_KEY_1]"], data.EnumerateObject().Select(static p => p.Name));
        Assert.Equal("[REDACTED]", data.GetProperty("[REDACTED_KEY_2]").GetString());
        Assert.Equal("[REDACTED]", data.GetProperty("[REDACTED_KEY_3]").GetString());
        Assert.Equal("plain text", data.GetProperty("harmless").GetString());
        Assert.Equal("pre-existing look-alike", data.GetProperty("[REDACTED_KEY_1]").GetString());
    }

    [Fact]
    public void Secret_property_names_are_replaced_at_every_depth_including_serialized_json_strings()
    {
        var secretKey = "sk-" + new string('n', 24);
        var bus = NewBus(out _);
        bus.Publish(Make(
            "deep",
            "rz.test.one",
            At(0),
            data: new
            {
                list = new object[] { new Dictionary<string, object?> { [secretKey] = "in array" } },
                nested = new { inner = new Dictionary<string, object?> { [secretKey] = "in object" } },
                payload = JsonSerializer.Serialize(new Dictionary<string, object?> { [secretKey] = "in string", ["ok"] = "fine" }),
            }));

        var text = File.ReadAllText(Directory.GetFiles(_dir).Single());

        Assert.DoesNotContain(secretKey, text);
        Assert.DoesNotContain("in array", text);
        Assert.DoesNotContain("in object", text);
        Assert.DoesNotContain("in string", text);
        Assert.Contains("\"ok\":\"fine\"", text.Replace("\\u0022", "\"").Replace("\\\"", "\""));
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(text, @"\[REDACTED_KEY_1\]").Count);
    }

    [Fact]
    public void A_property_name_whose_redaction_times_out_drops_the_event()
    {
        var slow = SecretRedactor.FromJson("""{"patterns":[{"name":"slow","regex":"^(a+)+$"}]}""");
        var store = new EventLogStore(_dir, slow, clock: _clock);

        store.Append(Make("slow-key", "rz.test.one", At(0), data: new Dictionary<string, object?> { [new string('a', 45) + "!"] = "value" }));
        store.Append(Make("fine", "rz.test.one", At(1)));

        Assert.Equal(1, store.DroppedCount);
        Assert.Contains("\"id\":\"fine\"", Assert.Single(ReadAllLines()));
    }

    [Fact]
    public void Token_counters_survive_while_credential_names_are_redacted()
    {
        var bus = NewBus(out _);
        bus.Publish(Make(
            "usage",
            "rz.test.one",
            At(0),
            data: new
            {
                max_tokens = "4096",
                usage = new { input_tokens = "12", output_tokens = "34", total_tokens = "46" },
                tokenizer = "cl100k",
                access_token = "short",
                cookie = "short",
                private_key = "short",
            }));

        using var doc = JsonDocument.Parse(ReadAllLines().Single());
        var data = doc.RootElement.GetProperty("data");
        Assert.Equal("4096", data.GetProperty("max_tokens").GetString());
        Assert.Equal("46", data.GetProperty("usage").GetProperty("total_tokens").GetString());
        Assert.Equal("cl100k", data.GetProperty("tokenizer").GetString());
        Assert.Equal("[REDACTED]", data.GetProperty("access_token").GetString());
        Assert.Equal("[REDACTED]", data.GetProperty("cookie").GetString());
        Assert.Equal("[REDACTED]", data.GetProperty("private_key").GetString());
    }

    [Fact]
    public void Oversized_lines_in_a_day_file_are_skipped_without_losing_the_following_lines()
    {
        var store = new EventLogStore(_dir, _redactor, clock: _clock);
        store.Append(Make("before", "rz.test.one", At(0)));
        var path = Directory.GetFiles(_dir).Single();
        File.AppendAllText(path, new string('z', 200_000) + "\n");
        store.Append(Make("after", "rz.test.one", At(1)));

        Assert.Equal(["before", "after"], store.Query(new EventQuery()).Select(e => e.Id));
    }

    [Fact]
    public void Reaching_the_day_cap_latches_so_later_events_do_not_rerun_retention()
    {
        var today = DateOnly.FromDateTime(Now.UtcDateTime);
        var store = new EventLogStore(_dir, _redactor, new EventLogOptions { MaxTotalBytes = 700 }, _clock);
        for (var i = 0; i < 6; i++) store.Append(Make($"id-{i}", "rz.test.one", At(i)));
        Assert.True(store.DroppedCount > 0);
        var before = store.DroppedCount;

        // An older file appearing now would be deleted by a retention run; the latch must skip that run for the rest of the day.
        WriteDayFile(today.AddDays(-5), 10);
        store.Append(Make("late", "rz.test.one", At(10)));

        Assert.Equal(before + 1, store.DroppedCount);
        Assert.True(File.Exists(DayPath(today.AddDays(-5))));

        // The next UTC day clears the latch and writing resumes.
        _clock.Set(Now.AddDays(1));
        store.Append(Make("next", "rz.test.one", At(0)));
        Assert.True(File.Exists(DayPath(today.AddDays(1))));
    }

    [Fact]
    public void Restricted_events_are_neither_persisted_nor_kept_in_the_in_memory_history()
    {
        var bus = NewBus(out _);
        bus.Publish(Make("hidden", "rz.test.one", At(0), visibility: EventVisibility.Restricted));
        bus.Publish(Make("shown", "rz.test.one", At(1), visibility: EventVisibility.Owner));

        var line = Assert.Single(ReadAllLines());
        Assert.Contains("\"id\":\"shown\"", line);
        Assert.Equal(["shown"], bus.Query(new EventQuery()).Select(e => e.Id));
        Assert.Equal(["shown"], bus.GetRecent().Select(e => e.Id));
    }

    [Fact]
    public void Query_reads_at_most_thirty_one_day_files_and_stops_at_the_limit()
    {
        var store = new EventLogStore(_dir, _redactor, clock: _clock);
        var today = DateOnly.FromDateTime(Now.UtcDateTime);
        Directory.CreateDirectory(_dir);
        for (var d = 0; d < 40; d++)
        {
            var day = today.AddDays(-d);
            var time = new DateTimeOffset(day.Year, day.Month, day.Day, 8, 0, 0, TimeSpan.Zero);
            File.WriteAllText(DayPath(day), SerializeLine(Make($"day-{d:D2}", "rz.test.one", time)) + "\n");
        }

        var all = store.Query(new EventQuery { Limit = 1000 });
        Assert.Equal(31, all.Count);
        Assert.Equal("day-30", all[0].Id);
        Assert.Equal("day-00", all[^1].Id);

        Assert.Equal(["day-01", "day-00"], store.Query(new EventQuery { Limit = 2 }).Select(e => e.Id));
    }

    [Fact]
    public void A_partial_last_line_and_foreign_lines_are_skipped()
    {
        var store = new EventLogStore(_dir, _redactor, clock: _clock);
        store.Append(Make("ok-1", "rz.test.one", At(0)));
        var path = Directory.GetFiles(_dir).Single();
        File.AppendAllText(path, "not json\n{\"id\":\"half\",\"ty");

        Assert.Equal(["ok-1"], store.Query(new EventQuery()).Select(e => e.Id));
    }

    [Fact]
    public void Concurrent_publishers_produce_whole_lines()
    {
        var bus = NewBus(out _);
        Parallel.For(0, 200, i => bus.Publish(Make($"id-{i:D3}", "rz.test.one", At(i), data: new { i })));

        var lines = ReadAllLines();
        Assert.Equal(200, lines.Length);
        Assert.All(lines, l => JsonDocument.Parse(l).Dispose());
        Assert.Equal(200, lines.Select(l => JsonDocument.Parse(l).RootElement.GetProperty("id").GetString()).Distinct().Count());
    }

    private AssistantEventBus NewBus(out EventLogStore store)
    {
        store = new EventLogStore(_dir, _redactor, clock: _clock);
        return new AssistantEventBus(store);
    }

    private static DateTimeOffset At(int seconds) => Now.AddSeconds(seconds);

    private string DayPath(DateOnly day) => Path.Combine(_dir, EventLogStore.FileNameFor(day));

    private void WriteDayFile(DateOnly day, int bytes)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(DayPath(day), new string('a', bytes));
    }

    private string[] ReadAllLines() =>
        Directory.GetFiles(_dir, "events-*.jsonl").OrderBy(f => f, StringComparer.Ordinal)
            .SelectMany(f => File.ReadAllLines(f)).ToArray();

    private static string SerializeLine(EventEnvelope e) => JsonSerializer.Serialize(e, RyzhukJson.Options);

    private static EventEnvelope Make(
        string id,
        string type,
        DateTimeOffset time,
        object? data = null,
        string corr = "corr",
        string actor = "tester",
        EventVisibility visibility = EventVisibility.Owner,
        string subject = "test") => new()
        {
            Id = id,
            Type = type,
            Time = time.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture),
            Subject = subject,
            DataSchema = "rz.event.test/1.0",
            Data = data ?? new { },
            CorrelationId = corr,
            RzActorType = ActorType.System,
            RzActorId = actor,
            RzVisibility = visibility,
            RzRisk = EventRisk.Low,
        };

    private sealed class FakeClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public void Set(DateTimeOffset value) => _now = value;

        public override DateTimeOffset GetUtcNow() => _now;
    }
}
