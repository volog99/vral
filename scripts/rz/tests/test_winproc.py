"""winproc: process identity pinned by handle (pid reuse) and job objects with KILL_ON_JOB_CLOSE.
Only throwaway child processes started by this test are touched (python -I -c sleep); nothing else is ever killed."""
import os
import subprocess
import sys
import time
import unittest

import support  # noqa: F401  (adds the rz dir to sys.path)
import winproc

WIN = os.name == "nt"
SLEEPER = [sys.executable, "-I", "-c", "import time; time.sleep(60)"]


def _wait_dead(pid, created, timeout=10.0):
    end = time.time() + timeout
    while time.time() < end:
        if not winproc.alive(pid, created):
            return True
        time.sleep(0.05)
    return False


@unittest.skipUnless(WIN, "Windows only")
class Identity(unittest.TestCase):
    def child(self):
        p = subprocess.Popen(SLEEPER, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        self.addCleanup(p.wait, 10)
        self.addCleanup(lambda: p.poll() is None and p.kill())
        return p

    def test_start_time_matches_child_creation(self):
        t0 = time.time()
        p = self.child()
        got = winproc.start_time(p.pid)
        self.assertIsNotNone(got)
        self.assertLess(abs(got - t0), 5.0)

    def test_start_time_none_for_invalid_pid(self):
        for bad in (None, True, -1, 0, 4, "123", 2 ** 40):
            self.assertIsNone(winproc.start_time(bad), bad)

    def test_pin_refuses_wrong_start_time(self):
        p = self.child()
        created = winproc.start_time(p.pid)
        with self.assertRaises(winproc.IdentityError):
            with winproc.pin(p.pid, created - 100):
                pass
        with self.assertRaises(winproc.IdentityError):
            with winproc.pin(p.pid, None):  # absent fact: not proven, refused
                pass

    def test_pin_refuses_exited_process(self):
        p = self.child()
        created = winproc.start_time(p.pid)
        p.kill()
        p.wait(10)  # Popen still holds the handle: same pid, same start time, but no longer running
        with self.assertRaises(winproc.IdentityError):
            with winproc.pin(p.pid, created):
                pass

    def test_pinned_taskkill_never_runs_taskkill_when_identity_differs(self):
        p = self.child()
        created = winproc.start_time(p.pid)
        calls = []
        runner = lambda argv, **kw: calls.append(argv) or subprocess.CompletedProcess(argv, 0)
        self.assertFalse(winproc.pinned_taskkill(p.pid, created + 50, runner=runner))
        self.assertFalse(winproc.pinned_taskkill(p.pid, None, runner=runner))
        self.assertEqual(calls, [])
        self.assertIsNone(p.poll())

    def test_pinned_taskkill_holds_handle_while_taskkill_runs(self):
        p = self.child()
        created = winproc.start_time(p.pid)
        seen = []

        def runner(argv, **kw):
            seen.append((argv[1:], winproc.alive(p.pid, created)))
            return subprocess.CompletedProcess(argv, 0)
        self.assertTrue(winproc.pinned_taskkill(p.pid, created, runner=runner))
        self.assertEqual(seen, [(["/PID", str(p.pid), "/T", "/F"], True)])
        self.assertTrue(os.path.isabs(winproc.taskkill_exe()))

    def test_terminate_verified_kills_only_the_matching_process(self):
        p = self.child()
        created = winproc.start_time(p.pid)
        self.assertFalse(winproc.terminate_verified(p.pid, created - 30))
        self.assertIsNone(p.poll())
        self.assertTrue(winproc.terminate_verified(p.pid, created))
        self.assertTrue(_wait_dead(p.pid, created))


@unittest.skipUnless(WIN, "Windows only")
class Jobs(unittest.TestCase):
    def test_start_in_job_resumes_the_suspended_child(self):
        proc, job = winproc.start_in_job([sys.executable, "-I", "-c", "import sys; sys.stdout.buffer.write('h\\u00e9llo'.encode('utf-8'))"], stdout=subprocess.PIPE)
        self.addCleanup(job.close)
        out, _ = proc.communicate(timeout=30)
        self.assertEqual(proc.returncode, 0)
        self.assertEqual(out.decode("utf-8", "replace").strip(), "héllo")

    def test_job_close_kills_child_and_grandchild(self):
        code = ("import subprocess, sys, time; "
                "g = subprocess.Popen([sys.executable, '-I', '-c', 'import time; time.sleep(60)']); "
                "print(g.pid, flush=True); time.sleep(60)")
        proc, job = winproc.start_in_job([sys.executable, "-I", "-c", code], stdout=subprocess.PIPE)
        self.addCleanup(lambda: proc.poll() is None and proc.kill())
        gpid = int(proc.stdout.readline().decode().strip())
        gcreated = winproc.start_time(gpid)
        ccreated = winproc.start_time(proc.pid)
        self.assertTrue(winproc.alive(gpid, gcreated))
        job.close()
        self.assertTrue(_wait_dead(proc.pid, ccreated))
        self.assertTrue(_wait_dead(gpid, gcreated))
        job.close()  # idempotent

    def owner(self, mode):
        """A stand-in for the rz daemon: starts a throwaway sleeper with start_in_job, optionally releases the job
        (the 'launch recorded' step), prints pid + start time and exits WITHOUT job.close (as a crash/stop/logoff)."""
        code = ("import os, subprocess, sys; sys.path.insert(0, sys.argv[1]); import winproc; "
                "p, job = winproc.start_in_job([sys.executable, '-I', '-c', 'import time; time.sleep(60)'], "
                "stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL); "
                "sys.argv[2] == 'release' and job.release(); "
                "print(p.pid, repr(winproc.start_time(p.pid)), flush=True); os._exit(0)")
        out = subprocess.run([sys.executable, "-I", "-c", code, support.RZ_DIR, mode], capture_output=True, timeout=60)
        self.assertEqual(out.returncode, 0, out.stderr.decode("utf-8", "replace"))
        pid, created = out.stdout.decode().split()
        pid, created = int(pid), float(created)
        self.addCleanup(winproc.terminate_verified, pid, created)  # only the proven sleeper we started
        return pid, created

    def test_released_job_survives_owner_exit(self):
        pid, created = self.owner("release")
        self.assertFalse(_wait_dead(pid, created, timeout=1.5), "a recorded launch must outlive the rz process")
        self.assertTrue(winproc.terminate_verified(pid, created))

    def test_unreleased_job_kills_on_owner_exit(self):
        pid, created = self.owner("keep")
        self.assertTrue(_wait_dead(pid, created), "the launch window keeps kill-on-close")

    def test_release_is_idempotent_and_close_after_release_does_not_kill(self):
        proc, job = winproc.start_in_job(SLEEPER, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        created = winproc.start_time(proc.pid)
        self.addCleanup(lambda: proc.poll() is None and proc.kill())
        job.release()
        job.release()
        job.close()
        self.assertFalse(_wait_dead(proc.pid, created, timeout=1.0))

    def test_start_in_job_bad_argv_raises_and_leaks_nothing(self):
        with self.assertRaises(OSError):
            winproc.start_in_job([os.path.join(support.RZ_DIR, "no-such-exe-ü.exe")])
        with self.assertRaises(ValueError):
            winproc.start_in_job("python -c 1")  # a command string is never accepted


class NotWindows(unittest.TestCase):
    def test_alive_and_start_time_fail_closed_on_bad_input(self):
        self.assertFalse(winproc.alive(None, 1.0))
        self.assertFalse(winproc.alive(os.getpid(), None))


if __name__ == "__main__":
    unittest.main()
