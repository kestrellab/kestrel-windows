// Kestrel Lab netplay lobby. No game data passes through here: only room codes and the few messages two PCs need
// to connect to each other (WebRTC offers, answers and candidates). Rooms live in memory and close when empty.
//
// POST /rooms                 -> { code }            a new 6-letter room
// GET  /rooms/<code>  (WebSocket)                    join it; at most 4 players
// Messages from the server: {t:"joined", you, host, players, iceServers}, {t:"peer", id, name}, {t:"left", id},
//   {t:"signal", from, data}, {t:"full"}, {t:"closed"}
// Messages to the server: {t:"hello", name, app, v}, {t:"signal", to, data}, {t:"info", data} (to everyone)

const ALPHABET = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
const MAX_PLAYERS = 4;

export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    if (request.method === "POST" && url.pathname === "/rooms") {
      const bytes = crypto.getRandomValues(new Uint8Array(6));
      const code = Array.from(bytes, b => ALPHABET[b % ALPHABET.length]).join("");
      return Response.json({ code }, { headers: { "Cache-Control": "no-store" } });
    }
    const match = url.pathname.match(/^\/rooms\/([A-Z2-9]{6})$/);
    if (match && request.headers.get("Upgrade") === "websocket") {
      const room = env.ROOMS.get(env.ROOMS.idFromName(match[1]));
      return room.fetch(request);
    }
    if (url.pathname === "/") return new Response("Kestrel Lab netplay lobby", { headers: { "Content-Type": "text/plain" } });
    return new Response("Not found", { status: 404 });
  },
};

export class Room {
  constructor(state, env) {
    this.state = state;
    this.env = env;
  }

  players() {
    return this.state.getWebSockets().map(ws => ws.deserializeAttachment()).filter(p => p && p.ready);
  }

  async fetch(request) {
    const pair = new WebSocketPair();
    const [client, server] = Object.values(pair);
    if (this.state.getWebSockets().length >= MAX_PLAYERS) {
      server.accept();
      server.send(JSON.stringify({ t: "full" }));
      server.close(1000, "full");
      return new Response(null, { status: 101, webSocket: client });
    }
    this.state.acceptWebSocket(server);
    server.serializeAttachment({ id: crypto.randomUUID().slice(0, 8), ready: false, name: "Player", joined: Date.now() });
    return new Response(null, { status: 101, webSocket: client });
  }

  async webSocketMessage(ws, raw) {
    let msg;
    try { msg = JSON.parse(typeof raw === "string" ? raw : new TextDecoder().decode(raw)); } catch { return; }
    const me = ws.deserializeAttachment();
    if (!me) return;
    if (msg.t === "hello" && !me.ready) {
      me.name = String(msg.name || "Player").slice(0, 40);
      me.ready = true;
      ws.serializeAttachment(me);
      const others = this.players().filter(p => p.id !== me.id);
      // The first player in is the host: they run the game and send its state to the others.
      const host = others.length === 0 ? me.id : others.sort((a, b) => a.joined - b.joined)[0].id;
      ws.send(JSON.stringify({ t: "joined", you: me.id, host, players: others.map(p => ({ id: p.id, name: p.name })), iceServers: await this.iceServers() }));
      this.broadcast({ t: "peer", id: me.id, name: me.name }, me.id);
      return;
    }
    if (!me.ready) return;
    if (msg.t === "signal" && typeof msg.to === "string") {
      for (const other of this.state.getWebSockets()) {
        const p = other.deserializeAttachment();
        if (p && p.id === msg.to) other.send(JSON.stringify({ t: "signal", from: me.id, data: msg.data }));
      }
    } else if (msg.t === "info") {
      this.broadcast({ t: "info", from: me.id, data: msg.data }, me.id);
    }
  }

  async webSocketClose(ws) { this.leave(ws); }
  async webSocketError(ws) { this.leave(ws); }

  leave(ws) {
    const me = ws.deserializeAttachment();
    if (me && me.ready) this.broadcast({ t: "left", id: me.id }, me.id);
  }

  broadcast(message, except) {
    const text = JSON.stringify(message);
    for (const ws of this.state.getWebSockets()) {
      const p = ws.deserializeAttachment();
      if (p && p.ready && p.id !== except) { try { ws.send(text); } catch {} }
    }
  }

  // STUN for direct connections, and the owner's Metered TURN relay as the fallback (logins made per room join; the
  // API key never leaves the Worker).
  async iceServers() {
    const servers = [{ urls: "stun:stun.cloudflare.com:3478" }];
    if (this.env.METERED_API_KEY && this.env.METERED_DOMAIN) {
      try {
        const response = await fetch(`https://${this.env.METERED_DOMAIN}/api/v1/turn/credentials?apiKey=${encodeURIComponent(this.env.METERED_API_KEY)}`);
        if (response.ok) {
          const list = await response.json();
          if (Array.isArray(list)) servers.push(...list.filter(s => String(s.urls || "").startsWith("turn")));
        }
      } catch {}
    }
    return servers;
  }
}
