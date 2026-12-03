"""Offline HTTP contract checks. Never contacts an OASE device."""
import json
import os
from pathlib import Path
import socket
import subprocess
import time
import unittest
import urllib.error
import urllib.request

ROOT = Path(__file__).resolve().parents[1]
DOTNET = os.environ.get('DOTNET', '/home/groot/.local/share/dotnet/dotnet')

class ApiTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        subprocess.run([DOTNET, 'build', str(ROOT / 'Oase.Backend.csproj'), '-o', str(ROOT / 'test-output')], check=True, stdout=subprocess.PIPE)
        with socket.socket() as s:
            s.bind(('127.0.0.1', 0))
            port = s.getsockname()[1]
        cls.base = f'http://127.0.0.1:{port}'
        cls.proc = subprocess.Popen([DOTNET, str(ROOT / 'test-output/Oase.Backend.dll')], env={**os.environ, 'ASPNETCORE_URLS': cls.base, 'OASE_API_TOKEN': 'test-token', 'OASE_DLL_DIR': '/nonexistent/oase-test'}, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        for _ in range(100):
            try:
                cls.call('/health', token=None)
                break
            except OSError:
                time.sleep(.05)
        else:
            cls.proc.terminate()
            raise RuntimeError('Backend did not start')

    @classmethod
    def tearDownClass(cls):
        cls.proc.terminate()
        cls.proc.wait(timeout=10)

    @classmethod
    def call(cls, path, body=None, token='test-token'):
        req = urllib.request.Request(cls.base + path, data=None if body is None else json.dumps(body).encode(), headers={'Content-Type': 'application/json', **({'Authorization': f'Bearer {token}'} if token else {})})
        try:
            with urllib.request.urlopen(req) as r:
                return r.status, json.load(r)
        except urllib.error.HTTPError as e:
            return e.code, json.load(e)

    def test_missing_libraries_health_is_explicit(self):
        status, body = self.call('/health')
        self.assertEqual(status, 503)
        self.assertFalse(body['ready'])
        self.assertEqual(body['error'], 'missing_libraries')

    def test_health_requires_token(self):
        self.assertEqual(self.call('/health', token=None)[0], 401)

    def test_missing_token_refuses_start(self):
        proc = subprocess.run([DOTNET, str(ROOT / 'test-output/Oase.Backend.dll')], env={**os.environ, 'OASE_API_TOKEN': '', 'OASE_OPTIONS_FILE': '/nonexistent/oase-options'}, capture_output=True, timeout=10)
        self.assertNotEqual(proc.returncode, 0)
        self.assertIn(b'OASE_API_TOKEN', proc.stderr)

    def test_authentication(self):
        for token in [None, 'incorrect']:
            self.assertEqual(self.call('/api/state', {'host': '192.168.1.1', 'password': 'never-log-me'}, token)[0], 401)

    def test_bad_hosts_rejected_before_dependency_check(self):
        for host in ['8.8.8.8', '127.0.0.1', 'localhost', '::1', '224.0.0.1', '192.168.1.255', '169.254.169.254', '10.1', '0x0a000001']:
            self.assertEqual(self.call('/api/state', {'host': host, 'password': 'secret'})[0], 400, host)

    def test_endpoint_validation_and_dependency_failure(self):
        base = {'host': '192.168.1.1', 'password': 'secret'}
        self.assertEqual(self.call('/api/socket', {**base, 'socket': 3, 'on': True})[0], 400)
        self.assertEqual(self.call('/api/socket', {**base, 'on': True})[0], 400)
        self.assertEqual(self.call('/api/socket', {**base, 'socket': 0})[0], 400)
        self.assertEqual(self.call('/api/dimmer', {**base, 'level': 256})[0], 400)
        self.assertEqual(self.call('/api/dimmer', base)[0], 400)
        for path, extra in [('/api/state', {}), ('/api/socket', {'socket': 0, 'on': False}), ('/api/dimmer', {'level': 0})]:
            status, body = self.call(path, {**base, **extra})
            self.assertEqual(status, 503)
            self.assertEqual(body['error'], 'missing_libraries')
            self.assertNotIn('secret', json.dumps(body))

if __name__ == '__main__':
    unittest.main()
