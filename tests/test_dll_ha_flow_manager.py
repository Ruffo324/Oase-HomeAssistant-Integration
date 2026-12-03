"""Exercise the real Home Assistant flow manager without any device traffic."""
import asyncio

from homeassistant import config_entries
from homeassistant.core import HomeAssistant
from homeassistant.loader import async_get_integration, async_setup as setup_loader
from pathlib import Path


def test_real_ha_flow_manager_offers_dll_setup(tmp_path):
    async def run():
        hass = HomeAssistant(str(tmp_path))
        try:
            # Custom integration discovery uses HA's actual configured directory.
            (tmp_path / 'custom_components').symlink_to(
                Path(__file__).resolve().parents[1] / 'custom_components',
                target_is_directory=True,
            )
            setup_loader(hass)
            hass.config_entries = config_entries.ConfigEntries(hass, {})
            info = await async_get_integration(hass, 'oase_fm')
            assert info.domain == 'oase_fm'
            initial = await hass.config_entries.flow.async_init(
                'oase_fm', context={'source': config_entries.SOURCE_USER}
            )
            assert initial['type'] == 'form'
            selected = await hass.config_entries.flow.async_configure(
                initial['flow_id'], {'setup_mode': 'dll_backend'}
            )
            assert selected['type'] == 'form'
            assert selected['step_id'] == 'dll_backend'
            assert {'backend_url', 'backend_token', 'host', 'password'} <= set(
                selected['data_schema'].schema
            )
        finally:
            await hass.async_stop()
    asyncio.run(run())
