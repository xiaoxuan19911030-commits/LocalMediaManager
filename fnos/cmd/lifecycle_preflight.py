#!/usr/bin/env python3
"""Run the image gate before fnOS creates the Docker Compose project."""
import json
import os
import pathlib
import subprocess
import sys
import time

ROOT = pathlib.Path(os.environ.get("TRIM_PKGVAR", "/var/packages/localmediamanager"))
RUN = ROOT / "run"
MARKER = RUN / "lifecycle-preflight.json"
IMAGE_STATE = RUN / "image-update" / "state.json"
SCRIPT_DIR = pathlib.Path(__file__).resolve().parent
TIMING = SCRIPT_DIR / "lifecycle_timing.py"
IMAGE_CONTROLLER = SCRIPT_DIR / "image_update_controller.py"
MAX_MARKER_AGE = 20 * 60
# During fnOS install_init the new app payload has not been unpacked yet, so
# the Compose file is unavailable. Keep the package contract explicit for that
# phase instead of accepting an unverified or stale image set.
EXPECTED_IMAGES = [
    "ghcr.io/sqzw-x/amane:0.22.0",
    "teddysun/xray:26.9.9",
    "ghcr.io/metatube-community/metatube-server:1.4.0",
    "ubuntu/squid:6.6-24.04_beta",
    "ghcr.io/xiaoxuan19911030-commits/localmediamanager-server:2.1.8",
    "nginx:1.27-alpine",
    "ghcr.io/xiaoxuan19911030-commits/localmediamanager-remote-edge:2.1.8",
]

def compose_path():
    """Resolve the Compose file for the current lifecycle phase.

    fnOS runs upgrade_init before switching TRIM_APPDEST to the new payload.
    The new FPK's cmd/ directory is therefore the authoritative source during
    init; the target path becomes authoritative after the package switch.
    """
    explicit = os.environ.get("LMM_COMPOSE_FILE")
    candidates = []
    if explicit:
        candidates.append(pathlib.Path(explicit))
    candidates.append(SCRIPT_DIR.parent / "app" / "docker" / "docker-compose.yaml")
    trim_appdest = pathlib.Path(os.environ.get("TRIM_APPDEST", "/var/apps/localmediamanager/target"))
    # fnOS exposes the live package root directly, while older releases expose a target/app subdirectory.
    candidates.append(trim_appdest / "docker" / "docker-compose.yaml")
    candidates.append(trim_appdest / "app" / "docker" / "docker-compose.yaml")
    for candidate in candidates:
        if candidate.is_file():
            return candidate
    return candidates[0]


def compose_image_refs():
    """Read the literal Compose image tags without touching the Docker API."""
    compose = compose_path()
    try:
        refs = []
        for line in compose.read_text(encoding="utf-8").splitlines():
            stripped = line.strip()
            if stripped.startswith("image:"):
                ref = stripped.split(":", 1)[1].strip()
                if ref and ref not in refs:
                    refs.append(ref)
        return refs
    except OSError:
        return []

def lifecycle_expected_images():
    """Use the new FPK Compose set, or its explicit contract before unpacking."""
    new_compose = SCRIPT_DIR.parent / "app" / "docker" / "docker-compose.yaml"
    if new_compose.is_file():
        refs = compose_image_refs()
        if refs:
            return refs
    return EXPECTED_IMAGES

def accept_external_preflight(action):
    """Accept a recent root/UI Docker import attestation before Compose."""
    try:
        state = json.loads(IMAGE_STATE.read_text(encoding="utf-8"))
        state_time = float(state.get("time", 0))
        images = state.get("images")
    except (OSError, ValueError, TypeError):
        return False
    expected = lifecycle_expected_images()
    if (state.get("state") not in {"local-complete", "offline-complete", "registry-complete"}
            or not state.get("external")
            or not expected
            or sorted(images or []) != sorted(expected)
            or time.time() - state_time < 0
            or time.time() - state_time > MAX_MARKER_AGE):
        return False
    # The imported state is owned by the platform root.  Package callbacks
    # cannot reliably create a sibling marker in the root-owned run directory;
    # consume this bounded attestation directly from state.json instead.
    return True

def accept_fresh_marker(action):
    """Accept the root upgrade marker when fnOS has not exposed Compose yet."""
    try:
        marker = json.loads(MARKER.read_text(encoding="utf-8"))
        created = float(marker.get("createdAt", 0))
        images = marker.get("images") or []
    except (OSError, ValueError, TypeError):
        return False
    expected = lifecycle_expected_images()
    if (marker.get("action") not in {action, "upgrade"}
            or not marker.get("runId")
            or sorted(images) != sorted(expected)
            or time.time() - created < 0
            or time.time() - created > MAX_MARKER_AGE):
        return False
    if action == "install" and marker.get("action") != "install":
        try:
            atomic(MARKER, {"action": "install", "runId": marker["runId"],
                            "createdAt": created, "imageState": marker.get("imageState"),
                            "images": images})
        except OSError:
            pass
    return True

def local_images_present(images):
    """Verify the Docker daemon has every exact tag before Compose can run."""
    for image in images:
        try:
            result = subprocess.run(["/usr/bin/docker", "image", "inspect", image],
                                    stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                                    timeout=15)
        except (OSError, subprocess.TimeoutExpired):
            return False
        if result.returncode:
            return False
    return True

def atomic(path, value):
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_name("." + path.name + ".tmp")
    temporary.write_text(json.dumps(value, ensure_ascii=False) + "\n", encoding="utf-8")
    os.chmod(temporary, 0o600)
    os.replace(temporary, path)

def timing(run_id, command, *args):
    subprocess.run(["/usr/bin/python3", "-I", str(TIMING), command, run_id, *map(str, args)],
                   stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)

def user_visible(message):
    """Leave a short actionable reason in the fnOS lifecycle error channel."""
    logfile = os.environ.get("TRIM_TEMP_LOGFILE")
    if not logfile:
        return
    try:
        pathlib.Path(logfile).write_text(message + "\n", encoding="utf-8")
    except OSError:
        pass

def prepare(action):
    # Docker access is a privileged operation.  fnOS has executed lifecycle
    # callbacks as the package UID even when config/privilege declares root;
    # never guess that init has a Docker socket or image API.  A non-root init
    # fails before Compose so App Center cannot enter a partial project state.
    # During fnOS install_init the package payload may still be unavailable
    # even when the callback runs as root.  If the preceding root/UI stage
    # already attested the exact image set, consume that bounded attestation
    # instead of asking the controller to parse a missing Compose file.
    new_compose = SCRIPT_DIR.parent / "app" / "docker" / "docker-compose.yaml"
    if not new_compose.is_file() and (accept_external_preflight(action) or accept_fresh_marker(action)):
        expected = lifecycle_expected_images()
        # Reuse a platform attestation only after checking every exact tag.
        # A stale local-complete state must fall through to the controller so
        # its offline tar candidate can load the missing set before Compose.
        if getattr(os, "geteuid", lambda: 0)() == 0 and local_images_present(expected):
            print("pre-compose-image-preflight-external-attestation", file=sys.stderr)
            return 0
        if getattr(os, "geteuid", lambda: 0)() != 0:
            print("pre-compose-image-preflight-images-missing", file=sys.stderr)
            return 79
    if getattr(os, "geteuid", lambda: 0)() != 0:
        if accept_external_preflight(action) or accept_fresh_marker(action):
            return 0
        message = ("LMM pre-compose image gate stopped safely: "
                   "upgrade_init ran without root Docker access "
                   f"(euid={getattr(os, 'geteuid', lambda: -1)()}); "
                   "no Compose project or image tag was changed. "
                   "fnOS must invoke the verified root status consumer before Compose initialization.")
        user_visible(message)
        print("pre-compose-image-preflight-requires-root", file=sys.stderr)
        return 77
    started = time.monotonic()
    result = subprocess.run(["/usr/bin/python3", "-I", str(TIMING), "begin", action], text=True, capture_output=True)
    run_id = result.stdout.strip()
    controller_env = dict(os.environ)
    if not new_compose.is_file():
        # fnOS has not unpacked app.tgz during upgrade_init.  Do not inspect
        # the old installed Compose file; pass the new package contract.
        controller_env["LMM_EXPECTED_IMAGES"] = json.dumps(EXPECTED_IMAGES)
    else:
        controller_env["LMM_COMPOSE_FILE"] = str(new_compose)
    result = subprocess.run(["/usr/bin/python3", "-I", str(IMAGE_CONTROLLER)], text=True,
                             capture_output=True, env=controller_env)
    timing(run_id, "stage", "IMAGE_PREPARE", round((time.monotonic() - started) * 1000))
    if result.returncode:
        reason = (result.stderr or result.stdout or "image-controller-failed").strip()[-2000:]
        if reason:
            print(reason, file=sys.stderr)
        timing(run_id, "finish", "failed", reason)
        return result.returncode
    try:
        state = json.loads(IMAGE_STATE.read_text(encoding="utf-8"))
    except (OSError, ValueError, TypeError):
        timing(run_id, "finish", "failed", "image-preflight-state-missing")
        print("image-preflight-state-missing", file=sys.stderr)
        return 1
    if state.get("state") not in {"local-complete", "offline-complete", "registry-complete"}:
        timing(run_id, "finish", "failed", "image-preflight-state-not-complete")
        print("image-preflight-state-not-complete", file=sys.stderr)
        return 1
    # Some fnOS releases run the init hook as root but expose the package
    # runtime directory through a root-owned mount where an atomic sibling
    # rename is denied.  The image state itself is already the platform-owned
    # attestation, and the callback accepts that bounded external attestation
    # when the local marker is unavailable.  Do not turn a successful image
    # gate into an upgrade failure just because this optional marker cannot be
    # written.
    try:
        atomic(MARKER, {"action": action, "runId": run_id, "createdAt": time.time(),
                        "imageState": state.get("state"), "images": state.get("images", [])})
    except OSError as exc:
        print(f"pre-compose-image-preflight-marker-fallback errno={getattr(exc, 'errno', 'unknown')}",
              file=sys.stderr)
    return 0

def consume(action):
    try:
        marker = json.loads(MARKER.read_text(encoding="utf-8"))
    except (OSError, ValueError, TypeError):
        if accept_external_preflight(action):
            return 0
        print("pre-compose-image-preflight-missing", file=sys.stderr)
        return 78
    if marker.get("action") != action or not marker.get("runId"):
        print("pre-compose-image-preflight-invalid", file=sys.stderr)
        return 78
    try:
        age = time.time() - float(marker["createdAt"])
    except (KeyError, TypeError, ValueError):
        print("pre-compose-image-preflight-invalid", file=sys.stderr)
        return 78
    if age < 0 or age > MAX_MARKER_AGE:
        print("pre-compose-image-preflight-expired", file=sys.stderr)
        return 78
    try:
        MARKER.unlink()
    except OSError:
        # fnOS may run the callback as the package UID after the root init
        # stage created this marker in the root-owned package run directory.
        # The marker is still valid for this one lifecycle invocation; the
        # next root init overwrites it after a fresh image verification.
        print("pre-compose-image-preflight-consumed-root-owned", file=sys.stderr)
    return 0

if __name__ == "__main__":
    if len(sys.argv) != 3 or sys.argv[1] not in {"prepare", "consume"} or sys.argv[2] not in {"install", "upgrade"}:
        raise SystemExit("usage: lifecycle_preflight.py prepare|consume install|upgrade")
    raise SystemExit(prepare(sys.argv[2]) if sys.argv[1] == "prepare" else consume(sys.argv[2]))



