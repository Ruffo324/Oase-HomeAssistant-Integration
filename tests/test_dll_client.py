"""Exercise the DLL adapter against a real local HTTP server (no device required)."""
import asyncio
import importlib
from contextlib import asynccontextmanager

import aiohttp
import pytest
from aiohttp import web


@asynccontextmanager
async def backend(handler):
    app = web.Application()
    app.router.add_route('*', '/{path:.*}', handler)
    runner = web.AppRunner(app)
    await runner.setup()
    site = web.TCPSite(runner, '127.0.0.1', 0)
    await site.start()
    url = f'http://127.0.0.1:{site._server.sockets[0].getsockname()[1]}'
    try:
        async with aiohttp.ClientSession() as session:
            yield url, session
    finally:
        await runner.cleanup()


def client_class():
    module = importlib.import_module('custom_components.oase_fm.dll_client')
    return module.DllBackendClient


def test_read_state_uses_authenticated_backend_not_device_transport():
    async def run():
        calls = []

        async def handler(request):
            calls.append((request.method, request.path, request.headers.get('Authorization'), await request.json()))
            return web.json_response({'sockets': [True, False, True, False], 'dimmer': 42})

        async with backend(handler) as (url, session):
            assert hasattr(importlib.import_module('custom_components.oase_fm'), '__path__')
            client = client_class()(session, url, 'backend-secret', '192.168.1.25', 'device-secret')
            assert await client.read_sockets() == (True, False, True, False)
            assert await client.read_dimmer_level() == 42
        assert calls == [('POST', '/api/state', 'Bearer backend-secret', {'host': '192.168.1.25', 'password': 'device-secret'})] * 2
    asyncio.run(run())


@pytest.mark.parametrize('token', ['', '   ', 'secret\nheader'])
def test_invalid_token_rejected(token):
    with pytest.raises(ValueError):
        client_class()(None, 'http://127.0.0.1', token, 'device', 'password')


def test_network_timeout_and_invalid_json_are_normalized():
    async def run():
        class Session:
            def post(self, *args, **kwargs):
                assert kwargs['timeout'].total == 30
                assert kwargs['allow_redirects'] is False
                raise asyncio.TimeoutError('secret')
        client = client_class()(Session(), 'http://127.0.0.1', 'token', 'device', 'password')
        with pytest.raises(ConnectionError, match='unavailable'):
            await client.read_sockets()
        async def handler(request):
            return web.Response(text='not JSON', content_type='application/json')
        async with backend(handler) as (url, session):
            client = client_class()(session, url, 'token', 'device', 'password')
            with pytest.raises(ValueError, match='invalid JSON'):
                await client.read_sockets()
    asyncio.run(run())


def test_commands_match_backend_contract():
    async def run():
        calls = []
        async def handler(request):
            calls.append((request.path, await request.json()))
            return web.json_response({'ok': True})
        async with backend(handler) as (url, session):
            client = client_class()(session, url, 'token', 'device', 'password')
            await client.set_socket(2, True)
            await client.set_dimmer_level(255)
        assert calls == [
            ('/api/socket', {'host': 'device', 'password': 'password', 'socket': 2, 'on': True}),
            ('/api/dimmer', {'host': 'device', 'password': 'password', 'level': 255}),
        ]
    asyncio.run(run())


@pytest.mark.parametrize('url', [
    'http://example.com', 'http://8.8.8.8', 'http://169.254.169.254',
    'http://user:password@127.0.0.1', 'https://example.com/api',
    'https://example.com?token=secret', 'https://example.com#fragment',
    'file:///tmp/backend', 'http://127.0.0.1:bad', 'http://127.0.0.1?',
])
def test_reject_unsafe_backend_urls(url):
    with pytest.raises(ValueError):
        client_class()(None, url, 'secret', 'device', 'password')


@pytest.mark.parametrize('url', ['http://192.168.1.2:8099/', 'http://127.0.0.1', 'http://[::1]:8099', 'https://example.com'])
def test_allow_secure_or_private_backend_urls(url):
    client_class()(None, url, 'secret', 'device', 'password')


@pytest.mark.parametrize('state', [
    {}, {'sockets': [True]*3, 'dimmer': 10},
    {'sockets': [1, 0, 0, 0], 'dimmer': 10},
    {'sockets': [False]*4, 'dimmer': True},
    {'sockets': [False]*4, 'dimmer': 256},
    {'sockets': [False]*4, 'dimmer': -1},
    {'sockets': [False]*4, 'dimmer': '10'},
    [],
])
def test_reject_malformed_state(state):
    async def run():
        async def handler(request):
            return web.json_response(state)
        async with backend(handler) as (url, session):
            client = client_class()(session, url, 'secret', 'device', 'password')
            with pytest.raises(ValueError):
                await client.read_sockets()
            with pytest.raises(ValueError):
                await client.read_dimmer_level()
    asyncio.run(run())


@pytest.mark.parametrize('status', [301, 302, 307, 400, 401, 403, 500, 503])
def test_http_errors_are_safe_connection_errors(status):
    async def run():
        async def handler(request):
            return web.Response(status=status, text='secret device password', headers={'Location': '/redirected'})
        async with backend(handler) as (url, session):
            client = client_class()(session, url, 'secret', 'device', 'password')
            with pytest.raises(ConnectionError) as error:
                await client.read_sockets()
            assert 'secret' not in str(error.value)
            assert 'password' not in str(error.value)
    asyncio.run(run())


@pytest.mark.parametrize('method,args', [('set_socket', (3, True)), ('set_socket', (True, True)), ('set_socket', (0, 1)), ('set_dimmer_level', (256,)), ('set_dimmer_level', (True,))])
def test_invalid_commands_fail_before_network(method, args):
    client = client_class()(None, 'http://127.0.0.1', 'token', 'device', 'password')
    with pytest.raises(ValueError):
        asyncio.run(getattr(client, method)(*args))
