"""Run inside a disposable Linux test container with the local Docker socket.
The driver fixes the project to lmm-test and refuses existing resources. It
uses the production controller, a real Server/Gateway, and a fake fnOS API.
No NAS connection, production volume, or release artifact is used.
"""
import http.server
import importlib.util
import json
import os
import re
from pathlib import Path
import shutil
import socketserver
import subprocess
import threading
import time
import uuid
from urllib.parse import quote

ROOT = Path('/repo')
APP = Path(os.environ['LMM_TEST_ROOT']) / 'app'
STATE = APP.parent / 'state'
CMD = Path('/opt/lmm-native-test/cmd')
PROJECT = 'lmm-test'
desired = []
token = uuid.uuid4().hex
image = os.environ['LMM_NATIVE_TEST_IMAGE']
if not re.fullmatch(r'ghcr\.io/xiaoxuan19911030-commits/localmediamanager-server:[0-9]\.[0-9]\.[0-9]', image):
    raise ValueError('Unexpected test image')


def docker(*args, data=None):
    value = subprocess.run(['/usr/bin/docker', *args], input=data, text=True, capture_output=True, timeout=60)
    if value.returncode:
        raise RuntimeError('test Docker operation failed: ' + args[0])
    return value.stdout.strip()


def check(value, name):
    if not value:
        raise AssertionError(name)
    print(name + '=PASS', flush=True)


class ApiHandler(http.server.BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_POST(self):
        request = json.loads(self.rfile.read(int(self.headers['Content-Length'])))
        ok = (self.headers.get('Authorization') == 'Bearer ' + token and request['appName'] == 'localmediamanager'
              and request['req'] == 'trim.file.getSharedAccessibleFolders')
        body = json.dumps({'code': 0 if ok else 1, 'data': {'paths': desired}}).encode()
        self.send_response(200 if ok else 403)
        self.send_header('Content-Length', str(len(body)))
        self.end_headers()
        self.wfile.write(body)


def inspect_service(service):
    ids = docker('ps', '-aq', '--filter', 'label=com.docker.compose.project=lmm-test',
                 '--filter', 'label=com.docker.compose.service=' + service).split()
    if len(ids) != 1:
        raise AssertionError('test service identity mismatch')
    return json.loads(docker('inspect', ids[0]))[0]


def health():
    for _ in range(40):
        try:
            docker('exec', inspect_service('localmediamanager-server')['Id'], 'curl', '--max-time', '2', '--fail', '--silent', 'http://127.0.0.1:47831/health')
            return
        except RuntimeError:
            time.sleep(0.5)
    raise AssertionError('test Server did not become healthy')


def edge_health(edge_id):
    started_at = time.monotonic()
    for _ in range(12):
        try:
            code = docker('exec', edge_id, 'curl', '--noproxy', '*', '--silent', '--max-time', '2',
                          '--cacert', '/certs/lmm-local-ca.crt', '--resolve', 'localmediamanager-remote-edge:47931:127.0.0.1',
                          '-o', '/dev/null', '-w', '%{http_code}', 'https://localmediamanager-remote-edge:47931/health')
            if code == '200':
                return round(time.monotonic() - started_at, 3)
        except RuntimeError:
            pass
        time.sleep(0.5)
    raise AssertionError('Edge did not reconnect with verified TLS')


check(not docker('ps', '-aq', '--filter', 'label=com.docker.compose.project=lmm-test'), 'EXISTING_LMM_TEST_UNTOUCHED')
check(not docker('network', 'ls', '-q', '--filter', 'label=com.docker.compose.project=lmm-test'), 'EXISTING_TEST_NETWORK_UNTOUCHED')
CMD.mkdir(parents=True)
APP.joinpath('docker').mkdir(parents=True)
for relative in ['state/data', 'state/run', 'media-a/child-a', 'media-b/child-b', 'media-c/child-c',
                 'media-d/child-d', 'media-e/child-e']:
    APP.parent.joinpath(relative).mkdir(parents=True, exist_ok=True)
for name in ['server-entrypoint.sh', 'gateway-entrypoint.sh', 'nginx.conf.template']:
    shutil.copyfile(ROOT / 'fnos/app/docker' / name, APP / 'docker' / name)
shutil.copyfile(ROOT / 'fnos/cmd/media_auth_controller.py', CMD / 'media_auth_controller.py')
os.chmod(CMD / 'media_auth_controller.py', 0o644)
template = (ROOT / 'tools/fixtures/fnos-media-order/docker-compose.media-template.yaml').read_text()
template = (template.replace('${LMM_ORDER_SERVER_IMAGE:?}', image)
            .replace('${LMM_ORDER_EDGE_IMAGE:?}', image.replace('localmediamanager-server:', 'localmediamanager-remote-edge:'))
            .replace('${LMM_ORDER_STATE_ROOT:?}', str(STATE)).replace('${LMM_ORDER_APP_ROOT:?}', str(APP))
            .replace('${LMM_ORDER_SERVER_IPV4:-172.30.247.10}', '172.30.247.10')
            .replace('      LMM_MEDIA_AUTHORIZED: "0"', '      LMM_MEDIA_AUTHORIZED: "0"\n      TRIM_API_TOKEN: ${TRIM_API_TOKEN:-}')
            .replace('  gateway-check:', '  localmediamanager-gateway-proxy:').replace('    profiles: [gateway-check]\n', ''))
(CMD / 'media-auth.compose.yaml').write_text(template)
os.environ.update(TRIM_APPDEST=str(APP), TRIM_PKGVAR=str(STATE), TRIM_API_TOKEN=token)
spec = importlib.util.spec_from_file_location('native', CMD / 'media_auth_controller.py')
m = importlib.util.module_from_spec(spec)
spec.loader.exec_module(m)
m.PROJECT = PROJECT  # Test driver only. Released helper has no project override.
native_account = m.pwd.getpwnam
native_groups = m.os.getgrouplist
m.pwd.getpwnam = lambda name: native_account('localmediamanager')
m.os.getgrouplist = lambda name, gid: native_groups('localmediamanager', gid)
api = socketserver.UnixStreamServer(m.API_SOCKET, ApiHandler)
os.chmod(m.API_SOCKET, 0o666)  # Fake API fixture: it still requires the random in-memory token.
thread = threading.Thread(target=api.serve_forever, daemon=True)
# Gateway uses tmpfs for its Unix socket on Docker Desktop. Probe the same
# unchanged nginx endpoint through docker exec; fnOS uses the real host socket.
original_request = m.unix_request


def gateway_transport(path, url, *args, **kwargs):
    if path == str(APP / 'app.sock'):
        try:
            gateway = inspect_service('localmediamanager-gateway-proxy')['Id']
            code = docker('exec', gateway, 'curl', '--silent', '--max-time', '5', '--unix-socket', '/app/target/app.sock',
                          '-o', '/dev/null', '-w', '%{http_code}', 'http://localhost' + url)
        except RuntimeError as exc:
            raise OSError('gateway probe temporarily unavailable') from exc
        return int(code), b''
    return original_request(path, url, *args, **kwargs)


m.unix_request = gateway_transport
started = False
worker_pid = None
worker_signal_w = None
worker_signal_r, worker_signal_w = os.pipe()
worker_pid = os.fork()
if worker_pid == 0:
    os.close(worker_signal_w)
    signal = os.read(worker_signal_r, 1)
    os.close(worker_signal_r)
    if signal != b'1':
        os._exit(0)
    m.POLL_SECONDS = 1
    os.environ['LMM_MEDIA_GENERATION'] = Path(m.CONTROL + '/enabled').read_text()
    os._exit(m.run('daemon'))
os.close(worker_signal_r)
thread.start()
try:
    initial = m.render(template, [])
    (APP / 'docker/docker-compose.yaml').write_text(initial)
    started = True
    docker('compose', '-p', PROJECT, '--env-file', '/dev/null', '-f', '-', 'up', '-d', '--no-build', '--pull', 'never', data=initial)
    health()
    gateway_id = inspect_service('localmediamanager-gateway-proxy')['Id']
    witness_id = inspect_service('witness')['Id']
    edge_id = inspect_service('localmediamanager-remote-edge')['Id']
    edge_health(edge_id)  # Establish a live upstream connection before Server IP changes.
    (STATE / 'data/sentinel.txt').write_text('preserve-test-data')

    # Reproduce the real fnOS order: a package-user upgrade callback can query
    # and stage Compose but cannot access Docker.  A later root status poll is
    # the guaranteed privileged handoff and must consume that state once.
    desired[:] = [str(APP.parent / 'media-a')]
    (CMD / 'media-auth.compose.yaml').write_text(template.replace('172.30.247.10', '172.30.247.11'))
    docker('rm', '-f', inspect_service('localmediamanager-server')['Id'])
    os.chown(APP / 'docker', 984, 979)
    os.chown(APP / 'docker/docker-compose.yaml', 984, 979)
    os.chown(STATE / 'run', 984, 979)
    lifecycle_pid = os.fork()
    if lifecycle_pid == 0:
        class NoDockerController(m.Controller):
            def container(self, service):
                raise PermissionError('simulated non-root Docker socket denial')
        m.Controller = NoDockerController
        m.CONTROL = str(STATE / 'run/media-auth-control')
        os.environ['LMM_CONTROL_DIR'] = m.CONTROL
        os.setgroups([979])
        os.setgid(979)
        os.setuid(984)
        os._exit(m.run('refresh'))
    _, lifecycle_status = os.waitpid(lifecycle_pid, 0)
    check(os.waitstatus_to_exitcode(lifecycle_status) == 0, 'NONROOT_UPGRADE_CALLBACK_STAGED')
    staged = json.loads((STATE / 'run/fnos-media-sync-status.json').read_text())['state']
    check(staged == 'staged-docker-unavailable', 'LIFECYCLE_STATE_STAGED')
    check(m.run('status') == 3, 'PRIVILEGED_STATUS_DEFERRED_WITHOUT_SERVER')
    check(json.loads((STATE / 'run/fnos-media-sync-status.json').read_text())['state'] == 'staged-awaiting-platform-start',
          'TEMPORARY_TARGET_UNAVAILABLE_REMAINS_STAGED')
    docker('compose', '-p', PROJECT, '--env-file', '/dev/null', '-f', '-', 'up', '-d', '--no-deps', '--no-build',
           '--pull', 'never', 'localmediamanager-server', data=initial)
    health()
    check(m.run('status') == 0, 'PRIVILEGED_STATUS_CONSUMED_STAGED')
    check(m.Controller().matches(inspect_service('localmediamanager-server'), desired), 'STAGED_MEDIA_MOUNT_APPLIED')
    check(json.loads((STATE / 'run/fnos-media-sync-status.json').read_text())['state'] == 'synchronized', 'LIFECYCLE_STATE_SYNCHRONIZED')
    refreshed_gateway_id = inspect_service('localmediamanager-gateway-proxy')['Id']
    check(refreshed_gateway_id != gateway_id, 'STAGED_GATEWAY_RECREATED')
    gateway_id = refreshed_gateway_id
    server_after_staged = inspect_service('localmediamanager-server')['Id']
    gateway_after_staged = gateway_id
    for poll in range(3):
        check(m.run('status') == 0, 'READONLY_STATUS_POLL_' + str(poll))
        check(inspect_service('localmediamanager-server')['Id'] == server_after_staged and
              inspect_service('localmediamanager-gateway-proxy')['Id'] == gateway_after_staged,
              'STATUS_POLL_DOES_NOT_RECREATE_' + str(poll))

    # Simulate stop/start or NAS reboot with no daemon running: a root status poll
    # detects official authorization drift, adopts TRIM_API_TOKEN from the running
    # Server container if absent in status env, and recreates Server + Gateway.
    media_c_drift = str(APP.parent / 'media-c')
    desired[:] = [media_c_drift]
    m.remove(m.CONTROL + '/last-status-auth-check')
    saved_token = os.environ.pop('TRIM_API_TOKEN', '')
    server_before_drift = inspect_service('localmediamanager-server')['Id']
    gateway_before_drift = gateway_id
    try:
        check(m.run('status') == 0, 'PRIVILEGED_STATUS_DETECTS_AND_APPLIES_AUTH_DRIFT')
    finally:
        if saved_token:
            os.environ['TRIM_API_TOKEN'] = saved_token
    server_after_drift = inspect_service('localmediamanager-server')
    check(server_after_drift['Id'] != server_before_drift, 'STATUS_AUTH_DRIFT_RECREATED_SERVER')
    check(m.Controller().matches(server_after_drift, desired), 'STATUS_AUTH_DRIFT_MOUNT_APPLIED')
    check(any(item == 'TRIM_API_TOKEN=' + token for item in server_after_drift['Config']['Env']),
          'STATUS_AUTH_DRIFT_PRESERVED_CONTAINER_TOKEN')
    check(json.loads((STATE / 'run/fnos-media-sync-status.json').read_text())['state'] == 'synchronized',
          'STATUS_AUTH_DRIFT_STATE_SYNCHRONIZED')
    refreshed_gateway_id = inspect_service('localmediamanager-gateway-proxy')['Id']
    check(refreshed_gateway_id != gateway_before_drift, 'STATUS_AUTH_DRIFT_RECREATED_GATEWAY')
    gateway_id = refreshed_gateway_id

    media_a = str(APP.parent / 'media-a')
    media_b = str(APP.parent / 'media-b')
    media_c = str(APP.parent / 'media-c')
    media_d = str(APP.parent / 'media-d')
    media_e = str(APP.parent / 'media-e')
    stable = {path: '/media-roots/' + __import__('hashlib').sha256(path.encode()).hexdigest()[:12]
              for path in [media_a, media_b, media_c, media_d, media_e]}
    sequences = [
        [media_b],
        [media_a, media_b],
        [media_a, media_b, media_c],
        [media_c, media_a, media_b],
        [media_a, media_c],
        [media_c, media_a, media_b],
        [media_e, media_c, media_a, media_d, media_b],
        [],
        [media_a],
    ]
    previous_canonical_paths = sorted(desired)
    for index, paths in enumerate(sequences):
        desired[:] = paths
        check(m.run('refresh') == 0, 'NATIVE_CALLBACK_' + str(index))
        controller = m.Controller()
        server = inspect_service('localmediamanager-server')
        canonical_paths = sorted(paths)
        check(controller.matches(server, canonical_paths), 'ACTUAL_MOUNT_' + str(index))
        check(all(item['RW'] for item in server['Mounts'] if item['Destination'].startswith('/media-roots/')),
              'AUTHORIZED_MEDIA_RW_' + str(index))
        if index == 0:
            test_file = stable[paths[0]] + '/lmm-isolated-managed-delete.txt'
            docker('exec', server['Id'], 'sh', '-c', 'set -eu; test ! -e "$1"; printf test > "$1"; rm -- "$1"; test ! -e "$1"',
                   'lmm-isolated-test', test_file)
            check(True, 'AUTHORIZED_TEST_FILE_CREATE_DELETE')
        mounts = {item['Source']: item['Destination'] for item in server['Mounts']
                  if item['Destination'].startswith('/media-roots/')}
        check(mounts == {path: stable[path] for path in paths}, 'STABLE_MEDIA_MOUNTS_' + str(index))
        request_path = '/media-roots'
        if paths:
            mounts_value = next(item.split('=', 1)[1] for item in server['Config']['Env']
                                if item.startswith('LMM_FNOS_MEDIA_MOUNTS='))
            request_path = json.loads(mounts_value)[paths[0]]
        request_url = 'http://127.0.0.1:47831/api/media-directories?path=' + quote(request_path, safe='/')
        response = docker('exec', server['Id'], 'sh', '-c', 't=$(cat /run/localmediamanager/bridge-token); curl --max-time 5 -sS -H "X-LMM-Session: $t" ' + request_url)
        body = json.loads(response)
        check(body['available'] == bool(paths), 'ACTUAL_API_' + str(index))
        if paths:
            child = 'child-' + Path(paths[0]).name.removeprefix('media-')
            check([item['name'] for item in body['directories']] == [child], 'REAL_DIRECTORY_' + str(index))
        check(gateway_transport(str(APP / 'app.sock'), '/app/localmediamanager/health')[0] == 200, 'GATEWAY_RECONNECTED_' + str(index))
        elapsed = edge_health(edge_id)
        check(inspect_service('localmediamanager-remote-edge')['Id'] == edge_id, 'EDGE_UNCHANGED_' + str(index))
        print('EDGE_TLS_UPSTREAM_RECOVERY_SECONDS_' + str(index) + '=' + str(elapsed), flush=True)
        refreshed_gateway_id = inspect_service('localmediamanager-gateway-proxy')['Id']
        gateway_changed = refreshed_gateway_id != gateway_id
        check(gateway_changed == (canonical_paths != previous_canonical_paths),
              ('GATEWAY_RECREATED_' if gateway_changed else 'GATEWAY_NOOP_') + str(index))
        gateway_id = refreshed_gateway_id
        previous_canonical_paths = canonical_paths
        check(inspect_service('witness')['Id'] == witness_id, 'OTHER_CONTAINERS_PRESERVED_' + str(index))
        check((STATE / 'data/sentinel.txt').read_text() == 'preserve-test-data', 'DATA_PRESERVED_' + str(index))
    before = inspect_service('localmediamanager-server')['Id']
    m.run('refresh')
    check(inspect_service('localmediamanager-server')['Id'] == before, 'NATIVE_NOOP_DOES_NOT_RECREATE')
    (APP.parent / 'media-a/new-child').mkdir()
    m.run('refresh')
    check(inspect_service('localmediamanager-server')['Id'] == before, 'CHILD_CREATION_DOES_NOT_RECREATE')
    check(token not in (APP / 'docker/docker-compose.yaml').read_text(), 'NO_TOKEN_IN_COMPOSE')
    # Actual worker loop and cross-process stop lock. Only its scheduling
    # interval/project/transport are adapted for this local fixture.
    m.POLL_SECONDS = 1
    m.atomic(m.CONTROL + '/enabled', 'integration-worker', 0o600)
    os.write(worker_signal_w, b'1')
    os.close(worker_signal_w)
    worker_signal_w = None
    desired[:] = [str(APP.parent / 'media-b')]
    for _ in range(180):
        try:
            synchronized = json.loads((STATE / 'run/fnos-media-sync-status.json').read_text())['state'] == 'synchronized'
            if m.Controller().matches(inspect_service('localmediamanager-server'), desired) and synchronized:
                break
        except (RuntimeError, AssertionError, FileNotFoundError):
            pass
        time.sleep(0.5)
    else:
        raise AssertionError('background polling did not apply changed authorization')
    check(m.run('stop') == 0, 'NATIVE_WORKER_STOP')
    for _ in range(30):
        finished, status = os.waitpid(worker_pid, os.WNOHANG)
        if finished:
            worker_pid = None
            check(os.waitstatus_to_exitcode(status) == 0, 'POLLING_WORKER_EXITED_CLEANLY')
            break
        time.sleep(0.2)
    check(worker_pid is None, 'STOP_WAITS_FOR_WORKER')
    stopped_id = inspect_service('localmediamanager-server')['Id']
    desired[:] = []
    time.sleep(1.2)
    check(inspect_service('localmediamanager-server')['Id'] == stopped_id, 'STOP_PREVENTS_FURTHER_RECREATION')
    check(m.Controller().matches(inspect_service('localmediamanager-server'), [str(APP.parent / 'media-b')]), 'BACKGROUND_AUTH_CHANGE_APPLIED')
    desired[:] = []
    m.Controller().status('staged-awaiting-platform-start')
    # Keep the production controller path and invoke the real Docker Compose
    # CLI with a deliberately invalid trusted fixture. This must be terminal,
    # unlike a valid Compose whose platform-managed Server is not present yet.
    (CMD / 'media-auth.compose.yaml').write_text(template + '\ninvalid-compose: [\n')
    before_failed_status = inspect_service('localmediamanager-server')['Id']
    # Root status polls deliberately absorb reconcile exceptions so fnOS does not
    # turn a lifecycle failure into a status failure or an automatic retry loop.
    # The durable state is the observable failure contract.
    m.run('status')
    check(json.loads((STATE / 'run/fnos-media-sync-status.json').read_text())['state'] ==
          'synchronization-failed-privileged-reconcile', 'REAL_DOCKER_ERROR_IS_TERMINAL')
    check(inspect_service('localmediamanager-server')['Id'] == before_failed_status,
          'REAL_DOCKER_ERROR_DOES_NOT_RECREATE')
    m.run('status')
    check(json.loads((STATE / 'run/fnos-media-sync-status.json').read_text())['state'] ==
          'synchronization-failed-privileged-reconcile', 'FAILED_STATUS_IS_NOT_RETRIED')
    check(inspect_service('localmediamanager-server')['Id'] == before_failed_status,
          'FAILED_STATUS_REMAINS_NOOP')
    print('NATIVE_CONTROLLER_DOCKER_INTEGRATION=PASS; FNOS_PLATFORM_EVENTS=NOT_TESTED', flush=True)
finally:
    if worker_pid:
        try:
            m.remove(m.CONTROL + '/enabled')
        except FileNotFoundError:
            pass
        if worker_signal_w is not None:
            os.close(worker_signal_w)
            worker_signal_w = None
        os.waitpid(worker_pid, 0)
    if started:
        docker('compose', '-p', PROJECT, '--env-file', '/dev/null', '-f', '-', 'down', '--timeout', '10', data=m.render(template, []))
    api.shutdown()
