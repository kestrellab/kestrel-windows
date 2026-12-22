# Wi-Fi sync (PLAN step 4c)

The PC serves a sync folder to paired iPhones on the home network. The iPhone treats it as one more sync storage
behind the same engine, so catalogs, blobs and merge rules are exactly those of [sync-format.md](sync-format.md).

- Folder: `<data folder>\Wi-Fi Sync\Kestrel Lab Sync`. Pairings: `<data folder>\Wi-Fi Sync\paired-phones.json`.
- Port 52757, TCP, HTTP/1.1. Bonjour service `_kestrelsync._tcp` (Windows DNS-SD, dnsapi.dll).
- Off by default: Settings › Cloud Sync › Wi-Fi sync.

## Pairing

1. The PC shows an 8-character code (A–Z without I/O, 2–9), valid 5 minutes or 5 wrong tries.
2. The phone sends `POST /pair` with JSON `{phone, name, salt, proof}`:
   - `phone`: the phone's UUID; `name`: its name; `salt`: 16 random bytes, base64.
   - `codeKey = PBKDF2-SHA256(code, salt, 200000, 32 bytes)`.
   - `proof = HMAC-SHA256(codeKey, "pair\n" + phone + "\n" + salt-base64)`, base64.
3. The PC answers `{pc, nonce, key, tag}`: a new 32-byte key sealed with AES-GCM under `codeKey`
   (12-byte nonce, 16-byte tag, the phone UUID as associated data). The phone keeps the key in its keychain.

## Requests

Every request except `/pair` and `/hello` carries:

- `X-Kestrel-Phone`: the phone UUID.
- `X-Kestrel-Time`: Unix seconds, within 10 minutes of the PC's clock.
- `X-Kestrel-Sign`: base64 `HMAC-SHA256(key, METHOD + "\n" + target + "\n" + time + "\n" + hex(sha256(body)))`,
  where target is the path and query exactly as sent.

Replies to `/list` and to `.json`/`.txt` files carry `X-Kestrel-Sign = HMAC(key, status + "\n" + hex(sha256(body)))`.
Blobs aren't signed: the phone checks them against the SHA-256 in their names.

| Request | Does |
|---|---|
| `GET /hello` | `{name, format, changed}`, unsigned |
| `GET /list` | JSON array of every file's path, `/`-separated, hidden files left out |
| `GET /file?name=` | the file |
| `PUT /file?name=` | writes the body there (staged, then moved into place) |
| `DELETE /file?name=` | removes it |
| `POST /move?name=&to=` | renames; if `to` exists the source is deleted (same hash, same bytes) |

`changed` (at most 64 characters, opaque) is different whenever the PC's own lists in the folder are: a phone that is open
asks for it every 10 seconds and syncs when it isn't what it was as its last sync began. It is worked out after each
pass, stays the same over a restart, and leaves the phones' own lists out. `/hello` doesn't keep the PC awake. A reply
without `changed` is from an older version, which does: don't ask that one again and again.

Names are checked like `SyncedGame.safePath`: no `\`, `:`, empty or dot-leading parts; they must stay inside the folder.
