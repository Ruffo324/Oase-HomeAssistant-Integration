# Original DLL backend (.NET 8)

This bridge loads the original user-supplied Oase.Domain and Oase.Networking assemblies at runtime, with no build-time proprietary dependency. No vendor DLL or source is redistributed. Canonical independently authored implementation is in `../oase_dll_backend/src`; this project links the same files so HA's per-App Docker build context remains self-contained.

## Run

```sh
export OASE_API_TOKEN="$(openssl rand -hex 32)"
export OASE_DLL_DIR=/private/path/to/original-libraries
export OASE_CERT_DIR=/private/writable/certs
export ASPNETCORE_URLS=http://127.0.0.1:8099
dotnet run --project backend/Oase.Backend.csproj
```

The library folder must include compatible original `Oase.Domain.dll`, `Oase.Networking.dll`, `Oase.Utility.dll`, `Newtonsoft.Json.dll` and any transitive dependencies required by your vendor build. Only load trusted DLLs: they execute code in this process. Tested offline against private .NET 8 firmware test suite binaries. Missing/incompatible libraries return 503 readiness; install/restart after supplying libraries. No credentials are persisted. Runtime errors are sanitized, and request/vendor exception logging is disabled.

All endpoints, including health, require `Authorization: Bearer <OASE_API_TOKEN>`:

* GET `/health`: `{"ready":true,"backend":"original_dll","hardware_verified":false}` or 503 with `missing_libraries`/`incompatible_libraries`.
* POST `/api/state`: `{"host":"192.168.1.20","password":"device-password"}` → `{"sockets":[true,false,false,true],"dimmer":137}` (example schema, not measured hardware state).
* POST `/api/socket`: same host/password plus `"socket":0..2,"on":true|false` → `{"ok":true}` after device acknowledgement.
* POST `/api/dimmer`: same host/password plus `"level":0..255` → `{"ok":true}` after acknowledgement. Level is raw O-Net byte, not percent.

Only canonical private/link-local IPv4 literals are accepted; no DNS, public IP, loopback or metadata endpoint. Network/broadcast-like final octets 0 and 255 are rejected conservatively. All requests are serialized globally with a 15-second deadline including queue time. Callback TCP 5999 and UDP 5959 must be available; another OASE application can conflict. Callback peer IP, transaction and reply type are validated. TLS 1.2 is used with a persistent self-signed `com.oase.easycontrol` server certificate (0600 PFX) under OASE_CERT_DIR. Device password authentication follows TLS. HTTP itself is not TLS: use a trusted network/reverse proxy, firewall 8099, never expose to the internet.

## Offline tests (no hardware traffic)

```sh
python -m unittest discover -s backend/tests -v
OASE_TEST_DLL_DIR=/private/original-libraries python -m unittest discover -s backend/tests -v
```

The opt-in test actually loads Domain/Networking, exercises password/callback/query/scene request encoding, original reply decoding, transaction allocation and frame roundtrip, and rejects truncated frames. It also exercises the actual transport against an independently authored loopback-only UDP/TLS fixture, including state/socket/dimmer, bad password and timeout paths, and checks certificate file permissions. Without the private folder that one test explicitly skips; HTTP auth/validation/missing-library tests still run. Set DOTNET to your SDK executable if not on PATH (tests default to the development host SDK).

Hardware behavior is not verified by offline checks; no device traffic is generated during build/startup/tests. Provisioning is not included.
