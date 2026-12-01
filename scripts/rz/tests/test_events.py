"""Event archive (events.EventStore): secrets censored before storing, time order, prune keeps per-task summaries,
hostile input (malformed, oversize, NUL/CRLF/BOM, non-ASCII, bad kinds and usage) never corrupts the archive."""
import json
import os
import unittest

import support
import events

TOK = "ab" * 32
TG = "123456789:AA" + "x" * 33


class EventStoreTests(unittest.TestCase):
    def setUp(self):
        self.d = support.tempdir(self)
        self.path = os.path.join(self.d, "eventi.jsonl")
        self.now = 1_800_000_000.0
        self.store = events.EventStore(self.path, secrets=[TOK], clock=lambda: self.now)

    def test_secret_redacted_before_store(self):
        gh, sk = "ghp_" + "a" * 36, "sk-" + "b" * 24
        self.store.append({"ts": 100.0, "task": "T1", "kind": "message", "agent": "implementatore",
                           "text": "tok %s tg %s gh %s password=hunter2 key %s" % (TOK, TG, gh, sk),
                           "command": "curl -H 'X-RZ-Token: %s' -H 'Authorization: Bearer zzz'" % TOK})
        raw = support.read_text(self.path)
        for s in (TOK, TG, gh, sk, "hunter2", "zzz"):
            self.assertNotIn(s, raw)
        self.assertIn("[REDACTED]", raw)
        got = self.store.query(task="T1")
        self.assertEqual(1, len(got))
        self.assertNotIn(TOK, json.dumps(got))

    def test_hostile_text_is_cleaned_and_capped(self):
        long = "é" * (events.MAX_TEXT * 3)
        self.store.append({"ts": 1.0, "task": "T1", "kind": "tool", "text": "a\x00b\r\nc﻿d " + long,
                           "command": "x" * 10000, "bogus_key": "dropped"})
        ev = self.store.query(task="T1")[0]
        self.assertNotIn("\x00", ev["text"])
        self.assertNotIn("\r", ev["text"])
        self.assertNotIn("﻿", ev["text"])
        self.assertLessEqual(len(ev["text"]), events.MAX_TEXT)
        self.assertLessEqual(len(ev["command"]), events.MAX_COMMAND)
        self.assertNotIn("bogus_key", ev)
        with open(self.path, encoding="utf-8") as f:
            self.assertEqual(1, len(f.read().splitlines()))  # one line per event, CRLF never splits it

    def test_bad_events_rejected(self):
        for bad in ({"kind": "rm -rf"}, {"kind": "tool", "usage": {"input": -1}}, {"kind": "tool", "usage": {"input": "9"}},
                    {"kind": "tool", "usage": {"input": True}}, {"kind": "tool", "ts": "not a time"},
                    {"kind": "tool", "task": "../../etc"}, "not a dict", {"kind": "tool", "ts": float("nan")}):
            with self.assertRaises(ValueError, msg=repr(bad)):
                self.store.append(bad)
        self.assertEqual([], self.store.query())

    def test_corrupt_lines_skipped_bom_tolerated(self):
        self.store.append({"ts": 5.0, "task": "T1", "kind": "gate", "outcome": "verde"})
        with open(self.path, "ab") as f:
            f.write(b"{not json\n\xff\xfe garbage\n[1,2]\n")
        self.store.append({"ts": 6.0, "task": "T1", "kind": "merge"})
        with open(self.path, "rb") as f:
            raw = f.read()
        with open(self.path, "wb") as f:
            f.write(b"\xef\xbb\xbf" + raw)
        self.assertEqual(["gate", "merge"], [e["kind"] for e in self.store.task_timeline("T1")])

    def test_timeline_ordered_by_time(self):
        for ts, task in ((300.0, "T1"), (100.0, "T1"), (150.0, "T2"), ("2026-10-23T10:00:00+02:00", "T1"), (200.0, "T1")):
            self.store.append({"ts": ts, "task": task, "kind": "tool"})
        tl = self.store.task_timeline("T1")
        self.assertEqual([100.0, 200.0, 300.0], [e["ts"] for e in tl][:3])
        self.assertEqual(4, len(tl))
        self.assertEqual(sorted(e["ts"] for e in tl), [e["ts"] for e in tl])
        self.assertTrue(all(e["task"] == "T1" for e in tl))
        self.assertEqual(["T2"], [e["task"] for e in self.store.query(task="T2")])
        self.assertEqual(2, len(self.store.query(task="T1", limit=2)))
        self.assertEqual(1, len(self.store.query(since=250.0)) - 1)  # 300 and the 2026 one

    def test_query_filters_text_agent_area(self):
        self.store.append({"ts": 1.0, "task": "T1", "area": "script", "agent": "revisore", "kind": "review",
                           "text": "Verdetto APPROVE città"})
        self.store.append({"ts": 2.0, "task": "T2", "area": "backend", "agent": "impl", "kind": "tool"})
        self.assertEqual(["T1"], [e["task"] for e in self.store.query(text="città")])
        self.assertEqual(["T2"], [e["task"] for e in self.store.query(area="backend")])
        self.assertEqual(["T1"], [e["task"] for e in self.store.query(agent="revisore")])
        with self.assertRaises(ValueError):
            self.store.query(limit=0)

    def test_prune_keeps_task_summaries(self):
        day = 86400.0
        old = self.now - 100 * day
        self.store.append({"ts": old, "task": "T1", "kind": "tool", "model": "m",
                           "usage": {"input": 10, "cache_read": 100, "output": 5}})
        self.store.append({"ts": old + 1, "task": "T1", "kind": "gate", "outcome": "verde",
                           "usage": {"input": 1, "output": 1}})
        self.store.append({"ts": self.now - day, "task": "T2", "kind": "tool"})
        self.assertEqual(2, self.store.prune(90))
        self.assertEqual([], self.store.task_timeline("T1"))
        self.assertEqual(1, len(self.store.task_timeline("T2")))
        s = self.store.summaries()["T1"]
        self.assertEqual(2, s["events"])
        self.assertEqual(11, s["usage"]["input"])
        self.assertEqual(100, s["usage"]["cache_read"])
        self.assertEqual(old, s["first_ts"])
        self.assertEqual(0, self.store.prune(90))  # idempotent: the summary is not counted twice
        self.assertEqual(2, self.store.summaries()["T1"]["events"])
        for bad in (0, -1, True, "90", 100000):
            with self.assertRaises(ValueError):
                self.store.prune(bad)

    def test_redactor_covers_auth_schemes_quoted_keys_and_pwd(self):
        cases = (("Authorization: Basic dXNlcjpwYXNz", "dXNlcjpwYXNz"), ('{"password": "hunter2xyz"}', "hunter2xyz"),
                 ('{"api_key":"k3yv4lu3abc"}', "k3yv4lu3abc"), ("pwd=s3cr3tpw", "s3cr3tpw"),
                 ("PWD: s3cr3tpw2", "s3cr3tpw2"), ("authorization: token t0k3nv4lue", "t0k3nv4lue"),
                 ('{\\"passwd\\": \\"esc4ped99\\"}', "esc4ped99"), ("'secret' = 'qu0ted77'", "qu0ted77"),
                 ("Authorization=Digest d1g3stv4l", "d1g3stv4l"))
        for text, secret in cases:
            out = events.redact(text)
            self.assertNotIn(secret, out, text)
            self.assertIn("[REDACTED]", out, text)
        self.store.append({"ts": 1.0, "task": "T1", "kind": "tool", "command": 'curl -d \'{"password": "hunter2xyz"}\''})
        self.assertNotIn("hunter2xyz", support.read_text(self.path))
        self.assertEqual("cwd is C:\\work", events.redact("cwd is C:\\work"))  # plain text is left alone

    def test_prune_crash_between_replaces_does_not_double_count(self):
        day = 86400.0
        old = self.now - 100 * day
        self.store.append({"ts": old, "task": "T1", "kind": "tool", "usage": {"input": 10}})
        self.store.append({"ts": old + 1, "task": "T1", "kind": "gate", "outcome": "verde", "usage": {"input": 1}})
        self.store.append({"ts": self.now - day, "task": "T2", "kind": "tool"})
        real = events.EventStore._write_atomic

        def crash_on_archive(path, text):
            if path == self.path:
                raise OSError("simulated crash between the two replaces")
            real(path, text)
        self.store._write_atomic = crash_on_archive
        with self.assertRaises(OSError):
            self.store.prune(90)
        del self.store._write_atomic
        self.assertEqual(3, len(self.store.query()))  # the archive was not rewritten
        self.assertEqual(2, self.store.prune(90))     # re-run after the crash
        summ = self.store.summaries()
        self.assertEqual(2, summ["T1"]["events"])
        self.assertEqual(11, summ["T1"]["usage"]["input"])
        self.assertEqual({"verde": 1}, summ["T1"]["outcomes"])
        self.assertEqual(["T1"], sorted(summ))  # the watermark is not shown as a task
        self.now += 90 * day  # a later prune still counts the newly old events once
        self.assertEqual(1, self.store.prune(90))
        self.assertEqual(1, self.store.summaries()["T2"]["events"])
        self.assertEqual(2, self.store.summaries()["T1"]["events"])


if __name__ == "__main__":
    unittest.main()
