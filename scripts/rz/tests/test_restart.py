"""rz doctor --restart: pre-flight check before the v2 restart. Pure function with a fake brief linter + CLI runs
on a throwaway state file (no daemon, no real data dir)."""
import copy
import os
import unittest

import support
from modules import liveness

GOOD_TASK = {"stato": "in_coda", "area": "src", "tipo": "normale", "file_dichiarati": ["src/A.cs"], "brief": "b1.md"}


def good_state():
    return {"versione": 1, "process_version": 2,
            "ripartenza": {"moduli_concordati": ["ram"], "moduli_provati": ["ram"],
                           "vecchi_script": {"guardiano_ram.py": {"modulo": "ram", "attivo": False}},
                           "ram_baseline": {"free_mb": 9000}},
            "task": {"T1": copy.deepcopy(GOOD_TASK)}}


def lint_ok(path):
    return (True, "BRIEF OK")


def run(st, armed=("ram",), lint=lint_ok):
    return liveness.restart_check(st, armed, lint)


class RestartCheck(unittest.TestCase):
    def test_complete_state_is_ready(self):
        self.assertEqual([], run(good_state())[0])

    def test_process_version_must_be_2(self):
        st = good_state()
        st["process_version"] = 1
        self.assertTrue(any("process_version" in r for r in run(st)[0]))

    def test_armed_module_outside_agreed_list(self):
        self.assertTrue(any("telegram" in r and "armato" in r for r in run(good_state(), armed=("ram", "telegram"))[0]))

    def test_old_script_active_for_proven_module(self):
        st = good_state()
        st["ripartenza"]["vecchi_script"]["guardiano_ram.py"]["attivo"] = True
        self.assertTrue(any("guardiano_ram.py" in r for r in run(st)[0]))
        st["ripartenza"]["moduli_provati"] = []  # not proven yet: the old script may stay on
        self.assertEqual([], run(st)[0])

    def test_missing_ram_baseline(self):
        st = good_state()
        del st["ripartenza"]["ram_baseline"]
        self.assertTrue(any("baseline" in r for r in run(st)[0]))

    def test_queued_task_without_area_type_files(self):
        st = good_state()
        st["task"]["T1"].pop("area")
        st["task"]["T2"] = dict(GOOD_TASK, file_dichiarati=[])
        st["task"]["T3"] = dict(GOOD_TASK)
        del st["task"]["T3"]["tipo"]
        out = "\n".join(run(st)[0])
        self.assertIn("T1: manca area", out)
        self.assertIn("T2: nessun file dichiarato", out)
        self.assertIn("T3: manca tipo", out)

    def test_invalid_brief_and_missing_brief(self):
        st = good_state()
        st["task"]["T2"] = dict(GOOD_TASK)
        del st["task"]["T2"]["brief"]
        out = "\n".join(run(st, lint=lambda p: (False, "BRIEF FAIL x"))[0])
        self.assertIn("T1: brief non valido", out)
        self.assertIn("T2: manca brief", out)

    def test_non_queued_tasks_ignored(self):
        st = good_state()
        st["task"]["OLD"] = {"stato": "chiusa"}
        self.assertEqual([], run(st)[0])

    def test_parked_task_is_not_checked(self):
        st = good_state()
        st["task"]["P1"] = {"stato": "in_coda", "parked": True}  # never launched: the daemon skips it
        self.assertEqual([], run(st)[0])
        st["task"]["P1"]["parked"] = False
        self.assertIn("P1: manca area", "\n".join(run(st)[0]))

    def test_parked_tasks_are_listed_as_not_checked(self):
        st = good_state()
        st["task"]["P1"] = {"stato": "in_coda", "parked": True}
        code, lines = liveness.restart_report(st, ("ram",), lint_ok)
        self.assertEqual(0, code)
        self.assertIn("parcheggiate, non controllate: P1", lines)

    def test_folded_and_duplicate_ids(self):
        st = good_state()
        st["task"]["T2"] = dict(GOOD_TASK, piegata_in="T1")
        st["task"]["T3"] = dict(GOOD_TASK, id="T1")
        out = "\n".join(run(st)[0])
        self.assertIn("T2: piegata in T1", out)
        self.assertIn("id doppio", out)

    def test_android_listed_apart_not_a_reason(self):
        st = good_state()
        st["task"]["K1"] = {"stato": "in_coda", "area": "android"}
        reasons, apart = run(st)
        self.assertEqual([], reasons)
        self.assertEqual(["K1"], apart)


class RestartCli(unittest.TestCase):
    def test_cli_exit_codes(self):
        d = support.tempdir(self)
        port = support.free_port()
        cfg, data = support.write_config(d, port)
        env = support.env_for(cfg, data, port)
        st = good_state()
        sp = os.path.join(d, "STATO.json")
        st["task"] = {"T1": {"stato": "in_coda"}}
        support.write_json(sp, st)
        r = support.run_rz(["doctor", "--restart", "--state", sp], env)
        self.assertEqual(1, r.returncode, r.stdout + r.stderr)
        self.assertIn("NOT READY", r.stdout)
        self.assertIn("T1: manca area", r.stdout)
        st["task"] = {}
        support.write_json(sp, st)
        r = support.run_rz(["doctor", "--restart", "--state", sp], env)
        self.assertEqual(0, r.returncode, r.stdout + r.stderr)
        self.assertIn("READY", r.stdout)


if __name__ == "__main__":
    unittest.main()
