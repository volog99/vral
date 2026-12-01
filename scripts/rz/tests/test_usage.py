"""usage (Task 6b): statusLine parsing, bounded numbers-only log, windows, sources, proposal. Deterministic: fixed
clocks, temp dirs, no network, no real data dir."""
import json
import os
import subprocess
import sys
import unittest
from types import SimpleNamespace

import support
import ipc
import usage
from modules import costi
from modules.base import Context

NOW = 1_800_000_000.0
FULL = {"session_id": "s-1", "prompt": "SEGRETO-PROMPT",
        "rate_limits": {"five_hour": {"used_percentage": 42, "resets_at": NOW + 3600},
                        "seven_day": {"used_percentage": 18.5, "resets_at": NOW + 86400}},
        "context_window": {"used_percentage": 31, "context_window_size": 200000,
                           "current_usage": {"input_tokens": 5, "output_tokens": 7, "cache_creation_input_tokens": 9,
                                             "cache_read_input_tokens": 11, "text": "SEGRETO"}}}


def raw(d):
    return json.dumps(d).encode()


def mklog(t, **kw):
    return usage.UsageLog(os.path.join(support.tempdir(t), "usage.jsonl"), **kw)


class ParseTests(unittest.TestCase):
    def test_parse_full_statusline_fixture(self):
        s = usage.parse_statusline(raw(FULL), now=NOW)
        self.assertEqual((s.five_hour_pct, s.seven_day_pct, s.context_pct, s.context_size, s.session_id),
                         (42.0, 18.5, 31.0, 200000, "s-1"))
        self.assertEqual(s.five_hour_resets_at, NOW + 3600)
        self.assertEqual(s.current_usage["cache_read_input_tokens"], 11)
        self.assertEqual(usage.brief_line(s), "5h 42% · sett 18% · ctx 31%")

    def test_missing_rate_limits_gives_none_not_zero(self):
        s = usage.parse_statusline(raw({"session_id": "x", "rate_limits": {"five_hour": {"used_percentage": "a"}}}))
        self.assertIsNone(s.five_hour_pct)
        self.assertIsNone(s.seven_day_pct)
        self.assertIsNone(s.context_pct)
        self.assertEqual(usage.brief_line(s), "5h — · sett — · ctx —")

    def test_context_null_after_compact(self):
        d = {"session_id": "x", "context_window": {"used_percentage": None, "context_window_size": 200000,
                                                    "current_usage": None}}
        s = usage.parse_statusline(raw(d))
        self.assertIsNone(s.context_pct)
        self.assertIsNone(s.current_usage)

    def test_invalid_json_and_oversize_rejected(self):
        for bad in (b"{nope", b"[1]", b"", b"\xff\xfe", b"[" * 100000, raw({"a": "x" * 70000})):
            with self.assertRaises(ValueError):
                usage.parse_statusline(bad)

    def test_hostile_values_become_none(self):
        d = {"session_id": "../../x", "rate_limits": {"five_hour": {"used_percentage": 1e999, "resets_at": -5},
                                                       "seven_day": {"used_percentage": True, "resets_at": "x"}},
             "context_window": {"used_percentage": 150, "context_window_size": 0}}
        s = usage.parse_statusline(raw(d).replace(b"1e999", b"1e999"))
        self.assertEqual((s.session_id, s.five_hour_pct, s.five_hour_resets_at, s.seven_day_pct, s.context_pct,
                          s.context_size), ("", None, None, None, None, None))


class LogTests(unittest.TestCase):
    def test_log_has_no_prompt_text_fields(self):
        log = mklog(self)
        log.append(usage.parse_statusline(raw(FULL), now=NOW))
        log.append_call(NOW, "s-1", model="m", agent="a\nb<script>", tool="Bash", tokens={"input_tokens": 3})
        with open(log.path, encoding="utf-8") as f:
            text = f.read()
        self.assertNotIn("SEGRETO", text)
        self.assertNotIn("script", text)
        for row in log.rows():
            self.assertLessEqual(set(row), {"kind", "ts", "session_id", "five_hour_pct", "five_hour_resets_at",
                                            "seven_day_pct", "seven_day_resets_at", "context_pct", "context_size",
                                            "current_usage", "model", "query_source", "agent", "tool", "tokens"})

    def test_log_rotation_keeps_size_bound(self):
        log = mklog(self, max_bytes=2048)
        for i in range(200):
            log.append(usage.parse_statusline(raw(FULL), now=NOW + i))
        total = sum(os.path.getsize(p) for p in (log.path, log.path + ".1") if os.path.exists(p))
        self.assertLess(total, 2048 * 2 + 1024)
        self.assertTrue(os.path.exists(log.path + ".1"))

    def test_rows_skip_corrupt_and_missing(self):
        log = mklog(self)
        self.assertEqual(log.rows(), [])
        with open(log.path, "wb") as f:
            f.write(b"{bad\n" + b"x" * (usage.LINE_MAX + 5) + b"\n[1]\n" + b'{"ts":1,"kind":"sl"}\n')
        self.assertEqual(len(log.rows()), 1)


class WindowTests(unittest.TestCase):
    def sample(self, log, ts, **over):
        d = json.loads(json.dumps(FULL))
        d.update(over)
        log.append(usage.parse_statusline(raw(d), now=ts))

    def test_remaining_marks_stale_data(self):
        log = mklog(self)
        self.sample(log, NOW - 60)
        r = usage.remaining(log, NOW, stale_min=10)
        self.assertTrue(r["five_hour"]["fresh"])
        self.assertEqual(r["five_hour"]["minutes_to_reset"], 60)
        old = usage.remaining(log, NOW + 20 * 60, stale_min=10)
        self.assertFalse(old["five_hour"]["fresh"])
        self.assertEqual(old["five_hour"]["pct"], 42.0)

    def test_remaining_without_data_is_none(self):
        self.assertEqual(usage.remaining(mklog(self), NOW), {"five_hour": None, "seven_day": None})

    def test_window_dropped_after_resets_at(self):
        log = mklog(self)
        self.sample(log, NOW)
        r = usage.remaining(log, NOW + 3601)
        self.assertIsNone(r["five_hour"])
        self.assertIsNotNone(r["seven_day"])

    def test_by_source_groups_agent_and_tool(self):
        log = mklog(self)
        t = {"input_tokens": 10, "output_tokens": 5}
        log.append_call(NOW, "s", model="son", query_source="main", agent="impl", tool="Bash", tokens=t)
        log.append_call(NOW + 1, "s", model="son", query_source="main", agent="impl", tool="Bash", tokens=t)
        log.append_call(NOW + 2, "s", model="son", query_source="sub", agent="rev", tool="Read", tokens=t)
        log.append_call(NOW - 10 ** 6, "s", model="son", agent="old", tokens=t)
        rows = usage.by_source(log, NOW - 5)
        self.assertEqual(len(rows), 2)
        self.assertEqual((rows[0]["agent"], rows[0]["calls"], rows[0]["input_tokens"]), ("impl", 2, 20))

    def test_proposal_none_until_enough_data(self):
        log = mklog(self)
        self.sample(log, NOW - 86400)
        self.assertIsNone(usage.research_proposal(log, NOW))
        for i in range(3):
            self.sample(log, NOW - (10 - i) * 86400, rate_limits={
                "seven_day": {"used_percentage": 5, "resets_at": NOW - (9 - 3 * i) * 86400}})
        p = usage.research_proposal(log, NOW, min_days=7, min_weekly_resets=2)
        self.assertIsNotNone(p)
        self.assertIn("rz cost sources", p.text)
        self.assertIsNone(usage.research_proposal(log, NOW, min_days=30))


class StatuslineTests(unittest.TestCase):
    def run_hook(self, data, stdin):
        env = {"RZ_DATA": data, "PATH": os.environ.get("PATH", ""), "SYSTEMROOT": os.environ.get("SYSTEMROOT", "")}
        script = os.path.join(support.RZ_DIR, "hooks", "rz_statusline.py")
        return subprocess.run([sys.executable, "-B", "-I", script], input=stdin, env=env, capture_output=True,
                              timeout=20)

    def test_statusline_prints_line_and_logs(self):
        d = support.tempdir(self)
        r = self.run_hook(d, raw(FULL))
        self.assertEqual(r.returncode, 0)
        self.assertIn("5h 42%", r.stdout.decode("utf-8"))
        self.assertEqual(len(usage.UsageLog(os.path.join(d, "usage.jsonl")).rows()), 1)

    def test_statusline_exits_0_when_log_unwritable(self):
        d = support.tempdir(self)
        os.mkdir(os.path.join(d, "usage.jsonl"))  # a directory where the log file should be
        r = self.run_hook(d, raw(FULL))
        self.assertEqual(r.returncode, 0)
        self.assertIn("5h 42%", r.stdout.decode("utf-8"))
        self.assertEqual(self.run_hook(d, b"{bad").returncode, 0)


class ProposalCommandTests(unittest.TestCase):
    def rig(self):
        d = support.tempdir(self)
        st = {"task": {}}
        cfg = SimpleNamespace(data_dir=d, costi_root="", costi_prices="", cloud_alarm_usd=200.0,
                              usage_stale_min=10, usage_min_days=7, usage_min_weekly_resets=2, usage_log_max_kb=1024)

        def upd(fn):
            fn(st)
            return st
        ctx = Context(config=cfg, read_state=lambda: st, update_state=upd, dry_run=False)
        m = costi.Module(clock=lambda: NOW)
        m.bind(ctx)
        log = usage.UsageLog(os.path.join(d, "usage.jsonl"))
        for i in range(10):
            log.append(usage.parse_statusline(raw({"session_id": "s", "rate_limits": {"seven_day": {
                "used_percentage": 1, "resets_at": NOW - (9 - i) * 86400 + 5}}}), now=NOW - (9 - i) * 86400))
        return m, st, log

    def test_proposal_never_creates_task_without_accept(self):
        m, st, _ = self.rig()
        out = m.handle("propose", {})
        self.assertTrue(out["proposta"])
        self.assertEqual(st["task"], {})
        out = m.handle("propose", {"accept": True})
        self.assertEqual(st["task"][out["creata"]]["stato"], "in_coda")

    def test_usage_and_sources_commands(self):
        m, _, log = self.rig()
        u = m.handle("usage", {})
        self.assertIn("five_hour", u)
        self.assertIn("seven_day", u)
        log.append_call(NOW, "s", model="m", agent="a", tool="Bash", tokens={"input_tokens": 1})
        self.assertEqual(m.handle("sources", {"since": "2026-01-01"})["righe"][0]["calls"], 1)
        with self.assertRaises(ipc.CommandError):
            m.handle("sources", {"since": "garbage"})


if __name__ == "__main__":
    unittest.main()
