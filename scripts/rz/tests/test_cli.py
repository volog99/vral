"""rz CLI: daemon down, idempotent pause/resume, park via daemon, usage errors, docs and metrics (local commands)."""
import json
import logging
import os
import unittest

import support
import daemon


class DaemonDownTests(unittest.TestCase):
    def setUp(self):
        d = support.tempdir(self)
        self.port = support.free_port()
        cfg, self.data = support.write_config(d, self.port)
        self.env = support.env_for(cfg, self.data, self.port)

    def test_status_exit_2_when_daemon_down(self):
        for cmd in (["status"], ["pause"], ["queue"], ["stop"]):
            r = support.run_rz(cmd, self.env)
            self.assertEqual(2, r.returncode, cmd)
            self.assertIn("rz daemon not running", r.stderr)

    def test_usage_errors_exit_2(self):
        for cmd in ([], ["bogus"], ["park", "T1"], ["park", "T1", "--note"], ["metrics"],
                    ["docs"], ["docs", "--write", "--check"], ["log"]):
            r = support.run_rz(cmd, self.env)
            self.assertEqual(2, r.returncode, (cmd, r.stderr))

    def test_malformed_config_exit_2(self):
        for text in ("port = [", "port = 'abc'\n", "port = 80\n", "dry_run = 'no'\n", "modules = 'gate'\n"):
            with open(self.env["RZ_CONFIG"], "w", encoding="utf-8") as f:
                f.write(text)
            env = dict(self.env)
            env.pop("RZ_PORT")
            r = support.run_rz(["status"], env)
            self.assertEqual(2, r.returncode, text)
            self.assertIn("config", r.stderr.lower(), text)

    def test_missing_explicit_config_exit_2(self):
        env = dict(self.env, RZ_CONFIG=os.path.join(self.data, "nope.toml"))
        r = support.run_rz(["status"], env)
        self.assertEqual(2, r.returncode)


class DaemonUpTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls._holder = unittest.TestCase()  # cleanup carrier for the shared daemon
        d = support.tempdir(cls._holder)
        cls.port = support.free_port()
        cfg, cls.data = support.write_config(d, cls.port)
        st = support.legacy_state()
        support.write_json(os.path.join(cls.data, "STATO.json"), st)
        cls.env = support.env_for(cfg, cls.data, cls.port)
        support.start_daemon(cls._holder, cls.env, cls.data)

    @classmethod
    def tearDownClass(cls):
        cls._holder.doCleanups()

    def status(self):
        r = support.run_rz(["status", "--json"], self.env)
        self.assertEqual(0, r.returncode, r.stderr)
        return json.loads(r.stdout)

    def test_pause_resume_idempotent(self):
        for _ in range(2):
            self.assertEqual(0, support.run_rz(["pause"], self.env).returncode)
        self.assertTrue(self.status()["paused"])
        for _ in range(2):
            self.assertEqual(0, support.run_rz(["resume"], self.env).returncode)
        self.assertFalse(self.status()["paused"])
        self.assertTrue(self.status()["dry_run"])

    def test_park_and_unpark_through_daemon(self):
        r = support.run_rz(["park", "C.3", "--note", "attesa <owner> & à"], self.env)
        self.assertEqual(0, r.returncode, r.stderr)
        t = support.read_json(os.path.join(self.data, "STATO.json"))["task"]["C.3"]
        self.assertTrue(t["parked"])
        self.assertEqual("attesa <owner> & à", t["park_note"])
        self.assertEqual(0, support.run_rz(["unpark", "C.3"], self.env).returncode)
        self.assertFalse(support.read_json(os.path.join(self.data, "STATO.json"))["task"]["C.3"]["parked"])
        r = support.run_rz(["park", "ghost", "--note", "x"], self.env)
        self.assertEqual(1, r.returncode)
        r = support.run_rz(["park", "C.3", "--note", "x" * 5000], self.env)
        self.assertEqual(1, r.returncode)

    def test_queue_lists_waiting_tasks(self):
        r = support.run_rz(["queue"], self.env)
        self.assertEqual(0, r.returncode, r.stderr)
        self.assertIn("C.3", r.stdout)
        self.assertNotIn("A-1", r.stdout)

    def test_doctor_and_log_tail(self):
        r = support.run_rz(["doctor"], self.env)
        self.assertEqual(0, r.returncode, r.stdout + r.stderr)
        self.assertIn("state: ok", r.stdout)
        r = support.run_rz(["log", "tail"], self.env)
        self.assertEqual(0, r.returncode, r.stderr)
        token = support.read_text(os.path.join(self.data, "token")).strip()
        self.assertNotIn(token, r.stdout)
        with open(os.path.join(self.data, "rz.log"), encoding="utf-8") as f:
            self.assertNotIn(token, f.read())


class LogRedactionTests(unittest.TestCase):
    def test_secrets_censored(self):
        f = daemon.RedactFilter(["ab" * 32])
        rec = logging.LogRecord("rz", logging.INFO, __file__, 1,
                                "tok %s tg 123456789:AAH%s gh ghp_%s", ("ab" * 32, "x" * 33, "y" * 36), None)
        f.filter(rec)
        msg = rec.getMessage()
        self.assertNotIn("ab" * 32, msg)
        self.assertNotIn("x" * 33, msg)
        self.assertNotIn("y" * 36, msg)
        self.assertIn("[REDACTED]", msg)


ROADMAP = {
    "updated_at": "2026-10-22T10:00:00+02:00",
    "phases": [
        {"id": "P1", "title": "Fase uno | base", "status": "done",
         "tasks": [{"id": "TASK-001", "status": "done", "summary": "x"}]},
        {"id": "P2", "title": "Fase due è", "status": "in_progress",
         "tasks": [{"id": "TASK-002", "status": "done", "summary": "y"},
                   {"id": "TASK-003", "status": "todo", "summary": "Richiede owner"},
                   {"id": "EXTRA", "status": "todo", "summary": "z"}]},
    ],
}


class DocsTests(unittest.TestCase):
    def setUp(self):
        self.repo = support.tempdir(self)
        os.makedirs(os.path.join(self.repo, "docs"))
        support.write_json(os.path.join(self.repo, "docs", "ROADMAP.json"), ROADMAP)
        for rel, body in (("NEXT.md", "# Next\r\n<!-- status:begin -->\r\nold\r\n<!-- status:end -->\r\nTail à\r\n"),
                          ("docs/PROJECT_STATUS.md", "# S\n<!-- status:begin -->\n<!-- status:end -->\n"),
                          ("docs/AI-HANDOFF.md", "# H\n<!-- GENERATED:START -->\nx\n<!-- GENERATED:END -->\n## Old\n")):
            with open(os.path.join(self.repo, rel), "w", encoding="utf-8", newline="") as f:
                f.write(body)
        self.env = {k: v for k, v in os.environ.items() if not k.startswith(("RZ_", "RYZHUK_"))}

    def docs(self, *flags):
        return support.run_rz(["docs"] + list(flags) + ["--repo", self.repo], self.env)

    def test_docs_check_fails_after_manual_edit_of_next_md(self):
        r = self.docs("--write")
        self.assertEqual(0, r.returncode, r.stdout + r.stderr)
        r = self.docs("--check")
        self.assertEqual(0, r.returncode, r.stdout)
        p = os.path.join(self.repo, "NEXT.md")
        text = support.read_text(p, newline="")
        self.assertIn("task done 2/4", text)
        self.assertIn("Aperti: 003 (owner), EXTRA.", text)
        self.assertTrue(text.endswith("Tail à\r\n"))  # outside the markers untouched
        with open(p, "w", encoding="utf-8", newline="") as f:
            f.write(text.replace("task done 2/4", "task done 4/4"))
        r = self.docs("--check")
        self.assertEqual(1, r.returncode)
        self.assertIn("NEXT.md", r.stdout)
        handoff = support.read_text(os.path.join(self.repo, "docs", "AI-HANDOFF.md"))
        self.assertIn("## Old", handoff)
        self.assertIn("2/4", handoff)

    def test_docs_missing_markers_or_roadmap_fail_closed(self):
        with open(os.path.join(self.repo, "NEXT.md"), "w", encoding="utf-8") as f:
            f.write("no markers\n")
        self.assertEqual(1, self.docs("--write").returncode)
        os.remove(os.path.join(self.repo, "docs", "ROADMAP.json"))
        self.assertEqual(1, self.docs("--check").returncode)


class MetricsTests(unittest.TestCase):
    def test_metrics_minutes_per_task_on_fixture(self):
        d = support.tempdir(self)
        st = support.legacy_state()
        st["task"] = {
            "M1": {"stato": "unita", "avvio": "2026-10-05T10:00:00+02:00", "aggiornato": "2026-10-05T11:00:00+02:00",
                   "type": "normale", "tokens": 1500},
            "M2": {"stato": "chiusa", "avvio": "2026-10-06T09:00:00+02:00", "aggiornato": "2026-10-06T10:30:00+02:00",
                   "type": "sicurezza"},
            "M3": {"stato": "unita", "avvio": "2026-09-20T09:00:00+02:00", "aggiornato": "2026-09-20T10:00:00+02:00",
                   "type": "src"},
            "M4": {"stato": "in_coda", "avvio": None},
            "M5": {"stato": "lanciata", "avvio": "2026-10-07T09:00:00+02:00", "type": "normale"},
        }
        path = os.path.join(d, "STATO.json")
        support.write_json(path, st)
        with open(os.path.join(d, "eventi.jsonl"), "w", encoding="utf-8") as f:
            for ev in ({"ts": "2026-10-05T10:00:00+02:00", "task": "M1", "da": "in_coda", "a": "lanciata"},
                       {"ts": "2026-10-05T10:42:00+02:00", "task": "M1", "da": "gate", "a": "unita"},
                       "not json", {"ts": "bad", "task": "M1", "a": "unita"}):
                f.write((ev if isinstance(ev, str) else json.dumps(ev)) + "\n")
        env = {k: v for k, v in os.environ.items() if not k.startswith(("RZ_", "RYZHUK_"))}
        r = support.run_rz(["metrics", "--since", "2026-10-01", "--state", path], env)
        self.assertEqual(0, r.returncode, r.stderr)
        self.assertRegex(r.stdout, r"(?m)^M1\s+42\s+1500\s+normale\s+unita$")
        self.assertRegex(r.stdout, r"(?m)^M2\s+~90\s+-\s+sicurezza\s+chiusa$")
        self.assertRegex(r.stdout, r"(?m)^M5\s+-\s+-\s+normale\s+lanciata$")
        self.assertNotRegex(r.stdout, r"(?m)^M3\s")
        self.assertNotRegex(r.stdout, r"(?m)^M4\s")
        self.assertIn("normal tasks: 67% (2/3 typed)", r.stdout)
        bad = support.run_rz(["metrics", "--since", "yesterday", "--state", path], env)
        self.assertEqual(2, bad.returncode)


class DocsHostileTests(unittest.TestCase):
    setUp = DocsTests.setUp
    docs = DocsTests.docs

    def test_docs_hostile_roadmap_fails_closed(self):
        for road in ({"phases": ["x"]}, {"phases": [None]},
                     {"phases": [{"title": "t", "status": "done", "tasks": None}, 5]}):
            support.write_json(os.path.join(self.repo, "docs", "ROADMAP.json"), road)
            r = self.docs("--check")
            self.assertEqual(1, r.returncode, road)
            self.assertIn("rz docs:", r.stdout, road)
            self.assertNotIn("Traceback", r.stderr, road)


if __name__ == "__main__":
    unittest.main()
