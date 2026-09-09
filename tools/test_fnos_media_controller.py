"""Linux native controller tests. Docker/API are mocked here; live Docker
ordering and proxy recovery are covered by the separate Compose experiment.
"""
import copy
import importlib.util
import json
import os
import re
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location('media_controller', ROOT / 'fnos/cmd/media_auth_controller.py')
m = importlib.util.module_from_spec(spec)
spec.loader.exec_module(m)
TEMPLATE = (ROOT / 'fnos/cmd/media-auth.compose.yaml').read_text()


class FakeController(m.Controller):
    def __init__(self, root):
        self.app, self.var = str(root / 'app'), str(root / 'state')
        self.template = TEMPLATE
        self.image = re.search(r'    image: (ghcr.io/[^\n]+/localmediamanager-server:[0-9.]+)', TEMPLATE).group(1)
        self.env = {'PATH': '/usr/bin:/bin', 'TRIM_API_TOKEN': 'test-token-never-persist'}
        self.paths, self.operations, self.states = [], [], []
        self.server = {'Id': 'server-old', 'State': {'Running': True}, 'Mounts': [
            {'Type': 'bind', 'Source': self.var + '/data', 'Destination': '/data', 'RW': True}],
            'Config': {'Image': self.image, 'Env': ['LMM_MEDIA_AUTHORIZED=0', 'LMM_FNOS_MEDIA_HOST_PATH=']}}
        self.gateway = {'Id': 'gateway-fixed', 'State': {'Running': True}, 'Config': {'Image': 'nginx:1.27-alpine'}}

    def current_paths(self):
        return self.paths

    def container(self, service):
        return copy.deepcopy(self.server if service == m.SERVER else self.gateway)

    def docker(self, *args, document=None, timeout=35):
        if args[0] == 'compose' and 'config' in args:
            return json.dumps({'services': {m.SERVER: {'volumes': [
                {'type': v['Type'], 'source': v['Source'], 'target': v['Destination'], 'read_only': not v['RW']}
                for v in self.server['Mounts'] if v['Destination'] != '/media']}}})
        self.operations.append((args, document))
        if args[0] == 'compose':
            self.server['Id'] = 'server-updated'
            self.server['Mounts'] = [v for v in self.server['Mounts'] if v['Destination'] != '/media']
            if self.paths:
                self.server['Mounts'].append({'Type': 'bind', 'Source': self.paths[0], 'Destination': '/media', 'RW': False})
            self.server['Config']['Env'] = ['LMM_MEDIA_AUTHORIZED=' + ('1' if self.paths else '0'),
                                            'LMM_FNOS_MEDIA_HOST_PATH=' + (self.paths[0] if self.paths else '')]
        return ''

    def status(self, state):
        self.states.append(state)


class ControllerTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)
        self.c = FakeController(self.root)
        self.http = patch.object(m, 'unix_request', return_value=(200, b'ok'))
        self.http.start()

    def tearDown(self):
        self.http.stop()
        self.temp.cleanup()

    def response(self, paths):
        return json.dumps({'code': 0, 'data': {'paths': paths}})

    def test_parse_authorized_empty_and_multiple(self):
        self.assertEqual(m.parse_paths(200, self.response(['/media-root'])), ['/media-root'])
        self.assertEqual(m.parse_paths(200, self.response([])), [])
        with self.assertRaises(m.SyncError):
            m.parse_paths(200, self.response(['/one', '/two']))

    def test_trusted_template_matches_release_template(self):
        self.assertEqual(TEMPLATE, (ROOT / 'fnos/app/docker/docker-compose.media-template.yaml').read_text())

    def test_malformed_and_non_success_are_not_authorization(self):
        for status, body in [(500, self.response(['/one'])), (200, '{}'), (200, 'bad'), (200, '{"code":true,"data":{"paths":[]}}')]:
            with self.subTest(body=body), self.assertRaises(m.SyncError):
                m.parse_paths(status, body)

    def test_reject_path_injection(self):
        for path in ['/', 'relative', '/one/../etc', '/one\nprivileged: true', '/one\x00', '/one:/two', 1]:
            with self.subTest(path=path), self.assertRaises(m.SyncError):
                m.parse_paths(200, self.response([path]))

    def test_yaml_and_compose_escaping(self):
        text = m.render(TEMPLATE, ["/media/'${HOME}"])
        self.assertIn("source: '/media/''$${HOME}'", text)
        self.assertIn('read_only: true', text)
        self.assertIn('create_host_path: false', text)

    def test_first_authorization_and_gateway_hup(self):
        self.c.paths = ['/authorized']
        self.c.reconcile()
        self.assertTrue(self.c.matches(self.c.server, self.c.paths))
        self.assertEqual(self.c.operations[0][0], ('compose', '--env-file', '/dev/null', '-p', m.PROJECT,
            '--project-directory', self.c.app + '/docker', '-f', '-', 'up', '-d', '--no-deps', '--no-build', '--pull', 'never', m.SERVER))
        self.assertIn((('kill', '--signal', 'HUP', 'gateway-fixed'), None), self.c.operations)
        self.assertEqual((self.root / 'state/run/fnos-authorized-media-path').read_text(), '/authorized\n')
        self.assertNotIn('test-token-never-persist', (self.root / 'app/docker/docker-compose.yaml').read_text())

    def test_changed_and_revoked_authorization(self):
        for paths in [['/one'], ['/two'], []]:
            self.c.paths = paths
            self.c.reconcile()
            self.assertTrue(self.c.matches(self.c.server, paths))
        self.assertFalse((self.root / 'state/run/fnos-authorized-media-path').exists())
        self.assertNotIn('target: /media', (self.root / 'app/docker/docker-compose.yaml').read_text())

    def test_unchanged_does_not_recreate_or_hup(self):
        self.c.paths = ['/one']
        self.c.reconcile()
        self.c.operations.clear()
        self.c.reconcile()
        self.assertEqual(self.c.operations, [])

    def test_stopped_or_disabled_never_starts_server(self):
        self.c.paths = ['/one']
        self.c.server['State']['Running'] = False
        self.c.reconcile()
        self.c.server['State']['Running'] = True
        self.c.reconcile(lambda: False)
        self.assertEqual(self.c.operations, [])

    def test_data_mismatch_fails_before_docker_update(self):
        self.c.server['Mounts'][0]['Source'] = '/other-data'
        self.c.paths = ['/one']
        with self.assertRaises(m.SyncError):
            self.c.reconcile()
        self.assertEqual(self.c.operations, [])

    def test_other_version_is_left_to_platform(self):
        self.c.server['Config']['Image'] = 'unrelated:latest'
        self.c.paths = ['/one']
        self.c.reconcile()
        self.assertEqual(self.c.operations, [])

    def test_other_gateway_image_is_not_signalled(self):
        self.c.paths = ['/one']
        self.c.gateway['Config']['Image'] = 'other:latest'
        with self.assertRaises(m.SyncError):
            self.c.reconcile()
        self.assertEqual(self.c.operations, [])

    def test_untrusted_application_compose_is_not_executed(self):
        target = self.root / 'app/docker/docker-compose.yaml'
        target.parent.mkdir(parents=True)
        target.write_text('services: {evil: {privileged: true}}')
        self.c.paths = ['/one']
        self.c.reconcile()
        self.assertNotIn('privileged: true', self.c.operations[0][1])

    def test_atomic_replace_does_not_follow_file_symlink(self):
        victim = self.root / 'victim'
        victim.write_text('untouched')
        link = self.root / 'link'
        link.symlink_to(victim)
        m.atomic(str(link), 'new-value')
        self.assertEqual(victim.read_text(), 'untouched')
        self.assertFalse(link.is_symlink())

    def test_runtime_parent_symlink_is_rejected(self):
        victim = self.root / 'victim'
        victim.mkdir()
        (self.root / 'link').symlink_to(victim, target_is_directory=True)
        with self.assertRaises(OSError):
            m.atomic(str(self.root / 'link/output'), 'must-not-write')
        self.assertFalse((victim / 'output').exists())

    def test_lock_excludes_concurrent_updates(self):
        with patch.object(m, 'CONTROL', str(self.root)):
            with m.lock('worker.lock'):
                with self.assertRaises(m.SyncError):
                    with m.lock('worker.lock', timeout=0):
                        self.fail('double lock')

    def test_non_root_cannot_invoke_lifecycle(self):
        with patch.object(m.os, 'geteuid', return_value=1000), self.assertRaises(m.SyncError):
            m.run('start')

    def test_query_subprocess_is_demoted_and_token_not_on_command_line(self):
        result = type('Result', (), {'returncode': 0, 'stdout': '["/one"]'})()
        account = type('Account', (), {'pw_uid': 984, 'pw_gid': 979})()
        with patch.object(m.pwd, 'getpwnam', return_value=account), patch.object(m.os, 'getgrouplist', return_value=[979]), patch.object(m.subprocess, 'run', return_value=result) as call:
            self.assertEqual(m.Controller.current_paths(self.c), ['/one'])
            self.assertEqual(call.call_args.kwargs['user'], 984)
            self.assertNotIn('test-token-never-persist', ' '.join(call.call_args.args[0]))

    def test_ambiguous_service_rejected(self):
        with patch.object(self.c, 'docker', return_value='one\ntwo\n'), self.assertRaises(m.SyncError):
            m.Controller.container(self.c, m.SERVER)

    def test_non_media_changes_refused(self):
        config = {'services': {m.SERVER: {'volumes': []}}}
        with patch.object(self.c, 'docker', return_value=json.dumps(config)), self.assertRaises(m.SyncError):
            self.c.protect_existing_mounts(self.c.server, TEMPLATE)

    def test_callback_stages_without_docker(self):
        self.c.paths = ['/one']
        with patch.object(self.c, 'container', side_effect=FileNotFoundError()):
            self.c.reconcile()
        self.assertEqual(self.c.states[-1], 'staged-docker-unavailable')
        self.assertIn("source: '/one'", (self.root / 'app/docker/docker-compose.yaml').read_text())
        self.assertEqual(self.c.operations, [])

    def test_query_failure_clears_previous_authorization(self):
        self.c.paths = ['/one']
        self.c.reconcile()
        self.c.paths = []
        with patch.object(self.c, 'current_paths', side_effect=m.SyncError('missing-current-api-token')):
            self.c.reconcile()
        self.assertTrue(self.c.matches(self.c.server, []))
        self.assertFalse((self.root / 'state/run/fnos-authorized-media-path').exists())
        self.assertEqual(self.c.states[-1], 'authorization-query-failed')

    def test_query_user_cannot_be_root(self):
        account = type('Account', (), {'pw_uid': 0})()
        with patch.object(m.pwd, 'getpwnam', return_value=account), self.assertRaises(m.SyncError):
            m.Controller.current_paths(self.c)

    def test_lifecycle_start_refresh_and_stop(self):
        with patch.object(m, 'CONTROL', str(self.root)), patch.object(m, 'Controller', return_value=self.c), patch.object(m, 'trusted_file', return_value=TEMPLATE), patch.object(m.subprocess, 'Popen') as spawn:
            self.assertEqual(m.run('start'), 0)
            first = m.generation()
            self.assertTrue(first)
            self.assertEqual(m.run('refresh'), 0)
            self.assertNotEqual(m.generation(), first)
            self.assertEqual(spawn.call_count, 2)
            self.assertEqual(set(spawn.call_args.kwargs['env']), set(self.c.env) | {'LMM_MEDIA_GENERATION'})
            self.assertEqual(m.run('stop'), 0)
            self.assertEqual(m.generation(), '')
            self.assertTrue((self.root / 'stopped').exists())
            self.c.paths = ['/one']
            m.run('refresh')
            self.assertEqual(self.c.operations, [])

    def test_worker_failure_does_not_loop_recreate(self):
        (self.root / 'enabled').write_text('generation-one')
        with patch.object(m, 'CONTROL', str(self.root)), patch.dict(os.environ, {'LMM_MEDIA_GENERATION': 'generation-one'}), patch.object(m, 'Controller', return_value=self.c), patch.object(m, 'trusted_file', return_value=TEMPLATE), patch.object(self.c, 'reconcile', side_effect=m.SyncError('failed')) as reconcile:
            self.assertEqual(m.run('daemon'), 1)
            self.assertEqual(reconcile.call_count, 1)
            self.assertEqual(self.c.states[-1], 'synchronization-failed-restart-required')

    def test_native_refresh_replaces_worker_token_without_persisting(self):
        with patch.object(m, 'CONTROL', str(self.root)), patch.object(m, 'Controller', return_value=self.c), patch.object(m, 'trusted_file', return_value=TEMPLATE), patch.object(m.subprocess, 'Popen') as spawn:
            m.run('start')
            old_generation = m.generation()
            self.c.env['TRIM_API_TOKEN'] = 'rotated-fixture-token'
            m.run('refresh')
            self.assertNotEqual(old_generation, m.generation())
            self.assertEqual(spawn.call_args.kwargs['env']['TRIM_API_TOKEN'], 'rotated-fixture-token')
            for path in self.root.iterdir():
                if path.is_file():
                    self.assertNotIn('rotated-fixture-token', path.read_text())
            m.run('stop')

    def test_docker_errors_are_redacted(self):
        result = type('Result', (), {'returncode': 1, 'stdout': '', 'stderr': 'secret-value'})()
        with patch.object(m.subprocess, 'run', return_value=result):
            with self.assertRaisesRegex(m.SyncError, '^docker-operation-failed$'):
                m.Controller.docker(self.c, 'ps')


if __name__ == '__main__':
    unittest.main(verbosity=2)
