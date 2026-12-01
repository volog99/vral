"""stato.py (the rz wrapper over state.StateStore) must print exactly what the legacy stato.py printed.

fixtures/legacy_expected.json was produced by fixtures/make_legacy_expected.py with the ORIGINAL stato.py
(sessions dir, md5 5db9c5e67a9db528193b69d7cf0aab11) on a temp copy of fixtures/legacy_STATO.json."""
import os
import shutil
import unittest

import support
import compat_cases

WRAPPER = os.path.join(support.RZ_DIR, "stato.py")


def expected():
    return support.read_json(os.path.join(support.FIXTURES, "legacy_expected.json"))


class CompatTests(unittest.TestCase):
    def fresh(self):
        d = support.tempdir(self)
        shutil.copy(os.path.join(support.FIXTURES, "legacy_STATO.json"), os.path.join(d, "STATO.json"))
        return d

    def assertSameRuns(self, want, got):
        self.assertEqual(len(want), len(got))
        for w, g in zip(want, got):
            self.assertEqual((w["rc"], w["stdout"], w["stderr"]), (g["rc"], g["stdout"], g["stderr"]), w["argv"])

    def test_stato_list_json_matches_legacy_fixture(self):
        d = self.fresh()
        got = compat_cases.run_sequence(WRAPPER, d, compat_cases.READ_ONLY)
        self.assertSameRuns(expected()["read_only"], got)

    def test_stato_mutations_match_legacy_fixture(self):
        d = self.fresh()
        got = compat_cases.run_sequence(WRAPPER, d, compat_cases.SEQUENCE)
        self.assertSameRuns(expected()["sequence"], got)
        final = support.read_json(os.path.join(d, "STATO.json"))["task"]["NEW1"]
        self.assertEqual(compat_cases.scrub(expected()["final_task"]), compat_cases.scrub(final))

    def test_wrapper_without_data_dir_fails_closed(self):
        env = {k: v for k, v in os.environ.items() if not k.startswith(("RYZHUK_", "RZ_"))}
        d = support.tempdir(self)
        env["RZ_CONFIG"] = os.path.join(d, "missing.toml")
        import subprocess
        import sys
        r = subprocess.run([sys.executable, "-I", WRAPPER, "list"], capture_output=True, text=True,
                           encoding="utf-8", errors="replace", env=env, timeout=60, stdin=subprocess.DEVNULL)
        self.assertEqual(2, r.returncode, r.stdout + r.stderr)
        self.assertEqual([], os.listdir(d))

    def test_corrupt_state_keeps_legacy_exit_4(self):
        d = self.fresh()
        with open(os.path.join(d, "STATO.json"), "wb") as f:
            f.write(b"{broken")
        got = compat_cases.run_sequence(WRAPPER, d, [["list"]])[0]
        self.assertEqual(4, got["rc"])
        self.assertIn("STATO.json corrupt; copy kept at STATO.json.corrotto-", got["stdout"])


if __name__ == "__main__":
    unittest.main()
