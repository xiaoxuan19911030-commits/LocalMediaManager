import importlib.util
import json
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch


ROOT = Path(__file__).resolve().parents[1]
SPEC = importlib.util.spec_from_file_location('image_update', ROOT / 'fnos/cmd/image_update_controller.py')
MODULE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(MODULE)


class ImageUpdateTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        MODULE.STATE_DIR = Path(self.temp.name) / 'run' / 'image-update'
        MODULE.STATE = MODULE.STATE_DIR / 'state.json'
        MODULE.OFFLINE = Path(self.temp.name) / 'images.tar'
        self.images = ['registry.example/server:2.1.1', 'registry.example/edge:2.1.1']

    def tearDown(self):
        self.temp.cleanup()

    def read_state(self):
        return json.loads(MODULE.STATE.read_text())

    def test_local_complete_skips_pull(self):
        with patch.object(MODULE, 'compose_images', return_value=self.images), \
             patch.object(MODULE, 'image_present', return_value=True), \
             patch.object(MODULE, 'docker') as command:
            self.assertEqual(MODULE.apply(), 0)
            command.assert_not_called()
        self.assertEqual(self.read_state()['state'], 'local-complete')

    def test_registry_pulls_only_missing(self):
        present = {self.images[0]}

        def is_present(reference):
            return reference in present

        def pull(*args, **kwargs):
            present.add(args[1])
            return ''

        with patch.object(MODULE, 'compose_images', return_value=self.images), \
             patch.object(MODULE, 'image_present', side_effect=is_present), \
             patch.object(MODULE, 'docker', side_effect=pull) as command:
            self.assertEqual(MODULE.apply(), 0)
        self.assertEqual([call.args[0:2] for call in command.call_args_list], [('pull', self.images[1])])
        self.assertEqual(self.read_state()['state'], 'registry-complete')

    def test_registry_failure_loads_offline_tar(self):
        self.images_present = set()
        MODULE.OFFLINE.write_bytes(b'fixture')

        def command(*args, **kwargs):
            if args[0] == 'pull':
                raise MODULE.UpdateError('docker-operation-failed')
            if args[0] == 'load':
                self.images_present.update(self.images)
                return ''
            return ''

        with patch.object(MODULE, 'compose_images', return_value=self.images), \
             patch.object(MODULE, 'image_present', side_effect=lambda ref: ref in self.images_present), \
             patch.object(MODULE, 'docker', side_effect=command):
            self.assertEqual(MODULE.apply(), 0)
        self.assertEqual(self.read_state()['state'], 'offline-complete')

    def test_registry_failure_without_offline_is_terminal(self):
        with patch.object(MODULE, 'compose_images', return_value=self.images), \
             patch.object(MODULE, 'image_present', return_value=False), \
             patch.object(MODULE, 'docker', side_effect=MODULE.UpdateError('docker-operation-failed')):
            with self.assertRaises(MODULE.UpdateError):
                MODULE.apply()
        self.assertEqual(self.read_state()['state'], 'failed')


if __name__ == '__main__':
    unittest.main()
