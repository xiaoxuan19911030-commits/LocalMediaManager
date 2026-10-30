#!/usr/bin/env python3
"""Small, dependency-free lifecycle timing journal for fnOS callbacks.

The journal is append-by-replacement, bounded, and contains no credentials or
database contents.  It is intentionally separate from the verbose diagnostic
log so a failed upgrade still leaves a compact historical comparison.
"""
import json
import os
import pathlib
import tempfile
import time
import uuid

ROOT = pathlib.Path(os.environ.get("TRIM_PKGVAR", "/var/packages/localmediamanager")) / "run"
PATH = ROOT / "lifecycle-timing.json"
MAX_RUNS = 20


def _load():
    try:
        value = json.loads(PATH.read_text(encoding="utf-8"))
        return value if isinstance(value, dict) and isinstance(value.get("runs"), list) else {"runs": []}
    except (OSError, ValueError, TypeError):
        return {"runs": []}


def _save(value):
    ROOT.mkdir(parents=True, exist_ok=True)
    fd, name = tempfile.mkstemp(prefix=".lifecycle-timing-", dir=ROOT)
    try:
        with os.fdopen(fd, "w", encoding="utf-8") as handle:
            json.dump(value, handle, ensure_ascii=False, separators=(",", ":"))
            handle.write("\n")
        os.chmod(name, 0o600)
        os.replace(name, PATH)
    finally:
        try:
            os.unlink(name)
        except FileNotFoundError:
            pass


def begin(action):
    run = {"runId": uuid.uuid4().hex, "action": action, "startedAt": time.time(), "stages": [], "retries": 0}
    data = _load()
    data["runs"] = (data["runs"] + [run])[-MAX_RUNS:]
    _save(data)
    return run["runId"]


def update(run_id, stage, elapsed_ms=None, status="completed", error=None, retries=0, **extra):
    data = _load()
    for run in reversed(data["runs"]):
        if run.get("runId") != run_id:
            continue
        item = {"stage": stage, "status": status, "at": time.time()}
        if elapsed_ms is not None:
            item["elapsedMs"] = max(0, int(elapsed_ms))
        if error:
            item["error"] = str(error)[:500]
        if retries:
            run["retries"] = int(run.get("retries", 0)) + int(retries)
        item.update(extra)
        run.setdefault("stages", []).append(item)
        run["updatedAt"] = time.time()
        if status in {"completed", "failed"} and stage == "TOTAL":
            run["status"] = status
            run["elapsedMs"] = round((time.time() - float(run["startedAt"])) * 1000)
        break
    _save(data)


if __name__ == "__main__":
    import sys
    if len(sys.argv) < 3:
        raise SystemExit("usage: lifecycle_timing.py begin|stage|finish ...")
    command = sys.argv[1]
    if command == "begin":
        print(begin(sys.argv[2]))
    elif command == "stage":
        update(sys.argv[2], sys.argv[3], int(sys.argv[4]) if len(sys.argv) > 4 else None)
    elif command == "finish":
        update(sys.argv[2], "TOTAL", status=sys.argv[3] if len(sys.argv) > 3 else "completed",
               error=sys.argv[4] if len(sys.argv) > 4 else None)
    else:
        raise SystemExit("unknown command")


