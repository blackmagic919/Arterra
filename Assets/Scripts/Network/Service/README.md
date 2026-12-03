# Self-hosted multiplayer

`NetworkSettings.ServiceUrl` defaults to `https://alpha.api.playarterra.com`.
Use the same environment on both players. Beta and production are
`https://beta.api.playarterra.com` and `https://api.playarterra.com`.
Google and Unity Player Accounts authenticate directly with GameService as separate providers. The game does not use the Unity Authentication SDK. Unity Multiplayer/Relay/Transport are no longer used.

## Flow

1. The host enables multiplayer in a local world. The client exchanges an Arterra guest credential or a provider authorization code plus PKCE verifier at `/login`.
2. `/sessions` returns signed upload targets. The host uploads PreviewInfo (PNG) and DetailedInfo (world metadata, config, and display chunk JSON), then calls `/complete`.
3. `/host` returns a single-use discovery ticket. The game connects to the discovery endpoint using LiteNetLib protocol version 1 and authenticates with that ticket and its local endpoint. `hostReady` marks the session discoverable.
4. The remote-world list uses `/sessions`. List entries download PreviewInfo images. Selecting a world downloads DetailedInfo once for both config and the options chunk preview. Neither action opens a game connection.
5. Play opens the game scene. Startup initializes fresh transport state and shows the loading UI, then calls `/join`, authenticates the returned ticket over UDP, and waits for the introduction. Both NAT traversal and gameplay use the same UDP socket. The joining client initiates the direct connection using the introduction ID. The host binds the peer to the service-provided user ID.
6. The existing transport request/reply machinery requests the owning player before local player initialization. Config remains local to each process, initially loaded from the published DetailedInfo. Player creation stays deferred through EntityManager. Chunk requests and entity replication then use the existing drivers.
7. The joining discovery connection closes after introduction; the host's stays connected to maintain its lease. Stopping hosting deletes the session and stops the socket. Hosting recovery recreates a session after failure, as before.

Published metadata is immutable for the session lifetime. Config is not replicated; shared environment state uses its own replication.
The service stores two opaque objects: PreviewInfo (up to 4 MiB) and DetailedInfo (up to 32 MiB),
returning signed download URLs for each. Empty objects are allowed.
Arterra uses raw PNG bytes for PreviewInfo, with an empty or undecodable image falling back to the default icon.
DetailedInfo is `PublishedWorld` JSON: `id`, `config`, and `displayChunk`.
`displayChunk` is Base64-encoded shared `ChunkMapCodec` data (localized materials and gzip map data),
or an empty byte array for a world with no saved chunk. No presence prefixes or local filesystem paths are included.

Remote saves use the service's user GUID, qualified by service URL, as their account key.
Offline saves use the installation's LocalProfile identity, independently of the selected provider.
No privacy, password, player-cap, or relay options are implemented.

## Playtest

Use two processes/accounts. Enable multiplayer in a local world on the host, then select
that session under DirectWAN on the other process. Verify the preview before clicking Play.
Test player/chunk streaming, disconnect/rejoin, and disabling multiplayer. Use two different
networks to verify real NAT traversal; local tests cannot establish router compatibility.
Transport logs summarize outgoing work once per second (total and peak CPU time, message count, and submitted bytes). Warnings and errors remain enabled. If a direct connection cannot
be established, joining reports a timeout; there is no relay fallback.

Game transport sends one complete reliable-ordered LiteNetLib message per application event.
Its header is message ID (uint), reference ID (Guid), event ID (ushort), and reply-to ID (uint),
followed by the payload. LiteNetLib handles fragmentation, reassembly, and small-packet merging.
The deferred send batch keeps the first variable update and its latest pending replacement;
submission releases it immediately, without waiting for delivery acknowledgment.
Request timeouts and cancellation remain application-level. Partial-message storage and cleanup
belong to LiteNetLib and the connection lifecycle; there is no separate application reassembly timer.
Authenticated user IDs are stored in NetPeer.Tag and cleared when the connection is removed.
Both peers must use this message format; the previous custom-fragment format is incompatible.


## Direct account login

The account panel reads enabled public OAuth settings from `GET /login/providers`, opens the selected provider in the system browser, and receives its authorization code over a temporary loopback listener. S256 PKCE, state, and nonce bind the callback to that sign-in attempt. Desktop/editor builds are supported; mobile/deep-link callbacks are not implemented.

The game validates callback state and posts `{ "credential": { "google": { "code": "...", "codeVerifier": "...", "redirectUri": "...", "nonce": "..." } } }` to `/login`. Unity uses the same shape under `unity`. GameService exchanges the code with that provider, validates its ID token and nonce, and returns the Arterra user GUID, session token, expiration, optional display name, and provider refresh credential. There are no provider-specific exchange endpoints, provider token HTTP calls, or ID-token parsing in the game. Google credentials never pass through Unity.

Unity requests `openid;offline_access` with a literal semicolon separator in the authorization URL, matching its SDK. Spaces and percent-encoded semicolon separators are rejected by Unity. Google keeps its separate space-separated scopes and offline-access parameters.

Sessions and refresh credentials are cached under `Application.persistentDataPath/Authentication`, in separate files for each service URL. An expired session posts `{ "credential": { "unity": { "refreshToken": "..." } } }` to the same `/login` endpoint (or `google` for Google). The server performs the refresh and validates the identity. Rotated refresh tokens replace the cached credential; absent replacements preserve the existing one. Failures require sign-in rather than silently changing accounts. A persistent random `Guest.key` supplies guest credentials. These files contain credentials and should not be shared or committed.

Public client IDs and the private Google client-secret name are configured in `/Users/jonathanliu/ArterraResources/ArterraDiscoveryCDK/lib/config.ts`. The Google secret belongs in AWS Secrets Manager, not in game assets or source. Setup instructions are in `/Users/jonathanliu/ArterraResources/ArterraGameService/README.md`. Deploy GameService and refresh Unity before testing this code-based protocol against the API.
