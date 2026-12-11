namespace Kestrel.Controller;

/// The touch controller a phone's browser shows (PhonePadServer serves it at /). Buttons are sent by position (bottom,
/// right, left, top), labelled for the console being played; several fingers at once, sliding between buttons.
internal static class PhonePadPage
{
    public const string Html = """
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1, maximum-scale=1, user-scalable=no, viewport-fit=cover">
<meta name="apple-mobile-web-app-capable" content="yes">
<meta name="theme-color" content="#111317">
<title>Kestrel Lab controller</title>
<style>
  * { box-sizing: border-box; -webkit-user-select: none; user-select: none; -webkit-touch-callout: none; -webkit-tap-highlight-color: transparent; }
  html, body { margin: 0; height: 100%; background: #111317; color: #f2f3f5; font-family: system-ui, -apple-system, "Segoe UI", sans-serif; overflow: hidden; touch-action: none; }
  #pad { position: fixed; inset: 0; display: none; }
  .b { position: absolute; display: flex; align-items: center; justify-content: center; border-radius: 50%; background: rgba(255,255,255,.1);
       border: 1px solid rgba(255,255,255,.18); font-weight: 700; font-size: 20px; }
  .b.on { background: rgba(124,92,255,.75); }
  .sh { border-radius: 14px; font-size: 15px; }
  .sm { border-radius: 14px; font-size: 12px; font-weight: 600; letter-spacing: .03em; }
  .stick { position: absolute; border-radius: 50%; background: rgba(255,255,255,.06); border: 1px solid rgba(255,255,255,.14); }
  .knob { position: absolute; width: 44%; height: 44%; left: 28%; top: 28%; border-radius: 50%; background: rgba(255,255,255,.22); }
  #status { position: fixed; top: max(6px, env(safe-area-inset-top)); left: 50%; transform: translateX(-50%); font-size: 12px; opacity: .7; }
  #join { position: fixed; inset: 0; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 14px; padding: 24px; text-align: center; }
  #join input { font-size: 28px; width: 7.5em; text-align: center; letter-spacing: .25em; padding: 10px; border-radius: 12px; border: 1px solid #444; background: #1c1f25; color: #fff; }
  #join button { font-size: 18px; padding: 10px 26px; border-radius: 12px; border: 0; background: #7c5cff; color: #fff; }
  #rotate { display: none; position: fixed; inset: 0; align-items: center; justify-content: center; font-size: 18px; text-align: center; padding: 30px; background: #111317; }
  @media (orientation: portrait) { body.playing #rotate { display: flex; } }
</style>
</head>
<body>
<div id="join">
  <div style="font-size:22px;font-weight:700">Kestrel Lab controller</div>
  <div style="opacity:.75">Enter the code shown on your PC in Settings › Controls › Phones as controllers.</div>
  <input id="code" inputmode="numeric" maxlength="6" autocomplete="off">
  <button id="go">Connect</button>
  <div id="joinNote" style="opacity:.75;min-height:1.2em"></div>
</div>
<div id="pad"></div>
<div id="status"></div>
<div id="rotate">Turn your phone sideways to play.</div>
<script>
"use strict";
// Bits by position, SDL order: 0 bottom, 1 right, 2 left, 3 top, 4 select, 5 home, 6 start, 7 L3, 8 R3, 9 L, 10 R, 11-14 d-pad.
const LABELS = {
  nintendo: ["B", "A", "Y", "X"], playstation: ["✕", "○", "□", "△"], xbox: ["A", "B", "X", "Y"],
};
const NINTENDO = ["nes","snes","n64","gb","gbc","gba","nds","n3ds","gamecube","wii","wiiu","nintendoSwitch","nintendoSwitch2","virtualBoy","pokemonMini"];
const PLAYSTATION = ["ps1","ps2","ps3","psp","vita"];
let socket = null, buttons = 0, axes = { lx: 0, ly: 0, rx: 0, ry: 0, lt: 0, rt: 0 }, dirty = true, code = "";
const pad = document.getElementById("pad"), status = document.getElementById("status");
const els = [];

function add(cls, text, x, y, w, h, bit, extra) {
  const e = document.createElement("div");
  e.className = "b " + cls; e.textContent = text;
  Object.assign(e.style, { left: x, top: y, width: w, height: h });
  e.dataset.bit = bit; if (extra) e.dataset.trigger = extra;
  pad.appendChild(e); els.push(e); return e;
}
const face = [];
function layout() {
  pad.innerHTML = ""; els.length = 0; face.length = 0;
  const vw = innerWidth, vh = innerHeight, s = Math.min(vw / 9.5, vh / 4.6);
  const px = v => v + "px";
  // Shoulders and triggers.
  add("sh", "ZL", px(s * .3), px(s * .25), px(s * 1.5), px(s * .7), -1, "lt");
  add("sh", "L", px(s * 2), px(s * .25), px(s * 1.5), px(s * .7), 9);
  add("sh", "R", px(vw - s * 3.5), px(s * .25), px(s * 1.5), px(s * .7), 10);
  add("sh", "ZR", px(vw - s * 1.8), px(s * .25), px(s * 1.5), px(s * .7), -1, "rt");
  // D-pad.
  const dx = s * 1.6, dy = s * 2.0, d = s * .95;
  add("sh", "▲", px(dx), px(dy - d), px(d), px(d), 11);
  add("sh", "▼", px(dx), px(dy + d), px(d), px(d), 12);
  add("sh", "◀", px(dx - d), px(dy), px(d), px(d), 13);
  add("sh", "▶", px(dx + d), px(dy), px(d), px(d), 14);
  // Face buttons: bottom, right, left, top.
  const fx = vw - s * 2.55, fy = s * 2.0, f = s * 1.0;
  face.push(add("", "", px(fx), px(fy + f), px(f), px(f), 0));
  face.push(add("", "", px(fx + f), px(fy), px(f), px(f), 1));
  face.push(add("", "", px(fx - f), px(fy), px(f), px(f), 2));
  face.push(add("", "", px(fx), px(fy - f), px(f), px(f), 3));
  // Select, home, start.
  add("sm", "SELECT", px(vw / 2 - s * 2.2), px(s * .35), px(s * 1.3), px(s * .55), 4);
  add("sm", "HOME", px(vw / 2 - s * .65), px(s * .35), px(s * 1.3), px(s * .55), 5);
  add("sm", "START", px(vw / 2 + s * .9), px(s * .35), px(s * 1.3), px(s * .55), 6);
  // Sticks.
  stick("l", vw / 2 - s * 2.6, vh - s * 1.95, s * 1.7);
  stick("r", vw / 2 + s * .9, vh - s * 1.95, s * 1.7);
  label(window.currentSystem || null);
}
const sticks = {};
function stick(side, x, y, size) {
  const e = document.createElement("div"); e.className = "stick";
  Object.assign(e.style, { left: x + "px", top: y + "px", width: size + "px", height: size + "px" });
  const k = document.createElement("div"); k.className = "knob"; e.appendChild(k);
  e.dataset.stick = side; pad.appendChild(e);
  sticks[side] = { e, k, x: x + size / 2, y: y + size / 2, r: size / 2, touch: null };
}
function label(system) {
  window.currentSystem = system;
  const set = NINTENDO.includes(system) ? LABELS.nintendo : PLAYSTATION.includes(system) ? LABELS.playstation : system ? LABELS.xbox : LABELS.nintendo;
  face.forEach((e, i) => e.textContent = set[i]);
}

// Touches: each finger presses whatever button it's over (sliding moves the press); a finger that starts on a stick
// stays on it.
function touches(ev) {
  ev.preventDefault();
  let next = 0; const trig = { lt: 0, rt: 0 };
  const held = new Set();
  for (const t of ev.touches) {
    const owner = Object.values(sticks).find(st => st.touch === t.identifier);
    if (owner) { moveStick(owner, t); continue; }
    const el = document.elementFromPoint(t.clientX, t.clientY);
    const target = el && (el.dataset.stick ? el : el.parentElement && el.parentElement.dataset.stick ? el.parentElement : el);
    if (target && target.dataset.stick && ev.type === "touchstart" && sticks[target.dataset.stick].touch === null) {
      sticks[target.dataset.stick].touch = t.identifier; moveStick(sticks[target.dataset.stick], t); continue;
    }
    if (target && target.dataset.bit !== undefined) {
      held.add(target);
      if (target.dataset.trigger) trig[target.dataset.trigger] = 32767; else next |= 1 << Number(target.dataset.bit);
    }
  }
  for (const st of Object.values(sticks)) {
    if (st.touch !== null && ![...ev.touches].some(t => t.identifier === st.touch)) { st.touch = null; moveStick(st, null); }
  }
  els.forEach(e => e.classList.toggle("on", held.has(e)));
  if (next !== buttons || trig.lt !== axes.lt || trig.rt !== axes.rt) {
    if ((next & ~buttons) && navigator.vibrate) navigator.vibrate(8);
    buttons = next; axes.lt = trig.lt; axes.rt = trig.rt; dirty = true;
  }
}
function moveStick(st, t) {
  let dx = 0, dy = 0;
  if (t) { dx = (t.clientX - st.x) / st.r; dy = (t.clientY - st.y) / st.r; const m = Math.hypot(dx, dy); if (m > 1) { dx /= m; dy /= m; } }
  st.k.style.transform = `translate(${dx * st.r * .6}px, ${dy * st.r * .6}px)`;
  const side = st.e.dataset.stick;
  axes[side + "x"] = Math.round(dx * 32767); axes[side + "y"] = Math.round(dy * 32767); dirty = true;
}
for (const type of ["touchstart", "touchmove", "touchend", "touchcancel"]) pad.addEventListener(type, touches, { passive: false });

function send(obj) { if (socket && socket.readyState === 1) socket.send(JSON.stringify(obj)); }
let lastSent = 0;
function tick(now) {
  if (dirty || now - lastSent > 200) { send({ t: "pad", b: buttons, ...axes }); dirty = false; lastSent = now; }
  requestAnimationFrame(tick);
}
function connect() {
  status.textContent = "Connecting…";
  socket = new WebSocket(`ws://${location.host}/pad`);
  socket.onopen = () => send({ t: "hello", k: code, name: deviceName(), app: "browser", v: 1 });
  socket.onmessage = m => {
    const msg = JSON.parse(m.data);
    if (msg.t === "welcome") {
      document.getElementById("join").style.display = "none"; pad.style.display = "block"; document.body.classList.add("playing");
      status.textContent = msg.player ? `Player ${msg.player}` : "Connected"; label(msg.system || null);
      try { localStorage.setItem("kestrelCode", code); } catch (e) {}
      if (document.documentElement.requestFullscreen) document.documentElement.requestFullscreen().catch(() => {});
    } else if (msg.t === "denied") {
      socket.onclose = null; socket.close(); showJoin(msg.why === "code" ? "That code isn't right. Check your PC." : msg.why === "full" ? "Four phones are already connected." : "Phones as controllers is turned off on the PC.");
    } else if (msg.t === "rumble") {
      if (navigator.vibrate) navigator.vibrate(msg.strong > 0 || msg.weak > 0 ? 120 : 0);
    } else if (msg.t === "bye") { socket.onclose = null; showJoin("The PC stopped sharing its controllers."); }
  };
  socket.onclose = () => { status.textContent = "Reconnecting…"; setTimeout(connect, 1500); };
}
function deviceName() {
  const ua = navigator.userAgent;
  return /iPhone/.test(ua) ? "iPhone" : /iPad/.test(ua) ? "iPad" : /Android/.test(ua) ? "Android phone" : "Browser";
}
function showJoin(note) {
  pad.style.display = "none"; document.body.classList.remove("playing");
  document.getElementById("join").style.display = "flex"; document.getElementById("joinNote").textContent = note || "";
}
document.getElementById("go").onclick = () => { code = document.getElementById("code").value.trim(); if (code.length === 6) connect(); };
addEventListener("resize", layout);
layout();
requestAnimationFrame(tick);
const given = new URLSearchParams(location.search).get("k") || (() => { try { return localStorage.getItem("kestrelCode"); } catch (e) { return null; } })();
if (given) { code = given; document.getElementById("code").value = given; connect(); }
</script>
</body>
</html>
""";
}
