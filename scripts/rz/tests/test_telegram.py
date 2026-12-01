"""telegram module: fixed-schema HTML formatters, pinned message, 429 retry_after, dry-run unless armed, no token
in logs or files. A FakeTelegramApi stands in for the network: no test calls api.telegram.org."""
import io
import json
import logging
import os
import unittest
import urllib.error
from types import SimpleNamespace

import support
import config
import ipc
from modules import telegram
from modules.base import Context

TOKEN = "123456789:AAH" + "x" * 32  # fake, shaped like a bot token
EMOJI = ("✅", "\U0001F4E6", "⏱", "\U0001F9E0", "\U0001F4BE", "⚠️")
FULL = {"task": "PV2-6", "esito": "verde", "durata": "42 min", "token": "1.2M", "costo": "3.10 USD",
        "ram_prima": "9.1 GB", "ram_dopo": "9.0 GB", "avvisi": ["B-2 parcheggiata"]}


def u16(s):
    return len(s.encode("utf-16-le")) // 2


class FakeTelegramApi:
    def __init__(self):
        self.calls, self.errors, self.next_id = [], [], 100

    def call(self, method, payload):
        self.calls.append((method, dict(payload)))
        if self.errors:
            raise self.errors.pop(0)
        self.next_id += 1
        return {"message_id": self.next_id} if method == "sendMessage" else True


class Clock:
    def __init__(self):
        self.t = 1792400000.0

    def __call__(self):
        return self.t


def channel(test, armed=True, api=None, clock=None, d=None, log=None, **kw):
    d = d or support.tempdir(test)
    return telegram.Channel(api or FakeTelegramApi(), armed=armed, clock=clock or Clock(), data_dir=d,
                            min_edit_s=5.0, log=log or logging.getLogger("rz-test-tg"), **kw), d


class Formatters(unittest.TestCase):
    def test_task_closed_has_all_emoji_fields(self):
        text = telegram.format_task_closed(FULL)
        for e in EMOJI:
            self.assertIn(e, text)
        for v in ("PV2-6", "verde", "42 min", "1.2M", "3.10 USD", "9.1 GB", "9.0 GB", "B-2 parcheggiata"):
            self.assertIn(v, text)
        self.assertTrue(text.splitlines()[1].startswith("✅"), text)

    def test_missing_fields_render_dash(self):
        for fn in (telegram.format_task_closed, telegram.format_batch_closed, telegram.format_daily):
            text = fn({})
            lines = text.splitlines()
            self.assertEqual(len(lines), 7, text)
            for line in lines[1:]:
                self.assertIn("—", line, line)
            self.assertNotIn("None", text)
        # wrong types are missing too, never str(dict) or True
        text = telegram.format_task_closed({"task": {"a": 1}, "esito": True, "durata": float("nan"), "avvisi": "x"})
        self.assertNotIn("{", text)
        self.assertNotIn("True", text)
        self.assertNotIn("nan", text)

    def test_html_special_chars_escaped(self):
        hostile = "<b>x</b> & <a href='y'>\x00\r\n‮​﻿\U000E0041\U000E0100\ud800 è中"
        text = telegram.format_task_closed(dict(FULL, task=hostile, avvisi=[hostile]))
        self.assertIn("&lt;b&gt;x&lt;/b&gt; &amp; &lt;a href='y'&gt;", text)
        self.assertNotIn("<a", text)
        for bad in ("\x00", "\r", "‮", "​", "﻿", "\U000E0041", "\U000E0100", "\ud800"):
            self.assertNotIn(bad, text)
        self.assertIn("è中", text)  # ordinary non-ASCII survives
        self.assertEqual(len(text.splitlines()), 7)  # an embedded CR/LF never adds a line
        tags = [t for t in text.replace("</b>", "<b>").split("<b>")[1:]]
        self.assertTrue(all("<" not in t for t in tags))  # only our own <b> tags remain

    def test_message_never_exceeds_4096_and_keeps_outcome(self):
        long_esito = "rosso & " * 2000
        warn = ["\U0001F600<&>" * 80 + str(i) for i in range(500)]
        for fn in (telegram.format_task_closed, telegram.format_batch_closed, telegram.format_daily):
            text = fn({"esito": long_esito, "task": "T" * 9000, "avvisi": warn, "parcheggiate": warn,
                       "tasks": ["A"] * 3000})
            self.assertLessEqual(u16(text), telegram.MAX_CHARS)
            self.assertIn("✅ Esito: <b>rosso &amp; rosso", text)
            self.assertRegex(text, r"\+\d+ altre\Z")
        # the "+N altre" count is exact
        text = telegram.format_task_closed({"avvisi": ["w%04d" % i + "x" * 250 for i in range(100)]})
        shown = text.count("⚠️ w")
        self.assertEqual(int(text.rsplit("+", 1)[1].split()[0]), 100 - shown)
        # boundary: warnings that fit exactly are all shown, no "+N altre"
        few = telegram.format_task_closed({"avvisi": ["a", "b", "c"]})
        self.assertNotIn("altre", few)
        self.assertEqual(few.count("⚠️"), 3)


class ChannelTests(unittest.TestCase):
    def test_pin_update_skips_when_text_unchanged(self):
        api, clock = FakeTelegramApi(), Clock()
        ch, d = channel(self, api=api, clock=clock)
        ch.pin_update("<b>uno</b>")
        self.assertEqual([c[0] for c in api.calls], ["sendMessage", "pinChatMessage"])
        clock.t += 60
        self.assertEqual(ch.pin_update("<b>uno</b>")["result"], "unchanged")
        self.assertEqual(len(api.calls), 2)
        self.assertEqual(ch.pin_update("<b>due</b>")["result"], "edited")
        self.assertEqual(api.calls[-1][0], "editMessageText")
        self.assertEqual(api.calls[-1][1]["message_id"], 101)
        clock.t += 1  # within min_edit_s: deferred, sent by the next flush once the delay is over
        self.assertEqual(ch.pin_update("<b>tre</b>")["result"], "deferred")
        self.assertEqual(len(api.calls), 3)
        ch.flush()
        self.assertEqual(len(api.calls), 3)
        clock.t += 5
        ch.flush()
        self.assertEqual(api.calls[-1][1]["text"], "<b>tre</b>")
        # a restart keeps the pinned id and the hash: same text is still unchanged
        api2 = FakeTelegramApi()
        ch2, _ = channel(self, api=api2, clock=clock, d=d)
        clock.t += 60
        self.assertEqual(ch2.pin_update("<b>tre</b>")["result"], "unchanged")
        self.assertEqual(api2.calls, [])

    def test_429_waits_retry_after(self):
        api, clock = FakeTelegramApi(), Clock()
        api.errors = [telegram.TgError(429, "Too Many Requests", 7)]
        ch, d = channel(self, api=api, clock=clock)
        self.assertEqual(ch.notify("⚠️ serve il proprietario")["result"], "queued")
        self.assertEqual(len(api.calls), 1)
        self.assertEqual(ch.status()["pending"], 1)
        clock.t += 6.9
        ch.flush()
        self.assertEqual(len(api.calls), 1)  # retry_after honoured
        # a restart in between loses nothing
        ch2, _ = channel(self, api=api, clock=clock, d=d)
        self.assertEqual(ch2.status()["pending"], 1)
        clock.t += 0.1
        ch2.flush()
        self.assertEqual(len(api.calls), 2)
        self.assertEqual(api.calls[-1][1]["text"], "⚠️ serve il proprietario")
        self.assertEqual(ch2.status()["pending"], 0)
        # bogus retry_after (huge, negative, bool, missing) is clamped, never a hang or a busy loop
        for ra in (10 ** 9, -5, True, None, "x"):
            api.errors = [telegram.TgError(429, "slow", ra)]
            ch2.notify("x")
            wait = ch2.not_before - clock.t
            self.assertTrue(1 <= wait <= telegram.RETRY_AFTER_MAX, (ra, wait))
            clock.t += telegram.RETRY_AFTER_MAX
            ch2.flush()
            self.assertEqual(ch2.status()["pending"], 0)

    def test_permanent_pin_error_backs_off_then_drops(self):
        api, clock = FakeTelegramApi(), Clock()
        api.errors = [telegram.TgError(400, "Bad Request: can't parse entities")] * telegram.MAX_TRIES
        ch, _ = channel(self, api=api, clock=clock)
        self.assertEqual(ch.pin_update("x")["result"], "queued")
        ch.flush()
        self.assertEqual(len(api.calls), 1)  # backoff: no retry on the very next tick
        for _ in range(telegram.MAX_TRIES):
            clock.t += telegram.ERROR_BACKOFF_S
            ch.flush()
        self.assertEqual(len(api.calls), telegram.MAX_TRIES)
        self.assertEqual(ch.status()["pending"], 0)

    def test_not_action_folds_into_pin(self):
        api = FakeTelegramApi()
        ch, _ = channel(self, api=api)
        ch.notify("info", action=False)
        self.assertEqual([c[0] for c in api.calls], ["sendMessage", "pinChatMessage"])

    def test_dry_run_unless_armed(self):
        api = FakeTelegramApi()
        ch, d = channel(self, armed=False, api=api)
        self.assertEqual(ch.notify("x")["result"], "dry_run")
        self.assertEqual(ch.pin_update("y")["result"], "dry_run")
        ch.flush()
        self.assertEqual(api.calls, [])
        self.assertEqual(ch.status()["pending"], 0)

    def test_token_never_in_log_output(self):
        def opener(req, timeout):
            raise urllib.error.URLError("cannot reach %s" % req.full_url)
        api = telegram.TgApi(TOKEN, "42", opener=opener)
        with self.assertRaises(telegram.TgError) as cm:
            api.call("sendMessage", {"text": "x"})
        self.assertNotIn(TOKEN, str(cm.exception))
        self.assertNotIn(TOKEN.split(":")[1], repr(api.__dict__.get("chat")))
        stream = io.StringIO()
        log = logging.getLogger("rz-test-tg-token")
        log.handlers[:] = [logging.StreamHandler(stream)]
        log.setLevel(logging.DEBUG)
        log.propagate = False
        clock = Clock()
        ch, d = channel(self, api=api, clock=clock, log=log)
        ch.notify("testo con %s dentro" % TOKEN)
        clock.t += 100
        ch.flush()
        out = stream.getvalue()
        self.assertIn("telegram", out)
        self.assertNotIn(TOKEN, out)
        for name in os.listdir(d):
            self.assertNotIn(TOKEN, support.read_text(os.path.join(d, name)), name)
        self.assertNotIn(TOKEN, json.dumps(ch.status()))
        self.assertNotIn(TOKEN, repr(api))

    def test_unreadable_state_file_starts_empty(self):
        for raw in (b"\xef\xbb\xbf{\"pin_id\": 5, \"pin_hash\": \"h\", \"outbox\": []}", b"\x00garbage", b"[1]",
                    b"{\"pin_id\": true, \"outbox\": [{\"text\": 5}]}", b"{\"outbox\": " + b"[" * 100000):
            d = support.tempdir(self)
            with open(os.path.join(d, telegram.STATE_NAME), "wb") as f:
                f.write(raw)
            ch, _ = channel(self, d=d)
            st = ch.status()
            self.assertIn(st["pending"], (0,))
        self.assertTrue(st is not None)

    def test_get_creds_env_then_registry(self):
        self.assertEqual(telegram.get_creds({"RYZHUK_TG_TOKEN": "t", "RYZHUK_TG_CHAT": "c"}, lambda: (None, None)),
                         ("t", "c"))
        self.assertEqual(telegram.get_creds({}, lambda: ("rt", "rc")), ("rt", "rc"))
        self.assertEqual(telegram.get_creds({"RYZHUK_TG_TOKEN": "t"}, lambda: (None, "rc")), ("t", "rc"))
        self.assertEqual(telegram.get_creds({}, lambda: (_ for _ in ()).throw(OSError())), (None, None))


class ModuleTests(unittest.TestCase):
    def rig(self, armed=True, dry_run=False, creds=("tok", "42")):
        d = support.tempdir(self)
        cfg = SimpleNamespace(data_dir=d, dry_run=dry_run, telegram_armed=armed, telegram_min_edit_s=5.0)
        ctx = Context(config=cfg, read_state=dict, update_state=None, dry_run=dry_run,
                      log=logging.getLogger("rz-test-tgmod"))
        api = FakeTelegramApi()
        mod = telegram.Module(api_factory=lambda tok, chat: api, creds=lambda: creds, clock=Clock())
        mod.bind(ctx)
        return mod, ctx, api

    def test_send_honours_dry_run_arm_and_pause(self):
        for armed, dry in ((False, False), (True, True), (False, True)):
            mod, ctx, api = self.rig(armed=armed, dry_run=dry)
            out = mod.handle("send", {"kind": "task_closed", "data": FULL, "action": True})
            self.assertTrue(out["dry_run"])
            self.assertIn("PV2-6", out["text"])
            mod.tick(ctx)
            self.assertEqual(api.calls, [], (armed, dry))
        mod, ctx, api = self.rig()
        ctx.paused = True
        with self.assertRaises(ipc.CommandError):
            mod.handle("send", {"kind": "daily", "data": {}})
        self.assertEqual(api.calls, [])
        ctx.paused = False
        out = mod.handle("send", {"kind": "daily", "data": {}, "action": True})
        self.assertFalse(out["dry_run"])
        self.assertEqual(api.calls[0][0], "sendMessage")

    def test_bad_arguments_are_usage_errors(self):
        mod, ctx, api = self.rig()
        for args in ({"kind": "nope"}, {"kind": "daily", "data": []}, {"kind": "daily", "action": "yes"},
                     {"kind": ["daily"]}, {}):
            with self.assertRaises(ipc.CommandError) as cm:
                mod.handle("send", args)
            self.assertEqual(cm.exception.code, 2, args)
        self.assertEqual(api.calls, [])

    def test_preview_and_send_output_redacted(self):
        mod, ctx, api = self.rig(creds=(TOKEN, "42"))
        for cmd in ("preview", "send"):
            out = mod.handle(cmd, {"kind": "task_closed", "data": dict(FULL, task="t %s" % TOKEN), "action": True})
            self.assertNotIn(TOKEN, json.dumps(out), cmd)
        self.assertNotIn(TOKEN, json.dumps([c[1] for c in api.calls]))

    def test_armed_without_credentials_fails_closed(self):
        mod, ctx, api = self.rig(creds=(None, None))
        with self.assertRaises(ipc.CommandError):
            mod.handle("send", {"kind": "daily", "data": {}})
        checks = mod.doctor_checks()
        self.assertTrue(any("FAIL" in c for c in checks), checks)
        st = mod.handle("status", {})
        self.assertFalse(st["creds"])

    def test_production_default_config_is_dry_run(self):
        d = support.tempdir(self)
        cfg_path, data = support.write_config(d, support.free_port())
        cfg = config.load(cfg_path, environ={})
        self.assertFalse(cfg.telegram_armed)
        self.assertEqual(cfg.telegram_min_edit_s, 5.0)
        for bad in ("telegram_armed = 1\n", "telegram_min_edit_s = -1\n", "telegram_min_edit_s = true\n"):
            p, _ = support.write_config(support.tempdir(self), support.free_port(), bad)
            with self.assertRaises(config.ConfigError):
                config.load(p, environ={})


class ReviewFixes(unittest.TestCase):
    """Security review of stage 6: redaction before escaping, pin_id kept on a generic 400, clamped timers, outbox
    TTL, network calls outside the daemon lock."""

    def rig(self, **kw):
        return ModuleTests.rig(self, **kw)

    def test_redaction_keeps_valid_html(self):
        mod, _ctx, _api = self.rig()
        for esito in ("password=x", "secret:x", "PASSWORD = x y"):
            text = telegram.format_task_closed(dict(FULL, esito=esito))
            out = mod.handle("preview", {"kind": "task_closed", "data": dict(FULL, esito=esito)})["text"]
            for t in (text, out):
                self.assertTrue(t.splitlines()[1].startswith("✅ Esito: <b>[REDACTED]"), t)
                self.assertTrue(t.splitlines()[1].endswith("</b>"), t)
                self.assertEqual(t.count("<b>"), t.count("</b>"), t)
                self.assertNotIn("=x", t)
                self.assertNotIn(":x", t)
        # the backstop on finished HTML (raw notify text) never swallows a tag either
        self.assertEqual(mod.channel._prep("<b>password=x</b> secret:y&amp;z"), "<b>[REDACTED]</b> [REDACTED]&amp;z")

    def test_generic_400_keeps_pin_id(self):
        api, clock = FakeTelegramApi(), Clock()
        ch, _ = channel(self, api=api, clock=clock)
        ch.pin_update("uno")
        pid = ch.pin_id
        self.assertIsNotNone(pid)
        clock.t += 60
        api.errors = [telegram.TgError(400, "Bad Request: can't parse entities")]
        self.assertEqual(ch.pin_update("due")["result"], "queued")
        self.assertEqual(ch.pin_id, pid)  # a generic 400 never orphans the pinned message
        clock.t += telegram.ERROR_BACKOFF_S + 1
        api.errors = [telegram.TgError(400, "Bad Request: message to edit not found")]
        ch.flush()
        self.assertIsNone(ch.pin_id)
        clock.t += telegram.ERROR_BACKOFF_S + 1
        ch.flush()
        self.assertEqual([c[0] for c in api.calls[-2:]], ["sendMessage", "pinChatMessage"])
        self.assertNotEqual(ch.pin_id, pid)

    def test_future_timers_clamped_on_load_and_doctor_fails(self):
        clock = Clock()
        d = support.tempdir(self)
        support.write_json(os.path.join(d, telegram.STATE_NAME),
                           {"not_before": clock.t + 10 ** 9, "last_edit": clock.t + 10 ** 9, "outbox": []})
        ch, _ = channel(self, d=d, clock=clock)
        self.assertLessEqual(ch.not_before, clock.t + telegram.RETRY_AFTER_MAX)
        self.assertLessEqual(ch.last_edit, clock.t + telegram.RETRY_AFTER_MAX)
        mod, _ctx, _api = self.rig()
        now = mod.clock()
        mod.channel.not_before = now + 10
        self.assertFalse(any("FAIL" in c for c in mod.doctor_checks()), mod.doctor_checks())
        mod.channel.not_before = now + telegram.RETRY_AFTER_MAX + 60
        self.assertTrue(any("FAIL" in c for c in mod.doctor_checks()), mod.doctor_checks())

    def test_outbox_ttl_drops_stale_messages(self):
        api, clock = FakeTelegramApi(), Clock()
        api.errors = [telegram.TgError(429, "slow", 600)]
        ch, d = channel(self, api=api, clock=clock, outbox_ttl_s=3600)
        self.assertEqual(ch.notify("vecchio")["result"], "queued")
        saved = support.read_json(os.path.join(d, telegram.STATE_NAME))
        self.assertEqual(saved["outbox"][0]["t"], clock.t)  # enqueue time persisted
        clock.t += 3601
        ch2, _ = channel(self, api=api, clock=clock, d=d, outbox_ttl_s=3600)  # restart keeps the enqueue time
        ch2.flush()
        self.assertEqual(len(api.calls), 1)  # expired: dropped, never sent late
        self.assertEqual(ch2.status()["pending"], 0)
        # within the TTL it is still sent
        api.errors = [telegram.TgError(429, "slow", 1)]
        ch2.notify("fresco")
        clock.t += 2
        ch2.flush()
        self.assertEqual(api.calls[-1][1]["text"], "fresco")
        # config: default 24h, documented in the example, bad values rejected
        p, _ = support.write_config(support.tempdir(self), support.free_port())
        self.assertEqual(config.load(p, environ={}).telegram_outbox_ttl_s, 86400.0)
        ex = config.load(os.path.join(support.RZ_DIR, "rz.example.toml"), environ={"RZ_DATA": support.tempdir(self)})
        self.assertEqual(ex.telegram_outbox_ttl_s, 86400.0)
        for bad in ("telegram_outbox_ttl_s = 0\n", "telegram_outbox_ttl_s = true\n", "telegram_outbox_ttl_s = 'x'\n"):
            p, _ = support.write_config(support.tempdir(self), support.free_port(), bad)
            with self.assertRaises(config.ConfigError):
                config.load(p, environ={})

    def test_slow_api_does_not_block_pause(self):
        import dataclasses
        import threading
        import daemon
        gate, entered = threading.Event(), threading.Event()

        class SlowApi(FakeTelegramApi):
            def call(self, method, payload):
                entered.set()
                gate.wait(10)
                return super().call(method, payload)

        api = SlowApi()
        p, _ = support.write_config(support.tempdir(self), support.free_port())
        cfg = dataclasses.replace(config.load(p, {}), telegram_armed=True, dry_run=False)
        mod = telegram.Module(api_factory=lambda tok, chat: api, creds=lambda: ("tok", "42"))
        dmn = daemon.Daemon(cfg, [mod])
        self.addCleanup(gate.set)

        def blocked(fn):
            out = []
            t = threading.Thread(target=lambda: out.append(fn()), daemon=True)
            t.start()
            t.join(3)
            return not out
        # an IPC send stuck on the network
        s = threading.Thread(target=lambda: dmn.dispatch("telegram.send", {"kind": "daily", "data": {},
                                                                           "action": True}), daemon=True)
        s.start()
        self.assertTrue(entered.wait(5))
        self.assertFalse(blocked(lambda: dmn.dispatch("pause", {})), "pause blocked by a telegram send")
        self.assertFalse(blocked(lambda: dmn.dispatch("telegram.status", {})), "status blocked by a send")
        self.assertFalse(blocked(lambda: dmn.dispatch("doctor", {})), "doctor blocked by a send")
        gate.set()
        s.join(5)
        dmn.dispatch("resume", {})
        # a tick flush stuck on the network: queue one message (429), then block the API
        api.errors = [telegram.TgError(429, "slow", 1)]
        self.assertEqual(mod.handle("send", {"kind": "daily", "data": {}, "action": True})["result"], "queued")
        mod.channel.not_before = 0.0
        gate.clear()
        entered.clear()
        tk = threading.Thread(target=dmn.tick, daemon=True)
        tk.start()
        self.assertTrue(entered.wait(5))
        self.assertFalse(blocked(lambda: dmn.dispatch("pause", {})), "pause blocked by a telegram tick")
        gate.set()
        tk.join(5)


if __name__ == "__main__":
    unittest.main()
