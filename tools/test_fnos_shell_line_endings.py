"""Reject CRLF in shell scripts that run in Linux/fnOS containers."""

from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
EXCLUDED_PARTS = {
    ".codex-temp", "assets", "node_modules", "dist", "build", "__pycache__",
    "artifacts", "tmp"
}


def is_scoped(path: Path) -> bool:
    try:
        relative = path.resolve().relative_to(ROOT)
    except ValueError:
        return False
    return not any(part in EXCLUDED_PARTS for part in relative.parts) and not path.name.endswith(".js.map")


SHELL_FILES = (
    *(path for path in ROOT.glob("docker/*.sh") if is_scoped(path)),
    *(path for path in ROOT.glob("fnos/app/**/*.sh") if is_scoped(path)),
    *(path for path in ROOT.glob("remote-edge/*.sh") if is_scoped(path)),
    ROOT / "fnos/cmd/main",
    *ROOT.glob("fnos/cmd/*_callback"),
    *ROOT.glob("fnos/cmd/*_init"),
)

seen = set()
for path in sorted(SHELL_FILES):
    path = path.resolve()
    if path in seen or not path.is_file() or not is_scoped(path):
        continue
    seen.add(path)
    data = path.read_bytes()
    if b"\r" in data:
        raise AssertionError(f"Linux shell file contains CR bytes: {path}")
    print(f"LF_ONLY={path.relative_to(ROOT).as_posix()}", flush=True)

print(f"FNOS_SHELL_EOL=PASS ({len(seen)} files)", flush=True)
