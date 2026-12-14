#include "kestrel_ra.h"

#include "libretro.h"
#include "rc_client.h"
#include "rc_consoles.h"
#include "rc_hash.h"
#include "rc_libretro.h"

#include <stdlib.h>
#include <string.h>

// Copied from the iPhone app (kestrellab/switch-interp-lab, Tools/kestrel-ra, 44a124e). For Windows: a native lock in
// place of pthreads, exported kra_* functions, hardcore on request, logging, and every rc_client event passed on.

// The memory lock: pthreads on Apple platforms, a slim reader/writer lock on Windows (no winpthread DLL to ship).
#ifdef _WIN32
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <windows.h>
typedef SRWLOCK kra_lock_t;
#define KRA_LOCK_INIT SRWLOCK_INIT
#define kra_lock(l) AcquireSRWLockExclusive(l)
#define kra_unlock(l) ReleaseSRWLockExclusive(l)
#else
#include <pthread.h>
typedef pthread_mutex_t kra_lock_t;
#define KRA_LOCK_INIT PTHREAD_MUTEX_INITIALIZER
#define kra_lock(l) pthread_mutex_lock(l)
#define kra_unlock(l) pthread_mutex_unlock(l)
#endif

static rc_client_t *client;
static kra_http_fn http_send;
static kra_event_fn event_sink;
static kra_log_fn log_sink;

static kra_lock_t memory_lock = KRA_LOCK_INIT;
static rc_libretro_memory_regions_t regions;
static int regions_ready;
static struct retro_memory_descriptor *map_copy;
static unsigned map_count;
static kra_core_memory_data_fn core_data;
static kra_core_memory_size_fn core_size;
static uint32_t loaded_console;
static unsigned frames_without_memory;
static char *loaded_path;

typedef struct {
    rc_client_server_callback_t callback;
    void *callback_data;
} pending_request;

typedef struct {
    kra_result_fn done;
    void *context;
} pending_result;

static void copy_text(char *to, size_t size, const char *from) {
    if (!size) return;
    if (!from) from = "";
    strncpy(to, from, size - 1);
    to[size - 1] = 0;
}

static uint32_t read_memory(uint32_t address, uint8_t *buffer, uint32_t count, rc_client_t *c) {
    (void)c;
    // Under the lock: a game ending (kra_unload_game) or its regions being found must not free them mid-read.
    kra_lock(&memory_lock);
    uint32_t read = regions_ready ? rc_libretro_memory_read(&regions, address, buffer, count) : 0;
    kra_unlock(&memory_lock);
    return read;
}

static void server_call(const rc_api_request_t *request, rc_client_server_callback_t callback, void *callback_data,
                        rc_client_t *c) {
    (void)c;
    pending_request *pending = malloc(sizeof *pending);
    pending->callback = callback;
    pending->callback_data = callback_data;
    http_send(request->url, request->post_data, request->content_type, pending);
}

void kra_http_done(void *request, const char *body, size_t length, int status) {
    pending_request *pending = request;
    rc_api_server_response_t response = { body ? body : "", body ? length : 0, status };
    pending->callback(&response, pending->callback_data);
    free(pending);
}

static void image_url(const rc_client_achievement_t *a, int state, char *out, size_t size) {
    if (rc_client_achievement_get_image_url(a, state, out, size) != RC_OK) out[0] = 0;
}

static void on_event(const rc_client_event_t *event, rc_client_t *c) {
    (void)c;
    if (!event_sink) return;
    const rc_client_achievement_t *a = event->achievement;
    switch (event->type) {
    case RC_CLIENT_EVENT_ACHIEVEMENT_TRIGGERED: {
        char badge[256];
        image_url(a, RC_CLIENT_ACHIEVEMENT_STATE_UNLOCKED, badge, sizeof badge);
        event_sink(event->type, a->id, a->title, a->description, badge, a->points);
        break;
    }
    case RC_CLIENT_EVENT_ACHIEVEMENT_PROGRESS_INDICATOR_SHOW:
    case RC_CLIENT_EVENT_ACHIEVEMENT_PROGRESS_INDICATOR_UPDATE:
    case RC_CLIENT_EVENT_ACHIEVEMENT_CHALLENGE_INDICATOR_SHOW: {
        char badge[256];
        image_url(a, RC_CLIENT_ACHIEVEMENT_STATE_UNLOCKED, badge, sizeof badge);
        event_sink(event->type, a->id, a->title, a->measured_progress, badge, a->points);
        break;
    }
    case RC_CLIENT_EVENT_ACHIEVEMENT_PROGRESS_INDICATOR_HIDE:
        event_sink(event->type, 0, "", "", "", 0);
        break;
    case RC_CLIENT_EVENT_ACHIEVEMENT_CHALLENGE_INDICATOR_HIDE:
        event_sink(event->type, a ? a->id : 0, "", "", "", 0);
        break;
    case RC_CLIENT_EVENT_GAME_COMPLETED: {
        const rc_client_game_t *game = rc_client_get_game_info(client);
        event_sink(event->type, 0, game ? game->title : "", "", game && game->badge_url ? game->badge_url : "", 0);
        break;
    }
    case RC_CLIENT_EVENT_SERVER_ERROR:
        event_sink(event->type, 0, event->server_error && event->server_error->api ? event->server_error->api : "",
                   event->server_error && event->server_error->error_message ? event->server_error->error_message : "",
                   "", 0);
        break;
    case RC_CLIENT_EVENT_DISCONNECTED:
    case RC_CLIENT_EVENT_RECONNECTED:
    case RC_CLIENT_EVENT_RESET:
        event_sink(event->type, 0, "", "", "", 0);
        break;
    case RC_CLIENT_EVENT_LEADERBOARD_STARTED:
    case RC_CLIENT_EVENT_LEADERBOARD_FAILED:
    case RC_CLIENT_EVENT_LEADERBOARD_SUBMITTED: {
        const rc_client_leaderboard_t *l = event->leaderboard;
        if (!l) break;
        const char *detail = event->type == RC_CLIENT_EVENT_LEADERBOARD_SUBMITTED ? l->tracker_value : l->description;
        event_sink(event->type, l->id, l->title ? l->title : "", detail ? detail : "", "", 0);
        break;
    }
    case RC_CLIENT_EVENT_LEADERBOARD_TRACKER_SHOW:
    case RC_CLIENT_EVENT_LEADERBOARD_TRACKER_UPDATE:
    case RC_CLIENT_EVENT_LEADERBOARD_TRACKER_HIDE: {
        const rc_client_leaderboard_tracker_t *t = event->leaderboard_tracker;
        if (!t) break;
        event_sink(event->type, t->id, "", event->type == RC_CLIENT_EVENT_LEADERBOARD_TRACKER_HIDE ? "" : t->display, "", 0);
        break;
    }
    case RC_CLIENT_EVENT_LEADERBOARD_SCOREBOARD: {
        const rc_client_leaderboard_scoreboard_t *b = event->leaderboard_scoreboard;
        if (!b) break;
        event_sink(event->type, b->leaderboard_id, b->submitted_score, b->best_score, "", b->new_rank);
        break;
    }
    case RC_CLIENT_EVENT_SUBSET_COMPLETED: {
        const rc_client_subset_t *subset = event->subset;
        if (!subset) break;
        event_sink(event->type, subset->id, subset->title ? subset->title : "", "", subset->badge_url ? subset->badge_url : "", 0);
        break;
    }
    default:
        break;
    }
}

void kra_use_disc_reader(void); // kestrel_ra_discs.c

static kra_log_fn hash_log;
static void RC_CCONV on_hash_message(const char *message) { if (hash_log && message) hash_log(message); }

int kra_hash_file(uint32_t console_id, const char *path, char *hash33, kra_log_fn log) {
    kra_use_disc_reader();
    hash_log = log;
    rc_hash_init_verbose_message_callback(log ? on_hash_message : NULL);
    rc_hash_init_error_message_callback(log ? on_hash_message : NULL);
    int ok = rc_hash_generate_from_file(hash33, console_id, path);
    rc_hash_init_verbose_message_callback(NULL);
    rc_hash_init_error_message_callback(NULL);
    hash_log = NULL;
    return ok;
}

void kra_init(kra_http_fn http, kra_event_fn event) {
    if (client) return;
    // CHD, PBP and CSO discs hash as the plain image inside them (Texel 1.0.6).
    kra_use_disc_reader();
    http_send = http;
    event_sink = event;
    client = rc_client_create(read_memory, server_call);
    rc_client_set_event_handler(client, on_event);
    // The achievements' addresses are checked in kra_do_frame, on the emulator's thread once the game's memory is
    // there, not on the network thread as soon as the game's data comes (where memory a core gives late reads as 0
    // and rcheevos would turn those achievements off for good).
    rc_client_set_allow_background_memory_reads(client, 0);
    // Softcore unless the player turns hardcore on (kra_set_hardcore): saves, rewind and cheats stay on.
    rc_client_set_hardcore_enabled(client, 0);
    rc_client_set_unofficial_enabled(client, 0);
}

static void on_log(const char *message, const rc_client_t *c) {
    (void)c;
    kra_log_fn sink = log_sink;
    if (sink && message) sink(message);
}

void kra_set_log(kra_log_fn log) {
    log_sink = log;
    if (client) rc_client_enable_logging(client, log ? RC_CLIENT_LOG_LEVEL_WARN : RC_CLIENT_LOG_LEVEL_NONE, log ? on_log : NULL);
}

void kra_set_hardcore(int enabled) {
    if (client) rc_client_set_hardcore_enabled(client, enabled ? 1 : 0);
}

int kra_hardcore(void) {
    return client ? rc_client_get_hardcore_enabled(client) : 0;
}

size_t kra_user_agent_clause(char *buffer, size_t size) {
    return client ? rc_client_get_user_agent_clause(client, buffer, size) : 0;
}

static void on_result(int result, const char *message, rc_client_t *c, void *userdata) {
    (void)c;
    pending_result *pending = userdata;
    if (pending->done) pending->done(result, message, pending->context);
    free(pending);
}

static pending_result *result_for(kra_result_fn done, void *context) {
    pending_result *pending = malloc(sizeof *pending);
    pending->done = done;
    pending->context = context;
    return pending;
}

void kra_login_password(const char *user, const char *password, kra_result_fn done, void *context) {
    if (!client) {
        if (done) done(RC_INVALID_STATE, "kra_init wasn't called", context);
        return;
    }
    rc_client_begin_login_with_password(client, user, password, on_result, result_for(done, context));
}

void kra_login_token(const char *user, const char *token, kra_result_fn done, void *context) {
    if (!client) {
        if (done) done(RC_INVALID_STATE, "kra_init wasn't called", context);
        return;
    }
    rc_client_begin_login_with_token(client, user, token, on_result, result_for(done, context));
}

void kra_logout(void) {
    if (client) rc_client_logout(client);
}

int kra_user(char *user, size_t user_size, char *display, size_t display_size, char *token, size_t token_size,
             uint32_t *softcore_score) {
    const rc_client_user_t *info = client ? rc_client_get_user_info(client) : NULL;
    if (!info) return 0;
    copy_text(user, user_size, info->username);
    copy_text(display, display_size, info->display_name);
    copy_text(token, token_size, info->token);
    if (softcore_score) *softcore_score = info->score_softcore;
    return 1;
}

int kra_user_hardcore_score(uint32_t *hardcore_score) {
    const rc_client_user_t *info = client ? rc_client_get_user_info(client) : NULL;
    if (!info) return 0;
    if (hardcore_score) *hardcore_score = info->score;
    return 1;
}

void kra_set_memory_map(const struct retro_memory_map *map) {
    kra_lock(&memory_lock);
    free(map_copy);
    map_copy = NULL;
    map_count = 0;
    if (map && map->descriptors && map->num_descriptors) {
        map_copy = malloc(sizeof *map_copy * map->num_descriptors);
        memcpy(map_copy, map->descriptors, sizeof *map_copy * map->num_descriptors);
        // The address space names belong to the core and aren't needed to find memory.
        for (unsigned i = 0; i < map->num_descriptors; i++) map_copy[i].addrspace = NULL;
        map_count = map->num_descriptors;
    }
    kra_unlock(&memory_lock);
}

static void core_memory_info(uint32_t id, rc_libretro_core_memory_info_t *info) {
    info->data = core_data ? core_data(id) : NULL;
    info->size = core_size ? core_size(id) : 0;
}

/// Finds the game's memory from the core's map, or from retro_get_memory_data when the core gives no map.
static void init_regions(void) {
    kra_lock(&memory_lock);
    if (regions_ready) rc_libretro_memory_destroy(&regions);
    struct retro_memory_map map = { map_copy, map_count };
    regions_ready = rc_libretro_memory_init(&regions, map_count ? &map : NULL, core_memory_info, loaded_console);
    if (regions_ready && regions.total_size == 0) {
        rc_libretro_memory_destroy(&regions);
        regions_ready = 0;
    }
    kra_unlock(&memory_lock);
}

void kra_load_game(uint32_t console_id, const char *path, kra_core_memory_data_fn data, kra_core_memory_size_fn size,
                   kra_result_fn done, void *context) {
    if (!client) return;
    rc_client_unload_game(client);
    core_data = data;
    core_size = size;
    loaded_console = console_id;
    frames_without_memory = 0;
    init_regions();
    // rcheevos may open the file again while it tries other ways of identifying the game; keep a copy of the path.
    free(loaded_path);
    loaded_path = strdup(path);
    rc_client_begin_identify_and_load_game(client, console_id, loaded_path, NULL, 0, on_result, result_for(done, context));
}

void kra_unload_game(void) {
    if (!client) return;
    rc_client_unload_game(client);
    kra_lock(&memory_lock);
    if (regions_ready) rc_libretro_memory_destroy(&regions);
    regions_ready = 0;
    core_data = NULL;
    core_size = NULL;
    kra_unlock(&memory_lock);
    kra_set_memory_map(NULL);
}

void kra_do_frame(void) {
    if (!client) return;
    // Some cores only expose their memory once the game is running: look again every second or so.
    if (!regions_ready && core_data && ++frames_without_memory % 60 == 0) init_regions();
    if (regions_ready) rc_client_do_frame(client);
    else rc_client_idle(client);
}

void kra_idle(void) {
    if (client) rc_client_idle(client);
}

void kra_reset(void) {
    if (client) rc_client_reset(client);
}

int kra_achievements(kra_achievement *out, int capacity) {
    if (!client || !rc_client_get_game_info(client)) return 0;
    rc_client_achievement_list_t *list = rc_client_create_achievement_list(client, RC_CLIENT_ACHIEVEMENT_CATEGORY_CORE,
                                                                           RC_CLIENT_ACHIEVEMENT_LIST_GROUPING_LOCK_STATE);
    if (!list) return 0;
    int count = 0;
    for (uint32_t b = 0; b < list->num_buckets; b++) {
        const rc_client_achievement_bucket_t *bucket = &list->buckets[b];
        for (uint32_t i = 0; i < bucket->num_achievements; i++, count++) {
            if (count >= capacity) continue;
            const rc_client_achievement_t *a = bucket->achievements[i];
            kra_achievement *item = &out[count];
            item->id = a->id;
            item->points = a->points;
            item->unlocked = a->unlocked != RC_CLIENT_ACHIEVEMENT_UNLOCKED_NONE;
            item->unlock_time = (int64_t)a->unlock_time;
            copy_text(item->title, sizeof item->title, a->title);
            copy_text(item->description, sizeof item->description, a->description);
            copy_text(item->progress, sizeof item->progress, a->measured_progress);
            item->progress_percent = a->measured_percent;
            image_url(a, RC_CLIENT_ACHIEVEMENT_STATE_UNLOCKED, item->badge_url, sizeof item->badge_url);
            image_url(a, RC_CLIENT_ACHIEVEMENT_STATE_ACTIVE, item->locked_badge_url, sizeof item->locked_badge_url);
        }
    }
    rc_client_destroy_achievement_list(list);
    return count;
}

int kra_leaderboards(kra_leaderboard *out, int capacity) {
    if (!client || !rc_client_get_game_info(client)) return 0;
    rc_client_leaderboard_list_t *list = rc_client_create_leaderboard_list(client, RC_CLIENT_LEADERBOARD_LIST_GROUPING_NONE);
    if (!list) return 0;
    int count = 0;
    for (uint32_t b = 0; b < list->num_buckets; b++) {
        const rc_client_leaderboard_bucket_t *bucket = &list->buckets[b];
        for (uint32_t i = 0; i < bucket->num_leaderboards; i++, count++) {
            if (count >= capacity) continue;
            const rc_client_leaderboard_t *l = bucket->leaderboards[i];
            kra_leaderboard *item = &out[count];
            item->id = l->id;
            item->lower_is_better = l->lower_is_better;
            copy_text(item->title, sizeof item->title, l->title);
            copy_text(item->description, sizeof item->description, l->description);
        }
    }
    rc_client_destroy_leaderboard_list(list);
    return count;
}

typedef struct {
    kra_entries_fn done;
    void *context;
} pending_entries;

static void on_entries(int result, const char *message, rc_client_leaderboard_entry_list_t *list, rc_client_t *c,
                       void *userdata) {
    (void)c;
    pending_entries *pending = userdata;
    int count = (result == RC_OK && list) ? (int)list->num_entries : 0;
    kra_leaderboard_entry *entries = count ? calloc((size_t)count, sizeof *entries) : NULL;
    for (int i = 0; i < count && entries; i++) {
        const rc_client_leaderboard_entry_t *e = &list->entries[i];
        entries[i].rank = e->rank;
        entries[i].submitted = (int64_t)e->submitted;
        entries[i].is_user = list->user_index == i;
        copy_text(entries[i].user, sizeof entries[i].user, e->user);
        copy_text(entries[i].score, sizeof entries[i].score, e->display);
    }
    pending->done(result, message, entries, entries ? count : 0,
                  (result == RC_OK && list) ? (int)list->total_entries : 0, pending->context);
    free(entries);
    if (list) rc_client_destroy_leaderboard_entry_list(list);
    free(pending);
}

void kra_fetch_leaderboard(uint32_t leaderboard_id, int around_user, uint32_t count, kra_entries_fn done, void *context) {
    if (!client) {
        done(-1, "Not signed in", NULL, 0, 0, context);
        return;
    }
    pending_entries *pending = malloc(sizeof *pending);
    pending->done = done;
    pending->context = context;
    if (around_user)
        rc_client_begin_fetch_leaderboard_entries_around_user(client, leaderboard_id, count, on_entries, pending);
    else
        rc_client_begin_fetch_leaderboard_entries(client, leaderboard_id, 1, count, on_entries, pending);
}

int kra_game(uint32_t *id, char *title, size_t title_size) {
    const rc_client_game_t *game = client ? rc_client_get_game_info(client) : NULL;
    if (!game || !game->id) return 0;
    if (id) *id = game->id;
    copy_text(title, title_size, game->title);
    return 1;
}
