"""Unit tests for the isolated fnOS lmm-scraper deploy controller."""
import importlib.util
import json
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location('scraper_deploy', ROOT / 'fnos/cmd/scraper_deploy_controller.py')
s = importlib.util.module_from_spec(spec)
spec.loader.exec_module(s)


class ScraperDeployValidationTests(unittest.TestCase):
    def test_validate_proxy_url_accepts_http_https_and_rejects_injection(self):
        self.assertEqual(s.validate_proxy_url('  '), '')
        self.assertEqual(s.validate_proxy_url('http://192.168.1.50:7890'), 'http://192.168.1.50:7890')
        self.assertEqual(s.validate_proxy_url('https://proxy.local:8443'), 'https://proxy.local:8443')
        for bad in (
            'socks5://127.0.0.1:7890',
            'http://127.0.0.1:7890;rm -rf /',
            'http://127.0.0.1:7890\nEVIL=1',
            'http://127.0.0.1:7890"test',
            '192.168.1.50:7890',
        ):
            with self.assertRaises(s.ScraperError):
                s.validate_proxy_url(bad)

    def test_validate_request_checks_action_ports_and_distinctness(self):
        valid = s.validate_request({
            'action': 'deploy',
            'requestId': 'req-123',
            'amanePort': 18086,
            'metaTubePort': 8080,
            'javinizerPort': 8765,
            'proxyUrl': 'http://192.168.1.50:7890',
        })
        self.assertEqual(valid['action'], 'deploy')
        self.assertEqual(valid['amanePort'], 18086)
        self.assertEqual(valid['metaTubePort'], 8080)
        self.assertEqual(valid['javinizerPort'], 8765)

        with self.assertRaises(s.ScraperError):
            s.validate_request({'action': 'exec', 'requestId': 'r1'})
        with self.assertRaises(s.ScraperError):
            s.validate_request({'action': 'deploy', 'amanePort': 80, 'metaTubePort': 8080})
        with self.assertRaises(s.ScraperError):
            s.validate_request({'action': 'deploy', 'amanePort': 18086, 'metaTubePort': 18086})
        with self.assertRaises(s.ScraperError):
            s.validate_request({'action': 'deploy', 'amanePort': 18086, 'metaTubePort': 8080, 'javinizerPort': 8080})
        with self.assertRaises(s.ScraperError):
            s.validate_request({'action': 'deploy', 'requestId': '../bad'})

    def test_render_compose_and_env_are_isolated_from_core_lmm(self):
        yaml_text = s.render_scraper_compose(18086, 8080, 8765)
        self.assertIn('name: lmm-scraper', yaml_text)
        self.assertIn('container_name: lmm-amane', yaml_text)
        self.assertIn('container_name: lmm-metatube', yaml_text)
        self.assertIn('container_name: lmm-javinizer', yaml_text)
        self.assertIn('ghcr.io/metatube-community/metatube-server:latest', yaml_text)
        self.assertIn('ghcr.io/javinizer/javinizer-go:latest', yaml_text)
        self.assertIn('./amane-data:/data', yaml_text)
        self.assertIn('./metatube-data:/config', yaml_text)
        self.assertIn('./javinizer-data:/javinizer', yaml_text)
        self.assertNotIn('flaresolverr', yaml_text.lower())
        self.assertNotIn('localmediamanager-server', yaml_text)
        self.assertEqual(s.render_scraper_env('http://192.168.1.50:7890'), 'SCRAPER_PROXY=http://192.168.1.50:7890\n')

    def test_usable_ipv4_rejects_tun_cgnat_and_docker_bridge(self):
        self.assertTrue(s._usable_ipv4('192.168.1.50'))
        self.assertTrue(s._usable_ipv4('10.0.0.20'))
        self.assertFalse(s._usable_ipv4('127.0.0.1'))
        self.assertFalse(s._usable_ipv4('169.254.1.2'))
        self.assertFalse(s._usable_ipv4('198.18.0.1'))
        self.assertFalse(s._usable_ipv4('198.19.255.1'))
        self.assertFalse(s._usable_ipv4('100.64.0.1'))
        self.assertFalse(s._usable_ipv4('172.17.0.1'))
        self.assertIn('同名容器', s.format_docker_failure('创建失败', subprocess.CompletedProcess([], 1, '', 'Conflict. The container name "/lmm-amane" is already in use by container abc')))


class ScraperDeployExecutionTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.pkgvar = Path(self.temp.name)
        (self.pkgvar / 'run').mkdir(parents=True, exist_ok=True)

    def tearDown(self):
        self.temp.cleanup()

    def test_deploy_writes_isolated_stack_syncs_token_privately_and_updates_status(self):
        commands = []

        def fake_docker(args, cwd=None, timeout=30):
            commands.append((list(args), cwd))
            if args[:1] == ['--version']:
                return subprocess.CompletedProcess(args, 0, stdout='Docker version 27.0.0\n', stderr='')
            if args[:1] == ['info']:
                return subprocess.CompletedProcess(args, 0, stdout='27.0.0\n', stderr='')
            if args[:2] == ['compose', 'version']:
                return subprocess.CompletedProcess(args, 0, stdout='Docker Compose version v2.29.0\n', stderr='')
            if args[:1] == ['compose'] and 'up' in args:
                token_file = self.pkgvar / 'scraper' / 'amane-data' / 'token'
                token_file.parent.mkdir(parents=True, exist_ok=True)
                token_file.write_text('secret-amane-token-xyz\n', encoding='utf-8')
                return subprocess.CompletedProcess(args, 0, stdout='Started\n', stderr='')
            if args[:1] == ['inspect']:
                return subprocess.CompletedProcess(args, 0, stdout='true|running\n', stderr='')
            return subprocess.CompletedProcess(args, 0, stdout='', stderr='')

        req_path = self.pkgvar / 'run' / 'scraper-deploy-request.json'
        req_path.write_text(json.dumps({
            'action': 'deploy',
            'requestId': 'deploy01',
            'amanePort': 18087,
            'metaTubePort': 8081,
            'javinizerPort': 8766,
            'proxyUrl': 'http://192.168.1.50:7890',
        }), encoding='utf-8')

        with (patch.object(s, 'run_docker', side_effect=fake_docker),
              patch.object(s, 'wait_http_ready', return_value=True),
              patch.object(s, 'detect_host_lan_ip', return_value='192.168.1.88')):
            rc = s.process_request(str(self.pkgvar))

        self.assertEqual(rc, 0)
        self.assertFalse(req_path.exists())
        compose_text = (self.pkgvar / 'scraper' / 'docker-compose.yml').read_text(encoding='utf-8')
        self.assertIn('"18087:8000"', compose_text)
        self.assertIn('"8081:8080"', compose_text)
        self.assertIn('"8766:8765"', compose_text)
        self.assertNotIn('flaresolverr', compose_text.lower())
        env_text = (self.pkgvar / 'scraper' / '.env').read_text(encoding='utf-8')
        self.assertEqual(env_text, 'SCRAPER_PROXY=http://192.168.1.50:7890\n')

        token_handoff = (self.pkgvar / 'run' / 'scraper-amane-token').read_text(encoding='utf-8').strip()
        self.assertEqual(token_handoff, 'secret-amane-token-xyz')

        status_text = (self.pkgvar / 'run' / 'scraper-deploy-status.json').read_text(encoding='utf-8')
        self.assertNotIn('secret-amane-token-xyz', status_text)
        status_json = json.loads(status_text)
        self.assertEqual(status_json['state'], 'succeeded')
        self.assertEqual(status_json['projectName'], 'lmm-scraper')
        self.assertEqual(status_json['hostLanIp'], '192.168.1.88')
        self.assertTrue(status_json['amaneRunning'])
        self.assertTrue(status_json['metaTubeRunning'])
        self.assertTrue(status_json['javinizerRunning'])
        self.assertEqual(status_json['javinizerPort'], 8766)
        self.assertTrue(status_json['amaneTokenReady'])
        self.assertTrue(any(args[:3] == ['compose', '-p', 'lmm-scraper'] and 'up' in args for args, _ in commands))

    def test_deploy_failure_writes_failed_status_without_affecting_exit_safety(self):
        def failing_docker(args, cwd=None, timeout=30):
            if args[:1] == ['--version']:
                return subprocess.CompletedProcess(args, 0, stdout='Docker version 27.0.0\n', stderr='')
            if args[:1] == ['info']:
                return subprocess.CompletedProcess(args, 0, stdout='27.0.0\n', stderr='')
            if args[:2] == ['compose', 'version']:
                return subprocess.CompletedProcess(args, 0, stdout='Docker Compose v2.29.0\n', stderr='')
            if args[:1] == ['compose'] and 'up' in args:
                return subprocess.CompletedProcess(args, 1, stdout='', stderr='context deadline exceeded i/o timeout')
            return subprocess.CompletedProcess(args, 1, stdout='', stderr='No such object')

        (self.pkgvar / 'run' / 'scraper-deploy-request.json').write_text(json.dumps({
            'action': 'deploy',
            'requestId': 'deploy-fail',
        }), encoding='utf-8')

        with (patch.object(s, 'run_docker', side_effect=failing_docker),
              patch.object(s, 'detect_host_lan_ip', return_value='192.168.1.88')):
            rc = s.process_request(str(self.pkgvar))

        self.assertEqual(rc, 1)
        status_json = json.loads((self.pkgvar / 'run' / 'scraper-deploy-status.json').read_text(encoding='utf-8'))
        self.assertEqual(status_json['state'], 'failed')
        self.assertIn('ghcr.io', status_json['error'])


if __name__ == '__main__':
    unittest.main(verbosity=2)
