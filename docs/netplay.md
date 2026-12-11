# Kestrel netplay

Online play for the consoles where run-ahead works: NES, SNES, Mega Drive, Game Boy, Game Boy Advance, PlayStation, DS and the other consoles with those cores. Up to 4 players. The games run in lockstep, so every player's PC runs the same game frame by frame.

## How players meet

The lobby is a Cloudflare Worker at `server/lobby`. The `lobby` workflow deploys it.

1. The host pauses the game and chooses **Play online**. The lobby makes a 6-character room code (`POST /rooms`), and the host joins that room.
2. A friend chooses **Settings › Playing › Online › Join a friend's game** and enters the code.
3. The two PCs exchange `signal` messages through the lobby's WebSocket (`/rooms/<code>`):
   - The host sends `welcome`: the joiner's player slot, a session token, the game (title, console, SHA-256 / content key / size, core, core options), and the host's addresses.
   - The joiner checks that it has the same game and core, then answers `hello` with its own addresses. If it can't play, it answers `no` with the reason.
4. The lobby's `joined` message lists the ICE servers:
   - Cloudflare's STUN server.
   - Short-lived TURN logins from the owner's Metered account. The Worker requests them with `METERED_API_KEY`, which never leaves the Worker.

No game data passes through the lobby.

## Connecting

Each PC uses one UDP socket (`Netplay/NetSocket.cs`). The addresses it offers are:
- its local addresses, plus 127.0.0.1 for two copies on one PC;
- its internet address, learned through STUN;
- its relay address, from a TURN allocation (RFC 5766: Allocate, CreatePermission, Send and Data indications, refreshed every 4 minutes).

Both sides send probe packets to every address the other offered, both directly and through their own relay. The first path that answers is used. A direct path replaces a relayed one as soon as one works. There is no port forwarding.

## Packets

Every packet starts with: `C5`, kind, sender slot, then the 4-byte session token.

- **Inputs** (unreliable): generation, ack, first frame, then up to 24 frames. Each frame is a player mask followed by, for each player, buttons (int32) and four stick axes (int16). The packet is sent every frame, and every 30 ms otherwise, so a lost packet costs nothing.
- **Reliable** (sequence number, acknowledged, resent): hello, game state begin/chunk (zlib, 1000-byte chunks), ready, go (input delay, player mask, names), fingerprint check, resync request, leave.
- **Probe, ping/pong.** Pings are sent every 500 ms and give the round trip.

## Lockstep

- **Hub:** the host collects each player's buttons. A frame is confirmed once every player's buttons for it have arrived, and the host sends each confirmed frame to the others. Nobody runs a frame before it is confirmed.
- **Input delay:** each PC's buttons are used `delay` frames later. The delay is half the worst round trip in frames, plus 2, kept between 2 and 8. On a good connection, nobody waits.
- **Joining:** when a player joins, leaves or drifts, the host:
  1. takes its game's state;
  2. sends it to everyone;
  3. waits for every PC to report it ready;
  4. sends go.

  Everyone then starts again from frame 0 with the new player mask.
- **Fingerprints:** every 300 frames, each PC takes an 8-byte SHA-1 fingerprint of its state, and the host sends its own. A joiner whose fingerprint differs asks for the state again. Resyncs happen at most once every 10 seconds.
- **Turned off during netplay:** fast-forward, rewind, run-ahead and loading save states.
- **Joiner's files:** a joiner's battery saves and auto-saves are not written. The game on its PC is the host's game.

## Not yet

- Wii and GameCube. Dolphin needs a deterministic setup first (Dolphin NetPlay's settings).
- Rollback, so that a high-latency connection doesn't add input delay.
- Finding players on the same network without the lobby.
