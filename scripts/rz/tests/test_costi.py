"""costi module: token and cost per task from Claude transcripts (counts only, never message text), cloud alarm like
cassiere.py. No spending cap and no block (spec decision 20). Fixture transcripts are written under %TEMP% only."""
import json
import logging
import os
import unittest
from datetime import date
from types import SimpleNamespace

import support
import config
import ipc
import state
from modules import costi
from modules.base import Context

SINCE = date(2026, 10, 1)
PRICES = {"modelli": {"sonnet": {"input": 3.0, "output": 15.0, "cache_write": 3.75, "cache_read": 0.30}}}


def rec(cwd, mid, inp, out, cw=0, cr=0, model="claude-sonnet-5-5", ts="2026-10-22T10:00:00Z", text="SEGRETO-TESTO"):
    msg = {"id": mid, "model": model, "role": "assistant", "content": [{"type": "text", "text": text}],
           "usage": {"input_tokens": inp, "output_tokens": out, "cache_creation_input_tokens": cw,
                     "cache_read_input_tokens": cr}}
    d = {"type": "assistant", "timestamp": ts, "message": msg}
    if cwd is not None:
        d["cwd"] = cwd
    return json.dumps(d, ensure_ascii=False)


class Rig:
    def __init__(self, test, prices=PRICES, cloud=12.25, root=True, alarm=200.0):
        self.dir = support.tempdir(test)
        self.root = os.path.join(self.dir, "projects", "C--wt-\u00e8")
        os.makedirs(self.root)
        self.wa = os.path.join(self.dir, "wt", "A-1")
        self.wb = os.path.join(self.dir, "wt", "B-2")
        self.state = {"task": {"A-1": {"stato": "chiusa", "worktree": self.wa},
                               "B-2": {"stato": "in_review", "worktree": self.wb.replace("\\", "/")},
                               "C-3": {"stato": "in_coda", "worktree": "\\\\?\\C:\\x"},
                               "D-4": {"stato": "in_coda", "worktree": 5}},
                      "costi": {"cloud_usd_stima": cloud}}
        pp = ""
        if prices is not None:
            pp = os.path.join(self.dir, "prezzi.json")
            with open(pp, "w", encoding="utf-8") as f:
                f.write(prices if isinstance(prices, str) else json.dumps(prices))
        cfg = SimpleNamespace(data_dir=self.dir, dry_run=True, costi_root=self.root if root else "",
                              costi_prices=pp, cloud_alarm_usd=alarm)
        self.ctx = Context(config=cfg, read_state=self.read, update_state=None, dry_run=True,
                           log=logging.getLogger("rz-test-costi"))
        self.mod = costi.Module(line_max=4096)
        self.mod.bind(self.ctx)
        self.bad = False

    def read(self):
        if self.bad:
            raise ValueError("unreadable")
        return json.loads(json.dumps(self.state))

    def write(self, name, lines, raw_prefix=b"", newline="\n"):
        with open(os.path.join(self.root, name), "wb") as f:
            f.write(raw_prefix + newline.join(lines).encode("utf-8") + newline.encode())


class CostiTests(unittest.TestCase):
    def test_costi_sums_fixture_transcripts(self):
        r = Rig(self)
        r.write("a.jsonl", [
            rec(r.wa, "m1", 10, 5),
            rec(r.wa, "m1", 10, 50),                       # streamed duplicate: the final (largest) one counts
            rec(os.path.join(r.wa, "src", "x"), "m2", 100, 200, cw=1000, cr=2000),
            "{not json",
            rec(r.wa, "m3", True, -5, cw=10 ** 11),       # bool, negative and absurd counts are 0
            rec(r.wa, "big", 7, 7, text="y" * 5000),      # oversize line (> line_max) is skipped
        ], raw_prefix=b"\xef\xbb\xbf", newline="\r\n")
        r.write("b.jsonl", [
            rec(r.wb.replace("\\", "/") + "/", "n1", 1, 2),
            rec(os.path.join(r.wa, "..", "B-2"), "n2", 3, 4),     # normalized: belongs to B-2, not A-1
            rec(r.wa + "-evil", "n3", 1000, 1000),          # sibling prefix is not containment
            rec(None, "n4", 5, 5),                           # no cwd: the file's last cwd (A-1-evil) -> other
            rec("C:\\x\x00y", "n5", 9, 9),
            rec(r.wa, "old", 999, 999, ts="2026-09-01T10:00:00Z"),  # before --since
            rec(r.wa, "m9", 1, 1, model="gpt-x"),            # unknown model: counted, not priced
        ])
        with open(os.path.join(r.root, "c.jsonl"), "wb") as f:
            f.write(b"\x00\x00\x00" + rec(r.wa, "z1", 1, 1).encode() + b"\n")
        with open(os.path.join(r.root, "notes.txt"), "w", encoding="utf-8") as f:
            f.write(rec(r.wa, "t1", 10 ** 6, 10 ** 6))
        out = r.mod.handle("status", {"since": SINCE.isoformat()})
        a, b, other = out["tasks"]["A-1"], out["tasks"]["B-2"], out["tasks"][costi.OTHER]
        self.assertEqual((a["in"], a["out"], a["cw"], a["cr"]), (111, 251, 1000, 2000))
        self.assertEqual((b["in"], b["out"]), (4, 6))
        self.assertEqual((other["in"], other["out"]), (1014, 1014))
        self.assertEqual(out["total"]["in"], 111 + 4 + 1014)
        # the gpt-x record (1 in, 1 out) is counted in the tokens but not priced
        self.assertAlmostEqual(a["usd_stima"], (110 * 3 + 250 * 15 + 1000 * 3.75 + 2000 * 0.3) / 1e6, places=9)
        self.assertEqual(a["token_senza_prezzo"], 2)
        self.assertNotIn("C-3", out["tasks"])
        self.assertNotIn("SEGRETO", json.dumps(out, ensure_ascii=False))
        self.assertIn("stima", out["nota"])

    def test_prices_missing_gives_none_not_zero(self):
        r = Rig(self, prices=None)
        r.write("a.jsonl", [rec(r.wa, "m1", 10, 5)])
        out = r.mod.handle("status", {"since": SINCE.isoformat()})
        self.assertIsNone(out["tasks"]["A-1"]["usd_stima"])
        self.assertIsNone(out["total"]["usd_stima"])
        self.assertEqual(out["tasks"]["A-1"]["in"], 10)

    def test_unreadable_prices_root_or_args_fail_closed(self):
        for prices in ("{bad", json.dumps({"modelli": {"x": {"input": -1}}}), json.dumps({"modelli": {}})):
            r = Rig(self, prices=prices)
            with self.assertRaises(ipc.CommandError) as cm:
                r.mod.handle("status", {})
            self.assertEqual(cm.exception.code, 2)
        r = Rig(self, root=False)
        with self.assertRaises(ipc.CommandError) as cm:
            r.mod.handle("status", {})
        self.assertEqual(cm.exception.code, 2)
        r = Rig(self)
        for args in ({"since": "2026-13-01"}, {"since": 5}, {"since": "../x"}, {"since": "2026-10-01\x00"}):
            with self.assertRaises(ipc.CommandError) as cm:
                r.mod.handle("status", args)
            self.assertEqual(cm.exception.code, 2, args)

    def test_cloud_alarm_like_cassiere(self):
        r = Rig(self, cloud=250.0)
        out = r.mod.handle("status", {})
        self.assertTrue(out["allarme_cloud"])
        self.assertEqual(out["cloud_usd_stima"], 250.0)
        ev = r.mod.tick(r.ctx)
        self.assertEqual([e.kind for e in ev], ["cloud_alarm"])
        self.assertEqual(r.mod.tick(r.ctx), [])  # once per crossing
        r.state["costi"]["cloud_usd_stima"] = 199.99
        self.assertEqual(r.mod.tick(r.ctx), [])
        self.assertFalse(r.mod.handle("status", {})["allarme_cloud"])
        r.state["costi"]["cloud_usd_stima"] = 200.0  # boundary: >= threshold alarms, as cassiere
        self.assertEqual([e.kind for e in r.mod.tick(r.ctx)], ["cloud_alarm"])
        for bad in ("12", float("nan"), -1, True, None):
            r.state["costi"]["cloud_usd_stima"] = bad
            out = r.mod.handle("status", {})
            self.assertIsNone(out["cloud_usd_stima"])
            self.assertTrue(out["allarme_cloud"], bad)  # unreadable figure alarms (fail closed), never blocks
        r.bad = True
        self.assertTrue(r.mod.handle("status", {})["allarme_cloud"])

    def test_cloud_alarm_counts_active_runs_like_cassiere(self):
        r = Rig(self, cloud=150.0)
        r.state["cloud"] = {"attive": {"run-1": {"avvio": "2026-10-22T10:00:00", "stima": 80.0}}}
        out = r.mod.handle("status", {})
        self.assertEqual(out["cloud_usd_stima"], 150.0)
        self.assertEqual(out["cloud_usd_impegnato"], 230.0)
        self.assertTrue(out["allarme_cloud"])  # 150 spent + 80 active >= 200
        ev = r.mod.tick(r.ctx)
        self.assertEqual([e.kind for e in ev], ["cloud_alarm"])
        self.assertEqual(ev[0].data["usd"], 230.0)
        r.state["cloud"] = {"attive": {"run-1": {"avvio": "x", "stima": 40.0}}}
        self.assertFalse(r.mod.handle("status", {})["allarme_cloud"])  # 190 < 200
        for bad in ({"attive": []}, {"attive": {"run-1": {"stima": -1}}}, {"attive": {"bad id!": {"stima": 1}}}, 5):
            r.state["cloud"] = bad
            out = r.mod.handle("status", {})
            self.assertTrue(out["allarme_cloud"], bad)  # malformed cloud section: fail closed
            self.assertIsNone(out["cloud_usd_impegnato"], bad)

    def test_daemon_sends_cloud_alarm_to_telegram(self):
        import dataclasses
        import daemon
        from modules import telegram
        d = support.tempdir(self)
        p, data = support.write_config(d, support.free_port())
        st = state.new_state()
        st["costi"]["cloud_usd_stima"] = 150.0
        st["cloud"] = {"attive": {"run-1": {"avvio": "2026-10-22T10:00:00", "stima": 80.0}}}
        support.write_json(os.path.join(data, "STATO.json"), st)
        cfg = dataclasses.replace(config.load(p, {}), telegram_armed=True, dry_run=False, cloud_alarm_usd=200.0)
        calls = []

        class Api:
            def call(self, method, payload):
                calls.append((method, dict(payload)))
                return {"message_id": 7} if method == "sendMessage" else True
        tg = telegram.Module(api_factory=lambda tok, chat: Api(), creds=lambda: ("tok", "42"))
        dmn = daemon.Daemon(cfg, [costi.Module(), tg])
        dmn.tick()
        sends = [c for c in calls if c[0] == "sendMessage"]
        self.assertEqual(len(sends), 1, calls)
        self.assertIn("cloud", sends[0][1]["text"].lower())
        self.assertIn("230", sends[0][1]["text"])
        dmn.tick()
        self.assertEqual(len([c for c in calls if c[0] == "sendMessage"]), 1)  # once per crossing

    def test_scan_skips_reparse_points_and_is_capped(self):
        r = Rig(self)
        outside = os.path.join(r.dir, "outside")
        os.makedirs(outside)
        with open(os.path.join(outside, "x.jsonl"), "w", encoding="utf-8") as f:
            f.write(rec(r.wa, "j1", 1000, 1000) + "\n")
        link = os.path.join(r.root, "link")
        if os.name == "nt":
            import _winapi
            _winapi.CreateJunction(outside, link)
        else:
            os.symlink(outside, link)
        self.addCleanup(lambda: os.path.isdir(link) and os.rmdir(link) if os.name == "nt" else None)
        r.write("a.jsonl", [rec(r.wa, "m1", 10, 5)])
        out = r.mod.handle("status", {"since": SINCE.isoformat()})
        self.assertEqual(out["tasks"]["A-1"]["in"], 10)  # the junction target is never read
        self.assertIsNone(out["scan_troncato"])
        for i in range(5):
            r.write("f%d.jsonl" % i, [rec(r.wa, "k%d" % i, 1, 1)])
        r.mod.scan_max_files = 3
        out = r.mod.handle("status", {"since": SINCE.isoformat()})
        self.assertEqual(out["scan_troncato"], "files")
        self.assertLessEqual(out["total"]["in"], 3 * 10)
        r.mod.scan_max_files, r.mod.scan_max_bytes = 10 ** 6, 10
        self.assertEqual(r.mod.handle("status", {"since": SINCE.isoformat()})["scan_troncato"], "bytes")
        r.mod.scan_max_bytes, r.mod.scan_max_s = 10 ** 12, 0.0
        self.assertEqual(r.mod.handle("status", {"since": SINCE.isoformat()})["scan_troncato"], "time")

    def test_one_scan_at_a_time(self):
        import threading
        from unittest import mock
        r = Rig(self)
        entered, release = threading.Event(), threading.Event()
        real = costi.scan

        def slow(*a, **kw):
            entered.set()
            release.wait(10)
            return real(*a, **kw)
        self.addCleanup(release.set)
        with mock.patch.object(costi, "scan", slow):
            t = threading.Thread(target=lambda: r.mod.handle("status", {}), daemon=True)
            t.start()
            self.assertTrue(entered.wait(5))
            with self.assertRaises(ipc.CommandError) as cm:
                r.mod.handle("status", {})
            self.assertIn("busy", str(cm.exception))
            release.set()
            t.join(5)
        self.assertIn("tasks", r.mod.handle("status", {}))  # free again afterwards

    def test_early_since_is_a_usage_error(self):
        from unittest import mock
        r = Rig(self)

        class BadDT(costi.datetime):
            def timestamp(self):
                raise OSError(22, "Invalid argument")
        with mock.patch.object(costi, "datetime", BadDT):
            with self.assertRaises(ipc.CommandError) as cm:
                r.mod.handle("status", {"since": "2026-10-01"})
        self.assertEqual(cm.exception.code, 2)
        try:  # the real early date: either a result or a usage error, never a crash
            r.mod.handle("status", {"since": "0001-01-01"})
        except ipc.CommandError as e:
            self.assertEqual(e.code, 2)

    def test_extension_point_for_usage(self):
        r = Rig(self)
        r.mod.providers.append(lambda ctx, since: {"usage": {"five_hour": None}})
        self.assertEqual(r.mod.handle("status", {})["extra"], {"usage": {"five_hour": None}})

    def test_production_default_config(self):
        d = support.tempdir(self)
        p, _ = support.write_config(d, support.free_port())
        cfg = config.load(p, environ={})
        self.assertEqual((cfg.costi_root, cfg.costi_prices, cfg.cloud_alarm_usd), ("", "", 200.0))
        for bad in ("cloud_alarm_usd = -1\n", "cloud_alarm_usd = true\n", "costi_root = 5\n"):
            p, _ = support.write_config(support.tempdir(self), support.free_port(), bad)
            with self.assertRaises(config.ConfigError):
                config.load(p, environ={})


class EndToEnd(unittest.TestCase):
    """Real daemon (our own temp child) with both modules, through the CLI: the production path of `rz cost status`."""

    def test_cli_cost_and_telegram_status_through_daemon(self):
        d = support.tempdir(self)
        port = support.free_port()
        root = os.path.join(d, "projects")
        os.makedirs(root)
        with open(os.path.join(root, "s.jsonl"), "w", encoding="utf-8") as f:
            f.write(rec(os.path.join(d, "wt"), "m1", 10, 20, ts="2026-10-22T10:00:00Z") + "\n")
        cfg, data = support.write_config(d, port, "costi_root = %s\n" % json.dumps(root))
        with open(cfg, encoding="utf-8") as f:
            text = f.read().replace("modules = []", 'modules = ["telegram", "costi"]')
        with open(cfg, "w", encoding="utf-8") as f:
            f.write(text)
        st = state.new_state()
        st["task"]["W-1"] = {"stato": "chiusa", "worktree": os.path.join(d, "wt")}
        support.write_json(os.path.join(data, "STATO.json"), st)
        env = support.env_for(cfg, data, port)
        support.start_daemon(self, env, data)
        r = support.run_rz(["cost", "status", "--since", "2026-10-01"], env)
        self.assertEqual(r.returncode, 0, r.stderr)
        self.assertIn("W-1 in=10 out=20", r.stdout)
        self.assertIn("TOTALE in=10 out=20", r.stdout)
        self.assertIn("usd_stima=—", r.stdout)
        self.assertNotIn("SEGRETO", r.stdout)
        r = support.run_rz(["cost", "status", "--since", "2026-13-01"], env)
        self.assertEqual(r.returncode, 2)
        r = support.run_rz(["telegram", "status"], env)
        self.assertEqual(r.returncode, 0, r.stderr)
        self.assertTrue(json.loads(r.stdout)["dry_run"])
        r = support.run_rz(["doctor"], env)
        self.assertIn("telegram: dry-run", r.stdout)

    def test_example_config_loads_with_safe_defaults(self):
        cfg = config.load(os.path.join(support.RZ_DIR, "rz.example.toml"), environ={"RZ_DATA": support.tempdir(self)})
        self.assertFalse(cfg.telegram_armed)
        self.assertTrue(cfg.dry_run)
        self.assertEqual(cfg.cloud_alarm_usd, 200.0)


if __name__ == "__main__":
    unittest.main()
