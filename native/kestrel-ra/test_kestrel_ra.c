// Loads kestrel_ra.dll as the app does and checks the layer starts without the network: kra_init, the User-Agent
// clause, hardcore on and off, and nothing loaded or signed in. Usage: test_kestrel_ra.exe <path to kestrel_ra.dll>
#include <stdint.h>
#include <stdio.h>
#include <string.h>
#include <windows.h>

typedef void (*http_fn)(const char *, const char *, const char *, void *);
typedef void (*event_fn)(uint32_t, uint32_t, const char *, const char *, const char *, uint32_t);

static int requests;

static void http(const char *url, const char *post, const char *type, void *request) {
    (void)post, (void)type, (void)request;
    printf("unexpected request: %s\n", url ? url : "(null)");
    requests++;
}

static void event(uint32_t kind, uint32_t id, const char *title, const char *detail, const char *badge, uint32_t points) {
    (void)id, (void)title, (void)detail, (void)badge, (void)points;
    printf("event %u\n", kind);
}

typedef void (*init_fn)(http_fn, event_fn);
typedef size_t (*clause_fn)(char *, size_t);
typedef void (*set_fn)(int);
typedef int (*get_fn)(void);
typedef int (*user_fn)(char *, size_t, char *, size_t, char *, size_t, uint32_t *);
typedef int (*game_fn)(uint32_t *, char *, size_t);
typedef int (*list_fn)(void *, int);
typedef void (*void_fn)(void);

#define LOAD(type, name)                                                                                               \
    type name = (type)(void (*)(void))GetProcAddress(dll, #name);                                                      \
    if (!name) {                                                                                                       \
        printf("missing export %s\n", #name);                                                                         \
        return 1;                                                                                                      \
    }

int main(int argc, char **argv) {
    if (argc < 2) return 2;
    HMODULE dll = LoadLibraryA(argv[1]);
    if (!dll) {
        printf("can't load %s (error %lu)\n", argv[1], GetLastError());
        return 1;
    }
    LOAD(init_fn, kra_init)
    LOAD(clause_fn, kra_user_agent_clause)
    LOAD(set_fn, kra_set_hardcore)
    LOAD(get_fn, kra_hardcore)
    LOAD(user_fn, kra_user)
    LOAD(game_fn, kra_game)
    LOAD(list_fn, kra_achievements)
    LOAD(void_fn, kra_idle)

    kra_init(http, event);
    char clause[64] = {0};
    size_t length = kra_user_agent_clause(clause, sizeof clause);
    printf("user agent clause: %s (%zu)\n", clause, length);
    if (strncmp(clause, "rcheevos/12.5", 13) != 0) return 1;
    if (kra_hardcore() != 0) { puts("hardcore should start off"); return 1; }
    kra_set_hardcore(1);
    if (kra_hardcore() != 1) { puts("hardcore didn't turn on"); return 1; }
    kra_set_hardcore(0);
    if (kra_hardcore() != 0) { puts("hardcore didn't turn off"); return 1; }
    char user[64], display[64], token[64];
    if (kra_user(user, sizeof user, display, sizeof display, token, sizeof token, NULL)) { puts("signed in?"); return 1; }
    uint32_t id = 0;
    char title[64];
    if (kra_game(&id, title, sizeof title)) { puts("a game is loaded?"); return 1; }
    if (kra_achievements(NULL, 0) != 0) { puts("achievements without a game?"); return 1; }
    kra_idle();
    if (requests) return 1;
    puts("kestrel_ra.dll: ok");
    return 0;
}
