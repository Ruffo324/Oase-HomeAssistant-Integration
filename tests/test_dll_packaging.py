"""Repository layout checks for an installable HA OS test App."""
from pathlib import Path

import yaml

ROOT = Path(__file__).resolve().parents[1]


def test_dll_app_is_discoverable_at_repository_root():
    config = ROOT / "oase_dll_backend" / "config.yaml"
    assert config.is_file(), "HA Supervisor scans App folders at repository root"
    data = yaml.safe_load(config.read_text())
    assert data["slug"] == "oase_dll_backend"
    assert set(data["arch"]) == {"amd64", "aarch64"}
    assert data["host_network"] is True
    assert "share:ro" in data["map"] or {"type": "share", "read_only": True} in data["map"]
    assert data["schema"]["api_token"] == "password"


def test_dll_app_build_context_has_backend_sources():
    app = ROOT / "oase_dll_backend"
    assert (app / "Dockerfile").is_file()
    assert (app / "Oase.Backend.csproj").is_file(), "Supervisor builds from the App folder only"
    assert list((app / "src").glob("*.cs"))
    source_dlls = [p for p in app.rglob('*.dll') if not {'bin', 'obj'} & set(p.relative_to(app).parts)]
    assert not source_dlls, "DLLs outside ignored build outputs must never be bundled"
    dockerignore = (app / '.dockerignore').read_text()
    assert 'bin/' in dockerignore and 'obj/' in dockerignore and '*.dll' in dockerignore


def test_app_backend_source_copy_matches_canonical_source():
    project = (ROOT / 'backend' / 'Oase.Backend.csproj').read_text()
    assert '../oase_dll_backend/src/*.cs' in project
    assert 'addons/oase_dll_backend' not in project
    assert list((ROOT / 'oase_dll_backend' / 'src').glob('*.cs'))
