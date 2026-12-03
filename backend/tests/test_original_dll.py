"""Opt-in real original DLL offline test; no device traffic."""
import os
from pathlib import Path
import subprocess
import unittest

class OriginalDllTests(unittest.TestCase):
    @unittest.skipUnless(os.environ.get('OASE_TEST_DLL_DIR'), 'Set OASE_TEST_DLL_DIR to private original library folder')
    def test_real_original_dll_roundtrip(self):
        root = Path(__file__).resolve().parents[1]
        result = subprocess.run([os.environ.get('DOTNET', '/home/groot/.local/share/dotnet/dotnet'), 'run', '--project', str(root / 'Oase.Backend.csproj'), '--', '--offline-test'], env={**os.environ, 'OASE_API_TOKEN': 'offline-only', 'OASE_DLL_DIR': os.environ['OASE_TEST_DLL_DIR']}, check=False, timeout=60, capture_output=True, text=True)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        print(result.stdout)
        self.assertIn('PASS loopback UDP callback/TLS/password/state/socket/dimmer', result.stdout)
