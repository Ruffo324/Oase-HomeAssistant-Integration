# Experimental C# / original-DLL test stand

This branch keeps the existing Python transport and adds an opt-in C# service.
It is not a replacement release for an existing installation. Use a separate HA
test instance or a backup before changing integration files.

## Boundary

- Home Assistant owns configuration and entities (three relay switches and one
  dimmable light).
- The C# service owns device requests using locally supplied original libraries.
- No OASE DLL, proprietary source, device credential, certificate or traffic
  capture is distributed in this repository or image.
- Compiled managed libraries are not a source-code protection mechanism. Some
  debug builds embed source. Only supply libraries you are entitled to use;
  redistribution is a separate permission.
- This first test stand targets an already provisioned IPv4 LAN device. C# Wi-Fi
  provisioning is not included. The existing Python onboarding path remains
  separate and is not evidence that the C# backend supports onboarding.

## Install this branch in HA OS

The default repository branch is intentionally unchanged. To test without
replacing the normal App repository, download this branch and copy the
`oase_dll_backend/` directory into your HA OS `/addons/oase_dll_backend/`
local-App directory. The folder contains its own complete build context.
Reload the App store and install **OASE Original DLL Backend** from local Apps.
See its README for `/share/oase-dlls`, API token and port instructions.

Copy this branch's `custom_components/oase_fm/` into the test HA instance's
`config/custom_components/` and restart HA. Add **OASE FM-Master Local**, choose
**DLL backend**, and enter `http://HA_HOST_IP:8099`, the App API token, the
device LAN IPv4 address and its device password. Existing entries keep their
Python backend; use a separate test instance if the same device already exists.

For developers, the App source tree is self-contained and backend build/tests
use it directly. Do not copy proprietary assemblies into either source tree.

## Test sequence

1. Build and run the backend tests (see `backend/`).
2. Supply a compatible, matched DLL/dependency set privately. Do not mix arbitrary
   versions of the application layer and lower-level libraries.
3. Start the service with a long random API token and a private DLL directory.
4. Check health/readiness; a missing library must not produce simulated state.
5. Install this branch's HA integration and select its DLL backend setup mode.
6. Configure the service URL/token and the device's LAN IPv4 address/password.
7. First validate a read-only status request. Independently authorize and verify
   any relay/dimmer changes before using connected equipment.

The API token protects the backend but HTTP does not encrypt it. Use only a
trusted local network or a private tunnel; do not expose this service to the
internet. The test service's host policy restricts targets to private/link-local
IPv4 addresses, not arbitrary URLs.

## Verification boundaries

A successful build, API test, original-library load or offline packet roundtrip
is not proof of device authentication, hardware control, HA OS Supervisor
installation or ARM64 runtime compatibility. Report those separately.

No existing device network configuration or outputs should be changed merely
to install this test branch.
