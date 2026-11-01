#!/usr/bin/python3
"""Pre-Compose image gate for fnOS install and upgrade hooks.

The App Center owns the Compose project.  This hook only reads the trusted
Compose contract and Docker image metadata before the platform stops the old
project.  It never pulls, loads, tags, removes, creates, or starts anything.
"""
import json
import os
import pathlib
import re
import subprocess
import sys

DOCKER = "/usr/bin/docker"
REF_RE = re.compile(r"^image:\s*([^\s#]+)\s*$")
VALID_ACTIONS = {"install", "upgrade"}
REFUSAL = 79


def report(message, visible=False):
    print(message, file=sys.stderr)
    if visible:
        logfile = os.environ.get("TRIM_TEMP_LOGFILE")
        if logfile:
            try:
                with open(logfile, "a", encoding="utf-8") as handle:
                    handle.write(message + "\n")
            except OSError:
                pass


def compose_candidates(action):
    script_dir = pathlib.Path(__file__).resolve().parent
    # During upgrade the live app target still contains the installed Compose.
    # The package-local trusted template is already present with the new FPK,
    # so it is the only implicit source for the target image contract.
    if action == "upgrade":
        return [script_dir / "media-auth.compose.yaml"]
    explicit = os.environ.get("LMM_COMPOSE_FILE", "").strip()
    candidates = [pathlib.Path(explicit)] if explicit else []
    candidates.append(script_dir / "media-auth.compose.yaml")
    return [path for path in candidates if str(path) and path.is_file()]


def image_refs(action):
    contract = os.environ.get("LMM_EXPECTED_IMAGES", "").strip()
    if contract:
        try:
            values = json.loads(contract)
        except (TypeError, ValueError) as exc:
            raise RuntimeError("image-contract-invalid") from exc
        if not isinstance(values, list) or not values or any(not isinstance(item, str) or not item for item in values):
            raise RuntimeError("image-contract-invalid")
        return list(dict.fromkeys(values))
    for compose in compose_candidates(action):
        refs = []
        for line in compose.read_text(encoding="utf-8").splitlines():
            match = REF_RE.match(line.strip())
            if match and match.group(1) not in refs:
                refs.append(match.group(1))
        if refs:
            return refs
    raise RuntimeError("compose-image-contract-missing")


def docker_inspect(reference):
    result = subprocess.run(
        [DOCKER, "image", "inspect", reference],
        text=True,
        capture_output=True,
        timeout=20,
        env={"PATH": "/usr/sbin:/usr/bin:/sbin:/bin"},
    )
    if result.returncode:
        return False
    try:
        item = json.loads(result.stdout)[0]
    except (ValueError, IndexError, TypeError):
        return False
    return item.get("Os") == "linux" and item.get("Architecture") == "amd64" and reference in (item.get("RepoTags") or [])


def prepare(action):
    refs = image_refs(action)
    missing = [ref for ref in refs if not docker_inspect(ref)]
    if missing:
        message = "LMM-IMAGE-PREFLIGHT refused action=%s missing-target-images=%s; old service was not touched" % (action, ",".join(missing))
        report(message, visible=True)
        return REFUSAL
    report("LMM-IMAGE-PREFLIGHT passed action=%s images=%d" % (action, len(refs)))
    return 0


def main():
    if len(sys.argv) != 3 or sys.argv[1] != "prepare" or sys.argv[2] not in VALID_ACTIONS:
        raise SystemExit("usage: image_preflight.py prepare install|upgrade")
    try:
        return prepare(sys.argv[2])
    except (OSError, RuntimeError, subprocess.TimeoutExpired) as exc:
        report("LMM-IMAGE-PREFLIGHT refused action=%s reason=%s" % (sys.argv[2], type(exc).__name__), visible=True)
        return REFUSAL


if __name__ == "__main__":
    raise SystemExit(main())
