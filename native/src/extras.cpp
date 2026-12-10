// Remaining exports of the PC YgoMasterLoader.dll, for Android.
#include <android/log.h>
#include <atomic>
#include <mutex>
#include <string>
#include <time.h>
extern "C" {
#include "shadowhook.h"
}
#define MINIMP3_FLOAT_OUTPUT  // the client reads float samples (same as the PC loader)
#define MINIMP3_IMPLEMENTATION
#include "minimp3_ex.h"

#define LOGI(...) __android_log_print(ANDROID_LOG_INFO, "YgoMaster", __VA_ARGS__)
#define LOGE(...) __android_log_print(ANDROID_LOG_ERROR, "YgoMaster", __VA_ARGS__)
#define EXPORT extern "C" __attribute__((visibility("default")))

// ---------------------------------------------------------------- time multiplier
// PC scales QueryPerformanceCounter; Unity on Android reads CLOCK_MONOTONIC. The hook is
// only installed the first time a multiplier other than 1 is requested.
static std::atomic<double> g_timeMultiplier{1.0};
static std::mutex g_clockLock;
static int (*g_origClockGettime)(clockid_t, struct timespec *);
static int64_t g_lastReal, g_fake;

static int64_t toNs(const struct timespec *t) { return (int64_t)t->tv_sec * 1000000000LL + t->tv_nsec; }

static int hookClockGettime(clockid_t id, struct timespec *ts) {
    int r = g_origClockGettime(id, ts);
    if (r != 0 || id != CLOCK_MONOTONIC || !ts) return r;
    std::lock_guard<std::mutex> lock(g_clockLock);
    int64_t now = toNs(ts);
    if (g_lastReal == 0) { g_lastReal = now; g_fake = now; }
    g_fake += (int64_t)((now - g_lastReal) * g_timeMultiplier.load());
    g_lastReal = now;
    ts->tv_sec = g_fake / 1000000000LL;
    ts->tv_nsec = g_fake % 1000000000LL;
    return r;
}

EXPORT void SetTimeMultiplier(double value) {
    double m = value != 0 ? value : 1;
    g_timeMultiplier = m;
    static bool hooked;
    if (!hooked && m != 1) {
        hooked = shadowhook_hook_sym_name("libc.so", "clock_gettime", (void *)hookClockGettime, (void **)&g_origClockGettime) != nullptr;
        LOGI("time multiplier hook %s", hooked ? "installed" : shadowhook_to_errmsg(shadowhook_get_errno()));
    }
}

// ---------------------------------------------------------------- vsync
// QualitySettings.set_vSyncCount is a static il2cpp method: (int value, MethodInfo*).
static void (*g_origSetVSyncCount)(int, void *);
static void hookSetVSyncCount(int, void *method) { g_origSetVSyncCount(0, method); }

EXPORT void CreateVSyncHook(void *funcPtr) {
    if (!funcPtr || g_origSetVSyncCount) return;
    if (!shadowhook_hook_func_addr(funcPtr, (void *)hookSetVSyncCount, (void **)&g_origSetVSyncCount))
        LOGE("vsync hook failed: %s", shadowhook_to_errmsg(shadowhook_get_errno()));
}

// ---------------------------------------------------------------- minimp3 (custom music)
static std::string utf16ToUtf8(const char16_t *s) {
    std::string out;
    for (; s && *s; s++) {
        uint32_t c = *s;
        if (c >= 0xD800 && c <= 0xDBFF && s[1] >= 0xDC00 && s[1] <= 0xDFFF) { c = 0x10000 + ((c - 0xD800) << 10) + (s[1] - 0xDC00); s++; }
        if (c < 0x80) out += (char)c;
        else if (c < 0x800) { out += (char)(0xC0 | (c >> 6)); out += (char)(0x80 | (c & 0x3F)); }
        else if (c < 0x10000) { out += (char)(0xE0 | (c >> 12)); out += (char)(0x80 | ((c >> 6) & 0x3F)); out += (char)(0x80 | (c & 0x3F)); }
        else { out += (char)(0xF0 | (c >> 18)); out += (char)(0x80 | ((c >> 12) & 0x3F)); out += (char)(0x80 | ((c >> 6) & 0x3F)); out += (char)(0x80 | (c & 0x3F)); }
    }
    return out;
}

EXPORT int lib_mp3dec_ex_t_sizeof() { return (int)sizeof(mp3dec_ex_t); }
EXPORT int lib_mp3dec_ex_open_w(mp3dec_ex_t *dec, const char16_t *fileName, int flags) {
    std::string path = utf16ToUtf8(fileName);
    // The client builds Windows-style paths in places.
    for (auto &c : path) if (c == '\\') c = '/';
    return mp3dec_ex_open(dec, path.c_str(), flags);
}
EXPORT int lib_mp3dec_ex_seek(mp3dec_ex_t *dec, uint64_t position) { return mp3dec_ex_seek(dec, position); }
EXPORT void lib_mp3dec_ex_get_info(mp3dec_ex_t *dec, uint64_t *samples, int *channels, int *hz) {
    *samples = dec->samples; *channels = dec->info.channels; *hz = dec->info.hz;
}
EXPORT int lib_mp3dec_ex_read(mp3dec_ex_t *dec, float *buf, int samples) { return (int)mp3dec_ex_read(dec, buf, samples); }
EXPORT void lib_mp3dec_ex_close(mp3dec_ex_t *dec) { mp3dec_ex_close(dec); }
