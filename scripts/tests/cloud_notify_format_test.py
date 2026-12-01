"""Self-test for scripts/cloud-notify-format.py (stdlib, offline). Run: python -I scripts/tests/cloud_notify_format_test.py"""
import importlib.util
import os
import re
import subprocess
import sys
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
SCRIPT = os.path.join(HERE, "..", "cloud-notify-format.py")
spec = importlib.util.spec_from_file_location("fmt", SCRIPT)
fmt = importlib.util.module_from_spec(spec)
spec.loader.exec_module(fmt)
TAG = re.compile(r"<(/?)(b|i|code)>")


def balanced(s):
    stack = []
    for m in TAG.finditer(s):
        if m.group(1):
            if not stack or stack.pop() != m.group(2):
                return False
        else:
            stack.append(m.group(2))
    return not stack


class FormatTests(unittest.TestCase):
    def test_body_is_escaped_and_tags_are_ours(self):
        out = "\n".join(fmt.build("REPORT", "T<1>", "10:00", "<b>x</b> & </code> <script>"))
        self.assertNotIn("<script>", out)
        self.assertIn("&lt;script&gt;", out)
        self.assertIn("T&lt;1&gt;", out)
        self.assertTrue(balanced(out))

    def test_long_heading_with_many_code_spans_stays_balanced_per_part(self):
        body = "# " + " ".join("`c%d`" % i for i in range(400))
        parts = fmt.build("REPORT", "T1", "10:00", body)
        self.assertGreater(len(parts), 1)
        for p in parts:
            self.assertLessEqual(len(p), 4096)
            self.assertTrue(balanced(p), p[:80])

    def test_nothing_is_dropped_when_splitting(self):
        body = "\n".join("line %04d marker" % i for i in range(1200))
        text = "\n".join(fmt.build("INFO", "", "10:00", body))
        for i in range(1200):
            self.assertIn("line %04d marker" % i, text)

    def test_no_footer_only_part_after_trailing_blank_lines(self):
        body = "x" * 3600 + "\n" * 300
        parts = fmt.build("INFO", "T", "10:00", body)
        self.assertEqual(len(parts), 1)
        for p in parts:
            self.assertRegex(p, r"x{10}")

    def test_identifiers_and_failed_zero_are_not_red(self):
        out = "\n".join(fmt.build("REPORT", "T", "10:00", "Blocker_ticket_pauses_the_mission ok\nPassed 93, Failed 0."))
        self.assertNotIn("\U0001F534", out.split("\n", 2)[2])

    def test_failure_is_red(self):
        out = "\n".join(fmt.build("REPORT", "T", "10:00", "Passed 9, Failed 2"))
        self.assertIn("\U0001F534 Passed", out)

    def test_cli_ends_every_part_with_nul(self):
        r = subprocess.run([sys.executable, "-I", SCRIPT, "ACK", "T1", "10:00"], input=b"started", capture_output=True)
        self.assertEqual(r.returncode, 0)
        self.assertTrue(r.stdout.endswith(b"\0"))
        self.assertEqual(r.stdout.count(b"\0"), 1)

    def test_known_section_heading_gets_its_own_icon(self):
        out = "\n".join(fmt.build("REPORT", "T", "10:00", "## ESITO: COMPLETATO\n## SERVE DA TE\n## Altro"))
        self.assertIn("<b>\U0001F3C1 ESITO: COMPLETATO</b>", out)
        self.assertIn("<b>\U0001F449 SERVE DA TE</b>", out)
        self.assertIn("<b>\U0001F4CC Altro</b>", out)

    def test_line_with_its_own_status_emoji_is_not_marked_twice(self):
        out = "\n".join(fmt.build("REPORT", "T", "10:00", "\u2705 tutto PASS\n\U0001F7E1 resta WARN"))
        self.assertNotIn("\u2705 \u2705", out)
        self.assertNotIn("\U0001F7E1 \U0001F7E1", out)

    def test_single_message_closes_with_separator_and_task(self):
        out = fmt.build("REPORT", "T9", "10:00", "## ESITO\nok")
        self.assertEqual(len(out), 1)
        self.assertTrue(out[0].endswith(fmt.SEP + "\n<i>T9</i>"))

    def test_missing_sections_reports_required_ones(self):
        self.assertEqual(fmt.missing_sections("## ESITO: ok\n## SERVE DA TE\nx"), [])
        self.assertEqual(fmt.missing_sections("## Altro\nx"), ["ESITO", "SERVE DA TE"])


if __name__ == "__main__":
    unittest.main()
