"""Reject CRLF in shell scripts that run in Linux/fnOS containers."""

from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
SHELL_FILES = (
    *ROOT.glob("**/*.sh"),
    ROOT / "fnos/cmd/main",
    *ROOT.glob("fnos/cmd/*_callback"),
    *ROOT.glob("fnos/cmd/*_init"),
)

seen = set()
for path in sorted(SHELL_FILES):
    path = path.resolve()
    if path in seen or not path.is_file():
        continue
    seen.add(path)
    data = path.read_bytes()
    if b"\r" in data:
        raise AssertionError(f"Linux shell file contains CR bytes: {path}")
    print(f"LF_ONLY={path.relative_to(ROOT).as_posix()}", flush=True)

print(f"FNOS_SHELL_EOL=PASS ({len(seen)} files)", flush=True)
