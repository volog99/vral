"""Claude Code `statusLine` command: read the JSON on stdin, append a numbers-only sample to usage.jsonl, print one
short Italian line. ALWAYS exits 0, even with broken input or an unwritable log. Run with `python -I`."""
import os
import sys

MAX_STDIN = 64 * 1024


def main():
    line = ""
    try:
        here = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
        if here not in sys.path:
            sys.path.insert(0, here)
        import usage
        raw = sys.stdin.buffer.read(MAX_STDIN + 1)
        s = usage.parse_statusline(raw)
        line = usage.brief_line(s)
        try:
            data = os.environ.get("RZ_DATA")
            if not data:
                import config
                data = config.load().data_dir
            usage.UsageLog(os.path.join(data, "usage.jsonl")).append(s)
        except BaseException:
            pass
    except BaseException:
        pass
    try:
        sys.stdout.buffer.write(line.encode("utf-8"))  # UTF-8 whatever the console code page is
        sys.stdout.buffer.flush()
    except BaseException:
        pass
    os._exit(0)


if __name__ == "__main__":
    main()
