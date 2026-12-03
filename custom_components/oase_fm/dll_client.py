"""HTTP adapter to the separately deployed, authenticated OASE DLL backend."""
from __future__ import annotations

from ipaddress import ip_address
from urllib.parse import urlsplit
from typing import Any

from aiohttp import ClientError, ClientSession, ClientTimeout


class DllBackendClient:
    """Expose LiveFmMasterClient operations without Python device protocol I/O.

    This client borrows HA's session; it must not close that shared session.
    Only private/loopback IP literals may use unencrypted HTTP. Hostnames
    require HTTPS to avoid leaking either credential through DNS rebinding.
    """

    def __init__(self, session: ClientSession, backend_url: str, backend_token: str,
                 host: str, password: str) -> None:
        try:
            parsed = urlsplit(backend_url)
            if (parsed.scheme not in ('http', 'https') or not parsed.hostname
                    or parsed.username is not None or parsed.password is not None
                    or parsed.path not in ('', '/') or '?' in backend_url or '#' in backend_url
                    or any(char.isspace() for char in backend_url)):
                raise ValueError
            if parsed.port is not None and not 1 <= parsed.port <= 65535:
                raise ValueError
            if parsed.scheme == 'http':
                address = ip_address(parsed.hostname)
                if (not (address.is_private or address.is_loopback)
                        or address.is_link_local or address.is_unspecified
                        or address.is_multicast or address.is_reserved and not address.is_loopback):
                    raise ValueError
        except (ValueError, TypeError):
            raise ValueError('Invalid backend base URL; use HTTPS or a private/loopback IP literal') from None
        if not backend_token or any(char.isspace() or ord(char) < 33 or ord(char) > 126 for char in backend_token):
            raise ValueError('A non-empty backend API token without whitespace is required')
        self._session = session
        self._url = backend_url.rstrip('/')
        self._token = backend_token
        self._credentials = {'host': host, 'password': password}

    async def _request(self, path: str, **fields: Any) -> Any:
        try:
            async with self._session.post(
                self._url + path, json={**self._credentials, **fields},
                headers={'Authorization': f'Bearer {self._token}'},
                timeout=ClientTimeout(total=30), allow_redirects=False,
            ) as response:
                if not 200 <= response.status < 300:
                    raise ConnectionError('DLL backend request failed')
                return await response.json()
        except (ClientError, TimeoutError, OSError):
            # Never include response bodies, URLs, credentials, or chained errors.
            raise ConnectionError('DLL backend is unavailable') from None
        except ValueError:
            raise ValueError('DLL backend returned invalid JSON') from None

    async def _read_state(self) -> dict[str, Any]:
        state = await self._request('/api/state')
        if (not isinstance(state, dict)
                or not isinstance(state.get('sockets'), list)
                or len(state['sockets']) != 4
                or any(type(value) is not bool for value in state['sockets'])
                or type(state.get('dimmer')) is not int
                or not 0 <= state['dimmer'] <= 255):
            raise ValueError('DLL backend returned invalid state')
        return state

    async def read_sockets(self) -> tuple[bool, bool, bool, bool]:
        return tuple((await self._read_state())['sockets'])

    async def read_dimmer_level(self) -> int:
        return (await self._read_state())['dimmer']

    async def set_socket(self, socket: int, on: bool) -> None:
        if type(socket) is not int or not 0 <= socket <= 2 or type(on) is not bool:
            raise ValueError('Relay socket must be 0 through 2 and on must be boolean')
        await self._request('/api/socket', socket=socket, on=on)

    async def set_dimmer_level(self, level: int) -> None:
        if type(level) is not int or not 0 <= level <= 255:
            raise ValueError('Dimmer level must be 0 through 255')
        await self._request('/api/dimmer', level=level)
