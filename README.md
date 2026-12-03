# OASE FM-Master Local

Local Home Assistant custom integration for the four FM-Master outlets.

## Experimental C# / original-DLL test branch

This branch adds an opt-in DLL-backed C# service without replacing the existing
Python transport. See [test stand setup and verification boundaries](docs/CSHARP_TEST_STAND.md).
Original OASE libraries must be supplied privately; none are included in Git.
This test stand targets already provisioned LAN devices, not C# Wi-Fi onboarding.

## Status

Protocol, authentication, state reads, and four-outlet switching are verified
against a local FM-Master. All outlet tests were restored to the prior state.

## Install

1. Copy `custom_components/oase_fm` into your Home Assistant
   `config/custom_components/` directory.
2. Restart Home Assistant.
3. Add **OASE FM-Master Local** under Devices & services.
4. Enter the FM-Master address and its device password.

The factory access-point address is normally `192.168.1.1`. A host with Home
Assistant must be reachable by the FM-Master over the same local network.

## Entities

- `Outlet 1` — relay switch
- `Outlet 2` — relay switch
- `Outlet 3` — relay switch
- `Outlet 4 dimmer` — brightness light, 0–255

## UI onboarding

For an already reachable gateway, choose **Existing LAN gateway** and enter its
LAN address plus device password.

For a factory-reset gateway, first configure the Home Assistant host's spare
Wi-Fi adapter to join the FM-Master access point while Ethernet remains its
default home-network route. Then choose **Gateway AP onboarding**:

1. Enter only the AP host (`192.168.1.1`) and device password.
2. Enter the destination home Wi-Fi SSID and password on the next screen.
3. The integration submits DHCP router configuration, then discovers the new
   LAN address through one O-Net broadcast.
4. If discovery times out, it offers one manual DHCP address fallback.

For zero-manual-action AP onboarding on HA OS/Supervised, install the optional
**OASE FM-Master Onboarding** App from `addons/oase_fm_onboard`. It scans spare
Wi-Fi adapters, lists only FM-Master APs, joins the selected AP while Ethernet
stays primary, then launches the integration's AP config flow through HA's
authenticated internal proxy. The App provisions home Wi-Fi, waits for LAN
discovery/verification, and creates the config entry. HA Container/Core lacks
the Supervisor Network API required for this App.

## Local operation

No OASE cloud endpoint is contacted. The integration uses O-Net v2 local UDP
control-channel setup plus a short TLS callback session for each operation.

## Security

The integration stores the device password in the Home Assistant config entry.
It generates a local TLS callback certificate beneath HA `.storage`. Neither
belongs in Git.

## Development verification

```bash
.venv/bin/python -m pytest -q
```

Private test utilities, traffic captures, credentials, and reference analysis
are intentionally gitignored.

## Verification

- 30 unit/component tests pass.
- Home Assistant lifecycle smoke test passed: setup created all four switch
  entities with current live-device state.
- Real FM-Master validation switched every outlet on, verified each readback,
  then restored the original state.
- Home-network onboarding succeeded: the FM-Master is reachable on the local
  LAN, and the same HA lifecycle smoke test created all four switch entities
  through its LAN address.

## Home Assistant UI setup

1. Copy `custom_components/oase_fm` into Home Assistant's `custom_components/`.
2. Restart Home Assistant.
3. **Settings → Devices & services → Add integration → OASE FM-Master Local**.
4. Enter the FM-Master's current LAN address and its device password.

The config flow stores the address/password in Home Assistant's encrypted
configuration storage. No OASE cloud account is used.
