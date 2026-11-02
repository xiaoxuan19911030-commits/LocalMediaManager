"""Linux native controller tests. Docker/API are mocked here; live Docker
ordering and proxy recovery are covered by the separate Compose experiment.
"""
import copy
import importlib.util
import json
import os
import re
import sqlite3
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location('media_controller', ROOT / 'fnos/cmd/media_auth_controller.py')
m = importlib.util.module_from_spec(spec)
spec.loader.exec_module(m)
TEMPLATE = (ROOT / 'fnos/cmd/media-auth.compose.yaml').read_text()


class DiagnosticLogRetentionTests(unittest.TestCase):
    def test_diagnostic_log_and_backup_remain_bounded(self):
        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp) / 'fnos-upgrade-diagnostic.log'
            path.write_bytes(b'legacy\n' * 1000)
            with patch.object(m, 'LOG_PATH', str(path)), \
                    patch.object(m, 'MAX_DIAGNOSTIC_LOG_BYTES', 256), \
                    patch.object(m, 'MAX_DIAGNOSTIC_ENTRY_BYTES', 80), \
                    patch.object(m, 'LOG_STAGES', True):
                for number in range(20):
                    m.diagnostic('entry-%02d %s' % (number, 'x' * 100))
                m.stage('COMPLETE')
            self.assertLessEqual(path.stat().st_size, 256)
            self.assertLessEqual(Path(str(path) + '.1').stat().st_size, 256)
            self.assertIn(b'stage=COMPLETE', path.read_bytes())


class FakeController(m.Controller):
    def __init__(self, root):
        self.app, self.var = str(root / 'app'), str(root / 'state')
        self.template = TEMPLATE
        self.image = re.search(r'    image: (ghcr.io/[^\n]+/localmediamanager-server:[0-9.]+)', TEMPLATE).group(1)
        self.gateway_images = {m.template_service_image(TEMPLATE, m.GATEWAY), 'nginx:1.27-alpine'}
        self.env = {'PATH': '/usr/bin:/bin', 'TRIM_API_TOKEN': 'test-token-never-persist'}
        self.paths, self.operations, self.states = [], [], []
        self.server = {'Id': 'server-old', 'State': {'Running': True}, 'Mounts': [
            {'Type': 'bind', 'Source': self.var + '/data', 'Destination': '/data', 'RW': True}],
            'Config': {'Image': self.image, 'Env': ['LMM_MEDIA_AUTHORIZED=0', 'LMM_LIBRARY_ROOTS=', 'LMM_FNOS_MEDIA_MOUNTS=', 'LMM_IMAGE_ROOT=/data/MediaStorage', 'LMM_BACKUP_ROOT=/data/data/backups']}}
        self.gateway = {'Id': 'gateway-fixed', 'State': {'Running': True}, 'Config': {'Image': 'nginx:1.27-alpine'}}

    def current_paths(self):
        return self.paths

    def container(self, service):
        return copy.deepcopy(self.server if service == m.SERVER else self.gateway)

    def docker(self, *args, document=None, timeout=35):
        if args[0] == 'compose' and 'config' in args:
            return json.dumps({'services': {m.SERVER: {'volumes': [
                {'type': v['Type'], 'source': v['Source'], 'target': v['Destination'], 'read_only': not v['RW']}
                for v in self.server['Mounts'] if not v['Destination'].startswith(m.MEDIA_CONTAINER_ROOT + '/')]}}})
        self.operations.append((args, document))
        if args[0] == 'compose' and m.GATEWAY in args:
            self.gateway['Id'] = 'gateway-updated'
        elif args[0] == 'compose':
            if self.server is None:
                self.server = {'Id': 'server-created', 'State': {'Running': True}, 'Mounts': [
                    {'Type': 'bind', 'Source': self.var + '/data', 'Destination': '/data', 'RW': True}],
                    'Config': {'Image': self.image, 'Env': ['LMM_IMAGE_ROOT=/data/MediaStorage', 'LMM_BACKUP_ROOT=/data/data/backups']}}
            self.server['Id'] = 'server-updated'
            self.server['State']['Running'] = True
            self.server['Mounts'] = [v for v in self.server['Mounts'] if not v['Destination'].startswith(m.MEDIA_CONTAINER_ROOT + '/')]
            roots = []
            mapping = {}
            for path in self.paths:
                target = m.MEDIA_CONTAINER_ROOT + '/' + m.hashlib.sha256(path.encode()).hexdigest()[:12]
                roots.append(target)
                mapping[path] = target
                self.server['Mounts'].append({'Type': 'bind', 'Source': path, 'Destination': target, 'RW': True})
            self.server['Config']['Env'] = ['LMM_MEDIA_AUTHORIZED=' + ('1' if self.paths else '0'),
                                            'LMM_LIBRARY_ROOTS=' + ','.join(roots),
                                            'LMM_FNOS_MEDIA_MOUNTS=' + (json.dumps(mapping, separators=(',', ':')) if mapping else ''),
                                            'LMM_IMAGE_ROOT=/data/MediaStorage',
                                            'LMM_BACKUP_ROOT=/data/data/backups']
        return ''

    def status(self, state):
        self.states.append(state)
        m.atomic(self.var + '/run/fnos-media-sync-status.json', json.dumps({'state': state}) + '\n')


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
        self.assertEqual(m.parse_paths(200, self.response(['/two', '/one'])), ['/one', '/two'])

    def test_trusted_template_matches_release_template(self):
        # Single source: the trusted native template is a byte-identical copy
        # of the packaged Compose that fnOS App Center itself runs.
        self.assertEqual(TEMPLATE, (ROOT / 'fnos/app/docker/docker-compose.yaml').read_text())
        self.assertFalse((ROOT / 'fnos/app/docker/docker-compose.media-template.yaml').exists())
        self.assertEqual(TEMPLATE.count('      # LMM_MEDIA_VOLUME\n'), 1)
        self.assertEqual(TEMPLATE.count('      # LMM_STORAGE_VOLUMES\n'), 1)

    def test_all_runtime_images_pull_only_when_missing(self):
        files = [
            ROOT / 'fnos/app/docker/docker-compose.yaml',
            ROOT / 'fnos/cmd/media-auth.compose.yaml',
        ]
        # Core services only: Amane, MetaTube and the scraper proxy are
        # deployed independently and are not part of the LMM package.
        expected_services = {
            'localmediamanager-server',
            'localmediamanager-gateway-proxy',
            'localmediamanager-remote-edge',
        }
        for path in files:
            text = path.read_text()
            blocks = re.findall(
                r'(?ms)^  ([A-Za-z0-9_-]+):\s*\n(.*?)(?=^  [A-Za-z0-9_-]+:\s*$|^networks:\s*$|\Z)',
                text,
            )
            image_blocks = {
                name: body for name, body in blocks if re.search(r'(?m)^    image:', body)
            }
            with self.subTest(path=path.name):
                self.assertEqual(set(image_blocks), expected_services)
                for service, body in image_blocks.items():
                    with self.subTest(service=service):
                        self.assertRegex(body, r'(?m)^    pull_policy: never\s*$')
                for forbidden in ('LMM_PERSIST_ROOT', ':-/var/', '/vol1/', 'scraper-proxy', 'metatube',
                                  'amane', 'xray', ':latest', 'LMM_DOCKER_PROVIDER'):
                    self.assertNotIn(forbidden, text)
                self.assertEqual(text.count('${TRIM_PKGVAR:?TRIM_PKGVAR is required}/data:/data'), 1)

    def test_media_order_fixture_keeps_its_two_local_release_images(self):
        path = ROOT / 'tools/fixtures/fnos-media-order/docker-compose.media-template.yaml'
        text = path.read_text()
        self.assertEqual(text.count('pull_policy: missing'), 2)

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
        self.assertIn('target: /media-roots/', text)

    def test_custom_storage_mounts_are_resolved_from_persisted_container_paths(self):
        authorized = Path(self.root / 'authorized')
        media = authorized / 'resources'
        backup = authorized / 'backups'
        media.mkdir(parents=True)
        backup.mkdir()
        host = str(authorized)
        stable = m.hashlib.sha256(host.encode('utf-8')).hexdigest()[:12]
        database = Path(self.c.var) / 'data' / 'data' / 'LocalMediaManager.db'
        database.parent.mkdir(parents=True)
        connection = sqlite3.connect(database)
        try:
            connection.execute('CREATE TABLE AppSettings(Key TEXT PRIMARY KEY, ValueJson TEXT NOT NULL)')
            connection.executemany('INSERT INTO AppSettings(Key,ValueJson) VALUES(?,?)', [
                ('mediaStorage.rootPath', json.dumps('/media-roots/' + stable + '/resources')),
                ('dataBackup.backupDirectory', json.dumps('/media-roots/' + stable + '/backups')),
            ])
            connection.commit()
        finally:
            connection.close()

        storage = self.c.storage_mounts([host])
        self.assertEqual(storage['media_source'], str(media.resolve()))
        self.assertEqual(storage['backup_source'], str(backup.resolve()))
        rendered = m.render(TEMPLATE, [host], storage)
        self.assertIn('target: /media-storage', rendered)
        self.assertIn('target: /backup-storage', rendered)
        self.assertIn('LMM_IMAGE_ROOT: /media-storage', rendered)
        self.assertIn('LMM_BACKUP_ROOT: /backup-storage', rendered)
        self.assertIn('read_only: false', rendered)
        self.assertIn('create_host_path: false', rendered)

    def test_custom_storage_mounts_allow_authorized_root_itself(self):
        authorized = Path(self.root / 'authorized-root')
        authorized.mkdir(parents=True)
        host = str(authorized)
        stable = m.hashlib.sha256(host.encode('utf-8')).hexdigest()[:12]
        database = Path(self.c.var) / 'data' / 'data' / 'LocalMediaManager.db'
        database.parent.mkdir(parents=True)
        connection = sqlite3.connect(database)
        try:
            connection.execute('CREATE TABLE AppSettings(Key TEXT PRIMARY KEY, ValueJson TEXT NOT NULL)')
            connection.execute('INSERT INTO AppSettings(Key,ValueJson) VALUES(?,?)',
                               ('mediaStorage.rootPath', json.dumps('/media-roots/' + stable)))
            connection.commit()
        finally:
            connection.close()
        storage = self.c.storage_mounts([host])
        self.assertEqual(storage['media_source'], str(authorized.resolve()))

    def test_first_authorization_recreates_server_then_gateway(self):
        self.c.paths = ['/authorized']
        self.c.reconcile()
        self.assertTrue(self.c.matches(self.c.server, self.c.paths))
        self.assertEqual(self.c.operations[0][0], ('compose', '--env-file', '/dev/null', '-p', m.PROJECT,
            '--project-directory', self.c.app + '/docker', '-f', '-', 'up', '-d', '--force-recreate', '--no-deps',
            '--no-build', '--pull', 'never', m.SERVER))
        gateway_operation = next(operation for operation in self.c.operations if operation[0][-1:] == (m.GATEWAY,))
        self.assertEqual(gateway_operation[0], ('compose', '--env-file', '/dev/null', '-p', m.PROJECT,
            '--project-directory', self.c.app + '/docker', '-f', '-', 'up', '-d', '--force-recreate', '--no-deps',
            '--no-build', '--pull', 'never', m.GATEWAY))
        self.assertEqual(self.c.gateway['Id'], 'gateway-updated')
        self.assertNotIn('test-token-never-persist', (self.root / 'app/docker/docker-compose.yaml').read_text())

    def test_changed_and_revoked_authorization(self):
        for paths in [['/one'], ['/one', '/two'], ['/two'], []]:
            self.c.paths = paths
            self.c.reconcile()
            self.assertTrue(self.c.matches(self.c.server, paths))
        self.assertNotIn('target: /media-roots/', (self.root / 'app/docker/docker-compose.yaml').read_text())

    def test_unchanged_does_not_recreate_server_or_gateway(self):
        self.c.paths = ['/one']
        self.c.reconcile()
        self.c.operations.clear()
        self.c.reconcile()
        self.assertEqual(self.c.operations, [])

    def test_stopped_non_release_server_never_starts_server(self):
        self.c.paths = ['/one']
        self.c.server['State']['Running'] = False
        self.c.server['Config']['Image'] = 'unrelated:latest'
        self.c.reconcile()
        self.assertEqual(self.c.operations, [])

    def test_stopped_release_server_is_left_to_platform(self):
        # fnOS App Center owns starting/recreating the project; the
        # controller only stages the media document for the next handoff.
        self.c.paths = ['/one']
        self.c.server['State']['Running'] = False
        self.c.reconcile()
        self.assertFalse(self.c.server['State']['Running'])
        self.assertEqual(self.c.operations, [])
        self.assertEqual(self.c.states[-1], 'staged-awaiting-platform-start')
        self.assertIn("source: '/one'", (self.root / 'app/docker/docker-compose.yaml').read_text())

    def test_missing_server_never_bootstraps_project(self):
        self.c.paths = ['/one']
        self.c.server = None
        self.c.reconcile()
        self.assertIsNone(self.c.server)
        self.assertEqual(self.c.operations, [])
        self.assertEqual(self.c.states[-1], 'staged-awaiting-platform-start')

    def test_data_alias_is_accepted_by_physical_path(self):
        os.makedirs(self.c.var + '/data', exist_ok=True)
        alias = self.root / 'alias-pkgvar'
        os.symlink(self.c.var, alias)
        self.assertTrue(self.c.data_mount_allowed(str(alias) + '/data'))
        self.assertFalse(self.c.data_mount_allowed(str(self.root / 'other-root') + '/data'))
        self.c.server['Mounts'][0]['Source'] = str(alias) + '/data'
        self.c.paths = ['/one']
        self.c.reconcile()
        self.assertTrue(self.c.matches(self.c.server, ['/one']))

    def test_data_safety_errors_have_dedicated_exit_code(self):
        self.assertEqual(m.DATA_SAFETY_EXIT, 65)
        self.assertIn('persistent-data-mount-mismatch', m.DATA_SAFETY_ERRORS)
        self.assertIn('non-media-mount-change-refused', m.DATA_SAFETY_ERRORS)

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

    def test_versioned_gateway_image_comes_from_template(self):
        gateway = m.template_service_image(TEMPLATE, m.GATEWAY)
        self.assertRegex(gateway, r'^ghcr\.io/xiaoxuan19911030-commits/localmediamanager-gateway:[0-9]\.[0-9]\.[0-9]$')
        self.assertEqual(gateway.rsplit(':', 1)[1], (ROOT / 'VERSION').read_text().strip())
        self.assertNotIn('image: nginx:', TEMPLATE)
        self.c.paths = ['/one']
        self.c.gateway['Config']['Image'] = gateway
        self.c.reconcile()
        self.assertTrue(self.c.matches(self.c.server, ['/one']))
        self.assertEqual(self.c.gateway['Id'], 'gateway-updated')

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

    def test_non_root_lifecycle_is_not_rejected_at_init(self):
        control = self.root.joinpath('control')
        control.mkdir()
        control.chmod(0o700)
        with (patch.object(m.os, 'geteuid', return_value=1000),
              patch.object(m, 'CONTROL', str(control)),
              patch.object(m, 'Controller', return_value=self.c),
              patch.object(m, 'trusted_file', return_value=TEMPLATE),
              patch.object(m.os, 'lstat', return_value=type('Info', (), {'st_mode': 0o040700, 'st_uid': 1000})()),
              patch.object(m.subprocess, 'Popen')):
            self.assertEqual(m.run('start'), 0)

    def test_non_root_selects_package_runtime_control_directory(self):
        expected = self.root / 'pkgvar' / 'run' / 'media-auth-control'
        with (patch.object(m.os, 'geteuid', return_value=1000),
              patch.object(m, 'CONTROL', m.DEFAULT_CONTROL),
              patch.dict(m.os.environ, {'TRIM_PKGVAR': str(self.root / 'pkgvar')}, clear=False)):
            m.configure_control()
            self.assertEqual(Path(m.CONTROL), expected)

    def test_trusted_file_accepts_fnOS_package_owner_without_write_bits(self):
        path = self.root / 'native.py'
        path.write_text('ok')
        account = type('Account', (), {'pw_uid': 1000})()
        def lstat(item):
            mode = 0o100755 if item == path else 0o040755
            return type('Info', (), {'st_mode': mode, 'st_uid': 1000 if item == path else 0})()
        with patch.object(m.pwd, 'getpwnam', return_value=account), patch.object(Path, 'lstat', lstat):
            self.assertEqual(m.trusted_file(path), 'ok')

    def test_trusted_file_rejects_group_or_world_writable_native_code(self):
        path = self.root / 'native.py'
        path.write_text('ok')
        path.chmod(0o775)
        account = type('Account', (), {'pw_uid': 1000})()
        with patch.object(m.pwd, 'getpwnam', return_value=account), self.assertRaises(m.SyncError):
            m.trusted_file(path)

    def test_directory_component_falls_back_to_opath_for_fnOS_mount_root(self):
        calls = []
        def fake_open(part, flags, dir_fd=None):
            calls.append((part, flags, dir_fd))
            if len(calls) == 1:
                raise PermissionError(13, 'permission denied')
            return 42
        with patch.object(m.os, 'open', side_effect=fake_open):
            self.assertEqual(m.open_directory_component('vol1', 7), 42)
        self.assertEqual(calls[0][0], 'vol1')
        self.assertTrue(calls[1][1] & m.os.O_PATH)
        self.assertTrue(calls[1][1] & m.os.O_NOFOLLOW)

    def test_query_subprocess_inherits_lifecycle_identity_and_hides_token(self):
        result = type('Result', (), {'returncode': 0, 'stdout': '["/one"]'})()
        account = type('Account', (), {'pw_uid': 984, 'pw_gid': 979})()
        with patch.object(m.pwd, 'getpwnam', return_value=account), patch.object(m.subprocess, 'run', return_value=result) as call:
            self.assertEqual(m.Controller.current_paths(self.c), ['/one'])
            self.assertNotIn('user', call.call_args.kwargs)
            self.assertNotIn('group', call.call_args.kwargs)
            self.assertNotIn('extra_groups', call.call_args.kwargs)
            self.assertNotIn('cwd', call.call_args.kwargs)
            self.assertEqual(call.call_args.kwargs['env']['TRIM_PKGVAR'], self.c.var)
            self.assertNotIn('test-token-never-persist', ' '.join(call.call_args.args[0]))

    def test_official_query_success_persists_authorized_path(self):
        authorized = self.root / 'authorized'
        authorized.mkdir()
        state = self.root / 'state'
        response = self.response([str(authorized)])
        with (patch.dict(m.os.environ, {'TRIM_PKGVAR': str(state), 'TRIM_API_TOKEN': 'token'}, clear=False),
              patch.object(m, 'unix_request', return_value=(200, response.encode()))):
            self.assertEqual(m.query(), [str(authorized)])
        self.assertEqual((state / 'run/fnos-authorized-media-paths').read_text(), str(authorized) + '\n')

    def test_official_query_accepts_authorized_roots_not_visible_to_package_user(self):
        state = self.root / 'state'
        paths = ['/vol1/1000/one', '/vol3/1000/two', '/vol3/1000/three']
        with (patch.dict(m.os.environ, {'TRIM_PKGVAR': str(state), 'TRIM_API_TOKEN': 'token'}, clear=False),
              patch.object(m, 'unix_request', return_value=(200, self.response(paths).encode())),
              patch.object(m.os.path, 'isdir', return_value=False),
              patch.object(m.os, 'access', return_value=False)):
            self.assertEqual(m.query(), sorted(paths))
        self.assertEqual((state / 'run/fnos-authorized-media-paths').read_text(), ''.join(path + '\n' for path in sorted(paths)))

    def test_multiple_roots_keep_stable_ids_across_order_delete_and_readd(self):
        roots = ['/vol1/1000/one', '/vol3/1000/two']
        self.c.paths = roots
        self.c.reconcile()
        first = {mount['Source']: mount['Destination'] for mount in self.c.server['Mounts'] if mount['Destination'].startswith(m.MEDIA_CONTAINER_ROOT + '/')}
        self.c.paths = [roots[1], '/vol3/1000/three', roots[0]]
        self.c.reconcile()
        second = {mount['Source']: mount['Destination'] for mount in self.c.server['Mounts'] if mount['Destination'].startswith(m.MEDIA_CONTAINER_ROOT + '/')}
        self.assertEqual(second[roots[0]], first[roots[0]])
        self.assertEqual(second[roots[1]], first[roots[1]])
        self.c.paths = ['/vol3/1000/three', roots[0]]
        self.c.reconcile()
        self.c.paths = [roots[1], roots[0], '/vol3/1000/three']
        self.c.reconcile()
        third = {mount['Source']: mount['Destination'] for mount in self.c.server['Mounts'] if mount['Destination'].startswith(m.MEDIA_CONTAINER_ROOT + '/')}
        self.assertEqual(third, second)

    def test_query_without_token_reads_persisted_path(self):
        authorized = self.root / 'authorized'
        state = self.root / 'state/run'
        state.mkdir(parents=True)
        (state / 'fnos-authorized-media-path').write_text(str(authorized) + '\n')
        with patch.dict(m.os.environ, {'TRIM_PKGVAR': str(state.parent), 'TRIM_API_TOKEN': ''}, clear=False):
            self.assertEqual(m.query(), [str(authorized)])

    def test_temporary_query_failure_preserves_persisted_path(self):
        authorized = self.root / 'authorized'
        state = self.root / 'state/run'
        state.mkdir(parents=True)
        cache = state / 'fnos-authorized-media-paths'
        cache.write_text(str(authorized) + '\n')
        with (patch.dict(m.os.environ, {'TRIM_PKGVAR': str(state.parent), 'TRIM_API_TOKEN': 'token'}, clear=False),
              patch.object(m, 'unix_request', side_effect=OSError('socket unavailable'))):
            self.assertEqual(m.query(), [str(authorized)])
        self.assertEqual(cache.read_text(), str(authorized) + '\n')

    def test_explicit_empty_query_clears_persisted_path(self):
        authorized = self.root / 'authorized'
        state = self.root / 'state/run'
        state.mkdir(parents=True)
        cache = state / 'fnos-authorized-media-paths'
        cache.write_text(str(authorized) + '\n')
        with (patch.dict(m.os.environ, {'TRIM_PKGVAR': str(state.parent), 'TRIM_API_TOKEN': 'token'}, clear=False),
              patch.object(m, 'unix_request', return_value=(200, self.response([]).encode()))):
            self.assertEqual(m.query(), [])
        self.assertFalse(cache.exists())

    def test_official_query_change_replaces_persisted_path(self):
        old = self.root / 'old'
        new = self.root / 'new'
        new.mkdir()
        state = self.root / 'state/run'
        state.mkdir(parents=True)
        cache = state / 'fnos-authorized-media-paths'
        cache.write_text(str(old) + '\n')
        with (patch.dict(m.os.environ, {'TRIM_PKGVAR': str(state.parent), 'TRIM_API_TOKEN': 'token'}, clear=False),
              patch.object(m, 'unix_request', return_value=(200, self.response([str(new)]).encode()))):
            self.assertEqual(m.query(), [str(new)])
        self.assertEqual(cache.read_text(), str(new) + '\n')

    def test_ambiguous_service_rejected(self):
        with patch.object(self.c, 'docker', return_value='one\ntwo\n'), self.assertRaises(m.SyncError):
            m.Controller.container(self.c, m.SERVER)

    def test_stale_server_container_is_ignored_when_current_image_is_unique(self):
        stale = {'Config': {'Image': 'ghcr.io/example/localmediamanager-server:1.9.7'}, 'State': {'Running': True}}
        current = copy.deepcopy(self.c.server)
        with patch.object(self.c, 'docker', side_effect=['stale\ncurrent\n', json.dumps([stale]), json.dumps([current])]):
            selected = m.Controller.container(self.c, m.SERVER)
        self.assertEqual(selected['Config']['Image'], self.c.image)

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

    def test_privileged_status_consumes_staged_before_reading_container(self):
        self.c.paths = ['/one']
        with patch.object(self.c, 'container', side_effect=PermissionError('docker denied')):
            self.c.reconcile()
        self.assertEqual(self.c.sync_state(), 'staged-docker-unavailable')
        with (patch.object(m, 'CONTROL', str(self.root)),
              patch.object(m, 'Controller', return_value=self.c),
              patch.object(m, 'trusted_file', return_value=TEMPLATE),
              patch.object(m.os, 'geteuid', return_value=0),
              patch.object(m.os, 'lstat', return_value=type('Info', (), {'st_mode': 0o040700, 'st_uid': 0})()),
              patch.object(self.c, 'consume_staged') as consume,
              patch.object(m, 'server_running', return_value=True)):
            self.assertEqual(m.run('status'), 0)
        consume.assert_called_once()
        self.assertEqual(self.c.sync_state(), 'staged-docker-unavailable')

    def test_status_result_ignores_staged_consumer_failure(self):
        with (patch.object(m, 'CONTROL', str(self.root)),
              patch.object(m, 'Controller', return_value=self.c),
              patch.object(m, 'trusted_file', return_value=TEMPLATE),
              patch.object(m.os, 'geteuid', return_value=0),
              patch.object(m.os, 'lstat', return_value=type('Info', (), {'st_mode': 0o040700, 'st_uid': 0})()),
              patch.object(self.c, 'consume_staged', side_effect=m.SyncError('docker-operation-failed')),
              patch.object(m, 'server_running', return_value=True)):
            self.assertEqual(m.run('status'), 0)
        with (patch.object(m, 'CONTROL', str(self.root)),
              patch.object(m, 'Controller', return_value=self.c),
              patch.object(m, 'trusted_file', return_value=TEMPLATE),
              patch.object(m.os, 'geteuid', return_value=0),
              patch.object(m.os, 'lstat', return_value=type('Info', (), {'st_mode': 0o040700, 'st_uid': 0})()),
              patch.object(self.c, 'consume_staged', return_value=False),
              patch.object(m, 'server_running', return_value=False)):
            self.assertEqual(m.run('status'), 3)

    def test_privileged_docker_unavailable_remains_retryable(self):
        self.c.status('staged-docker-unavailable')
        with (patch.object(m, 'CONTROL', str(self.root)),
              patch.object(self.c, 'container', side_effect=PermissionError('docker denied'))):
            self.assertFalse(self.c.consume_staged())
        self.assertEqual(self.c.sync_state(), 'staged-docker-unavailable')

    def test_privileged_missing_target_defers_then_reconciles_once(self):
        ready_server = copy.deepcopy(self.c.server)
        self.c.server = None
        self.c.paths = ['/one']
        self.c.status('staged-awaiting-platform-start')
        with patch.object(m, 'CONTROL', str(self.root)):
            self.assertFalse(self.c.consume_staged())
            self.assertEqual(self.c.sync_state(), 'staged-awaiting-platform-start')
            self.c.server = ready_server
            self.assertTrue(self.c.consume_staged())
            self.assertEqual(self.c.sync_state(), 'synchronized')
            operation_count = len(self.c.operations)
            for _ in range(3):
                self.assertFalse(self.c.consume_staged())
            self.assertEqual(len(self.c.operations), operation_count)

    def test_privileged_real_reconcile_error_is_terminal(self):
        self.c.status('staged-awaiting-platform-start')
        with (patch.object(m, 'CONTROL', str(self.root)),
              patch.object(self.c, 'reconcile', side_effect=m.SyncError('docker-operation-failed')),
              self.assertRaisesRegex(m.SyncError, '^docker-operation-failed$')):
            self.c.consume_staged()
        self.assertEqual(self.c.sync_state(), 'synchronization-failed-privileged-reconcile')

    def test_non_root_status_does_not_consume_staged(self):
        self.c.status('staged-awaiting-platform-start')
        with (patch.object(m, 'CONTROL', str(self.root)),
              patch.object(m, 'Controller', return_value=self.c),
              patch.object(m, 'trusted_file', return_value=TEMPLATE),
              patch.object(m.os, 'geteuid', return_value=984),
              patch.object(m.os, 'lstat', return_value=type('Info', (), {'st_mode': 0o040700, 'st_uid': 984})())):
            self.assertEqual(m.run('status'), 0)
        self.assertEqual(self.c.sync_state(), 'staged-awaiting-platform-start')
        self.assertEqual(self.c.operations, [])

    def test_query_failure_preserves_previous_authorization(self):
        cache = self.root / 'state/run/fnos-authorized-media-paths'
        cache.parent.mkdir(parents=True)
        cache.write_text('/one\n')
        self.c.paths = ['/one']
        self.c.reconcile()
        self.c.paths = []
        with patch.object(self.c, 'current_paths', side_effect=m.SyncError('missing-current-api-token')):
            self.c.reconcile()
        self.assertTrue(self.c.matches(self.c.server, []))
        self.assertEqual(cache.read_text(), '/one\n')
        self.assertEqual(self.c.states[-1], 'authorization-query-failed')

    def test_reconcile_never_writes_or_clears_authorization_state(self):
        cache = self.root / 'state/run/fnos-authorized-media-paths'
        cache.parent.mkdir(parents=True)
        cache.write_text('/official\n')
        for paths in [['/changed-outside-query'], []]:
            self.c.paths = paths
            self.c.reconcile()
            self.assertEqual(cache.read_text(), '/official\n')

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

    def test_polled_docker_success_does_not_append_output_and_failure_is_bounded(self):
        log = self.root / 'upgrade.log'
        success = type('Result', (), {'returncode': 0, 'stdout': 'private-output' * 10000, 'stderr': ''})()
        failure = type('Result', (), {'returncode': 1, 'stdout': '',
                                      'stderr': 'x' * 10000 + ' token=private-token'})()
        with patch.object(m, 'LOG_PATH', str(log)), patch.object(m.subprocess, 'run', return_value=success):
            self.assertEqual(m.Controller.docker(self.c, 'ps'), success.stdout)
        self.assertFalse(log.exists())
        with patch.object(m, 'LOG_PATH', str(log)), patch.object(m.subprocess, 'run', return_value=failure):
            with self.assertRaisesRegex(m.SyncError, '^docker-operation-failed$'):
                m.Controller.docker(self.c, 'ps')
        recorded = log.read_text()
        self.assertLess(len(recorded), 2300)
        self.assertNotIn('private-token', recorded)


class NoProjectOwnershipTests(unittest.TestCase):
    """fnOS App Center owns the Compose project; the controller never adopts,
    removes or bootstraps containers and never touches images."""

    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)
        self.c = FakeController(self.root)

    def tearDown(self):
        self.temp.cleanup()

    def test_controller_has_no_takeover_or_bootstrap_paths(self):
        for name in ('unmanaged_server', 'takeover_unmanaged_server'):
            self.assertFalse(hasattr(m.Controller, name), name)
        source = (ROOT / 'fnos/cmd/media_auth_controller.py').read_text()
        for forbidden in ("'rm'", "'pull'", "'load'", "DOCKER_PROJECT_BOOTSTRAP", 'LMM_PERSIST_ROOT', 'persist-root'):
            self.assertNotIn(forbidden, source)

    def test_no_container_removal_or_project_up_in_any_state(self):
        scenarios = [
            lambda c: setattr(c, 'server', None),
            lambda c: c.server['State'].update(Running=False),
            lambda c: c.server['Config'].update(Image='older:1.0.0'),
        ]
        for prepare in scenarios:
            c = FakeController(self.root)
            prepare(c)
            c.paths = ['/one']
            c.reconcile()
            for args, _ in c.operations:
                self.assertNotIn('rm', args)
                if args[0] == 'compose' and 'up' in args:
                    self.assertIn('--no-deps', args)

    def test_lifecycle_scripts_do_not_prepare_images(self):
        cmd = ROOT / 'fnos/cmd'
        self.assertFalse((cmd / 'image_update_controller.py').exists())
        self.assertFalse((cmd / 'lifecycle_preflight.py').exists())
        for name in ('main', 'install_init', 'upgrade_init', 'install_callback', 'upgrade_callback', 'config_callback'):
            text = (cmd / name).read_text()
            for forbidden in ('image_update_controller', 'lifecycle_preflight', 'docker load', 'docker pull', 'compose up'):
                self.assertNotIn(forbidden, text, name)


if __name__ == '__main__':
    unittest.main(verbosity=2)
