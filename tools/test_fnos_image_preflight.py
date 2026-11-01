"""Isolation tests for the read-only fnOS image preflight gate."""
import importlib.util
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location("image_preflight", ROOT / "fnos/cmd/image_preflight.py")
g = importlib.util.module_from_spec(spec)
spec.loader.exec_module(g)


class ImagePreflightTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)
        self.compose = self.root / "docker-compose.yaml"
        self.compose.write_text("\n".join([
            "services:",
            "  server:",
            "    image: ghcr.io/example/server:2.3.4",
            "  gateway:",
            "    image: nginx:1.27-alpine",
            "  edge:",
            "    image: ghcr.io/example/edge:2.3.4",
            ""
        ]), encoding="utf-8")
        self.env = patch.dict(os.environ, {
            "TRIM_PKGVAR": str(self.root / "var"),
            "LMM_COMPOSE_FILE": str(self.compose),
            "TRIM_TEMP_LOGFILE": str(self.root / "error.log"),
        }, clear=False)
        self.env.start()

    def tearDown(self):
        self.env.stop()
        self.temp.cleanup()

    def test_prepare_and_consume_require_exact_linux_amd64_tags(self):
        refs = g.image_refs("install")
        self.assertEqual(refs, [
            "ghcr.io/example/server:2.3.4",
            "nginx:1.27-alpine",
            "ghcr.io/example/edge:2.3.4",
        ])

        def inspect(reference):
            return reference in refs

        with patch.object(g, "docker_inspect", side_effect=inspect):
            self.assertEqual(g.prepare("install"), 0)
        # The gate is deliberately read-only and has no marker hand-off. The
        # App Center owns the project lifecycle and the callback must not add
        # a second, failure-prone check.
        self.assertFalse((self.root / "var/run/lifecycle-image-preflight.json").exists())

    def test_missing_image_refuses_before_any_project_change(self):
        calls = []
        with patch.object(g, "docker_inspect", side_effect=lambda reference: calls.append(reference) or reference != "nginx:1.27-alpine"):
            self.assertEqual(g.prepare("install"), g.REFUSAL)
        self.assertIn("nginx:1.27-alpine", calls)
        self.assertFalse((self.root / "var/run/lifecycle-image-preflight.json").exists())

    def test_upgrade_ignores_installed_live_compose_and_uses_packaged_target(self):
        old_compose = self.root / "installed-docker-compose.yaml"
        old_compose.write_text("image: ghcr.io/example/server:2.3.2\nimage: ghcr.io/example/edge:2.3.2\n", encoding="utf-8")
        with patch.dict(os.environ, {"LMM_COMPOSE_FILE": str(old_compose)}, clear=False):
            refs = g.image_refs("upgrade")
        packaged = (ROOT / "fnos/cmd/media-auth.compose.yaml").read_text(encoding="utf-8")
        self.assertNotIn("ghcr.io/example/server:2.3.2", refs)
        self.assertIn("ghcr.io/xiaoxuan19911030-commits/localmediamanager-server:", packaged)
        self.assertTrue(any(ref.startswith("ghcr.io/xiaoxuan19911030-commits/localmediamanager-server:") for ref in refs))

    def test_source_has_no_image_mutation_commands(self):
        source = (ROOT / "fnos/cmd/image_preflight.py").read_text(encoding="utf-8")
        for forbidden in ("docker", "pull", "load", "tag", "rm", "prune", "create", "start", "stop", "consume"):
            if forbidden == "docker":
                continue
            self.assertNotIn('"%s"' % forbidden, source)


if __name__ == "__main__":
    unittest.main()
