"""rz CLI. Talks to the daemon on loopback; never writes STATO.json itself.

Exit codes: 0 ok, 1 command failed / check stale, 2 usage, config error or daemon not running, 3 another daemon holds
the lock (serve). Local commands (no daemon): serve, docs, metrics --state.
"""
import argparse
import json
import os
import re
import sys
import time
from datetime import date

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)  # python -I: make the sibling modules importable

import config  # noqa: E402
import docs  # noqa: E402
import ipc  # noqa: E402
import metrics  # noqa: E402
import state  # noqa: E402

JOB_POLL_S = 2.0


def _since(text):
    if not re.fullmatch(r"\d{4}-\d{2}-\d{2}", text or ""):
        raise argparse.ArgumentTypeError("expected YYYY-MM-DD")
    try:
        return date.fromisoformat(text)
    except ValueError:
        raise argparse.ArgumentTypeError("expected YYYY-MM-DD") from None


def build_parser():
    p = argparse.ArgumentParser(prog="rz")
    s = p.add_subparsers(dest="cmd", required=True)
    st = s.add_parser("status")
    st.add_argument("--json", action="store_true")
    for name in ("pause", "resume", "queue", "stop", "serve"):
        s.add_parser(name)
    dc = s.add_parser("doctor")
    dc.add_argument("--restart", action="store_true", help="pre-flight check for the process v2 restart (offline)")
    dc.add_argument("--state", help="with --restart: STATO.json to check (default: the configured one)")
    pk = s.add_parser("park")
    pk.add_argument("task")
    pk.add_argument("--note", required=True)
    up = s.add_parser("unpark")
    up.add_argument("task")
    lg = s.add_parser("log")
    lgs = lg.add_subparsers(dest="logcmd", required=True)
    lt = lgs.add_parser("tail")
    lt.add_argument("-n", "--lines", type=int, default=50)
    dc = s.add_parser("docs")
    g = dc.add_mutually_exclusive_group(required=True)
    g.add_argument("--write", action="store_true")
    g.add_argument("--check", action="store_true")
    g.add_argument("--links", action="store_true", help="broken markdown links / repo paths in the docs")
    g.add_argument("--index", action="store_true", help="docs/ entries missing from DOCUMENTATION_INDEX.md")
    dc.add_argument("--repo")
    rm = s.add_parser("ram")
    rms = rm.add_subparsers(dest="ramcmd", required=True)
    rms.add_parser("status")
    rms.add_parser("leaks")
    rms.add_parser("baseline").add_argument("task")
    rr = rms.add_parser("release")
    rr.add_argument("task")
    rr.add_argument("--dry-run", action="store_true")
    mt = s.add_parser("metrics")
    mt.add_argument("--since", type=_since, required=True)
    mt.add_argument("--state", help="read this STATO.json copy instead of asking the daemon")
    la = s.add_parser("launch", help="launch a task window through launch-rc.ps1 (DRY-RUN unless armed)")
    la.add_argument("id", nargs="?")
    la.add_argument("--next", action="store_true", help="the next in_coda task of the open area without file overlap")
    la.add_argument("--title")
    la.add_argument("--prompt")
    la.add_argument("--model", default="sonnet")
    la.add_argument("--cwd")
    la.add_argument("--dry-run", action="store_true")
    cl = s.add_parser("clean", help="two-phase: without --code it previews and prints a one-use code")
    cls_ = cl.add_subparsers(dest="cleancmd", required=True)
    ct = cls_.add_parser("task")
    ct.add_argument("task")
    for x in (ct, cls_.add_parser("windows")):
        x.add_argument("--dry-run", action="store_true")
        x.add_argument("--code")
    s.add_parser("watchdog", help="one pass for the external scheduled task: restart rz if it does not answer")
    bt = s.add_parser("batch")
    bts = bt.add_subparsers(dest="batchcmd", required=True)
    bm = bts.add_parser("merge")
    bm.add_argument("task")
    bm.add_argument("area", choices=state.AREAS)
    bm.add_argument("--reviews", nargs="+", help="review files of the task (one must say APPROVE)")
    bs_ = bts.add_parser("secreview", help="record the security review file of batch/<area> (Verdict APPROVE|BLOCK, Head = batch head)")
    bs_.add_argument("area", choices=state.AREAS)
    bs_.add_argument("--review", required=True, help="<reviews_dir>/batch-<area>/review-batch-<area>-<reviewer>.md")
    bo = bts.add_parser("overlap")
    bo.add_argument("tasks", nargs="+")
    bc = bts.add_parser("close")
    bc.add_argument("area", choices=state.AREAS)
    bc.add_argument("--dry-run", action="store_true")
    co = s.add_parser("cost", help="token and cost per task from the transcripts (estimates, never a cap)")
    cos = co.add_subparsers(dest="costcmd", required=True)
    cst = cos.add_parser("status")
    cst.add_argument("--since", type=_since)
    cst.add_argument("--json", action="store_true")
    cos.add_parser("usage")
    csr = cos.add_parser("sources")
    csr.add_argument("--since", type=_since, required=True)
    cpr = cos.add_parser("propose")
    cpr.add_argument("--accept", action="store_true")
    tg =s.add_parser("telegram")
    tg.add_subparsers(dest="tgcmd", required=True).add_parser("status")
    gt = s.add_parser("gate")
    gts = gt.add_subparsers(dest="gatecmd", required=True)
    gp = gts.add_parser("prove")
    gp.add_argument("task")
    gp.add_argument("--tree", required=True, help="the task worktree, rebased on batch/<area>")
    tc = argparse.ArgumentParser(add_help=False)
    tc.add_argument("--confirm", dest="code", help="one-use code printed by the first call")
    tc.add_argument("--type", dest="obj", help="the exact object name (branch, pid, field, token)")
    tc.add_argument("--why", help="reason written to the audit register")
    gi = s.add_parser("git", help="level 4, two-phase: push | force-push | branch-delete")
    gis = gi.add_subparsers(dest="gitcmd", required=True)
    for n in ("push", "force-push", "branch-delete"):
        gis.add_parser(n, parents=[tc]).add_argument("branch")
    s.add_parser("kill", parents=[tc], help="level 4, two-phase").add_argument("pid", type=int)
    so = s.add_parser("stato")
    ss = so.add_subparsers(dest="statocmd", required=True).add_parser("set", parents=[tc], help="level 4, two-phase")
    ss.add_argument("field")
    ss.add_argument("value")
    tk = s.add_parser("token")
    tk.add_subparsers(dest="tokencmd", required=True).add_parser("rotate", parents=[tc], help="level 4, two-phase")
    au = s.add_parser("auto", help="automations registry: list | status <id> | run <id> | mode <id> <modalita> --why")
    aus = au.add_subparsers(dest="autocmd", required=True)
    aus.add_parser("list")
    aus.add_parser("status").add_argument("id")
    ar = aus.add_parser("run")
    ar.add_argument("id")
    ar.add_argument("--why", default="")
    am = aus.add_parser("mode")
    am.add_argument("id")
    am.add_argument("modalita", choices=("spenta", "prova", "armata"))
    am.add_argument("--why", required=True)
    am.add_argument("--confirm", dest="code", help="one-use code printed by the first call (destructive entries)")
    s.add_parser("panel", help="print the one-use panel address").add_argument("--open", action="store_true")
    return p


def _terminal(cfg, args):
    if args.cmd == "git":
        name, a, again = "git." + args.gitcmd, {"branch": args.branch}, "git %s %s" % (args.gitcmd, args.branch)
    elif args.cmd == "kill":
        name, a, again = "kill", {"pid": args.pid, "_caller_pid": os.getpid()}, "kill %d" % args.pid
    elif args.cmd == "stato":
        name, a, again = "stato.set", {"field": args.field, "value": args.value}, "stato set %s <valore>" % args.field
    else:
        name, a, again = "token.rotate", {}, "token rotate"
    if args.code is not None:
        a.update(code=args.code, type=args.obj, why=args.why)
    data = _ask(cfg, name, a, timeout=180.0)
    for line in data.get("preview") or []:
        print("  " + metrics.safe(line))
    mode = data.get("mode")
    if mode == "dry-run":
        print("dry-run: nothing done (rz is not armed)")
    elif mode == "confirm":
        # level 4: the owner types the exact object name (branch, process name, field, token) read in the preview;
        # the hint never pre-fills it, so a copy-paste is not a confirmation
        print("confirm within %s s: rz %s --confirm %s --type <nome esatto dall'anteprima> --why \"<motivo>\"" % (
            data.get("expires_in"), metrics.safe(again), metrics.safe(data.get("code"))))
    else:
        print("done")
        if data.get("token"):
            print("new token (shown once, never logged): %s" % data["token"])
    return 0


def _print_clean(data, args):
    print("%s %s: %s" % (data.get("action"), metrics.safe(data.get("target")), data.get("mode")))
    for t in data.get("planned") or []:
        print("  plan pid %s %s (%s, task %s)" % (t["pid"], metrics.safe(t["name"]), t["kind"], metrics.safe(t["task"])))
    for key in ("warnings", "reasons"):
        for w in data.get(key) or []:
            print("  %s: %s" % (key[:-1], metrics.safe(w)))
    if data.get("closed"):
        print("  closed: %s" % ", ".join(str(p) for p in data["closed"]))
    if data.get("code"):
        target = " %s" % metrics.safe(args.task) if args.cleancmd == "task" else ""
        print("confirm within %s s: rz clean %s%s --code %s" % (data.get("expires_in"), args.cleancmd, target,
                                                                 metrics.safe(data["code"])))


def _watchdog(cfg):
    import subprocess
    from modules import liveness

    def probe():
        try:
            _ask(cfg, "status")
            return True
        except (ipc.IpcError, ipc.CommandError):
            return False

    def start():
        flags = 0x00000008 | 0x00000200 | 0x08000000  # DETACHED_PROCESS | NEW_PROCESS_GROUP | CREATE_NO_WINDOW
        subprocess.Popen([sys.executable, "-I", HERE, "serve"], stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL,
                         stderr=subprocess.DEVNULL, close_fds=True, creationflags=flags if os.name == "nt" else 0)
        return True
    out = liveness.watchdog_once(probe, start, os.path.join(cfg.data_dir, "watchdog.json"))
    print("watchdog: %s" % out)
    return 0 if out in ("ok", "restarted") else 1


def _err(msg, code):
    print("rz: %s" % msg, file=sys.stderr)
    return code


def _ask(cfg, name, args=None, timeout=15.0):
    tok = ipc.read_token(cfg.data_dir)
    ans = ipc.call(cfg.port, tok, name, args or {}, timeout=timeout)
    if not ans.get("ok"):
        raise ipc.CommandError(ans.get("error") or "failed", 2 if ans.get("code") == 2 else 1)
    return ans.get("data") or {}


def _gate(cfg, args):
    """batch/gate commands: the daemon's gate module runs them as one job; the exit code is the engine's (gate.py)."""
    if args.cmd == "batch" and args.batchcmd == "overlap":
        data = _ask(cfg, "gate.overlap", {"tasks": args.tasks})
    else:
        if args.cmd == "gate":
            req = {"op": "prove", "task": args.task, "tree": os.path.abspath(args.tree)}
        elif args.batchcmd == "merge":
            req = {"op": "merge", "task": args.task, "area": args.area}
            if args.reviews:
                req["reviews"] = [os.path.abspath(r) for r in args.reviews]
        elif args.batchcmd == "secreview":
            req = {"op": "secreview", "area": args.area, "review": os.path.abspath(args.review)}
        else:
            req = {"op": "close", "area": args.area, "dry_run": args.dry_run}
        data = _ask(cfg, "gate.start", req)
        job = data.get("job")
        while not data.get("done"):
            time.sleep(JOB_POLL_S)
            data = _ask(cfg, "gate.job", {"id": job})
    for line in data.get("lines") or []:
        print(metrics.safe(line))
    code = data.get("exit")
    return code if isinstance(code, int) and not isinstance(code, bool) and 0 <= code <= 99 else 1


def _auto(cfg, args):
    if args.autocmd == "list":
        for r in _ask(cfg, "auto.list")["automazioni"]:
            print("%-24s %-7s L%s %-16s esec %s err %s" % (metrics.safe(r["id"]), r["modalita"], r["livello"],
                                                          metrics.safe(r["frequenza"]), r["n_esecuzioni"], r["n_errori"]))
        return 0
    a = {"id": args.id}
    if args.autocmd == "run":
        a["why"] = args.why
    elif args.autocmd == "mode":
        a.update(modalita=args.modalita, why=args.why)
        if args.code:
            a["code"] = args.code
    d = _ask(cfg, "auto." + args.autocmd, a, timeout=660.0 if args.autocmd == "run" else 15.0)
    if d.get("conferma"):
        print("conferma richiesta: %s (valido %s s)" % (metrics.safe(d["nota"]), d.get("scade_tra_s")))
    else:
        print(metrics.safe(json.dumps(d, ensure_ascii=False)))
    return 0 if d.get("ok", True) else 1


def _usd(v):
    return "—" if not isinstance(v, (int, float)) or isinstance(v, bool) else "%.4f" % v


def _print_cost(data):
    print("costi dal %s: %s" % (metrics.safe(data.get("since")), metrics.safe(data.get("nota"))))
    rows = dict(data.get("tasks") or {}, TOTALE=data.get("total") or {})
    for name, t in rows.items():
        print("%s in=%s out=%s cw=%s cr=%s usd_stima=%s" % (metrics.safe(name), t.get("in"), t.get("out"),
                                                             t.get("cw"), t.get("cr"), _usd(t.get("usd_stima"))))
    print("cloud usd stima %s, allarme da %s: %s" % (_usd(data.get("cloud_usd_stima")), _usd(data.get("cloud_alarm_usd")),
                                                    "SI" if data.get("allarme_cloud") else "no"))


def _print_status(data):
    print("rz pid %s port %s: %s, dry_run %s" % (data.get("pid"), data.get("port"),
                                                "paused" if data.get("paused") else "running", data.get("dry_run")))
    print("modules: %s" % (", ".join(data.get("modules") or []) or "none"))
    print("tasks: %s" % (", ".join("%s=%s" % kv for kv in sorted((data.get("tasks") or {}).items())) or "none"))
    if data.get("orphans"):
        print("orphans: %s" % ", ".join(data["orphans"]))


def _doctor_restart(cfg, args):
    from modules import liveness
    path = os.path.abspath(args.state or cfg.state_file)
    try:
        with open(path, encoding="utf-8-sig") as f:
            st = json.load(f)
        if not isinstance(st, dict):
            raise ValueError("not an object")
    except (OSError, ValueError) as e:
        print("NOT READY: stato illeggibile (%s)" % type(e).__name__)
        return 1
    code, lines = liveness.restart_report(st, liveness.armed_modules(cfg), liveness.lint_brief_script, os.path.dirname(path))
    for ln in lines:
        print(ln)
    return code


def main(argv=None):
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(encoding="utf-8", errors="replace")
        except (AttributeError, ValueError, OSError):
            pass
    args = build_parser().parse_args(argv)

    if args.cmd == "docs":
        repo = args.repo
        if not repo:
            try:
                repo = config.load().repo_main or None
            except config.ConfigError:
                repo = None
        repo = repo or os.path.dirname(os.path.dirname(HERE))
        if args.links:
            return docs.run_links(repo)
        if args.index:
            return docs.run_index(repo)
        return docs.run(repo, write=args.write)

    if args.cmd == "metrics" and args.state:
        return metrics.run(args.state, args.since)

    try:
        cfg = config.load()
    except config.ConfigError as e:
        return _err(e, 2)

    if args.cmd == "doctor" and args.restart:
        return _doctor_restart(cfg, args)

    if args.cmd == "serve":
        import daemon
        return daemon.serve(cfg)
    if args.cmd == "watchdog":
        return _watchdog(cfg)

    try:
        if args.cmd == "status":
            data = _ask(cfg, "status")
            if args.json:
                print(json.dumps(data, ensure_ascii=False))
            else:
                _print_status(data)
        elif args.cmd in ("pause", "resume"):
            data = _ask(cfg, args.cmd)
            print("%s%s" % ("paused" if data["paused"] else "running", "" if data["changed"] else " (unchanged)"))
        elif args.cmd == "queue":
            for tid in _ask(cfg, "queue")["queue"]:
                print(metrics.safe(tid))
        elif args.cmd == "park":
            _ask(cfg, "park", {"task": args.task, "note": args.note})
            print("parked %s" % metrics.safe(args.task))
        elif args.cmd == "unpark":
            _ask(cfg, "unpark", {"task": args.task})
            print("unparked %s" % metrics.safe(args.task))
        elif args.cmd == "log":
            for line in _ask(cfg, "log.tail", {"lines": args.lines})["lines"]:
                print(line)
        elif args.cmd == "doctor":
            data = _ask(cfg, "doctor")
            for c in data["checks"]:
                print(c)
            return 0 if data["ok"] else 1
        elif args.cmd == "stop":
            _ask(cfg, "stop")
            print("stopping")
        elif args.cmd == "ram":
            a = {} if args.ramcmd in ("status", "leaks") else {"task": args.task}
            if args.ramcmd == "release":
                a["dry_run"] = args.dry_run
            a["_caller_pid"] = os.getpid()  # this CLI and its parent chain are never closed
            print(json.dumps(_ask(cfg, "ram." + args.ramcmd, a, timeout=240.0), ensure_ascii=False, indent=2))
        elif args.cmd in ("batch", "gate"):
            return _gate(cfg, args)
        elif args.cmd in ("git", "kill", "stato", "token"):
            return _terminal(cfg, args)
        elif args.cmd == "auto":
            return _auto(cfg, args)
        elif args.cmd == "panel":
            url = _ask(cfg, "pannello.open")["url"]
            print("pannello (indirizzo monouso, valido 60 s): %s" % url)
            if args.open:
                import webbrowser
                webbrowser.open(url)
        elif args.cmd == "metrics":
            return metrics.report(_ask(cfg, "state.read")["state"], os.path.dirname(cfg.state_file), args.since)
        elif args.cmd == "cost" and args.costcmd in ("usage", "sources", "propose"):
            a = {"since": args.since.isoformat()} if args.costcmd == "sources" else (
                {"accept": True} if args.costcmd == "propose" and args.accept else {})
            print(json.dumps(_ask(cfg, "costi." + args.costcmd, a, timeout=60.0), ensure_ascii=False, indent=2))
        elif args.cmd == "cost":
            data =_ask(cfg, "costi.status", {"since": args.since.isoformat()} if args.since else {}, timeout=300.0)
            if args.json:
                print(json.dumps(data, ensure_ascii=False))
            else:
                _print_cost(data)
        elif args.cmd == "telegram":
            print(json.dumps(_ask(cfg, "telegram.status"), ensure_ascii=False, indent=2))
        elif args.cmd == "launch":
            if bool(args.id) == bool(args.next):
                return _err("give a task id or --next", 2)
            a = {"id": args.id, "next": args.next, "title": args.title, "prompt": args.prompt, "model": args.model,
                 "cwd": args.cwd, "dry_run": args.dry_run}
            d = _ask(cfg, "lancio.launch", a, timeout=180.0)
            print("%s %s%s" % (d.get("mode"), metrics.safe(d.get("id")),
                               " pid %s" % d["pid"] if d.get("pid") else ""))
            for line in (d.get("skipped") or []) + ([d["warning"]] if d.get("warning") else []):
                print("  " + metrics.safe(line))
        elif args.cmd == "clean":
            a = {"dry_run": args.dry_run}
            if args.cleancmd == "task":
                a["task"] = args.task
            if args.code:
                a["code"] = args.code
            _print_clean(_ask(cfg, "pulizia." + args.cleancmd, a), args)
    except ipc.DaemonDown:
        return _err("rz daemon not running", 2)
    except ipc.CommandError as e:
        return _err(e, e.code)
    except ipc.IpcError as e:
        return _err(e, 1)
    return 0


if __name__ == "__main__":
    sys.exit(main())
