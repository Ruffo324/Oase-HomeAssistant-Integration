"""DLL selection must probe the backend, then route runtime setup to it."""
import asyncio
import json
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import AsyncMock

import pytest
from aiohttp import web

from custom_components.oase_fm import config_flow
import custom_components.oase_fm as integration
from test_dll_client import backend, client_class


DATA = {'setup_mode': 'dll_backend', 'backend_url': 'http://127.0.0.1:8099',
        'backend_token': 'token', 'host': '192.168.1.25', 'password': 'password'}


def forbidden(*args, **kwargs):
    pytest.fail('DLL mode must never use Python device transport')


def test_dll_ui_explains_no_provisioning():
    strings = json.loads((Path(config_flow.__file__).parent / 'strings.json').read_text())
    step = strings['config']['step']['dll_backend']
    assert 'provisioning' in step['description']
    assert 'existing' in step['description'].lower()
    assert set(step['data']) == {'backend_url', 'backend_token', 'host', 'password'}


def test_select_dll_backend_shows_explicit_existing_device_form():
    result = asyncio.run(config_flow.OaseFmConfigFlow().async_step_user({'setup_mode': 'dll_backend'}))
    assert result['step_id'] == 'dll_backend'
    assert {'host', 'password', 'backend_url', 'backend_token'} <= set(result['data_schema'].schema)


@pytest.mark.parametrize('status,state,success', [
    (200, {'sockets': [True, False, False, False], 'dimmer': 70}, True),
    (503, {}, False), (401, {}, False), (200, {'sockets': [False]*4}, False),
])
def test_dll_flow_probes_state_before_creating_entry(monkeypatch, status, state, success):
    async def run():
        calls = []
        async def handler(request):
            calls.append(request.path)
            assert request.headers['Authorization'] == 'Bearer token'
            assert await request.json() == {'host': DATA['host'], 'password': DATA['password']}
            return web.json_response(state, status=status)
        async with backend(handler) as (url, session):
            monkeypatch.setattr(config_flow, 'async_get_clientsession', lambda hass: session, raising=False)
            monkeypatch.setattr(config_flow, 'open_authenticated_session', forbidden)
            flow = config_flow.OaseFmConfigFlow()
            flow.hass = SimpleNamespace()
            flow.async_set_unique_id = AsyncMock()
            flow._abort_if_unique_id_configured = lambda: None
            data = {**DATA, 'backend_url': url}
            result = await flow.async_step_dll_backend(data)
            assert calls == ['/api/state']  # /health is not a readiness requirement
            if success:
                assert result['type'] == 'create_entry'
                assert result['data'] == data
                flow.async_set_unique_id.assert_awaited_once_with(DATA['host'])
            else:
                assert result['type'] == 'form'
                assert result['errors'] == {'base': 'cannot_connect'}
    asyncio.run(run())


def test_dll_invalid_url_shows_cannot_connect(monkeypatch):
    flow = config_flow.OaseFmConfigFlow()
    flow.hass = SimpleNamespace()
    monkeypatch.setattr(config_flow, 'async_get_clientsession', lambda hass: None, raising=False)
    result = asyncio.run(flow.async_step_dll_backend({**DATA, 'backend_url': 'http://internet.example'}))
    assert result['errors'] == {'base': 'cannot_connect'}


def test_runtime_setup_uses_shared_session_dll_client_and_real_refresh(monkeypatch):
    async def run():
        async def handler(request):
            return web.json_response({'sockets': [True, False, True, False], 'dimmer': 70})
        async with backend(handler) as (url, session):
            monkeypatch.setattr(integration, 'async_get_clientsession', lambda hass: session, raising=False)
            monkeypatch.setattr(integration, 'open_authenticated_session', forbidden)
            hass = SimpleNamespace(data={}, config=SimpleNamespace(path=forbidden),
                config_entries=SimpleNamespace(async_forward_entry_setups=AsyncMock()))
            entry = SimpleNamespace(data={**DATA, 'backend_url': url}, entry_id='dll')
            assert await integration.async_setup_entry(hass, entry)
            runtime = hass.data['oase_fm']['dll']
            assert isinstance(runtime['client'], client_class())
            assert runtime['coordinator'].states == (True, False, True, False)
            hass.config_entries.async_forward_entry_setups.assert_awaited_once_with(entry, ['switch', 'light'])
            assert not session.closed
    asyncio.run(run())


def test_runtime_without_mode_still_uses_python_client(monkeypatch, tmp_path):
    async def run():
        session = SimpleNamespace(request=AsyncMock(return_value=(0xC5FF, bytes([0]*9+[101, 5, 0, 0, 0, 0, 0]))), close=AsyncMock())
        transport = AsyncMock(return_value=session)
        monkeypatch.setattr(integration, 'open_authenticated_session', transport)
        monkeypatch.setattr(integration, 'async_get_clientsession', forbidden, raising=False)
        hass = SimpleNamespace(data={}, config=SimpleNamespace(path=lambda *args: str(tmp_path)),
            config_entries=SimpleNamespace(async_forward_entry_setups=AsyncMock()))
        entry = SimpleNamespace(data={'host': 'device', 'password': 'password'}, entry_id='python')
        assert await integration.async_setup_entry(hass, entry)
        assert isinstance(hass.data['oase_fm']['python']['client'], integration.LiveFmMasterClient)
        transport.assert_awaited_once()
    asyncio.run(run())
