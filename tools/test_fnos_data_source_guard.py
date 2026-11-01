"""Tests for the read-only pre-Compose /data guard and the Server data identity."""
import importlib.util
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location('data_source_guard', ROOT / 'fnos/cmd/data_source_guard.py')
g = importlib.util.module_from_spec(spec)
spec.loader.exec_module(g)


class GuardTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)
        (self.root / 'pkgvar/data').mkdir(parents=True)
        self.env = patch.dict(os.environ, {'TRIM_PKGVAR': str(self.root / 'pkgvar'),
                                           'TRIM_TEMP_LOGFILE': str(self.root / 'user.log')})
        self.env.start()
        self.calls = []

    def tearDown(self):
        self.env.stop()
        self.temp.cleanup()

    def run_guard(self, sources):
        def docker(*args):
            self.calls.append(args)
            if args[0] == 'ps':
                return '\n'.join('c%d' % i for i in range(len(sources))) if 'label=com.docker.compose.project=' + g.PROJECT in args else ''
            if args[0] == 'inspect':
                index = int(args[1][1:])
                return json.dumps([{'Name': '/server-%d' % index,
                                    'Mounts': [{'Destination': '/data', 'Source': sources[index]}]}])
            raise AssertionError(args)
        with patch.object(g, 'docker', side_effect=docker), patch.object(g.os.path, 'exists', return_value=True):
            return g.main('upgrade')

    def test_fresh_install_passes(self):
        self.assertEqual(self.run_guard([]), 0)

    def test_same_physical_directory_passes_including_alias(self):
        alias = self.root / 'alias'
        os.symlink(self.root / 'pkgvar', alias)
        self.assertEqual(self.run_guard([str(alias) + '/data']), 0)
        self.assertFalse((self.root / 'user.log').exists())

    def test_different_directory_is_refused_before_any_change(self):
        (self.root / 'other/data').mkdir(parents=True)
        self.assertEqual(self.run_guard([str(self.root / 'other/data')]), g.REFUSED)
        self.assertIn('数据目录保护', (self.root / 'user.log').read_text(encoding='utf-8'))
        self.assertTrue(all(call[0] in {'ps', 'inspect'} for call in self.calls))

    def test_docker_unreachable_is_skipped_not_failed(self):
        with patch.object(g, 'docker', side_effect=OSError('denied')), patch.object(g.os.path, 'exists', return_value=True):
            self.assertEqual(g.main('install'), 0)


class ServerEntrypointIdentityTests(unittest.TestCase):
    """Run the real fnOS server-entrypoint.sh with paths redirected to a temp dir."""

    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)
        source = (ROOT / 'fnos/app/docker/server-entrypoint.sh').read_text()
        self.script = self.root / 'entrypoint.sh'
        self.script.write_text(source.replace('TOKEN_DIR=/run/localmediamanager', 'TOKEN_DIR="$TEST_RUN"')
                                     .replace('exec /entrypoint.sh', 'echo STARTED'))

    def tearDown(self):
        self.temp.cleanup()

    def start(self, name):
        case = self.root / name
        env = dict(os.environ, TEST_RUN=str(case / 'run'), LMM_DATA_ROOT=str(case / 'data'))
        env.pop('LMM_DATABASE_PATH', None)
        return subprocess.run(['sh', str(self.script)], env=env, capture_output=True, text=True).returncode

    def database(self, name):
        path = self.root / name / 'data/data/LocalMediaManager.db'
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text('db')

    def test_first_install_then_restart(self):
        self.assertEqual(self.start('a'), 0)
        identity = (self.root / 'a/run/data-identity').read_text()
        self.assertEqual(identity, (self.root / 'a/data/.lmm-data-identity').read_text())
        self.database('a')
        self.assertEqual(self.start('a'), 0)

    def test_installed_instance_with_empty_data_is_refused(self):
        self.assertEqual(self.start('a'), 0)
        (self.root / 'b/run').mkdir(parents=True)
        (self.root / 'b/run/data-identity').write_text((self.root / 'a/run/data-identity').read_text())
        self.assertEqual(self.start('b'), 78)
        self.assertFalse((self.root / 'b/data/data/LocalMediaManager.db').exists())

    def test_foreign_or_unmarked_database_is_refused(self):
        self.assertEqual(self.start('a'), 0)
        for name, marker in (('c', 'other-id'), ('d', None)):
            self.database(name)
            (self.root / name / 'run').mkdir(parents=True)
            (self.root / name / 'run/data-identity').write_text((self.root / 'a/run/data-identity').read_text())
            if marker:
                (self.root / name / 'data/.lmm-data-identity').write_text(marker)
            self.assertEqual(self.start(name), 78, name)

    def test_existing_unmarked_installation_is_adopted(self):
        self.database('e')
        self.assertEqual(self.start('e'), 0)
        self.assertEqual((self.root / 'e/run/data-identity').read_text(),
                         (self.root / 'e/data/.lmm-data-identity').read_text())


if __name__ == '__main__':
    unittest.main(verbosity=2)
