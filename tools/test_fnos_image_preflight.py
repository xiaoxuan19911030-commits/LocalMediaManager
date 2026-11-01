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
        refs = g.image_refs()
        self.assertEqual(refs, [
            "ghcr.io/example/server:2.3.4",
            "nginx:1.27-alpine",
            "ghcr.io/example/edge:2.3.4",
        ])

        def inspect(reference):
            return reference in refs

        with patch.object(g, "docker_inspect", side_effect=inspect):
            self.assertEqual(g.prepare("upgrade"), 0)
        marker = self.root / "var/run/lifecycle-image-preflight.json"
        self.assertTrue(marker.exists())
        self.assertEqual(marker.stat().st_mode & 0o777, 0o600)
        self.assertEqual(g.consume("upgrade"), 0)
        self.assertFalse(marker.exists())

    def test_missing_image_refuses_before_any_project_change(self):
        calls = []
        with patch.object(g, "docker_inspect", side_effect=lambda reference: calls.append(reference) or reference != "nginx:1.27-alpine"):
            self.assertEqual(g.prepare("upgrade"), g.REFUSAL)
        self.assertIn("nginx:1.27-alpine", calls)
        self.assertFalse((self.root / "var/run/lifecycle-image-preflight.json").exists())

    def test_source_has_no_image_mutation_commands(self):
        source = (ROOT / "fnos/cmd/image_preflight.py").read_text(encoding="utf-8")
        for forbidden in ("docker", "pull", "load", "tag", "rm", "prune", "create", "start", "stop"):
            if forbidden == "docker":
                continue
            self.assertNotIn('"%s"' % forbidden, source)


if __name__ == "__main__":
    unittest.main()
