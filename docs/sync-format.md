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

Windows status: **read-only**. `src/Kestrel/Sync/SyncLibrary.cs` lists devices, games and save slots. It never
writes to the folder. Two-way sync is milestone 3 (PLAN.md).

## Where the folder is

- **iCloud (the iPhone app's default, automatic sync)**: the app's iCloud container, made public in iCloud Drive
  under the name **Kestrel**, with the library in `Kestrel Lab Sync` inside it. With iCloud for Windows that should
  be `%USERPROFILE%\iCloudDrive\Kestrel\Kestrel Lab Sync` (**unverified**). Windows looks there by itself, and
  also in `%USERPROFILE%\iCloud Drive` and in any `iCloud~...kestrel...` container folder, in case iCloud for
  Windows shows the container under its identifier (`SyncLibrary.FindICloudLibrary`).
- **A folder the player picks** (OneDrive, Dropbox, Google Drive): the library is `Kestrel Lab Sync` inside it.

## The folder

The player picks a folder. The library lives in a subfolder named **`Kestrel Lab Sync`** inside it (or the picked
folder itself, if it already has that name). Every object is a flat file in that one folder; there are no
subfolders. Names come only from the formats below. Anything else is ignored, never deleted. iCloud Drive may show an
evicted file as `.<name>.icloud`; the iPhone treats that as `<name>`.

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

- `format` is 1. A reader that sees anything else stops ("needs a different version of Kestrel Lab").
- `generation` goes up by one each time this device publishes. A device only ever replaces its own catalog; if two
  copies with the same generation differ, the library is in conflict and the sync stops. Each device remembers the
  highest generation it has seen of every other device and waits ("still catching up") if a provider serves an
  older one.
- `writer` must match the UUID in the file name.
- Unknown top-level fields are skipped by older readers; unknown entries inside `saves` are rejected by them.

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
`TXLZ` is LZFSE. Windows can't read those two yet; NES and Super NES states are always far smaller and stored raw.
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
