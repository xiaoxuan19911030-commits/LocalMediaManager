#!/usr/bin/python3
"""Read-only pre-Compose guard: never let an install/upgrade switch /data.

fnOS App Center owns the Docker project and recreates its containers from the
new package's docker-compose.yaml.  That file always binds
``${TRIM_PKGVAR}/data`` to ``/data``.  If an existing LMM Server currently uses
a different physical directory, letting App Center continue would silently move
the application to another (possibly empty) database.  This guard runs from
install_init/upgrade_init, before App Center touches any container, and stops
the lifecycle with an explicit message in that case.

Scope is deliberately narrow:
* read-only Docker queries (``ps`` / ``inspect``); no pull, load, create,
  start, stop, remove or Compose command;
* no image checks, no media authorization, no network access;
* when Docker is not reachable from this lifecycle identity (fnOS may run the
  init hook as the package user), the guard records that it was skipped and
  returns success.  The Server entrypoint data-identity check is the second,
  always-on line of defence.
"""
import json
import os
import subprocess
import sys

PROJECT = 'localmediamanager'
SERVER = 'localmediamanager-server'
DOCKER = '/usr/bin/docker'

# Exit codes: 0 = continue, 65 = refused for data safety.
REFUSED = 65


def report(message, user_visible=False):
    """Always log to stderr; only refusals go to fnOS' user-visible error file."""
    print(message, file=sys.stderr)
    logfile = os.environ.get('TRIM_TEMP_LOGFILE')
    if user_visible and logfile:
        try:
            with open(logfile, 'a', encoding='utf-8') as handle:
                handle.write(message + '\n')
        except OSError:
            pass


def docker(*args):
    result = subprocess.run([DOCKER, *args], text=True, capture_output=True, timeout=20,
                            env={'PATH': '/usr/sbin:/usr/bin:/sbin:/bin'})
    if result.returncode:
        raise OSError('docker-query-failed')
    return result.stdout


def server_containers():
    """All containers that are, or were created as, the LMM Server."""
    ids = set(docker('ps', '-aq', '--filter', 'label=com.docker.compose.project=' + PROJECT,
                     '--filter', 'label=com.docker.compose.service=' + SERVER).split())
    # A historical hand-made container used the exact short name; include it so
    # its data source is checked too.  Nothing is ever modified here.
    for container_id in docker('ps', '-aq', '--filter', 'name=^/' + SERVER + '$').split():
        ids.add(container_id)
    rows = []
    for container_id in sorted(ids):
        payload = json.loads(docker('inspect', container_id))
        if isinstance(payload, list):
            rows.extend(payload)
    return rows


def data_sources(container):
    return [m.get('Source', '') for m in container.get('Mounts', []) or []
            if m.get('Destination') == '/data']


def main(action):
    pkgvar = os.environ.get('TRIM_PKGVAR', '').strip()
    if not pkgvar or not os.path.isabs(pkgvar):
        # Compose itself refuses to start without TRIM_PKGVAR (${TRIM_PKGVAR:?}).
        report('LMM-DATA-GUARD skipped action=%s reason=trim-pkgvar-unavailable' % action)
        return 0
    expected = os.path.realpath(os.path.join(pkgvar, 'data'))
    if not os.path.exists(DOCKER):
        report('LMM-DATA-GUARD skipped action=%s reason=docker-cli-unavailable' % action)
        return 0
    try:
        containers = server_containers()
    except (OSError, ValueError, subprocess.TimeoutExpired):
        report('LMM-DATA-GUARD skipped action=%s reason=docker-not-accessible euid=%s' % (action, os.geteuid()))
        return 0
    mismatched = []
    for container in containers:
        for source in data_sources(container):
            if os.path.realpath(source) != expected:
                mismatched.append((container.get('Name', '?'), source))
    if mismatched:
        names = ', '.join('%s:/data<-%s' % item for item in mismatched)
        report('LMM 数据目录保护：现有 Server 的 /data 来源与本安装包使用的 %s 不是同一物理目录（%s）。'
               '为避免切换到其他数据库，安装/升级已在修改任何容器之前停止。'
               '请先确认正式数据目录，再重试。' % (expected, names), user_visible=True)
        report('LMM-DATA-GUARD refused action=%s expected=%s found=%s' % (action, expected, names))
        return REFUSED
    report('LMM-DATA-GUARD passed action=%s servers=%d' % (action, len(containers)))
    return 0


if __name__ == '__main__':
    if len(sys.argv) != 2 or sys.argv[1] not in {'install', 'upgrade'}:
        raise SystemExit('usage: data_source_guard.py install|upgrade')
    try:
        sys.exit(main(sys.argv[1]))
    except Exception as exc:  # never block the lifecycle on an unexpected guard bug
        report('LMM-DATA-GUARD skipped reason=guard-error:%s' % type(exc).__name__)
        sys.exit(0)
