// SPDX-License-Identifier: GPL-3.0-or-later
// statfs for n3ds-crypto's free-space check, on Windows (GetDiskFreeSpaceExW).
#ifndef KESTREL_SYS_MOUNT_SHIM_H
#define KESTREL_SYS_MOUNT_SHIM_H
#include <stdint.h>
#include <windows.h>

struct statfs { uint64_t f_bavail; uint64_t f_bsize; };

static inline int statfs(const char *path, struct statfs *fs)
{
    wchar_t wide[1024];
    if (!MultiByteToWideChar(CP_UTF8, 0, path, -1, wide, 1024)) return -1;
    ULARGE_INTEGER available;
    if (!GetDiskFreeSpaceExW(wide, &available, NULL, NULL)) return -1;
    fs->f_bavail = available.QuadPart;
    fs->f_bsize = 1;
    return 0;
}
#endif
