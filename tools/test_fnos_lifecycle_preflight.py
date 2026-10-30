import importlib.util
import json
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[1]
SPEC = importlib.util.spec_from_file_location("lifecycle_preflight", ROOT / "fnos/cmd/lifecycle_preflight.py")
MODULE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(MODULE)


class LifecyclePreflightTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        root = Path(self.temp.name)
        MODULE.ROOT = root
        MODULE.RUN = root / "run"
        MODULE.MARKER = MODULE.RUN / "lifecycle-preflight.json"
        MODULE.IMAGE_STATE = MODULE.RUN / "image-update" / "state.json"
        MODULE.IMAGE_STATE.parent.mkdir(parents=True)

    def tearDown(self):
        MODULE.os.environ.pop("TRIM_APPDEST", None)
        MODULE.os.environ.pop("LMM_COMPOSE_FILE", None)
        self.temp.cleanup()

    def test_prepare_writes_one_shot_gate_and_consume_removes_it(self):
        MODULE.IMAGE_STATE.write_text(json.dumps({"state": "offline-complete", "images": ["a:1"]}))
        fake = type("Result", (), {"returncode": 0, "stdout": "run-1\n", "stderr": ""})()
        with patch.object(MODULE.subprocess, "run", return_value=fake):
            self.assertEqual(MODULE.prepare("upgrade"), 0)
        self.assertEqual(MODULE.consume("upgrade"), 0)
        self.assertFalse(MODULE.MARKER.exists())
        self.assertEqual(MODULE.consume("upgrade"), 78)

    def test_failed_image_prepare_never_writes_gate(self):
        fake = type("Result", (), {"returncode": 1, "stdout": "run-2\n", "stderr": "missing"})()
        with patch.object(MODULE.subprocess, "run", return_value=fake):
            self.assertEqual(MODULE.prepare("install"), 1)
        self.assertFalse(MODULE.MARKER.exists())

    def test_non_root_init_fails_closed_before_docker(self):
        with patch.object(MODULE.os, "geteuid", return_value=984, create=True), patch.object(MODULE.subprocess, "run") as command:
            self.assertEqual(MODULE.prepare("upgrade"), 77)
        command.assert_not_called()
        self.assertFalse(MODULE.MARKER.exists())

    def test_non_root_accepts_recent_external_image_attestation(self):
        app = Path(self.temp.name) / "app"
        compose = app / "app" / "docker"
        compose.mkdir(parents=True)
        compose.joinpath("docker-compose.yaml").write_text("services:\n  server:\n    image: server:2.1.7\n  edge:\n    image: edge:2.1.7\n")
        MODULE.os.environ["TRIM_APPDEST"] = str(app)
        MODULE.os.environ["LMM_COMPOSE_FILE"] = str(compose / "docker-compose.yaml")
        MODULE.IMAGE_STATE.write_text(json.dumps({
            "state": "local-complete", "external": True,
            "time": __import__("time").time(), "images": ["server:2.1.7", "edge:2.1.7"]
        }))
        with patch.object(MODULE.os, "geteuid", return_value=984, create=True):
            self.assertEqual(MODULE.prepare("upgrade"), 0)
        self.assertEqual(MODULE.consume("upgrade"), 0)

    def test_expired_gate_cannot_bypass_precompose_check(self):
        MODULE.MARKER.parent.mkdir(parents=True, exist_ok=True)
        MODULE.MARKER.write_text(json.dumps({"action": "upgrade", "runId": "old", "createdAt": 0}))
        self.assertEqual(MODULE.consume("upgrade"), 78)
        self.assertTrue(MODULE.MARKER.exists())

    def test_root_owned_marker_is_consumed_without_permission_loop(self):
        MODULE.MARKER.parent.mkdir(parents=True, exist_ok=True)
        MODULE.MARKER.write_text(json.dumps({
            "action": "upgrade", "runId": "root-run", "createdAt": __import__("time").time()
        }))
        with patch.object(type(MODULE.MARKER), "unlink", side_effect=OSError("permission denied")):
            self.assertEqual(MODULE.consume("upgrade"), 0)

    def test_marker_write_failure_keeps_successful_image_gate(self):
        MODULE.IMAGE_STATE.write_text(json.dumps({"state": "local-complete", "images": ["a:1"]}))
        fake = type("Result", (), {"returncode": 0, "stdout": "run-3\n", "stderr": ""})()
        with patch.object(MODULE.subprocess, "run", return_value=fake), patch.object(
            MODULE, "atomic", side_effect=OSError("read-only runtime mount")
        ):
            self.assertEqual(MODULE.prepare("upgrade"), 0)
        self.assertFalse(MODULE.MARKER.exists())

    def test_entrypoints_keep_image_gate_before_callback(self):
        init = (ROOT / "fnos/cmd/upgrade_init").read_text(encoding="utf-8")
        callback = (ROOT / "fnos/cmd/upgrade_callback").read_text(encoding="utf-8")
        self.assertIn("prepare upgrade", init)
        self.assertIn("consume upgrade", callback)
        self.assertNotIn("image_update_controller.py", callback)
        self.assertIn("LMM-UPGRADE-DEFERRED", callback)
        self.assertIn("rc=0", callback)

    def test_upgrade_init_prefers_new_fpk_compose_over_old_target(self):
        package = Path(self.temp.name) / "package"
        package_compose = package / "app" / "docker"
        package_compose.mkdir(parents=True)
        package_compose.joinpath("docker-compose.yaml").write_text(
            "services:\n  server:\n    image: server:2.1.7\n")
        old_target = Path(self.temp.name) / "old-target"
        old_compose = old_target / "app" / "docker"
        old_compose.mkdir(parents=True)
        old_compose.joinpath("docker-compose.yaml").write_text(
            "services:\n  server:\n    image: server:latest\n")
        with patch.object(MODULE, "SCRIPT_DIR", package / "cmd"), patch.dict(
                MODULE.os.environ, {"TRIM_APPDEST": str(old_target)}, clear=False):
            self.assertEqual(MODULE.compose_image_refs(), ["server:2.1.7"])

    def test_prepare_passes_selected_new_compose_to_controller(self):
        package = Path(self.temp.name) / "package"
        compose = package / "app" / "docker"
        compose.mkdir(parents=True)
        compose_file = compose / "docker-compose.yaml"
        compose_file.write_text("services:\n  server:\n    image: server:2.1.7\n")
        MODULE.IMAGE_STATE.write_text(json.dumps({
            "state": "local-complete", "images": ["server:2.1.7"]
        }))
        begin = type("Result", (), {"returncode": 0, "stdout": "run-4\n", "stderr": ""})()
        controller = type("Result", (), {"returncode": 0, "stdout": "", "stderr": ""})()
        stage = type("Result", (), {"returncode": 0, "stdout": "", "stderr": ""})()
        calls = []

        def run(*args, **kwargs):
            calls.append((args, kwargs))
            if len(calls) == 1:
                return begin
            if len(calls) == 2:
                return controller
            return stage

        with patch.object(MODULE, "SCRIPT_DIR", package / "cmd"), patch.object(
                MODULE.subprocess, "run", side_effect=run), patch.dict(
                MODULE.os.environ, {"TRIM_APPDEST": str(Path(self.temp.name) / "old-target")}, clear=False):
            self.assertEqual(MODULE.prepare("upgrade"), 0)
        controller_call = calls[1]
        self.assertEqual(controller_call[1]["env"]["LMM_COMPOSE_FILE"], str(compose_file))


if __name__ == "__main__":
    unittest.main()
