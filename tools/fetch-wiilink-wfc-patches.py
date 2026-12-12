#!/usr/bin/env python3
"""Refreshes src/Kestrel/Emulation/Online/wiilink-wfc-patches.json: WiiLink WFC's stage-0 Gecko codes for Wii discs.

The codes are WiiLink's own (github.com/WiiLink24/wfc-patcher-wii, GPL-2.0-or-later or their BSD-style licence), built
by the project and served at https://wfc.wiilink.ca/patches/<title>.txt, the same files its Dolphin guide has players
paste into Dolphin's Gecko codes. They point a game's Nintendo Wi-Fi Connection login at WiiLink's servers. The titles
come from the project's gamedefs.csv at a pinned commit; only disc titles (<ID4>D<revision>) are kept, since the Dolphin
core reads the codes by disc id and revision (cores/patches/dolphin-0010-texel-online.patch).

Run again when WiiLink updates its stage-1 payload (the codes carry its hash): python tools/fetch-wiilink-wfc-patches.py
"""
import datetime
import json
import pathlib
import re
import sys
import time
import urllib.request

PATCHER_COMMIT = "95834e9cba4241a39777b4ef0e8f44692939e4d7"
GAMEDEFS = f"https://raw.githubusercontent.com/WiiLink24/wfc-patcher-wii/{PATCHER_COMMIT}/gamedefs.csv"
PATCH_URL = "https://wfc.wiilink.ca/patches/{}.txt"
OUT = pathlib.Path(__file__).resolve().parent.parent / "src/Kestrel/Emulation/Online/wiilink-wfc-patches.json"
LINE = re.compile(r"^[0-9A-F]{8} [0-9A-F]{8}$")
TITLE = re.compile(r"^[A-Z0-9]{4}D[0-9]{2}$")


def get(url: str) -> bytes:
    request = urllib.request.Request(url, headers={"User-Agent": "KestrelLab-patch-refresh"})
    with urllib.request.urlopen(request, timeout=30) as response:
        return response.read()


def main() -> int:
    rows = get(GAMEDEFS).decode("utf-8").splitlines()
    titles = sorted({row.split(",", 1)[0] for row in rows[1:] if TITLE.match(row.split(",", 1)[0])})
    patches = {}
    for title in titles:
        try:
            text = get(PATCH_URL.format(title)).decode("ascii")
        except Exception as error:  # a title without a published patch
            print(f"skip {title}: {error}", file=sys.stderr)
            continue
        lines = [line.strip().upper() for line in text.splitlines() if line.strip()]
        if not lines or not all(LINE.match(line) for line in lines):
            print(f"skip {title}: not a Gecko code list", file=sys.stderr)
            continue
        patches[title] = "\n".join(lines)
        time.sleep(0.2)
    document = {
        "source": "https://wfc.wiilink.ca/patches/ (WiiLink WFC, github.com/WiiLink24/wfc-patcher-wii "
                  + PATCHER_COMMIT + ")",
        "licence": "GPL-2.0-or-later (or WiiLink's BSD-style licence)",
        "fetched": datetime.date.today().isoformat(),
        "patches": patches,
    }
    OUT.write_text(json.dumps(document, indent=1, sort_keys=True) + "\n", encoding="utf-8", newline="\n")
    print(f"{len(patches)} of {len(titles)} disc titles -> {OUT}")
    return 0 if patches else 1


if __name__ == "__main__":
    sys.exit(main())
