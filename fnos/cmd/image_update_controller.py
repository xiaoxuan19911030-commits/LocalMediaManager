#!/usr/bin/env python3
"""Resolve and fetch the images required by the installed Compose file.

This runs only from the root lifecycle status path.  It adds missing image
layers before the existing media controller reconciles containers; it never
stops or recreates a service and never touches application data volumes.
"""
import json
import os
import pathlib
import subprocess
import sys
import time
from contextlib import contextmanager

try:
    import fcntl
except ImportError:  # pragma: no cover - the target is Linux; keeps unit imports portable.
    fcntl = None


APP = pathlib.Path(os.environ.get("TRIM_APPDEST", "/var/apps/localmediamanager/target"))
VAR = pathlib.Path(os.environ.get("TRIM_PKGVAR", "/var/packages/localmediamanager"))
COMPOSE = APP / "app" / "docker" / "docker-compose.yaml"
STATE_DIR = VAR / "run" / "image-update"
STATE = STATE_DIR / "state.json"
LOCK = STATE_DIR / "update.lock"
OFFLINE = pathlib.Path(os.environ.get("LMM_OFFLINE_IMAGE_TAR", str(VAR / "updates" / "localmediamanager-images.tar")))
# Registry access is an explicit maintenance action.  Lifecycle callbacks must
# never turn a missing local image into an unexpected public pull.
ALLOW_REGISTRY = os.environ.get("LMM_ALLOW_REGISTRY_PULL", "0") == "1"


class UpdateError(Exception):
    pass


def docker(*args, timeout=120):
    try:
        result = subprocess.run(["/usr/bin/docker", *args], text=True,
                                capture_output=True, timeout=timeout)
    except (OSError, subprocess.TimeoutExpired) as exc:
        raise UpdateError("docker-unavailable") from exc
    if result.returncode:
        raise UpdateError("docker-operation-failed")
    return result.stdout


def atomic(path, value):
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_name("." + path.name + ".tmp")
    temporary.write_text(json.dumps(value, ensure_ascii=False) + "\n", encoding="utf-8")
    os.replace(temporary, path)


def compose_path():
    return pathlib.Path(os.environ.get("LMM_COMPOSE_FILE", str(COMPOSE)))


def compose_images():
    contract = os.environ.get("LMM_EXPECTED_IMAGES")
    if contract:
        try:
            images = json.loads(contract)
        except (TypeError, ValueError):
            raise UpdateError("compose-image-contract-invalid")
        if not isinstance(images, list) or not images or any(not isinstance(image, str) or not image for image in images):
            raise UpdateError("compose-image-contract-invalid")
        return list(dict.fromkeys(images))
    compose = compose_path()
    if not compose.is_file():
        raise UpdateError("compose-missing")
    env = dict(os.environ)
    env.setdefault("TRIM_APPDEST", str(APP))
    env.setdefault("TRIM_PKGVAR", str(VAR))
    try:
        result = subprocess.run(["/usr/bin/docker", "compose", "-f", str(compose),
                                 "config", "--format", "json"], text=True,
                                capture_output=True, timeout=30, env=env)
    except (OSError, subprocess.TimeoutExpired) as exc:
        raise UpdateError("compose-config-unavailable") from exc
    if result.returncode:
        raise UpdateError("compose-config-invalid")
    try:
        document = json.loads(result.stdout)
        services = document["services"]
        images = []
        for service in services.values():
            image = service.get("image")
            policy = service.get("pull_policy")
            # Compose must not pull before this controller runs.  `never` makes
            # the fnOS app-center lifecycle hand control to this root stage;
            # `missing` remains accepted for older candidate fixtures.
            if not image or "@" in image or policy not in {"never", "missing"}:
                raise UpdateError("compose-image-policy-invalid")
            if image.rsplit(":", 1)[-1] == "latest":
                raise UpdateError("compose-floating-tag-invalid")
            if image not in images:
                images.append(image)
        if not images:
            raise UpdateError("compose-image-set-empty")
        return images
    except (KeyError, TypeError, ValueError) as exc:
        raise UpdateError("compose-config-invalid") from exc


def image_present(reference):
    try:
        payload = json.loads(docker("image", "inspect", reference))
        item = payload[0]
        return (item.get("Os") == "linux" and item.get("Architecture") == "amd64"
                and reference in (item.get("RepoTags") or []))
    except (UpdateError, ValueError, IndexError, TypeError):
        return False

def offline_candidates():
    candidates = [OFFLINE]
    try:
        state = json.loads(STATE.read_text(encoding="utf-8"))
        state_tar = state.get("tar")
        if state_tar:
            candidates.append(pathlib.Path(state_tar))
    except (OSError, ValueError, TypeError):
        pass
    unique = []
    for candidate in candidates:
        if candidate not in unique:
            unique.append(candidate)
    return unique


def write_state(state, **extra):
    value = {"state": state, "time": int(time.time()), **extra}
    atomic(STATE, value)
    return value


@contextmanager
def update_lock():
    """Serialize root status polls so two callbacks cannot pull/load concurrently."""
    STATE_DIR.mkdir(parents=True, exist_ok=True)
    handle = LOCK.open("a+", encoding="utf-8")
    try:
        if fcntl is not None:
            fcntl.flock(handle.fileno(), fcntl.LOCK_EX)
        yield
    finally:
        if fcntl is not None:
            fcntl.flock(handle.fileno(), fcntl.LOCK_UN)
        handle.close()


def apply():
    started = time.monotonic()
    references = compose_images()
    missing = [reference for reference in references if not image_present(reference)]
    if not missing:
        write_state("local-complete", images=references, missing=[], elapsedMs=round((time.monotonic() - started) * 1000), prepared=references)
        return 0

    offline = next((candidate for candidate in offline_candidates() if candidate.is_file()), None)
    if offline is not None:
        load_started = time.monotonic()
        write_state("offline-loading", images=references, missing=missing,
                    prepared=[reference for reference in references if reference not in missing],
                    elapsedMs=round((time.monotonic() - started) * 1000))
        try:
            docker("load", "--input", str(offline), timeout=1800)
        except UpdateError as exc:
            write_state("failed", images=references, missing=missing,
                        reason="offline-load-failed", error=str(exc),
                        loadElapsedMs=round((time.monotonic() - load_started) * 1000),
                        elapsedMs=round((time.monotonic() - started) * 1000))
            raise
        if any(not image_present(reference) for reference in references):
            remaining = [reference for reference in references if not image_present(reference)]
            write_state("failed", images=references, missing=remaining,
                        reason="offline-verification-failed",
                        loadElapsedMs=round((time.monotonic() - load_started) * 1000),
                        elapsedMs=round((time.monotonic() - started) * 1000))
            raise UpdateError("offline-verification-failed")
        write_state("offline-complete", images=references, missing=[], prepared=references,
                    loadElapsedMs=round((time.monotonic() - load_started) * 1000),
                    elapsedMs=round((time.monotonic() - started) * 1000))
        return 0

    if not ALLOW_REGISTRY:
        write_state("failed", images=references, missing=missing,
                    reason="offline-image-bundle-required", prepared=[reference for reference in references if reference not in missing],
                    elapsedMs=round((time.monotonic() - started) * 1000))
        raise UpdateError("offline-image-bundle-required")

    write_state("registry-pulling", images=references, missing=missing,
                prepared=[reference for reference in references if reference not in missing],
                elapsedMs=round((time.monotonic() - started) * 1000))
    failed_reference = None
    try:
        for reference in missing:
            failed_reference = reference
            pull_started = time.monotonic()
            docker("pull", reference, timeout=900)
            write_state("registry-pulling", images=references, missing=[item for item in references if not image_present(item)],
                        prepared=[item for item in references if image_present(item)],
                        current=reference, currentElapsedMs=round((time.monotonic() - pull_started) * 1000),
                        elapsedMs=round((time.monotonic() - started) * 1000))
        if any(not image_present(reference) for reference in references):
            raise UpdateError("image-verification-failed")
        write_state("registry-complete", images=references, missing=[], prepared=references,
                    elapsedMs=round((time.monotonic() - started) * 1000))
        return 0
    except UpdateError as exc:
        if not OFFLINE.is_file():
            write_state("failed", images=references, missing=missing, prepared=[item for item in references if image_present(item)],
                        reason="registry-unavailable", failedReference=failed_reference,
                        error=str(exc), elapsedMs=round((time.monotonic() - started) * 1000))
            raise

    load_started = time.monotonic()
    write_state("offline-loading", images=references, missing=missing,
                prepared=[item for item in references if image_present(item)],
                elapsedMs=round((time.monotonic() - started) * 1000))
    try:
        docker("load", "--input", str(OFFLINE), timeout=1800)
    except UpdateError as exc:
        write_state("failed", images=references, missing=missing,
                    reason="offline-load-failed", failedReference=failed_reference,
                    error=str(exc), loadElapsedMs=round((time.monotonic() - load_started) * 1000),
                    elapsedMs=round((time.monotonic() - started) * 1000))
        raise
    if any(not image_present(reference) for reference in references):
        remaining = [reference for reference in references if not image_present(reference)]
        write_state("failed", images=references, missing=remaining,
                    reason="offline-verification-failed", failedReference=failed_reference,
                    loadElapsedMs=round((time.monotonic() - load_started) * 1000),
                    elapsedMs=round((time.monotonic() - started) * 1000))
        raise UpdateError("offline-verification-failed")
    write_state("offline-complete", images=references, missing=[], prepared=references,
                loadElapsedMs=round((time.monotonic() - load_started) * 1000),
                elapsedMs=round((time.monotonic() - started) * 1000))
    return 0


def main():
    try:
        with update_lock():
            return apply()
    except UpdateError as exc:
        print(str(exc), file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
