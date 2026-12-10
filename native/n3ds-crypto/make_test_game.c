// SPDX-License-Identifier: GPL-3.0-or-later
// For testing Kestrel Lab's 3DS decryption on a PC: writes a synthetic encrypted 3DS game made with the library's
// MADE-UP test keys (never real ones), the decrypted game it should become, and an aes_keys.txt with those keys.
// Usage: make_test_game <folder>. Built in CI; never shipped with the app.
#include "n3ds_fixture.h"
#include <stdio.h>
#include <string.h>

int main(int argc, char **argv)
{
    if (argc < 2) { fprintf(stderr, "usage: make_test_game <folder>\n"); return 2; }
    char a[1024], b[1024], keys[8192];
    snprintf(a, sizeof a, "%s/Kestrel Test Game (encrypted).3ds", argv[1]);
    snprintf(b, sizeof b, "%s/expected-decrypted.3ds", argv[1]);
    if (n3ds_fixture_make(N3DS_FIXTURE_CCI, a, b, NULL, 0x01, 2, NULL, NULL, "Kestrel Test", 8u << 20) != 0) { fprintf(stderr, "fixture failed\n"); return 1; }
    n3ds_fixture_keys(keys, sizeof keys);
    snprintf(a, sizeof a, "%s/aes_keys.txt", argv[1]);
    FILE *f = fopen(a, "wb");
    if (!f) return 1;
    fwrite(keys, 1, strlen(keys), f);
    fclose(f);
    puts("ok");
    return 0;
}
