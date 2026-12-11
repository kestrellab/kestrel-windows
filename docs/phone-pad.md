# Phones as controllers (protocol version 1)

Kestrel Lab for Windows (Controller/PhonePads.cs) and the Kestrel Lab iPhone app share this protocol. Phones that don't have the app use the touch controller page the PC serves.

- **Port:** the PC listens on TCP 47820, home-network addresses only, while Settings › Controls › Phones as controllers is on.
  - `GET /` serves the touch controller page.
  - `GET /pad` is the WebSocket.
- **Discovery:** Bonjour `_kestrelpad._tcp` on port 47820, with instance name = the PC's name and TXT `v=1`. The PC also shows a QR code for `http://<ip>:47820/?k=<code>`.
- **Code:** 6 digits, new each time the setting is turned on. Nothing is remembered between connections.
- **Messages:** JSON text frames.
  - phone → PC, first: `{"t":"hello","k":"123456","name":"…","app":"kestrel-ios"|"browser","v":1}`
  - PC → phone: `{"t":"welcome","player":N,"system":"snes"|null}`. The PC sends it again whenever the player number or console changes. `player` is 0 while the phone has no seat.
  - PC → phone: `{"t":"denied","why":"code"|"full"|"off"}`
  - phone → PC, on every change and at least every 250 ms: `{"t":"pad","b":bits,"lx","ly","rx","ry","lt","rt"}`
    - Sticks run -32768 to 32767, with y positive down. Triggers run 0 to 32767.
    - Bits follow SDL game controller order, by position: 0 bottom, 1 right, 2 left, 3 top, 4 Back/Select, 5 Guide (Kestrel's pause menu), 6 Start, 7 L3, 8 R3, 9 L, 10 R, 11 up, 12 down, 13 left, 14 right.
  - phone → PC: `{"t":"motion","g":[x,y,z],"a":[x,y,z]}`, up to 60 Hz. g is in deg/s and a is in g with gravity included, as Core Motion reports them (lying flat face up gives a ≈ (0,0,-1)). Both use the phone's own axes (x across the screen, y up it, z out of it), with the phone held sideways and the home bar on the right. The PC uses it for Wii motion while the phone is Player 1 and the game's motion source is the controller's gyro.
  - phone → PC: `{"t":"aim","x":0..1,"y":0..1}`. This is the Wii pointer, worked out on the phone. x and y run across the game picture from its top left. The phone sends it when the console is "wii", and the PC uses it as Player 1's Wii Remote pointer. Other consoles ignore it.
  - PC → phone: `{"t":"rumble","strong":0..1,"weak":0..1}`
  - Either side may send: `{"t":"bye"}`
- **Timeout:** the PC drops a phone after 3 s with no message. At most 4 phones connect at once.
- **On the PC:** each phone is an SDL virtual game controller, so it takes a player seat like any pad.
