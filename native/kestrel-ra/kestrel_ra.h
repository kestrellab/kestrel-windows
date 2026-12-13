// RetroAchievements for Kestrel Lab, a small C layer over rcheevos' rc_client.
// The app does the networking (URLSession on iPhone, HttpClient on Windows) and shows the pop-ups; this file owns the
// rc_client and the game's memory. Softcore by default; the Windows app lets the player turn hardcore on.
#ifndef KESTREL_RA_H
#define KESTREL_RA_H

#include <stddef.h>
#include <stdint.h>

struct retro_memory_map;

// On Windows only the kra_* functions leave kestrel_ra.dll (rcheevos' own stay inside).
#if defined(_WIN32) && defined(KRA_BUILD_DLL)
#define KRA_API __declspec(dllexport)
#else
#define KRA_API
#endif

#ifdef __cplusplus
extern "C" {
#endif

/// The app sends the request, then calls kra_http_done with the same `request` once, on any thread.
typedef void (*kra_http_fn)(const char *url, const char *post_data, const char *content_type, void *request);
/// Events from rc_client, mostly during kra_do_frame/kra_idle (the emulation thread); the server ones (16-18) can come
/// on the thread that calls kra_http_done. `kind` is an RC_CLIENT_EVENT_* value. What the fields hold:
///   1 achievement triggered, 5 challenge shown, 7/9 progress shown/updated: achievement id, title, description (1) or
///     measured progress (5, 7, 9), unlocked badge URL, points.
///   6 challenge hidden: achievement id. 8 progress hidden: nothing.
///   2 leaderboard started, 3 failed, 4 submitted: leaderboard id, title, description (2, 3) or the submitted score (4).
///   10 tracker shown, 12 tracker updated: tracker id, "", the value to show. 11 tracker hidden: tracker id.
///   13 scoreboard: leaderboard id, the submitted score, the player's best score, "", the player's new rank.
///   14 reset (hardcore was turned on with a game loaded: the app must reset the core): nothing.
///   15 game completed: 0, game title, "", game badge URL. 19 subset completed: subset id, title, "", badge URL.
///   16 server error: 0, the API, the message. 17 disconnected, 18 reconnected: nothing.
typedef void (*kra_event_fn)(uint32_t kind, uint32_t achievement_id, const char *title, const char *detail,
                             const char *badge_url, uint32_t points);
/// Finished login or game load. result is 0 (RC_OK) on success; message is set on failure.
typedef void (*kra_result_fn)(int result, const char *message, void *context);
/// rc_client's own log lines (warnings and errors), on any thread.
typedef void (*kra_log_fn)(const char *message);

KRA_API void kra_init(kra_http_fn http, kra_event_fn event);
KRA_API void kra_http_done(void *request, const char *body, size_t length, int status);
/// "rcheevos/12.5.0": the part of the User-Agent header rc_client asks frontends to send.
KRA_API size_t kra_user_agent_clause(char *buffer, size_t size);

/// The RetroAchievements hash of a game file (33 bytes with the end), through the same readers loading uses; 1 on
/// success. log, if given, receives rcheevos' messages about how it read the file. For tests and the log.
KRA_API int kra_hash_file(uint32_t console_id, const char *path, char *hash33, kra_log_fn log);
/// Sends rc_client's warnings and errors to `log`; NULL stops them.
KRA_API void kra_set_log(kra_log_fn log);

/// Hardcore on (1) or off (0); off after kra_init. Turning it on with a game loaded raises event 14 (reset).
/// Call it on the emulation thread while a game is loaded.
KRA_API void kra_set_hardcore(int enabled);
KRA_API int kra_hardcore(void);

KRA_API void kra_login_password(const char *user, const char *password, kra_result_fn done, void *context);
KRA_API void kra_login_token(const char *user, const char *token, kra_result_fn done, void *context);
KRA_API void kra_logout(void);
/// Copies of the signed-in user's names, token and softcore score; false when nobody is signed in.
KRA_API int kra_user(char *user, size_t user_size, char *display, size_t display_size, char *token, size_t token_size,
                     uint32_t *softcore_score);
/// The signed-in user's hardcore score; false when nobody is signed in.
KRA_API int kra_user_hardcore_score(uint32_t *hardcore_score);

/// The core's RETRO_ENVIRONMENT_SET_MEMORY_MAPS, copied (the core may free its own copy). NULL clears it.
KRA_API void kra_set_memory_map(const struct retro_memory_map *map);
typedef void *(*kra_core_memory_data_fn)(unsigned id);
typedef size_t (*kra_core_memory_size_fn)(unsigned id);
/// Call once the core has loaded the game. console_id is an RC_CONSOLE_* value; path is the game file.
KRA_API void kra_load_game(uint32_t console_id, const char *path, kra_core_memory_data_fn data,
                           kra_core_memory_size_fn size, kra_result_fn done, void *context);
KRA_API void kra_unload_game(void);
/// After each emulated frame, and roughly once a second while paused.
KRA_API void kra_do_frame(void);
KRA_API void kra_idle(void);
/// The game was reset or a save state was loaded: every achievement starts its checks again (rc_client_reset), so a
/// jump in the game's memory can't unlock one. On the emulation thread.
KRA_API void kra_reset(void);

typedef struct kra_achievement {
    uint32_t id;
    uint32_t points;
    int unlocked;
    int64_t unlock_time;
    char title[256];
    char description[512];
    char badge_url[256];
    char locked_badge_url[256];
    /// "3/10" or "30%" for achievements that count toward a target; empty otherwise.
    char progress[24];
    float progress_percent;
} kra_achievement;

/// The loaded game's achievements (core set, without unofficial). Fills up to `capacity`; returns how many there are.
KRA_API int kra_achievements(kra_achievement *out, int capacity);
typedef struct kra_leaderboard {
    uint32_t id;
    int lower_is_better;
    char title[256];
    char description[512];
} kra_leaderboard;

/// The loaded game's leaderboards. Fills up to `capacity`; returns how many there are.
KRA_API int kra_leaderboards(kra_leaderboard *out, int capacity);

typedef struct kra_leaderboard_entry {
    uint32_t rank;
    int64_t submitted;
    int is_user;
    char user[64];
    char score[32];
} kra_leaderboard_entry;

/// Finished leaderboard fetch; `entries` is only valid during the call. total is the number of entries on the server.
typedef void (*kra_entries_fn)(int result, const char *message, const kra_leaderboard_entry *entries, int count,
                               int total, void *context);
/// Fetches the top `count` entries, or `count` entries around the signed-in user. Needs a sign-in, not a loaded game.
KRA_API void kra_fetch_leaderboard(uint32_t leaderboard_id, int around_user, uint32_t count, kra_entries_fn done,
                                   void *context);

/// The loaded game's RetroAchievements id and title; false when no game is loaded.
KRA_API int kra_game(uint32_t *id, char *title, size_t title_size);

#ifdef __cplusplus
}
#endif

#endif
