// SPDX-License-Identifier: GPL-3.0-or-later
// Included before every n3ds-crypto source on Windows (-include): the POSIX file calls it makes, with UTF-8 paths,
// binary mode, 64-bit sizes and offsets, and rename over an existing file, so its sources build unchanged.
#ifndef KESTREL_N3DS_WIN_H
#define KESTREL_N3DS_WIN_H
#ifdef _WIN32

#include <errno.h>
#include <fcntl.h>
#include <direct.h>
#include <io.h>
#include <stdarg.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/stat.h>
#include <sys/types.h>
#include <unistd.h>
#include <windows.h>

#ifndef O_ACCMODE
#define O_ACCMODE (_O_RDONLY | _O_WRONLY | _O_RDWR)
#endif

// FILE_RENAME_INFO with its Windows 10 Flags member (older MinGW headers lack it); the same layout.
typedef struct kestrel_rename_info { DWORD Flags; HANDLE RootDirectory; DWORD FileNameLength; WCHAR FileName[1]; } kestrel_rename_info;

static inline wchar_t *kestrel_wide(const char *utf8)
{
    int n = MultiByteToWideChar(CP_UTF8, 0, utf8, -1, NULL, 0);
    if (n <= 0) return NULL;
    wchar_t *wide = malloc((size_t)n * sizeof(wchar_t));
    if (wide && !MultiByteToWideChar(CP_UTF8, 0, utf8, -1, wide, n)) { free(wide); wide = NULL; }
    return wide;
}

// Opened with every share mode, delete included, so a file can be renamed over or removed while it is open, as on
// POSIX systems (the library replaces a .cia it is reading).
static inline int kestrel_open(const char *path, int flags, ...)
{
    wchar_t *wide = kestrel_wide(path);
    if (!wide) { errno = EINVAL; return -1; }
    DWORD access = (flags & O_ACCMODE) == O_RDONLY ? GENERIC_READ : (flags & O_ACCMODE) == O_WRONLY ? GENERIC_WRITE : GENERIC_READ | GENERIC_WRITE;
    DWORD creation = (flags & O_CREAT) ? ((flags & O_EXCL) ? CREATE_NEW : (flags & O_TRUNC) ? CREATE_ALWAYS : OPEN_ALWAYS)
                                       : (flags & O_TRUNC) ? TRUNCATE_EXISTING : OPEN_EXISTING;
    HANDLE h = CreateFileW(wide, access, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, NULL, creation, FILE_ATTRIBUTE_NORMAL, NULL);
    free(wide);
    if (h == INVALID_HANDLE_VALUE) {
        DWORD e = GetLastError();
        errno = e == ERROR_FILE_NOT_FOUND || e == ERROR_PATH_NOT_FOUND ? ENOENT : e == ERROR_FILE_EXISTS ? EEXIST
              : e == ERROR_DISK_FULL ? ENOSPC : EACCES;
        return -1;
    }
    int fd = _open_osfhandle((intptr_t)h, (flags & (O_RDONLY | O_WRONLY | O_RDWR | O_APPEND)) | _O_BINARY);
    if (fd < 0) CloseHandle(h);
    return fd;
}

static inline FILE *kestrel_fopen(const char *path, const char *mode)
{
    wchar_t *wide = kestrel_wide(path), *wmode = kestrel_wide(mode);
    FILE *f = wide && wmode ? _wfopen(wide, wmode) : NULL;
    if (!wide || !wmode) errno = EINVAL;
    free(wide);
    free(wmode);
    return f;
}

static inline int kestrel_unlink(const char *path)
{
    wchar_t *wide = kestrel_wide(path);
    int r = wide ? _wunlink(wide) : -1;
    free(wide);
    return r;
}

// Replaces the target even while it is open elsewhere (POSIX rename semantics, Windows 10 1709 and later), falling
// back to MoveFileExW.
static inline int kestrel_rename(const char *from, const char *to)
{
    wchar_t *a = kestrel_wide(from), *b = kestrel_wide(to);
    int ok = 0;
    if (a && b) {
        HANDLE h = CreateFileW(a, DELETE | SYNCHRONIZE, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, NULL, OPEN_EXISTING, 0, NULL);
        if (h != INVALID_HANDLE_VALUE) {
            size_t length = wcslen(b) * sizeof(wchar_t);
            kestrel_rename_info *info = calloc(1, sizeof(kestrel_rename_info) + length);
            if (info) {
                info->Flags = 0x1 /* FILE_RENAME_FLAG_REPLACE_IF_EXISTS */ | 0x2 /* FILE_RENAME_FLAG_POSIX_SEMANTICS */;
                info->FileNameLength = (DWORD)length;
                memcpy(info->FileName, b, length);
                ok = SetFileInformationByHandle(h, (FILE_INFO_BY_HANDLE_CLASS)22 /* FileRenameInfoEx */, info, (DWORD)(sizeof(kestrel_rename_info) + length));
                free(info);
            }
            CloseHandle(h);
        }
        if (!ok) ok = MoveFileExW(a, b, MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH);
    }
    if (!ok) errno = EACCES;
    free(a);
    free(b);
    return ok ? 0 : -1;
}

static inline long long kestrel_rw(int fd, void *buffer, size_t length, long long offset, int write)
{
    HANDLE h = (HANDLE)_get_osfhandle(fd);
    if (h == INVALID_HANDLE_VALUE) { errno = EBADF; return -1; }
    OVERLAPPED at = {0};
    at.Offset = (DWORD)(uint64_t)offset;
    at.OffsetHigh = (DWORD)((uint64_t)offset >> 32);
    DWORD want = length > 0x40000000u ? 0x40000000u : (DWORD)length, done = 0;
    BOOL ok = write ? WriteFile(h, buffer, want, &done, &at) : ReadFile(h, buffer, want, &done, &at);
    if (!ok) {
        DWORD e = GetLastError();
        if (!write && e == ERROR_HANDLE_EOF) return 0;
        errno = e == ERROR_DISK_FULL || e == ERROR_HANDLE_DISK_FULL ? ENOSPC : EIO;
        return -1;
    }
    return done;
}

static inline long long kestrel_pread(int fd, void *buffer, size_t length, long long offset) { return kestrel_rw(fd, buffer, length, offset, 0); }
static inline long long kestrel_pwrite(int fd, const void *buffer, size_t length, long long offset) { return kestrel_rw(fd, (void *)buffer, length, offset, 1); }

static inline int kestrel_fsync(int fd)
{
    HANDLE h = (HANDLE)_get_osfhandle(fd);
    if (h == INVALID_HANDLE_VALUE || !FlushFileBuffers(h)) { errno = EIO; return -1; }
    return 0;
}

// For the library's own test program.
static inline int kestrel_truncate(const char *path, long long size)
{
    wchar_t *wide = kestrel_wide(path);
    HANDLE h = wide ? CreateFileW(wide, GENERIC_WRITE, FILE_SHARE_READ, NULL, OPEN_EXISTING, 0, NULL) : INVALID_HANDLE_VALUE;
    free(wide);
    if (h == INVALID_HANDLE_VALUE) { errno = ENOENT; return -1; }
    LARGE_INTEGER at;
    at.QuadPart = size;
    BOOL ok = SetFilePointerEx(h, at, NULL, FILE_BEGIN) && SetEndOfFile(h);
    CloseHandle(h);
    return ok ? 0 : -1;
}

#ifndef HAVE_STRLCPY
static inline size_t kestrel_strlcpy(char *dst, const char *src, size_t size)
{
    size_t n = strlen(src);
    if (size) {
        size_t copy = n < size - 1 ? n : size - 1;
        memcpy(dst, src, copy);
        dst[copy] = 0;
    }
    return n;
}
#define strlcpy kestrel_strlcpy
#endif

#ifndef HAVE_STRLCAT
static inline size_t kestrel_strlcat(char *dst, const char *src, size_t size)
{
    size_t used = strnlen(dst, size);
    if (used == size) return size + strlen(src);
    return used + kestrel_strlcpy(dst + used, src, size - used);
}
#define strlcat kestrel_strlcat
#endif

#define open kestrel_open
#define fopen kestrel_fopen
#define unlink kestrel_unlink
#define rename kestrel_rename
#define pread kestrel_pread
#define pwrite kestrel_pwrite
#define fsync kestrel_fsync
#define truncate kestrel_truncate
#define mkdir(path, mode) _mkdir(path)
// 64-bit sizes: struct stat and fstat become their 64-bit forms (sys/stat.h is already included above).
#define stat _stati64
#define fstat _fstati64

#endif
#endif
