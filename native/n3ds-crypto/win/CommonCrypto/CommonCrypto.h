// SPDX-License-Identifier: GPL-3.0-or-later
// The few CommonCrypto calls n3ds-crypto makes (AES-CBC in one call, AES-ECB through a cryptor, SHA-256), on
// Windows CNG (bcrypt.dll), so the library's sources build unchanged on Windows. Only what the library uses.
#ifndef KESTREL_COMMONCRYPTO_SHIM_H
#define KESTREL_COMMONCRYPTO_SHIM_H

#include <stddef.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>
#include <windows.h>
#include <bcrypt.h>

typedef int32_t CCCryptorStatus;
enum { kCCSuccess = 0, kCCParamError = -4300, kCCMemoryFailure = -4302, kCCUnimplemented = -4305 };
typedef uint32_t CCOperation;
enum { kCCEncrypt = 0, kCCDecrypt = 1 };
typedef uint32_t CCAlgorithm;
enum { kCCAlgorithmAES = 0 };
typedef uint32_t CCOptions;
enum { kCCOptionPKCS7Padding = 1, kCCOptionECBMode = 2 };

typedef struct kestrel_cc_cryptor {
    BCRYPT_KEY_HANDLE key;
    CCOperation op;
} *CCCryptorRef;

// One provider per chaining mode, opened once (CNG algorithm handles may be shared between threads).
static BCRYPT_ALG_HANDLE kestrel_cc_aes(int ecb)
{
    static BCRYPT_ALG_HANDLE handles[2];
    BCRYPT_ALG_HANDLE h = handles[ecb];
    if (h) return h;
    if (BCryptOpenAlgorithmProvider(&h, BCRYPT_AES_ALGORITHM, NULL, 0) < 0) return NULL;
    const wchar_t *mode = ecb ? BCRYPT_CHAIN_MODE_ECB : BCRYPT_CHAIN_MODE_CBC;
    if (BCryptSetProperty(h, BCRYPT_CHAINING_MODE, (PUCHAR)mode, (ULONG)((wcslen(mode) + 1) * sizeof(wchar_t)), 0) < 0) {
        BCryptCloseAlgorithmProvider(h, 0);
        return NULL;
    }
    BCRYPT_ALG_HANDLE previous = InterlockedCompareExchangePointer((PVOID *)&handles[ecb], h, NULL);
    if (previous) { BCryptCloseAlgorithmProvider(h, 0); return previous; }
    return h;
}

static CCCryptorStatus kestrel_cc_run(BCRYPT_KEY_HANDLE key, CCOperation op, const void *iv, const void *in, size_t length,
                                      void *out, size_t available, size_t *moved)
{
    if (length % 16 || available < length || length > 0xFFFFFFF0u) return kCCParamError;
    uint8_t chain[16];
    if (iv) memcpy(chain, iv, 16);
    ULONG done = 0;
    NTSTATUS s = op == kCCEncrypt
        ? BCryptEncrypt(key, (PUCHAR)in, (ULONG)length, NULL, iv ? chain : NULL, iv ? 16 : 0, (PUCHAR)out, (ULONG)available, &done, 0)
        : BCryptDecrypt(key, (PUCHAR)in, (ULONG)length, NULL, iv ? chain : NULL, iv ? 16 : 0, (PUCHAR)out, (ULONG)available, &done, 0);
    if (moved) *moved = done;
    return s < 0 ? kCCParamError : kCCSuccess;
}

static inline CCCryptorStatus CCCryptorCreate(CCOperation op, CCAlgorithm alg, CCOptions options, const void *key, size_t keyLength,
                                              const void *iv, CCCryptorRef *out)
{
    (void)iv;
    if (alg != kCCAlgorithmAES || !(options & kCCOptionECBMode) || (options & kCCOptionPKCS7Padding) || keyLength != 16) return kCCUnimplemented;
    BCRYPT_ALG_HANDLE provider = kestrel_cc_aes(1);
    if (!provider) return kCCUnimplemented;
    CCCryptorRef ref = calloc(1, sizeof *ref);
    if (!ref) return kCCMemoryFailure;
    if (BCryptGenerateSymmetricKey(provider, &ref->key, NULL, 0, (PUCHAR)key, (ULONG)keyLength, 0) < 0) { free(ref); return kCCParamError; }
    ref->op = op;
    *out = ref;
    return kCCSuccess;
}

static inline CCCryptorStatus CCCryptorUpdate(CCCryptorRef ref, const void *in, size_t length, void *out, size_t available, size_t *moved)
{
    return kestrel_cc_run(ref->key, ref->op, NULL, in, length, out, available, moved);
}

static inline CCCryptorStatus CCCryptorRelease(CCCryptorRef ref)
{
    if (ref) { BCryptDestroyKey(ref->key); free(ref); }
    return kCCSuccess;
}

static inline CCCryptorStatus CCCrypt(CCOperation op, CCAlgorithm alg, CCOptions options, const void *key, size_t keyLength, const void *iv,
                                      const void *in, size_t length, void *out, size_t available, size_t *moved)
{
    // CBC (the default) or ECB; no padding.
    if (alg != kCCAlgorithmAES || (options & ~(CCOptions)kCCOptionECBMode) || keyLength != 16) return kCCUnimplemented;
    int ecb = (options & kCCOptionECBMode) != 0;
    BCRYPT_ALG_HANDLE provider = kestrel_cc_aes(ecb);
    if (!provider) return kCCUnimplemented;
    BCRYPT_KEY_HANDLE handle;
    if (BCryptGenerateSymmetricKey(provider, &handle, NULL, 0, (PUCHAR)key, (ULONG)keyLength, 0) < 0) return kCCParamError;
    static const uint8_t zero[16];
    CCCryptorStatus s = kestrel_cc_run(handle, op, ecb ? NULL : iv ? iv : zero, in, length, out, available, moved);
    BCryptDestroyKey(handle);
    return s;
}

// SHA-256: the context holds a CNG hash (its object lives on the heap until Final).
typedef uint32_t CC_LONG;
typedef struct { BCRYPT_HASH_HANDLE hash; void *object; } CC_SHA256_CTX;

static inline int CC_SHA256_Init(CC_SHA256_CTX *c)
{
    static BCRYPT_ALG_HANDLE provider;
    memset(c, 0, sizeof *c);
    if (!provider) {
        BCRYPT_ALG_HANDLE h;
        if (BCryptOpenAlgorithmProvider(&h, BCRYPT_SHA256_ALGORITHM, NULL, 0) < 0) return 0;
        if (InterlockedCompareExchangePointer((PVOID *)&provider, h, NULL)) BCryptCloseAlgorithmProvider(h, 0);
    }
    ULONG size = 0, got = 0;
    if (BCryptGetProperty(provider, BCRYPT_OBJECT_LENGTH, (PUCHAR)&size, sizeof size, &got, 0) < 0) return 0;
    c->object = malloc(size);
    if (!c->object || BCryptCreateHash(provider, &c->hash, c->object, size, NULL, 0, 0) < 0) { free(c->object); c->object = NULL; return 0; }
    return 1;
}

static inline int CC_SHA256_Update(CC_SHA256_CTX *c, const void *data, CC_LONG length)
{
    return c->hash && BCryptHashData(c->hash, (PUCHAR)data, length, 0) >= 0;
}

static inline int CC_SHA256_Final(unsigned char *out, CC_SHA256_CTX *c)
{
    int ok = c->hash && BCryptFinishHash(c->hash, out, 32, 0) >= 0;
    if (!ok) memset(out, 0, 32);
    if (c->hash) BCryptDestroyHash(c->hash);
    free(c->object);
    memset(c, 0, sizeof *c);
    return ok;
}

#endif
