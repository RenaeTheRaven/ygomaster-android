// libygomaster.so: Android replacement for YgoMasterLoader.dll.
//  - waits for libil2cpp.so, hooks il2cpp_init
//  - after il2cpp_init: starts the embedded Mono runtime on a helper thread (attached to
//    il2cpp) and runs YgoMasterAndroid.Bootstrap.Start, while the game's thread waits
//  - exports the WL_* hook API used by YgoMasterClient (MinHook semantics on ShadowHook)
#include <android/log.h>
#include <ctype.h>
#include <dirent.h>
#include <dlfcn.h>
#include <link.h>
#include <pthread.h>
#include <semaphore.h>
#include <unistd.h>
#include <signal.h>
#include <stdlib.h>
#include <string.h>
#include <sys/stat.h>
#include <map>
#include <mutex>
#include <string>
extern "C" {
#include "shadowhook.h"
}

#define LOGI(...) __android_log_print(ANDROID_LOG_INFO, "YgoMaster", __VA_ARGS__)
#define LOGE(...) __android_log_print(ANDROID_LOG_ERROR, "YgoMaster", __VA_ARGS__)
#define EXPORT extern "C" __attribute__((visibility("default")))

static const char *kBaseDir = "/storage/emulated/0/Android/data/jp.konami.masterduel/files/YgoMaster";

// ---------------------------------------------------------------- WL_* hook API
// MinHook status codes the client checks: 0 = MH_OK, 3 = MH_ERROR_ALREADY_CREATED.
static std::mutex g_hooksLock;
static std::map<void *, void *> g_hooks;  // target -> shadowhook stub

EXPORT int WL_InitHooks() { return 0; }

EXPORT int WL_CreateHook(void *target, void *detour, void **original) {
    std::lock_guard<std::mutex> lock(g_hooksLock);
    if (g_hooks.count(target)) return 3;
    void *stub = shadowhook_hook_func_addr(target, detour, original);
    if (!stub) {
        int err = shadowhook_get_errno();
        LOGE("hook %p failed: %d %s", target, err, shadowhook_to_errmsg(err));
        return err == SHADOWHOOK_ERRNO_HOOK_DUP ? 3 : -1;
    }
    g_hooks[target] = stub;
    return 0;
}

EXPORT int WL_HookFunction(void *target, void *detour, void **original) { return WL_CreateHook(target, detour, original); }

EXPORT int WL_RemoveHook(void *target) {
    std::lock_guard<std::mutex> lock(g_hooksLock);
    auto it = g_hooks.find(target);
    if (it == g_hooks.end()) return 4;  // MH_ERROR_NOT_CREATED
    shadowhook_unhook(it->second);
    g_hooks.erase(it);
    return 0;
}

// Hooks are live as soon as they are created (ShadowHook has no separate enable step).
EXPORT int WL_EnableHook(void *) { return 0; }
EXPORT int WL_DisableHook(void *) { return 0; }
EXPORT int WL_EnableAllHooks(int) { return 0; }

// ---------------------------------------------------------------- Mono embedding
typedef int (*fn_monovm_initialize)(int, const char **, const char **);
typedef void *(*fn_jit_init_version)(const char *, const char *);
typedef void (*fn_set_signal_chaining)(int);
typedef void *(*fn_domain_assembly_open)(void *, const char *);
typedef void *(*fn_ptr1)(void *);
typedef void *(*fn_class_from_name)(void *, const char *, const char *);
typedef void *(*fn_class_get_method_from_name)(void *, const char *, int);
typedef void *(*fn_runtime_invoke)(void *, void *, void **, void **);
typedef void *(*fn_string_new)(void *, const char *);
typedef char *(*fn_string_to_utf8)(void *);

static void *g_il2cppInitAddr;      // address inside libil2cpp.so (caller for namespace)
static void *g_il2cppInitStub;
static int (*g_origIl2cppInit)(const char *);
static std::string g_status = "not started";

static void describeSignal(const char *when, int sig) {
    struct sigaction sa = {};
    sigaction(sig, nullptr, &sa);
    Dl_info info = {};
    void *h = (sa.sa_flags & SA_SIGINFO) ? (void *)sa.sa_sigaction : (void *)sa.sa_handler;
    dladdr(h, &info);
    LOGI("%s: signal %d handler %p (%s)", when, sig, h, info.dli_fname ? info.dli_fname : "?");
}

static void appendDlls(std::string &tpa, const std::string &dir) {
    DIR *d = opendir(dir.c_str());
    if (!d) return;
    while (struct dirent *e = readdir(d)) {
        size_t n = strlen(e->d_name);
        if (n > 4 && strcasecmp(e->d_name + n - 4, ".dll") == 0) {
            tpa += dir + "/" + e->d_name + ":";
        }
    }
    closedir(d);
}


// ---------------------------------------------------------------- Windows API stand-ins
// YgoMasterClient/Server P/Invoke a few kernel32/user32 functions. On Android they are
// answered here (see pinvokeOverride). Strings: plain DllImport string = UTF-8, CharSet.Unicode = UTF-16.
static void *handleForName(const char *path);

static int w_SetDllDirectoryW(const char16_t *) { return 1; }
static void *w_LoadLibrary(const char *path) {
    void *h = handleForName(path);
    if (!h && path) h = dlopen(path, RTLD_NOW);
    if (!h) LOGE("LoadLibrary(%s) failed", path ? path : "null");
    return h;
}
static void *w_GetModuleHandle(const char *path) { return handleForName(path); }
static void *w_GetProcAddress(void *h, const char *name) { return (h && name) ? dlsym(h, name) : nullptr; }
static int w_FreeLibrary(void *) { return 1; }
static int w_AllocConsole() { return 1; }
static int w_FreeConsole() { return 1; }
static void *w_GetConsoleWindow() { return nullptr; }
static void *w_GetStdHandle(uint32_t) { return nullptr; }
static void w_SetStdHandle(uint32_t, void *) {}
static int w_SetConsoleCP(int) { return 1; }
static uint32_t w_GetACP() { return 65001; }
static int w_WriteConsoleW(void *, const char16_t *buf, uint32_t n, uint32_t *written, void *) {
    std::string out;
    for (uint32_t i = 0; buf && i < n; i++) {  // UTF-16 -> UTF-8 (BMP is enough for log text)
        char16_t c = buf[i];
        if (c < 0x80) out += (char)c;
        else if (c < 0x800) { out += (char)(0xC0 | (c >> 6)); out += (char)(0x80 | (c & 0x3F)); }
        else { out += (char)(0xE0 | (c >> 12)); out += (char)(0x80 | ((c >> 6) & 0x3F)); out += (char)(0x80 | (c & 0x3F)); }
    }
    if (!out.empty()) LOGI("%s", out.c_str());
    if (written) *written = n;
    return 1;
}
static int w_SetWindowTextW(void *, const char16_t *) { return 1; }
static int w_ShowWindow(void *, int) { return 1; }
static int w_IsWindowVisible(void *) { return 0; }

static const struct { const char *name; void *fn; } kWin32[] = {
    {"SetDllDirectoryW", (void *)w_SetDllDirectoryW}, {"LoadLibrary", (void *)w_LoadLibrary},
    {"LoadLibraryA", (void *)w_LoadLibrary}, {"GetModuleHandle", (void *)w_GetModuleHandle},
    {"GetModuleHandleA", (void *)w_GetModuleHandle}, {"GetProcAddress", (void *)w_GetProcAddress},
    {"FreeLibrary", (void *)w_FreeLibrary}, {"AllocConsole", (void *)w_AllocConsole},
    {"FreeConsole", (void *)w_FreeConsole}, {"GetConsoleWindow", (void *)w_GetConsoleWindow},
    {"GetStdHandle", (void *)w_GetStdHandle}, {"SetStdHandle", (void *)w_SetStdHandle},
    {"SetConsoleCP", (void *)w_SetConsoleCP}, {"GetACP", (void *)w_GetACP},
    {"WriteConsoleW", (void *)w_WriteConsoleW}, {"WriteConsole", (void *)w_WriteConsoleW},
    {"SetWindowTextW", (void *)w_SetWindowTextW}, {"ShowWindow", (void *)w_ShowWindow},
    {"IsWindowVisible", (void *)w_IsWindowVisible},
};

static void *g_hIl2cpp, *g_hDuel, *g_hSelf;

// "../masterduel_Data/Plugins/x86_64/duel.dll" -> "duel"; "libil2cpp.so" -> "il2cpp"
static std::string libKey(const char *path) {
    std::string s = path ? path : "";
    size_t slash = s.find_last_of("/\\");
    if (slash != std::string::npos) s = s.substr(slash + 1);
    for (auto &c : s) c = (char)tolower((unsigned char)c);
    for (const char *ext : {".dll", ".so"}) {
        size_t n = strlen(ext);
        if (s.size() > n && s.compare(s.size() - n, n, ext) == 0) { s.resize(s.size() - n); break; }
    }
    if (s.rfind("lib", 0) == 0) s = s.substr(3);
    return s;
}

static void *handleForName(const char *path) {
    std::string k = libKey(path);
    if (k == "gameassembly" || k == "il2cpp") return g_hIl2cpp;
    if (k == "duel") return g_hDuel;
    if (k == "ygomasterloader" || k == "ygomaster") return g_hSelf;
    return nullptr;
}

// Native P/Invoke override (monovm property PINVOKE_OVERRIDE): resolve the PC library
// names against the handles captured inside the game, without calling back into C#.
static void *pinvokeOverride(const char *library, const char *entry) {
    if (!library || !entry) return nullptr;
    std::string k = libKey(library);
    if (k == "kernel32" || k == "user32") {
        for (auto &w : kWin32) if (strcmp(w.name, entry) == 0) return w.fn;
        LOGE("no Android stand-in for %s!%s", library, entry);
        return nullptr;
    }
    void *h = handleForName(library);
    if (!h) return nullptr;
    void *f = dlsym(h, entry);
    if (!f) LOGE("pinvoke %s!%s not found", library, entry);
    return f;
}

static void *gameHandle(const char *name) {
    // Ask the linker directly, passing a caller inside libil2cpp.so so the lookup/load
    // happens in the game's own linker namespace (never a second copy).
    static void *loaderDlopen;
    if (!loaderDlopen) {
        void *linker = shadowhook_dlopen("linker64");
        if (linker) { loaderDlopen = shadowhook_dlsym(linker, "__loader_dlopen"); shadowhook_dlclose(linker); }
    }
    if (!loaderDlopen) { LOGE("__loader_dlopen not found"); return nullptr; }
    void *h = ((void *(*)(const char *, int, const void *))loaderDlopen)(name, RTLD_NOW, g_il2cppInitAddr);
    if (!h) LOGE("game dlopen %s: %s", name, dlerror());
    return h;
}

static sem_t g_initDone;

// Called once the helper thread is finished with setup, on every path.
static void signalInitDone() { sem_post(&g_initDone); }

static void *monoThreadMain();

static void *monoThread(void *) {
    bool ranMono = monoThreadMain() != nullptr;
    signalInitDone();
    if (ranMono) {
        // This thread is attached to Mono. Detaching (or exiting) aborts under coop suspend
        // ("Cannot transition ... from STATE_BLOCKING"), so park it forever in a native wait;
        // it is already in Mono's GC-safe state, so the GC never waits for it.
        for (;;) pause();
    }
    return nullptr;
}

// Returns non-null if Mono was started on this thread.
static void *monoThreadMain() {
    // il2cpp API calls from this thread need it attached to the il2cpp runtime.
    void *il2cpp = g_hIl2cpp = gameHandle("libil2cpp.so");
    auto domainGet = (void *(*)())dlsym(il2cpp, "il2cpp_domain_get");
    auto threadAttach = (void *(*)(void *))dlsym(il2cpp, "il2cpp_thread_attach");
    auto threadDetach = (void (*)(void *))dlsym(il2cpp, "il2cpp_thread_detach");
    void *il2cppThread = threadAttach(domainGet());

    void *mono = dlopen("libmonosgen-2.0.so", RTLD_NOW | RTLD_NOLOAD);
    void *self = g_hSelf = dlopen("libygomaster.so", RTLD_NOW | RTLD_NOLOAD);
    void *duel = g_hDuel = gameHandle("libduel.so");
    std::string base = kBaseDir;
    std::string corelib = base + "/mono/System.Private.CoreLib.dll";
    struct stat st;
    if (stat((base + "/Disabled.txt").c_str(), &st) == 0) {
        g_status = "disabled (YgoMaster/Disabled.txt exists)";
        LOGI("%s, game runs unmodded", g_status.c_str());
        threadDetach(il2cppThread);
        return nullptr;
    }
    if (!mono || stat(corelib.c_str(), &st) != 0) {
        g_status = "missing runtime: " + corelib;
        LOGE("%s (game continues unmodded)", g_status.c_str());
        threadDetach(il2cppThread);
        return nullptr;
    }

    // Cooperative suspend: Mono must not install thread-suspend signal handlers,
    // il2cpp's Boehm GC already uses them.
    setenv("MONO_THREADS_SUSPEND", "coop", 1);
    // Mono installs handlers for the same suspend/restart signals as il2cpp's Boehm GC.
    // With coop suspend Mono never sends them, so give them back to il2cpp afterwards.
    const int gcSignals[] = {SIGPWR, SIGXCPU};
    struct sigaction saved[2];
    for (int i = 0; i < 2; i++) sigaction(gcSignals[i], nullptr, &saved[i]);
    ((fn_set_signal_chaining)dlsym(mono, "mono_set_signal_chaining"))(1);

    std::string tpa;
    appendDlls(tpa, base + "/mono");
    appendDlls(tpa, base);
    char overridePtr[32];
    snprintf(overridePtr, sizeof overridePtr, "%p", (void *)pinvokeOverride);
    const char *keys[] = {"TRUSTED_PLATFORM_ASSEMBLIES", "APP_PATHS", "NATIVE_DLL_SEARCH_DIRECTORIES", "PINVOKE_OVERRIDE"};
    const char *vals[] = {tpa.c_str(), base.c_str(), "", overridePtr};
    ((fn_monovm_initialize)dlsym(mono, "monovm_initialize"))(4, keys, vals);
    void *domain = ((fn_jit_init_version)dlsym(mono, "mono_jit_init_version"))("YgoMaster", "v4.0.30319");
    for (int i = 0; i < 2; i++) sigaction(gcSignals[i], &saved[i], nullptr);
    describeSignal("after mono (restored)", SIGPWR);
    describeSignal("after mono (restored)", SIGXCPU);

    std::string boot = base + "/YgoMasterAndroid.dll";
    void *assembly = ((fn_domain_assembly_open)dlsym(mono, "mono_domain_assembly_open"))(domain, boot.c_str());
    void *image = assembly ? ((fn_ptr1)dlsym(mono, "mono_assembly_get_image"))(assembly) : nullptr;
    void *cls = image ? ((fn_class_from_name)dlsym(mono, "mono_class_from_name"))(image, "YgoMasterAndroid", "Bootstrap") : nullptr;
    void *method = cls ? ((fn_class_get_method_from_name)dlsym(mono, "mono_class_get_method_from_name"))(cls, "Start", 1) : nullptr;
    if (!method) {
        g_status = "bootstrap not found: " + boot;
        LOGE("%s", g_status.c_str());
        threadDetach(il2cppThread);
        return (void *)1;  // Mono is initialised on this thread: must not exit
    }
    char arg[1024];
    snprintf(arg, sizeof arg, "il2cpp=%p;duel=%p;loader=%p;dir=%s", il2cpp, duel, self, base.c_str());
    void *params[] = {((fn_string_new)dlsym(mono, "mono_string_new"))(domain, arg)};
    void *exc = nullptr;
    ((fn_runtime_invoke)dlsym(mono, "mono_runtime_invoke"))(method, nullptr, params, &exc);
    if (exc) {
        void *str = ((fn_ptr1)dlsym(mono, "mono_object_to_string"))(exc);
        char *text = str ? ((fn_string_to_utf8)dlsym(mono, "mono_string_to_utf8"))(str) : nullptr;
        g_status = std::string("bootstrap exception: ") + (text ? text : "?");
        LOGE("%s", g_status.c_str());
    } else {
        g_status = "started";
        LOGI("bootstrap returned");
    }
    threadDetach(il2cppThread);
    return (void *)1;
}

static int hookIl2cppInit(const char *domainName) {
    int r = g_origIl2cppInit(domainName);
    LOGI("il2cpp_init(%s) = %d, starting YgoMaster", domainName ? domainName : "", r);
    sem_init(&g_initDone, 0, 0);
    pthread_t t;
    pthread_attr_t attr;
    pthread_attr_init(&attr);
    pthread_attr_setstacksize(&attr, 8 * 1024 * 1024);
    pthread_attr_setdetachstate(&attr, PTHREAD_CREATE_DETACHED);
    if (pthread_create(&t, &attr, monoThread, nullptr) == 0) {
        pthread_setname_np(t, "YgoMasterInit");
        while (sem_wait(&g_initDone) != 0) {}  // synchronous, like the PC loader
    }
    pthread_attr_destroy(&attr);
    LOGI("YgoMaster init finished: %s", g_status.c_str());
    return r;
}

static void onLibraryLoaded(struct dl_phdr_info *info, size_t, void *) {
    if (g_il2cppInitStub || !info->dlpi_name) return;
    size_t n = strlen(info->dlpi_name);
    if (n < 13 || strcmp(info->dlpi_name + n - 13, "/libil2cpp.so") != 0) return;
    void *h = shadowhook_dlopen("libil2cpp.so");
    g_il2cppInitAddr = h ? shadowhook_dlsym_dynsym(h, "il2cpp_init") : nullptr;
    if (h) shadowhook_dlclose(h);
    if (!g_il2cppInitAddr) { LOGE("il2cpp_init not found"); return; }
    g_il2cppInitStub = shadowhook_hook_func_addr(g_il2cppInitAddr, (void *)hookIl2cppInit, (void **)&g_origIl2cppInit);
    LOGI("libil2cpp.so loaded, il2cpp_init hook %s", g_il2cppInitStub ? "installed" : shadowhook_to_errmsg(shadowhook_get_errno()));
}

EXPORT void ygom_post_specialize() {
    int r = shadowhook_init(SHADOWHOOK_MODE_UNIQUE, true);
    if (r != 0) { LOGE("shadowhook_init: %s", shadowhook_to_errmsg(r)); return; }
    shadowhook_register_dl_init_callback(nullptr, onLibraryLoaded, nullptr);
    Dl_info self = {};
    dladdr((void *)onLibraryLoaded, &self);
    LOGI("waiting for libil2cpp.so (libygomaster base %p, onLibraryLoaded %p)", self.dli_fbase, (void *)onLibraryLoaded);
}

EXPORT const char *ygom_status() { return g_status.c_str(); }
