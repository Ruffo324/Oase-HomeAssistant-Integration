# C# test-stand verification

Executed locally on Ubuntu 24.04 x64 with .NET SDK 8.0.428/runtime 8.0.34.
The HA adapter test environment uses Home Assistant 2024.3.3 on Python 3.11.
This is a reproducible test baseline, not a claim of latest-HA compatibility.

## Executed

Combined local test run: **121 passed**, with one existing HA/aiohttp
deprecation warning. The opt-in original-DLL test was enabled for this run.

- Release build and publish of the actual C# bridge: successful.
- HTTP tests launch the actual backend process: bearer authentication, safe
  target validation, command validation, explicit missing-library errors.
- Private opt-in tests load original Domain/Networking DLLs and execute
  password/callback/query/scene encoding, state decoding and framing roundtrip.
- A separately authored localhost fixture exercises UDP callback negotiation,
  TLS/password/state/socket/dimmer, bad-password failure and bounded timeout.
  The fixture is test-only and cannot provide simulated state through the API.
- Published service started separately with original libraries: authenticated
  health returned `ready: true`, `backend: original_dll`, and
  `hardware_verified: false`; unauthenticated health returned HTTP 401.
- HA adapter tests use an actual localhost HTTP server; the real HA flow-manager
  test loads the custom integration and opens the DLL setup form.
- Existing Python integration/onboarding regression tests remain included.

## Not executed / not claimed

- No real-device request or output change was made for this test stand.
- No Wi-Fi credentials, network mode, firmware or resets were changed.
- No Docker daemon is available on the development host: native .NET publish
  was exercised, but the Docker image and HA OS Supervisor install were not.
- ARM64 is declared as an App build target, not runtime-validated here.
- Current Store package/library compatibility was not verified.
- CI results after push must be checked separately; local success is not a
  statement that GitHub Actions has already passed.

Private DLL paths, extracted metadata inventories, credentials and certificate
material are excluded from the repository. See test-stand setup documentation
for the opt-in commands and deployment boundaries.
