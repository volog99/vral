"""Self-test for scripts/docs-search.py. Run: python -I scripts/tests/docs_search_test.py
Works on a throwaway temp dir and temp DB only; no network."""
import os
import subprocess
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
SCRIPT = os.environ.get("DOCS_SEARCH_SCRIPT") or os.path.join(os.path.dirname(HERE), "docs-search.py")
FAKE_TOKEN = "ghp_" + "a" * 36


def write(path, text):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8") as fh:
        fh.write(text)


class DocsSearchTest(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        t = self.tmp.name
        self.repo = os.path.join(t, "repo")
        self.sessions = os.path.join(t, "sessions")
        self.memory = os.path.join(t, "memory")
        self.db = os.path.join(t, "idx", "docs.sqlite")
        write(os.path.join(self.repo, "docs", "a.md"),
              "# Title\n\nintro line\n\n## Alpha section\nfirst\nthe zebrafoo phrase lives here\nlast\n")
        write(os.path.join(self.repo, "docs", "leak.md"),
              "# Leak\nplanted %s inside a note about quokkaleak\nBearer abcdef123456 quokkaleak\n" % FAKE_TOKEN)
        write(os.path.join(self.repo, "docs", "secret.md"), "# S\nhidden pangolinsecret\n")
        write(os.path.join(self.repo, "docs", "app.log"), "pangolinlog\n")
        write(os.path.join(self.repo, "docs", "ryzhukai.net", "x.md"), "# X\npangolinforeign\n")
        write(os.path.join(self.repo, "docs", "many.md"),
              "".join("# H%d\nmanyhits entry %d\n" % (i, i) for i in range(30)))
        write(os.path.join(self.repo, "docs", "long.md"),
              "# Long\n" + "".join("filler %d\n" % i for i in range(100)) + "deepneedle here\n")
        write(os.path.join(self.sessions, "note.txt"), "session note about wombatsess\n")
        write(os.path.join(self.memory, "m.md"), "# Mem\nmemory fact about wombatmem\n")
        self.extra = ["sessions:" + self.sessions, "memory:" + self.memory]

    def tearDown(self):
        self.tmp.cleanup()

    def run_cli(self, *args):
        base = [sys.executable, "-I", SCRIPT]
        cmd = base + [args[0], "--repo", self.repo, "--db", self.db]
        for e in self.extra:
            cmd += ["--extra-root", e]
        cmd += list(args[1:])
        return subprocess.run(cmd, capture_output=True, text=True, timeout=60)

    def q(self, terms, *more):
        r = self.run_cli("query", terms, *more)
        self.assertEqual(r.returncode, 0, r.stdout + r.stderr)
        return r.stdout

    def test_finds_phrase_with_path_and_line(self):
        out = self.q("zebrafoo")
        self.assertIn("docs/a.md:7  [Alpha section]", out)

    def test_long_section_window_line(self):
        out = self.q("deepneedle")
        self.assertIn("docs/long.md:102", out)

    def test_area_filter(self):
        self.assertIn("wombatsess", self.q("wombatsess", "--area", "sessions"))
        self.assertIn("no hits", self.q("wombatsess", "--area", "docs"))
        self.assertIn("wombatmem", self.q("wombatmem", "--area", "memory"))
        self.assertIn("no hits", self.q("wombatmem", "--area", "sessions"))
        self.assertIn("wombatmem", self.q("wombatmem", "--area", "all"))

    def test_limit_and_output_cap(self):
        out = self.q("manyhits", "--limit", "3")
        self.assertEqual(len(out.strip().splitlines()), 3)
        for i in range(40):
            write(os.path.join(self.repo, "docs", "cap%d.md" % i),
                  "# Cap heading number %d\ncapword %s\n" % (i, "filler " * 40))
        self.run_cli("build")
        out = self.q("capword", "--limit", "500")
        self.assertGreater(len(out), 3000)  # many long hits were available
        self.assertLessEqual(len(out), 3500)

    def test_snippet_length(self):
        write(os.path.join(self.repo, "docs", "wide.md"), "# W\nwidephrase " + "word " * 100 + "\n")
        out = self.q("widephrase")
        for line in out.splitlines():
            self.assertLessEqual(len(line.split("  ", 2)[2]), 160)

    def test_masks_fake_token(self):
        out = self.q("quokkaleak")
        self.assertIn("quokkaleak", out)
        self.assertNotIn(FAKE_TOKEN, out)
        self.assertNotIn("a" * 20, out)
        self.assertNotIn("abcdef123456", out)

    def test_refuses_secret_named_and_excluded_files(self):
        for term in ("pangolinsecret", "pangolinlog", "pangolinforeign"):
            self.assertIn("no hits", self.q(term), term)

    def test_operator_and_quote_in_query(self):
        for bad in ['zebrafoo" OR', "zebrafoo AND NOT (", "a* NEAR b", '"', "col:zebrafoo", "-", "'; DROP TABLE chunks;--"]:
            r = self.run_cli("query", bad)
            self.assertEqual(r.returncode, 0, "%r -> %s" % (bad, r.stdout + r.stderr))
            self.assertNotIn("Traceback", r.stderr)
        self.assertIn("zebrafoo", self.q('"zebrafoo"'))
        # table still intact after the injection attempt
        self.assertIn("zebrafoo", self.q("zebrafoo"))

    def test_build_summary_incremental_and_auto_build(self):
        self.assertFalse(os.path.exists(self.db))
        self.q("zebrafoo")  # auto-build
        self.assertTrue(os.path.exists(self.db))
        r = self.run_cli("build")
        self.assertRegex(r.stdout.strip(), r"^docs-search build: files=\d+ chunks=\d+ changed=0 seconds=[\d.]+$")
        self.assertEqual(len(r.stdout.strip().splitlines()), 1)
        write(os.path.join(self.repo, "docs", "a.md"), "# T\nnewcontent harpyfresh\n")
        r = self.run_cli("build")
        self.assertIn("changed=1", r.stdout)
        self.assertIn("harpyfresh", self.q("harpyfresh"))
        self.assertIn("no hits", self.q("zebrafoo"))

    def test_refuses_real_data_dir(self):
        local = os.environ.get("LOCALAPPDATA")
        if not local:
            self.skipTest("no LOCALAPPDATA")
        bad = os.path.join(local, "RyzhukAssistant", "docs-index", "docs.sqlite")
        r = subprocess.run([sys.executable, "-I", SCRIPT, "build", "--repo", self.repo, "--db", bad,
                            "--extra-root", "sessions:" + self.sessions], capture_output=True, text=True, timeout=60)
        self.assertNotEqual(r.returncode, 0)
        self.assertFalse(os.path.exists(bad))


if __name__ == "__main__":
    unittest.main(verbosity=2)
