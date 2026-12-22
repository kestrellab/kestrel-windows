# The cloud library format

Kestrel Lab on iPhone syncs games, saves and play history through a folder the player picks: iCloud Drive or a Files
provider (Dropbox, OneDrive, Google Drive). On Windows, those services' desktop apps mirror the same folder to a local
one, so Kestrel Lab for Windows reads and (later) writes the same files there. This page describes the format as the
iPhone app writes it. The source of truth is the iPhone app's code:

- `Texel/Sync/SyncCatalog.swift`: the catalog, games, save revisions, slot names
- `Texel/Sync/SyncEngine.swift`: object names, how catalogs are read, merged and published
- `Texel/Sync/SyncStorage.swift`: the folder storage
- `Texel/Sync/SyncParts.swift`: files split into 32 MB parts
- `Texel/Sync/SyncPlay.swift`: play history
- `Texel/Sync/SyncDisk.swift`, `ConsoleSave.swift`: which local files belong to which slot

Windows status: `src/Kestrel/Sync/SyncLibrary.cs` reads format 1 and 2. With Settings › Cloud Sync › Sync saves both
ways on, `src/Kestrel/Sync/SyncEngine.cs` writes this PC's own format-2 catalog (`Devices/<PC name> [<UUID>]/catalog.json`)
with the battery saves and states (`battery`, `manual-<n>`, `auto-<n>`) of games the cloud library already lists, matched
by the game file's SHA-256, and applies the other devices' revisions by the same clock rules. It lists those games in its
own catalog with the entry copied as found. It doesn't upload its own games or console storage, and leaves Mii and 3DS
extra-data catalogs alone. Its journal is `<data folder>\CloudSync\<UUID>-<folder>.json`.

## Where the folder is

- **iCloud (the iPhone app's default, automatic sync)**: the app's iCloud container, made public in iCloud Drive
  under the name **Kestrel**, with the library in `Kestrel Lab Sync` inside it. With iCloud for Windows that should
  be `%USERPROFILE%\iCloudDrive\Kestrel\Kestrel Lab Sync` (**unverified**). Windows looks there by itself, and
  also in `%USERPROFILE%\iCloud Drive` and in any `iCloud~...kestrel...` container folder, in case iCloud for
  Windows shows the container under its identifier (`SyncLibrary.FindICloudLibrary`).
- **A folder the player picks** (OneDrive, Dropbox, Google Drive): the library is `Kestrel Lab Sync` inside it.

## The folder

The player picks a folder. The library lives in a subfolder named **`Kestrel Lab Sync`** inside it (or the picked
folder itself, if it already has that name). Names come only from the formats below; anything else is ignored, never
deleted. iCloud Drive may show an evicted file as `.<name>.icloud`; readers treat that as `<name>`.

### Format 2: folders a person can read (iPhone `Texel/Sync/SyncLayout.swift`)

```
Kestrel Lab Sync/
  Read me.txt
  Devices/<device name> [<device UUID>]/catalog.json        the device's catalog (below)
                                       /miis.json           its Wii Mii database revision (a side catalog)
                                       /3ds-extdata.json    its Nintendo 3DS extra data revisions (a side catalog)
                                       /play-<UUID>.json    its play history (the UUID is the play-history ID)
  Games/<console>/<title> [<sha256>].<ext>                   a one-file game
  Games/<console>/<title>/<folders>/<file> [<sha256>].<ext>  each file of a game of several files
  Saves/<console>/<title>/<what> - <device> - <yyyy-MM-dd HH.mm> [<sha256>].<ext>
  Saves/Console storage/<what> - <device> - <date> [<sha256>]   saves that belong to a console (Wii Miis, 3DS extra data)
  <any blob name>.part-<n>                                   a blob over 32 MB, in 32 MB parts numbered from 0
```

- **Every blob is found by the SHA-256 in its name**, in brackets just before the extension, wherever it is. So the same
  bytes are stored once (an upload first looks for the hash), a person may rename titles and folders (keeping the
  `[hash]`), and format 1's flat names still work. Catalogs keep naming blobs by hash and size, as in format 1.
- Names are cleaned for every file system: no `/ \ : * ? " < > |` or control characters (each becomes a space), no
  leading or trailing dot or space, at most 80 characters a name, Windows' reserved names get a `_`.
- `<console>` is the console's display name (`GameSystem.name`), `<what>` the slot's title ("Battery save", "Save slot
  3", "Auto save 1", or a console save location and its file). Device names come from the device that wrote the file.
- `catalog.json` etc. carry `"format": 2`. The catalog itself is unchanged from format 1; the number says the device
  uses this layout. Readers take formats 1 and 2. The device's UUID is the one in its folder name and must equal
  `writer`. If one device has two copies (format 1's name, or a folder under an earlier device name), the higher
  `generation` wins; equal generations must hold the same data apart from the format number.
- **Moving from format 1.** The first sync after updating publishes the device's catalogs in its `Devices` folder,
  then removes its own `device-`, `wii-miis-` and `3ds-extdata-<UUID>.json` and its old `play-<UUID>.json`; moves its
  own saves (`save-<its UUID>-<hash>` …) and the games it has (`rom-<hash>`) into `Saves/` and `Games/` (a rename:
  nothing is uploaded). Other devices' format-1 files are left for them to move.
- **Removing.** A device removes a save file only when its own previous catalog named the hash, its new one doesn't,
  and no other device's catalog names it (a file can serve several devices). Only files under `Saves/` (or its own
  format-1 `save-` names); games are shared and kept.
- **Account storages** on iPhone (Google Drive's app folder, a Dropbox App Folder) are one flat collection: a path's `/`
  is stored there as `∕` (U+2215).

### Format 1 (still read)

Every object is a flat file in that one folder; there are no subfolders.

| Name | What |
| --- | --- |
| `device-<UUID>.json` | One device's catalog (games, save revisions). Written only by that device. |
| `wii-miis-<UUID>.json` | That device's Wii Mii database revision (a side catalog). |
| `3ds-extdata-<UUID>.json` | That device's Nintendo 3DS extra data revisions (a side catalog). |
| `play-<UUID>.json` | That installation's play history. |
| `rom-<sha256>` | A game file's bytes, named by their SHA-256 (lowercase hex). |
| `save-<writer UUID>-<sha256>` | A save file's bytes, written by that device. |
| `wii-miis-save-<writer UUID>-<sha256>` | Mii database bytes. |
| `3ds-extdata-save-<writer UUID>-<sha256>` | 3DS extra data file bytes. |
| `<any of the blob names>.part-<n>` | A blob over 32 MB, split into 32 MB parts numbered from 0. A blob of 32 MB or less is one file with no suffix. |

UUIDs are written upper case, as Swift's `uuidString` does (`device-6F9619FF-8B86-D011-B42D-00C04FC964FF.json`).
A file is uploaded by copying it to `.upload-<UUID>` beside the target and then replacing the target, so a half-written
file is never visible under a real name.

## JSON encoding

Swift's default `JSONEncoder`:

- **Dates** are numbers: seconds since 1 January 2001 00:00 UTC (Apple's reference date), as a double.
- **UUIDs** are upper-case strings.
- **Dictionaries keyed by UUID** (`clock`) are not JSON objects: they are an **array of alternating keys and values**,
  `["UUID-A", 3, "UUID-B", 7]`. Readers should accept an object too.
- Dictionaries keyed by strings are JSON objects. Key order is not meaningful.

## The device catalog: `device-<UUID>.json`

```json
{
  "format": 1,
  "generation": 42,
  "writer": "6F9619FF-8B86-D011-B42D-00C04FC964FF",
  "games": { "<game key>": SyncedGame, ... },
  "saves": { "<game key>" or "console-saves": { "<slot name>": SaveRevision, ... }, ... },
  "wiiMiis": SaveRevision            // optional, early versions only
}
```

- `format` is 1 or 2 (above). A reader that sees anything else stops ("needs a different version of Kestrel Lab").
- `generation` goes up by one each time this device publishes. A device only ever replaces its own catalog; if two
  copies with the same generation differ, the library is in conflict and the sync stops. Each device remembers the
  highest generation it has seen of every other device and waits ("still catching up") if a provider serves an
  older one.
- `writer` must match the UUID in the file name.
- Unknown top-level fields are skipped by older readers; unknown entries inside `saves` are rejected by them.

### Forgotten devices (optional)

```json
"forgotten": { "<DEVICE UUID, upper case>": 41 }
```

- Top-level, optional, format stays 2. Written into its own catalog by the device where the player chose Forget; the
  number is the last generation of the list it deleted. A device that rewrites its catalog keeps the entries it has.
- A reader merges every catalog's `forgotten`, the highest number for each device. A list that is missing (or older) and
  whose remembered generation is at or below that number isn't waited for: its journal entry is dropped.
- The newest save may then be named by no list. When the remaining versions' joined clock doesn't cover the clock of the
  version last seen in place, the local save is recorded again with that version as its parent, though its files are
  unchanged; otherwise an older save still listed would replace it.

### Extras: BIOS, texture packs and manuals (optional)

```json
"extras": {
  "bios":     { "scph5501.bin": SyncBlob, "pcsx2/bios/ps2.bin": SyncBlob },
  "textures": { "GameCube/GM4E01/tex1_....png": SyncBlob },
  "manuals":  { "Super Nintendo/Some Game.pdf": SyncBlob }
}
```

- Top-level and optional (older readers skip unknown top-level fields). Paths are relative to the kind's folder on the
  device: the `System` folder (BIOS: only the player's own files, the names Settings › System files recognises at its
  top, plus `pcsx2/bios/*`, `Azahar/sysdata/aes_keys.txt`, `Azahar/sysdata/seeddb.bin`, `vita/vita_keys.txt`), the
  `Texture Packs` folder (`<console>/<game>/…`) and the `Manuals` folder.
- In the sync folder: `BIOS/…`, `Texture packs/…`, `Manuals/…`, the same folders, each file `<name> [<sha256>].<ext>`.
- A device lists only kinds switched on in its Cloud Sync settings (BIOS and manuals on, texture packs off at first).
  It gets each listed file it doesn't have and puts it at the same path; it never replaces or removes a local file.

### SyncedGame

```json
{
  "title": "Some Game",
  "system": "snes",
  "launch": "Some Game.sfc",
  "files": { "Some Game.sfc": { "hash": "<sha256 hex, lower case>", "size": 524288 } },
  "copyID": "UUID"                  // optional: a second, separate copy of the same game
}
```

- `system` is the iPhone app's `GameSystem` raw value (`nes`, `snes`, `genesis`, `gb`, `gba`, `n64`, `ps1`, `nds`, ...);
  `src/Kestrel/Models/GameSystem.cs` uses the same names.
- `files` maps relative paths (forward slashes, no empty or dot-leading parts, no backslashes, at most 255 bytes a
  part) to blobs. A one-file game has one entry. `launch` is the entry the emulator opens.
- **The game key** (the dictionary key in `games` and `saves`) is the lower-case hex SHA-256 of a byte stream built by
  appending strings, each followed by one zero byte:
  1. the `system` raw value;
  2. if `copyID` is set: `copy`, then the copy UUID (upper case);
  3. for each file path in ordinal sort order: if there is more than one file, the path and then `launch` or `file`;
     then the file's hash.

  So a one-file game's key is `sha256(system + "\0" + filehash + "\0")`: the same ROM has the same key on every
  device whatever its file name. Windows matches its own games this way (`SyncLibrary.SingleFileKey`).
- Validation: non-empty title, `launch` present in `files`, no two paths equal ignoring case and Unicode
  normalisation, no path that is a prefix folder of another, all blobs valid, and the key recomputes to the
  dictionary key.

### SaveRevision

```json
{
  "id": "UUID",
  "writer": "UUID of the device that made it (= the catalog's writer)",
  "deviceName": "Sam's iPhone",
  "clock": ["UUID-A", 3, "UUID-B", 7],
  "date": 787654321.5,
  "files": { "state": { "hash": "...", "size": 123 }, "png": { "hash": "...", "size": 456 } }
}
```

- `clock` is a vector clock: for each device, how many of its edits this revision had seen. A revision *includes*
  another when every entry of the other's clock is less than or equal to its own. The **heads** of a slot are the
  revisions no other revision strictly includes; one head means no conflict, several mean the player chooses
  (the iPhone shows each device's name and date). `date` is only for labels and ordering.
- `files` is empty for a deleted slot.
- Every clock value is greater than 0, and the writer's own entry is greater than 0.

### Slot names

| Slot | Files | Local file on iPhone |
| --- | --- | --- |
| `battery` | `sav` | `Saves/<game id>.sav` (the cartridge's battery RAM) |
| `manual-<n>` | `state`, optional `png` | `States/<game id>/manual-<n>.state` and `.png` |
| `auto-<n>` | `state`, optional `png` | `States/<game id>/auto-<n>.state` and `.png` |
| a console save location | `save`, or a folder of files | memory cards, NAND saves and the like (`ConsoleSave.rules`) |

`console-saves` holds saves that belong to a console rather than one game (for example the Wii's Mii database at
slot `wii-miis/RFL_DB.dat`, or 3DS extra data at `3ds-extdata/...`).

Windows keeps its files under the same names (`%APPDATA%\Kestrel Lab\Saves\<GAME ID>.sav`,
`%APPDATA%\Kestrel Lab\States\<GAME ID>\manual-<n>.state`), so two-way sync maps the same slots.

**Save state contents.** A `state` file is the core's `retro_serialize` output. States larger than 8 MB may be
stored compressed: a file starting with the 4 bytes `TXL4` is Apple LZ4 (`COMPRESSION_LZ4`, Apple's block framing),
`TXLZ` is LZFSE. Windows reads both and writes `TXL4`. Write LZ4 blocks of at most 64 KB: Apple's decoder refuses
larger ones. Read any size: Windows builds up to 612 wrote 1 MB blocks.
States are only portable between the same core at the same revision, which is why the Windows cores are built from
the iPhone app's pins with its patches.

## Play history: `play-<UUID>.json`

```json
{ "format": 1, "device": "UUID", "games": { "<game key>": { "lastPlayed": 787654321.5, "seconds": 3600.0 } } }
```

Each installation writes only its own file. Last played anywhere is the latest `lastPlayed` across files; total play
time is the sum of `seconds` across files. Files that don't parse or validate are skipped, never fatal.

## Outline of one sync on iPhone (a summary: read SyncEngine.swift before implementing two-way sync)

1. List the folder. Read every `device-`, `wii-miis-`, `3ds-extdata-` and `play-` file; validate each; keep the
   newest generation per device.
2. Merge every catalog's games and save revisions with the local library and local save files (by game key and slot).
3. Upload missing blobs (`rom-`, `save-` ...), parts first, then publish this device's catalog with generation + 1,
   then its play file. Catalogs are published only after the blobs they name exist.
4. Download blobs for slots where another device's revision is the single head and is newer than the local file;
   verify SHA-256 and size; write the local file atomically.
5. Keep a journal (local) of generations seen, so a lagging provider is detected.

## Choosing what to sync, and sending only that

The plan for the iPhone, Windows and Android apps, on top of the sync folder's format 2 (`docs/sync-format.md` in the
Windows app). Agreed by all three on 2026-12-12; built so far: all of it on Android.

### What the player sees (the same in all three)

- Two lists: **From your other devices** and **To your other devices**. Each is a list of consoles by name, with what each
  has ("12 games · 2 system files") and how many are marked.
- A console opens its own page: **BIOS and firmware** at the top, its **games** below, each with its size. What is already
  on this device says so and can't be marked. "Mark all" is for that console.
- Marks last from one console's page to the next. A bar at the bottom says how many are marked, their size and from how
  many consoles, with **Clear** and one **Add** for everything. What fails stays marked.
- BIOS, keys and firmware never come by themselves in this mode. A console's firmware is one thing to choose, taken whole.
- Games for a console the device doesn't play, or of several files, can be chosen too.
- Nothing already on a device is replaced or removed.

Android: `ui/WifiPick.kt`, `sync/Consoles.kt` (which file belongs to which console), `sync/Share.kt`.

### Sending only what was chosen

Today a device uploads everything it syncs before the others can see any of it. Three small files beside `catalog.json` in
`Devices/<name> [<id>]/` change that. Readers that don't know them skip them.

- `offers.json`: what this device has and hasn't uploaded. `{ "format": 1, "writer", "generation", "games", "extras" }`, with
  `games` and `extras` exactly as in the catalog.
- `wants.json`: what this device asks for. `{ "format": 1, "writer", "generation", "games": [<game key>], "bios": { "<path>": "<sha256>" } }`.
  The hash says which file, as two devices can have different ones at the same path. Firmware is asked for by every one of
  its paths, with the hashes of one device's set: it comes whole from that one, never mixed.

0. A cloud can deliver these files in any order, so the catalog says which ones it goes with, in an optional top-level field
   older readers skip: `"onRequest": { "wants": <generation>, "offers": <generation>, "saves": <generation> }`.
   - A catalog with the field is from a device that knows all this, whether or not its other files have arrived.
   - A file that is missing or older than its number is still on its way. A newer one is fine, as the catalog is written last.
     - `saves.json`: the sync stops and tries again later, as for a catalog that lags. Comparing saves without it can go wrong.
     - `wants.json` or `offers.json`: the rest of the sync carries on. The device still counts as one that knows all this, so
       nothing held back is uploaded because of it. Its wants wait for the next sync; its offers show as last seen, or not at all.
   - A device that finds one of its own three missing, or older than its own catalog says, writes it again on its next sync with
     a higher generation, so a deleted file doesn't leave the others waiting. `saves.json` is rebuilt from its journal and its
     local saves, with ids and clocks from the journal: a version it can't find there gets a new id and a higher count.
   - A file a device doesn't have is left out of the field. To stop having one, it publishes a catalog without the number
     first and deletes the file after that.
1. A device that knows this always writes `wants.json`, even an empty one, and the field, whether or not its player has turned
   choosing on. Its other files count only with a `catalog.json`. A device holds files back only while the catalog of **every**
   other device has the field. Otherwise it uploads as it does today, so an older version never waits for something that won't
   come. This is checked on every sync: if an older device joins later, what was held back until then is uploaded. The screen
   names the device that keeps everyone in today's way.
2. A catalog goes on meaning that the files are in the folder. A holder uploads what another device wants, looking again just
   before each upload whether those bytes have come from someone else, and only then lists it in its catalog.
3. Order of writing: files, then `saves.json` with anything new, `offers.json` and `wants.json`, then `catalog.json`. What has
   moved into the catalog is taken out of the others after that, or on the next sync. Both Wi-Fi servers take the arrival
   of `catalog.json` as the end of a sync and read the folder then.
4. The device that asked takes a want back once the file is in place.
5. Nothing is uploaded that nobody chose, so a game two devices have isn't sent just for its saves. A device that sees in
   another's catalog or offers a game it has too syncs its saves as now. While the game is only in its own offers, it lists
   those saves in `saves.json` beside them: `{ "format": 1, "writer", "generation", "saves" }`, with `saves` exactly as in the
   catalog. They can't go in the catalog: today's iPhone refuses a list with a save whose game isn't in it.
   - A save belongs in one of the two. Once the game is uploaded and in `games`, its saves move to the catalog
     with their ids and clocks unchanged. The catalog is written before they leave `saves.json`:
     the same version in both for a while is one version, as the ids match.
   - Readers join both files before comparing versions, and clean-up counts the hashes in both as used.
   - When an older device joins, rule 1 uploads the game and the saves move over. Until every holder has synced, the older
     device doesn't see those saves; it never sees a wrong one.
6. Unmarking stops new uploads and removes nothing from a device's own catalog, as a BIOS file that no catalog names is
   cleaned up. The device that keeps the folder may take out what only it has ever listed.
7. Nobody removes a game's files from the folder once everyone has them, as now.
8. Forgetting or renaming a device removes its old `offers.json`, `wants.json` and `saves.json` with its catalog.
9. A want is answered the next time a holder syncs. Until then the item says "Waiting for <device>".

10. (Agreed by all three on 2026-12-12; built on Android.) What a player chooses to send is sent without
    being asked for, and the others add it by themselves. `offers.json` says which with an optional
    `"sends": { "games": [<game key>], "bios": { "<path>": "<sha256>" } }`: only what was picked on purpose, never what is merely
    there to choose from. The files are uploaded and in the catalog as usual. Older readers skip the field.
    - It is added once. The receiver remembers it, a game by its key and a system file by its path and hash, when the file is
      in place, so one that failed is tried again. What its player removed doesn't come back by itself, even when it is
      unmarked and marked again; it can still be picked by hand.
    - A system file never replaces one already there, and firmware comes whole from one device or not at all. System files
      never come by themselves otherwise.
    - The receiver looks at its free space first. What doesn't fit is left to choose from, with a message, and the rest carries on.
    - `sends` goes to every device in the folder. The sending screen says so.
    - From a device without this, each app decides for itself: Android adds the games it can play, with a switch for it;
      Windows leaves them to choose from.

11. (The owner's rule, 2026-12-12: "every device should only keep the one copy they receive".) A device keeps one copy of each
    game and system file. One that hosts the folder for others serves what it has itself from that copy, under the name the
    folder gives it, and keeps no second one there. It never deletes the only copy, reads a file through before it lets the
    other one go, and puts a file back in the folder when the player removes it here and another device may still need it. A
    folder in a cloud service keeps its own copy: that is how files get from one device to the other.
    Android copies in one case still: a game inside a zip and over 32 MB, as every piece would unpack all that comes before it.

### Where each app stands

- A device that is paired and has no catalog yet: Android uploads what was chosen until its first list arrives. The iPhone
  does that only while no other device has a catalog; otherwise it holds files back, and uploads them on the next sync if
  that list comes without the field. Both fit rule 1.
- The iPhone's switches for what may be offered start on and never go in `sends`; sending is a separate action there.
- Windows and iPhone, from their chats reading the code: unknown files in `Devices/` are left alone. A device that wants a
  listed game whose files are missing stops with an error, which is why rule 2 stands.
- Both Wi-Fi servers (Android, Windows) take any safe name for `PUT` and `DELETE`, the new files included. From reading
  the code, not from a run.
- Clean-up of BIOS files no catalog names: iPhone and Android do it, Windows doesn't.
- The iPhone can't add games for a console it doesn't know, and leaves them out of its list.
- People who already sync everything keep doing so until they choose otherwise.

### For whoever builds it

- A journal can hold another device's version, with a joined clock. Only versions written by this device may be listed again
  in `saves.json`: the iPhone refuses a list with anyone else's. Keep a copy of the last published `saves.json` as well.
- On every sync, check that the files of this device's own published saves are still in the folder and send them again if not:
  an older iPhone can't see `saves.json` and may clean one up.

On Windows: SyncRequest.cs (the three files), SyncServed.cs (rule 11) and OnRequestCheck.cs (`--sync-check`). The PC offers
its other games after reading each once, a minute's worth per sync. It deletes no game files itself except the original of a
disc it made smaller, so nothing is put back in the Wi-Fi folder: a served file that went or changed leaves this PC's list,
and its saves move to saves.json.
