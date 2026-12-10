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

static inline wchar_t *kestrel_wide(const char *utf8)
{
    int n = MultiByteToWideChar(CP_UTF8, 0, utf8, -1, NULL, 0);
    if (n <= 0) return NULL;
    wchar_t *wide = malloc((size_t)n * sizeof(wchar_t));
    if (wide && !MultiByteToWideChar(CP_UTF8, 0, utf8, -1, wide, n)) { free(wide); wide = NULL; }
    return wide;
}

static inline int kestrel_open(const char *path, int flags, ...)
{
    int mode = 0;
    if (flags & O_CREAT) {
        va_list args;
        va_start(args, flags);
        mode = va_arg(args, int);
        va_end(args);
    }
    wchar_t *wide = kestrel_wide(path);
    if (!wide) { errno = EINVAL; return -1; }
    int fd = _wopen(wide, flags | _O_BINARY | _O_NOINHERIT, mode ? (_S_IREAD | _S_IWRITE) : 0);
    free(wide);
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

static inline int kestrel_rename(const char *from, const char *to)
{
    wchar_t *a = kestrel_wide(from), *b = kestrel_wide(to);
    int ok = a && b && MoveFileExW(a, b, MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH);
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
