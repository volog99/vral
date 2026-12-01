"""rz docs --links / --index: broken markdown links and backticked repo paths, files missing from the docs index.
Every case builds a throwaway tree under %TEMP%; the real repository is never scanned."""
import os
import pathlib
import stat
import time
import unittest
from unittest import mock

import support
import docs


def write(root, rel, text=""):
    full = os.path.join(root, *rel.split("/"))
    os.makedirs(os.path.dirname(full), exist_ok=True)
    with open(full, "w", encoding="utf-8", newline="\n") as f:
        f.write(text)


class LinksTests(unittest.TestCase):
    def setUp(self):
        self.root = support.tempdir(self)

    def scan(self):
        lines = []
        code = docs.run_links(self.root, out=lines.append)
        return code, lines

    def test_broken_markdown_link_is_reported_with_file_line_and_target(self):
        write(self.root, "docs/a.md", "intro\nsee [x](missing.md) now\n")
        code, lines = self.scan()
        self.assertEqual(1, code)
        self.assertIn("LINK docs/a.md:2 -> missing.md", lines)
        self.assertIn("LINKS FAIL 1", lines)

    def test_existing_link_is_ok_and_summary_counts_files(self):
        write(self.root, "docs/a.md", "see [x](b.md#sec) and [w](https://example.org/x.md) and [m](#top)\n")
        write(self.root, "docs/b.md", "text\n")
        code, lines = self.scan()
        self.assertEqual(0, code, lines)
        self.assertEqual(["LINKS OK 2 files"], lines)

    def test_backticked_path_with_line_suffix_is_checked_without_it(self):
        write(self.root, "src/Foo.cs", "x\n")
        write(self.root, "docs/a.md", "ok `src/Foo.cs:12-40` and `src/Foo.cs:7` and bad `src/Gone.cs:12-40`\n")
        code, lines = self.scan()
        self.assertEqual(1, code)
        self.assertEqual(["LINK docs/a.md:1 -> src/Gone.cs", "LINKS FAIL 1"], lines)

    def test_fenced_code_is_ignored(self):
        write(self.root, "docs/a.md", "```\n[x](nope.md) `src/Nope.cs`\n```\n~~~\n`src/Nope2.cs`\n~~~\n")
        code, lines = self.scan()
        self.assertEqual(0, code, lines)

    def test_placeholders_are_ignored(self):
        write(self.root, "docs/a.md", "`docs/adr/NNN.md` `docs/<x>/y.md` `docs/*.md` `docs/{a,b}.md` "
                                      "`docs/../up.md` `scripts/run x.ps1` [p](<t>.md) [q](docs/NNN.md)\n")
        code, lines = self.scan()
        self.assertEqual(0, code, lines)

    def test_excluded_trees_are_not_scanned(self):
        for rel in ("docs/archive/a.md", "docs/sources/a.md", "docs/research/research_notes/a.md",
                    ".claude/worktrees/t/a.md"):
            write(self.root, rel, "[x](gone.md) `src/Gone.cs`\n")
        write(self.root, "README.md", "fine\n")
        code, lines = self.scan()
        self.assertEqual(["LINKS OK 1 files"], lines)

    def test_design_history_and_dated_reports_are_not_scanned(self):
        for rel in ("docs/superpowers/plans/p.md", "docs/superpowers/specs/s.md", "docs/cloud-reports/r.md"):
            write(self.root, rel, "[x](gone.md) `src/Gone.cs`\n")
        write(self.root, "README.md", "fine\n")
        code, lines = self.scan()
        self.assertEqual(["LINKS OK 1 files"], lines)

    def test_scanned_trees_cover_root_claude_and_evals(self):
        write(self.root, "README.md", "[x](gone1.md)\n")
        write(self.root, ".claude/rules/r.md", "`docs/gone2.md`\n")
        write(self.root, "evals/e.md", "[x](gone3.md)\n")
        code, lines = self.scan()
        self.assertEqual(1, code)
        self.assertEqual(["LINKS FAIL 3"], lines[-1:])
        self.assertEqual(3, len([x for x in lines if x.startswith("LINK ")]))

    def test_historical_files_are_counted_not_failed(self):
        write(self.root, "CHANGELOG-DECISIONS.md", "[x](docs/moved.md)\n")
        write(self.root, "docs/process/METODO-DI-LAVORO.md", "`docs/ottimizzazione/errori.md`\n")
        code, lines = self.scan()
        self.assertEqual(0, code, lines)
        self.assertEqual(["LINKS HISTORICAL 2", "LINKS OK 2 files"], lines)

    def test_historical_count_does_not_hide_a_real_failure(self):
        write(self.root, "CHANGELOG-DECISIONS.md", "[x](docs/moved.md)\n")
        write(self.root, "docs/a.md", "[x](gone.md)\n")
        code, lines = self.scan()
        self.assertEqual(1, code)
        self.assertEqual(["LINK docs/a.md:1 -> gone.md", "LINKS HISTORICAL 1", "LINKS FAIL 1"], lines)

    def test_exemption_is_exact_path_only(self):
        write(self.root, "docs/CHANGELOG-DECISIONS.md", "[x](gone.md)\n")
        write(self.root, "docs/process/METODO-DI-LAVORO.md.bak.md", "[x](gone.md)\n")
        code, lines = self.scan()
        self.assertEqual(1, code)
        self.assertEqual(["LINKS FAIL 2"], lines[-1:])
        self.assertNotIn("LINKS HISTORICAL", " ".join(lines))

    def test_outside_repo_link_in_historical_file_still_fails(self):
        write(self.root, "CHANGELOG-DECISIONS.md", "[x](../../etc/passwd.md)\n")
        code, lines = self.scan()
        self.assertEqual(1, code)
        self.assertEqual(["LINKS FAIL 1"], lines[-1:])
        self.assertTrue(any("(outside repo)" in x for x in lines), lines)

    def test_unreadable_historical_file_still_fails(self):
        write(self.root, "CHANGELOG-DECISIONS.md", "[x](docs/moved.md)\n" * 4)
        with mock.patch.object(docs, "MAX_BYTES", 16):
            code, lines = self.scan()
        self.assertEqual(1, code)
        self.assertEqual(["LINK CHANGELOG-DECISIONS.md:1 -> (unreadable)", "LINKS FAIL 1"], lines)

    def test_unknown_top_folder_and_extensionless_paths_are_not_checked(self):
        write(self.root, "docs/a.md", "`other/x.md` `docs/process` `src/` `docs/a.md`\n")
        code, lines = self.scan()
        self.assertEqual(0, code, lines)


class HostileInputTests(unittest.TestCase):
    """Untrusted document text must never reach a filesystem probe outside the repo root."""

    def setUp(self):
        self.root = support.tempdir(self)
        self.real_root = os.path.realpath(self.root)

    def inside(self, path):
        p = os.path.normpath(os.path.join(self.real_root, str(path)))
        try:
            return os.path.commonpath([self.real_root, p]) == self.real_root
        except ValueError:
            return False

    def scan_recording(self):
        probes, lines = [], []
        real_exists, real_path_exists = os.path.exists, pathlib.Path.exists

        def rec_exists(path, *a, **k):
            probes.append(str(path))
            return real_exists(path, *a, **k)

        def rec_path_exists(self_, *a, **k):
            probes.append(str(self_))
            return real_path_exists(self_, *a, **k)

        with mock.patch("os.path.exists", rec_exists), mock.patch.object(pathlib.Path, "exists", rec_path_exists):
            code = docs.run_links(self.root, out=lines.append)
        return code, lines, probes

    def assert_outside_reported_without_probe(self, doc_text, target):
        write(self.root, "docs/a.md", doc_text)
        code, lines, probes = self.scan_recording()
        self.assertEqual(1, code, lines)
        self.assertIn("LINK docs/a.md:1 -> %s (outside repo)" % target, lines)
        self.assertEqual([], [p for p in probes if not self.inside(p)], probes)

    def test_percent_encoded_dotdot_is_decoded_before_the_check(self):
        t = "%2e%2e/%2e%2e/etc/passwd"
        self.assert_outside_reported_without_probe("[x](%s)\n" % t, t)

    def test_backslash_dotdot_is_outside(self):
        t = "..\\..\\x.md"
        self.assert_outside_reported_without_probe("[x](%s)\n" % t, t)

    def test_unc_link_is_outside(self):
        t = "\\\\host\\share\\a.md"
        self.assert_outside_reported_without_probe("[x](%s)\n" % t, t)

    def test_backticked_unc_after_known_top_is_outside(self):
        t = "docs/\\\\host\\share\\b.md"
        self.assert_outside_reported_without_probe("see `%s` now\n" % t, t)

    def test_drive_letter_is_outside(self):
        self.assert_outside_reported_without_probe("[x](C:/x.md)\n", "C:/x.md")

    def test_absolute_path_is_outside(self):
        self.assert_outside_reported_without_probe("[x](/etc/passwd)\n", "/etc/passwd")

    def test_encoded_leading_slash_is_outside(self):
        self.assert_outside_reported_without_probe("[x](%2fetc/passwd)\n", "%2fetc/passwd")

    def test_dotdot_that_leaves_the_root_is_outside_but_one_that_stays_is_not_probed_outside(self):
        write(self.root, "docs/a.md", "[x](../../up.md)\n")
        code, lines, probes = self.scan_recording()
        self.assertIn("LINK docs/a.md:1 -> ../../up.md (outside repo)", lines)
        self.assertEqual([], [p for p in probes if not self.inside(p)], probes)

    def test_reported_target_cannot_inject_lines(self):
        write(self.root, "docs/a.md", "[x](a%0aLINKS-OK.md)\n")
        code, lines, probes = self.scan_recording()
        self.assertEqual([], [ln for ln in lines if "\n" in ln or "\r" in ln], lines)
        self.assertEqual(2, len(lines), lines)


class DirectorySymlinkTests(unittest.TestCase):
    """A linked folder is never followed: a target through it is reported outside and never probed."""

    def setUp(self):
        self.root = support.tempdir(self)
        self.real_root = os.path.realpath(self.root)

    def link_dir(self, name, target):
        try:
            os.symlink(target, os.path.join(self.root, *name.split("/")), target_is_directory=True)
        except (OSError, NotImplementedError):
            self.skipTest("symlinks not available")

    def scan_recording_stats(self, link):
        """Run the scan and return (code, lines, probes): every os.stat/os.lstat/os.path.exists path that goes
        through or beyond the linked folder `link`, or lexically leaves the project root."""
        probes, lines = [], []
        real_stat, real_lstat, real_exists = os.stat, os.lstat, os.path.exists
        link_full = os.path.join(self.real_root, *link.split("/"))

        def record(path, following=True):
            try:
                p = os.path.normpath(os.path.join(self.real_root, os.fspath(path)))
            except TypeError:
                return  # a file descriptor, not a path
            if p == self.real_root or self.real_root.startswith(p.rstrip(os.sep) + os.sep):
                return  # the root itself and its ancestors: realpath(root) walks them, no document text is involved
            if p.startswith(link_full + os.sep) or not p.startswith(self.real_root + os.sep):
                probes.append(p)
            elif p == link_full and following:
                probes.append(p)  # stat/exists on the link itself resolve it onto the outside target

        def rec_stat(path, *a, **k):
            record(path)
            return real_stat(path, *a, **k)

        def rec_lstat(path, *a, **k):
            record(path, following=False)
            return real_lstat(path, *a, **k)

        def rec_exists(path, *a, **k):
            record(path)
            return real_exists(path, *a, **k)

        with mock.patch("os.stat", rec_stat), mock.patch("os.lstat", rec_lstat), mock.patch("os.path.exists", rec_exists):
            code = docs.run_links(self.root, out=lines.append)
        return code, lines, probes

    def make_outside(self):
        outside = support.tempdir(self)
        write(outside, "secret.md", "x\n")
        return outside

    def test_link_through_dir_symlink_is_outside_and_not_probed(self):
        write(self.root, "docs/a.md", "[x](out/secret.md)\n")
        self.link_dir("docs/out", self.make_outside())
        code, lines, probes = self.scan_recording_stats("docs/out")
        self.assertEqual(1, code, lines)
        self.assertIn("LINK docs/a.md:1 -> out/secret.md (outside repo)", lines)
        self.assertEqual([], probes)

    def test_ticked_path_through_dir_symlink_is_outside(self):
        write(self.root, "docs/a.md", "see `docs/out/secret.md` now\n")
        self.link_dir("docs/out", self.make_outside())
        code, lines, probes = self.scan_recording_stats("docs/out")
        self.assertEqual(1, code, lines)
        self.assertIn("LINK docs/a.md:1 -> docs/out/secret.md (outside repo)", lines)
        self.assertEqual([], probes)

    def test_junction_reparse_point_without_isjunction_is_outside_and_not_followed(self):
        """Python 3.11 has no os.path.isjunction and islink is False for a junction: lstat attributes decide."""
        write(self.root, "docs/a.md", "[x](out/secret.md)\n")
        os.makedirs(os.path.join(self.root, "docs", "out"))
        write(self.root, "docs/out/secret.md", "x\n")
        link_full = os.path.join(self.real_root, "docs", "out")
        real_lstat = os.lstat

        class Junction:
            st_mode = stat.S_IFDIR | 0o755
            st_file_attributes = stat.FILE_ATTRIBUTE_REPARSE_POINT if hasattr(stat, "FILE_ATTRIBUTE_REPARSE_POINT") else 0x400

        def fake_lstat(path, *a, **k):
            if os.path.normpath(os.fspath(path)) == link_full:
                return Junction()
            return real_lstat(path, *a, **k)

        lines = []
        with mock.patch("os.lstat", fake_lstat), mock.patch.object(os.path, "isjunction", None, create=True), \
                mock.patch.object(os.path, "islink", lambda p: False):
            code = docs.run_links(self.root, out=lines.append)
        self.assertEqual(1, code, lines)
        self.assertIn("LINK docs/a.md:1 -> out/secret.md (outside repo)", lines)

    @unittest.skipUnless(os.name == "nt", "directory junctions exist only on Windows")
    def test_real_junction_is_outside_and_not_probed(self):
        import _winapi
        write(self.root, "docs/a.md", "[x](out/secret.md)\n")
        link = os.path.join(self.root, "docs", "out")
        _winapi.CreateJunction(self.make_outside(), link)
        self.addCleanup(lambda: os.path.isdir(link) and os.rmdir(link))
        code, lines, probes = self.scan_recording_stats("docs/out")
        self.assertEqual(1, code, lines)
        self.assertIn("LINK docs/a.md:1 -> out/secret.md (outside repo)", lines)
        self.assertEqual([], probes)

    def test_scan_top_that_is_a_symlink_is_skipped(self):
        outside = self.make_outside()
        write(outside, "a.md", "[x](private-name.md)\n")
        self.link_dir("docs", outside)
        write(self.root, "README.md", "fine\n")
        opened = []
        real_read = docs._read

        def spy(path):
            opened.append(os.path.normpath(path))
            return real_read(path)

        lines = []
        with mock.patch.object(docs, "_read", spy):
            code = docs.run_links(self.root, out=lines.append)
        self.assertEqual(0, code, lines)
        self.assertEqual(["LINKS OK 1 files"], lines)
        self.assertEqual([os.path.normpath(os.path.join(self.root, "README.md"))], opened)

    def test_linked_subfolder_and_file_are_pruned_even_when_islink_is_blind(self):
        """Windows with Python 3.11: os.path.islink is False for a junction, so os.walk would descend into it."""
        outside = self.make_outside()
        write(outside, "a.md", "[x](private-name.md)\n")
        write(self.root, "docs/ok.md", "fine\n")
        self.link_dir("docs/sub", outside)
        try:
            os.symlink(os.path.join(outside, "a.md"), os.path.join(self.root, "docs", "linked.md"))
        except (OSError, NotImplementedError):
            self.skipTest("symlinks not available")
        opened = []
        real_read = docs._read

        def spy(path):
            opened.append(os.path.normpath(path))
            return real_read(path)

        lines = []
        with mock.patch.object(os.path, "islink", lambda p: False), mock.patch.object(docs, "_read", spy):
            code = docs.run_links(self.root, out=lines.append)
        self.assertEqual(0, code, lines)
        self.assertEqual(["LINKS OK 1 files"], lines)
        self.assertEqual([os.path.normpath(os.path.join(self.root, "docs", "ok.md"))], opened)

    def test_dir_symlink_inside_repo_is_also_refused(self):
        write(self.root, "docs/real/b.md", "text\n")
        write(self.root, "docs/a.md", "[x](alias/b.md)\n")
        self.link_dir("docs/alias", os.path.join(self.root, "docs", "real"))
        code, lines, probes = self.scan_recording_stats("docs/alias")
        self.assertEqual(1, code, lines)
        self.assertIn("LINK docs/a.md:1 -> alias/b.md (outside repo)", lines)
        self.assertEqual([], probes)


class FileSafetyTests(unittest.TestCase):
    def setUp(self):
        self.root = support.tempdir(self)

    def sparse(self, path, size):
        with open(path, "wb") as f:
            f.truncate(size)

    def test_symlinked_md_file_is_skipped_and_reports_nothing(self):
        outside = support.tempdir(self)
        big = os.path.join(outside, "big.md")
        self.sparse(big, docs.MAX_BYTES + 1)
        write(self.root, "docs/a.md", "fine\n")
        try:
            os.symlink(big, os.path.join(self.root, "docs", "linked.md"))
        except (OSError, NotImplementedError):
            self.skipTest("symlinks not available")
        lines = []
        self.assertEqual(0, docs.run_links(self.root, out=lines.append), lines)
        self.assertEqual(["LINKS OK 1 files"], lines)

    def test_oversize_real_file_is_unreadable(self):
        self.sparse(os.path.join(self.root, "README.md"), docs.MAX_BYTES + 1)
        lines = []
        self.assertEqual(1, docs.run_links(self.root, out=lines.append))
        self.assertIn("LINK README.md:1 -> (unreadable)", lines)

    def test_read_is_bounded_even_when_the_size_probe_lies(self):
        path = os.path.join(self.root, "x.md")
        self.sparse(path, docs.MAX_BYTES + 1)
        with mock.patch("os.path.getsize", lambda p: 0):
            with self.assertRaises(docs.DocsError):
                docs._read(path)


class LinearTimeTests(unittest.TestCase):
    def setUp(self):
        self.root = support.tempdir(self)

    def assert_fast(self, line):
        write(self.root, "docs/a.md", line + "\n")
        start = time.perf_counter()
        lines = []
        code = docs.run_links(self.root, out=lines.append)
        took = time.perf_counter() - start
        self.assertLess(took, 2.0, "took %.1fs" % took)
        self.assertEqual(0, code, lines[:3])

    def test_long_line_of_open_brackets(self):
        self.assert_fast("[" * 200000)

    def test_long_line_of_unterminated_titled_links(self):
        self.assert_fast('[x](a "' * 30000)

    def test_long_whitespace_run_inside_a_link(self):
        self.assert_fast("[x](a" + " " * 200000)

    def test_long_whitespace_run_after_a_target(self):
        self.assert_fast("[x](a" + " " * 200000 + "b")

    def test_many_broken_links_in_a_historical_file(self):
        write(self.root, "CHANGELOG-DECISIONS.md", "".join("[x](docs/g%d.md)\n" % i for i in range(40000)))
        self.assert_fast("ok")


class IndexTests(unittest.TestCase):
    def setUp(self):
        self.root = support.tempdir(self)

    def test_unindexed_file_and_folder_are_reported(self):
        write(self.root, "docs/DOCUMENTATION_INDEX.md", "| `docs/known.md` | x |\n| `docs/design/` | y |\n")
        write(self.root, "docs/known.md")
        write(self.root, "docs/orphan.md")
        write(self.root, "docs/design/d.md")
        write(self.root, "docs/lost/x.md")
        lines = []
        code = docs.run_index(self.root, out=lines.append)
        self.assertEqual(1, code)
        self.assertEqual(["UNINDEXED docs/lost", "UNINDEXED docs/orphan.md", "INDEX FAIL 2"], lines)

    def test_everything_indexed_is_ok(self):
        write(self.root, "docs/DOCUMENTATION_INDEX.md", "`docs/DOCUMENTATION_INDEX.md` `docs/k.md` `docs/f/`\n")
        write(self.root, "docs/k.md")
        write(self.root, "docs/f/z.md")
        lines = []
        self.assertEqual(0, docs.run_index(self.root, out=lines.append))
        self.assertEqual(["INDEX OK"], lines)

    def test_a_longer_name_does_not_index_a_shorter_one(self):
        write(self.root, "docs/DOCUMENTATION_INDEX.md", "`docs/plan-old.md`\n")
        write(self.root, "docs/plan.md")
        lines = []
        self.assertEqual(1, docs.run_index(self.root, out=lines.append))
        self.assertIn("UNINDEXED docs/plan.md", lines)


class CliTests(unittest.TestCase):
    def setUp(self):
        d = support.tempdir(self)
        cfg, data = support.write_config(d, support.free_port())
        self.env = support.env_for(cfg, data, support.free_port())
        self.root = support.tempdir(self)

    def test_exit_codes_and_usage(self):
        write(self.root, "docs/a.md", "[x](gone.md)\n")
        r = support.run_rz(["docs", "--links", "--repo", self.root], self.env)
        self.assertEqual(1, r.returncode, r.stderr)
        self.assertIn("LINK docs/a.md:1 -> gone.md", r.stdout)
        write(self.root, "docs/a.md", "fine\n")
        r = support.run_rz(["docs", "--links", "--repo", self.root], self.env)
        self.assertEqual(0, r.returncode, r.stderr)
        self.assertIn("LINKS OK 1 files", r.stdout)
        r = support.run_rz(["docs", "--links", "--check", "--repo", self.root], self.env)
        self.assertEqual(2, r.returncode)


if __name__ == "__main__":
    unittest.main()
