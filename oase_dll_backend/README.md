# OASE Original DLL Backend — Home Assistant OS App

Local control of already-provisioned FM-Master devices using your privately supplied original vendor DLLs. No proprietary libraries/source are included. No provisioning or automatic hardware probing.

1. Place compatible original Oase.Domain.dll, Oase.Networking.dll and their runtime dependencies (including Oase.Utility.dll and Newtonsoft.Json.dll) in `/share/oase-dlls` on HA OS. Use only libraries you are authorized to use. DLLs are executable code: only trust your originals. The App mounts `/share` read-only.
2. Install/build this local App for amd64 or aarch64. The Dockerfile builds .NET 8 then copies only published bridge artifacts into the ASP.NET runtime image; it does not bundle vendor DLLs. Architecture-specific original dependencies must support your architecture.
3. Set `api_token` to a long randomly generated secret (e.g. 64 hex characters). Empty token refuses startup. Start the App.
4. Configure the integration/backend URL as `http://HA_HOST_IP:8099`, with the same bearer token. Treat the options file as secret.
5. Authenticated `GET /health` reports 503 `missing_libraries` or `incompatible_libraries` until the original assemblies load. Restart after changing libraries. Ready does not mean hardware-verified.

Uses host networking for UDP 5959 and device-initiated TLS callbacks on TCP 5999. Firewall HTTP 8099 to trusted HA clients only; it is not internet-safe plaintext transport. Existing OASE apps may hold the required ports. Persistent callback certificate/private key lives in `/data/certs/callback.pfx` with owner-only permissions. Device passwords are sent per request, never saved/logged. Global serialized device operations have a bounded 15-second deadline.

API: bearer auth on all routes. POST `/api/state` with host/password; POST `/api/socket` additionally socket 0..2 and boolean on; POST `/api/dimmer` additionally raw level 0..255. Reads return four socket booleans and dimmer integer; mutations require original device acknowledgement. Only canonical private/link-local IPv4 literals, not DNS/public/loopback/metadata endpoints. See `backend/README.md` in the repository for detailed development/testing instructions.

No real-device or HA OS installation verification is implied by offline tests. Multi-architecture runtime images are configured, but each architecture must be built/tested with compatible private assemblies.
