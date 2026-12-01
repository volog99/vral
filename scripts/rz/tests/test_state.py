"""StateStore: atomic write, retries, backup restore, legacy schema, batch and park rules."""
import os
import sys
import threading
import unittest
from unittest import mock

import support  # noqa: F401  (sets sys.path)
import state


def with_tasks(*ids):
    st = support.legacy_state()
    for tid in ids:
        st["task"][tid] = {"stato": "in_coda", "note": ""}
    return st


class StoreTests(unittest.TestCase):
    def setUp(self):
        self.d = support.tempdir(self)
        self.path = os.path.join(self.d, "STATO.json")
        self.store = state.StateStore(self.path)

    def raw(self):
        with open(self.path, "rb") as f:
            return f.read()

    def test_atomic_write_survives_crash_mid_write(self):
        self.store.write(support.legacy_state())
        before = self.raw()
        with mock.patch.object(state.os, "fsync", side_effect=OSError("simulated crash")):
            with self.assertRaises(OSError):
                self.store.update(lambda st: st["task"].update(X={"stato": "in_coda"}))
        self.assertEqual(before, self.raw())
        self.assertEqual([], [n for n in os.listdir(self.d) if ".tmp" in n])
        self.assertNotIn("X", self.store.read()["task"])

    def test_legacy_file_without_areas_reads_ok(self):
        support.write_json(self.path, support.legacy_state())
        st = self.store.read()
        self.assertNotIn("areas", st)
        self.assertEqual({}, state.areas(st))
        self.assertEqual([], state.gate_tasks(st, "backend"))
        after = self.store.update(lambda s: None)
        self.assertEqual(support.legacy_state()["task"], after["task"])

    def test_bom_and_crlf_file_reads_ok(self):
        text = support.read_text(os.path.join(support.FIXTURES, "legacy_STATO.json"))
        with open(self.path, "wb") as f:
            f.write(b"\xef\xbb\xbf" + text.replace("\n", "\r\n").encode("utf-8"))
        self.assertIn("Ü6", self.store.read()["task"])

    def test_replace_retries_when_reader_holds_file(self):
        self.store.write(support.legacy_state())
        real = os.replace
        calls = []

        def flaky(a, b):
            calls.append(a)
            if len(calls) < 3:
                raise PermissionError(13, "held by a reader")
            return real(a, b)

        with mock.patch.object(state.os, "replace", flaky):
            self.store.update(lambda st: st["task"].update(X={"stato": "in_coda"}))
        self.assertEqual(3, len(calls))
        self.assertIn("X", self.store.read()["task"])

    @unittest.skipUnless(sys.platform == "win32", "Windows sharing semantics")
    def test_replace_retries_with_real_open_handle(self):
        self.store.write(support.legacy_state())
        reader = open(self.path, "rb")  # no FILE_SHARE_DELETE: MoveFileEx fails while open
        threading.Timer(0.06, reader.close).start()
        self.store.update(lambda st: st["task"].update(X={"stato": "in_coda"}))
        self.assertIn("X", self.store.read()["task"])

    def test_replace_gives_up_after_five_tries(self):
        self.store.write(support.legacy_state())
        before = self.raw()
        with mock.patch.object(state.os, "replace", side_effect=PermissionError(13, "held")) as rep:
            with self.assertRaises(PermissionError):
                self.store.update(lambda st: st["task"].update(X={}))
        self.assertEqual(5, rep.call_count)
        self.assertEqual(before, self.raw())
        self.assertEqual([], [n for n in os.listdir(self.d) if ".tmp" in n])

    def test_corrupt_state_restored_from_backup(self):
        self.store.write(support.legacy_state())
        self.store.update(lambda st: st["task"].update(X={"stato": "in_coda"}))
        with open(self.path, "wb") as f:
            f.write(b'{"task": {"half')
        st = self.store.read()
        self.assertIn("B-2", st["task"])          # restored from the backup (previous version)
        self.assertNotIn("X", st["task"])
        self.assertTrue(any(".corrotto-" in n for n in os.listdir(self.d)))
        self.assertIn("B-2", support.read_json(self.path)["task"])

    def test_corrupt_without_restore_fails_closed(self):
        self.store.write(support.legacy_state())
        for bad in (b"\x00\x00", b"[]", b'{"task": []}', b"\xff\xfe junk"):
            with open(self.path, "wb") as f:
                f.write(bad)
            with self.assertRaises(state.StateCorrupt):
                self.store.read(restore=False)

    def test_corrupt_without_backup_raises(self):
        with open(self.path, "wb") as f:
            f.write(b"not json")
        with self.assertRaises(state.StateCorrupt):
            self.store.read()

    def test_oversize_file_is_corrupt(self):
        with open(self.path, "wb") as f:
            f.write(b" " * (state.MAX_STATE_BYTES + 1))
        with self.assertRaises(state.StateCorrupt):
            self.store.read(restore=False)

    def test_missing_file_raises_missing(self):
        with self.assertRaises(state.StateMissing):
            self.store.read()

    def test_write_rejects_invalid_schema(self):
        for bad in ([], {"task": []}, {"task": {}, "areas": {"nope": {}}}):
            with self.assertRaises(state.StateError):
                self.store.write(bad)
        self.assertFalse(os.path.exists(self.path))


class BatchTests(unittest.TestCase):
    def test_batch_add_refuses_fifth_task(self):
        st = with_tasks("T1", "T2", "T3", "T4", "T5")
        for tid in ("T1", "T2", "T3", "T4"):
            state.batch_add(st, "backend", tid)
        with self.assertRaises(state.StateError):
            state.batch_add(st, "backend", "T5")
        area = state.areas(st)["backend"]
        self.assertEqual(["T1", "T2", "T3", "T4"], area["tasks"])
        self.assertEqual("batch/backend", area["branch"])
        self.assertEqual("open", area["state"])
        self.assertNotIn("batch", st["task"]["T5"])

    def test_batch_add_rejects_hostile_input(self):
        st = with_tasks("T1")
        with self.assertRaises(state.StateError):
            state.batch_add(st, "nope", "T1")        # unknown area
        with self.assertRaises(state.StateError):
            state.batch_add(st, "backend", "ghost")  # unknown task
        state.batch_add(st, "backend", "T1")
        with self.assertRaises(state.StateError):
            state.batch_add(st, "backend", "T1")     # duplicate
        with self.assertRaises(state.StateError):
            state.batch_add(st, "doc", "T1")         # already in another batch
        st["areas"]["backend"]["state"] = "gating"
        st["task"]["T9"] = {"stato": "in_coda"}
        with self.assertRaises(state.StateError):
            state.batch_add(st, "backend", "T9")     # batch not open

    def test_park_excludes_task_from_batch(self):
        st = with_tasks("T1", "T2", "T3")
        for tid in ("T1", "T2", "T3"):
            state.batch_add(st, "script", tid)
        state.park(st, "T2", "flaky gate")
        self.assertEqual(["T1", "T3"], state.gate_tasks(st, "script"))
        self.assertTrue(st["task"]["T2"]["parked"])
        self.assertEqual("flaky gate", st["task"]["T2"]["park_note"])
        state.unpark(st, "T2")
        self.assertEqual(["T1", "T2", "T3"], state.gate_tasks(st, "script"))
        self.assertFalse(st["task"]["T2"]["parked"])

    def test_park_requires_note_and_known_task(self):
        st = with_tasks("T1")
        for note in ("", "   ", None, "x" * 2001):
            with self.assertRaises(state.StateError):
                state.park(st, "T1", note)
        with self.assertRaises(state.StateError):
            state.park(st, "ghost", "note")


class StoreLockTests(unittest.TestCase):
    def setUp(self):
        self.d = support.tempdir(self)
        self.path = os.path.join(self.d, "STATO.json")
        self.store = state.StateStore(self.path)

    def test_restore_from_backup_only_under_lock(self):
        self.store.write(support.legacy_state())
        self.store.update(lambda st: None)  # STATO.json.bak now holds a valid copy
        with open(self.path, "wb") as f:
            f.write(b"{bad")
        with open(self.store.lock_path, "w", encoding="ascii") as f:
            f.write("999")  # another writer holds STATO.lock
        self.store.lock_wait = 0.2
        with self.assertRaises(state.StateError) as cm:
            self.store.read()
        self.assertEqual(5, cm.exception.code)
        with open(self.path, "rb") as f:
            self.assertEqual(b"{bad", f.read())  # not restored behind the lock holder's back
        os.remove(self.store.lock_path)
        self.assertIn("B-2", self.store.read()["task"])
        self.assertFalse(os.path.exists(self.store.lock_path))


if __name__ == "__main__":
    unittest.main()
