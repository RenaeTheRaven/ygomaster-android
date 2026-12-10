// Duel Companion inside the game: loads companion.dex (dev.renae.duelcompanion.Companion) into Master Duel
// with an InMemoryDexClassLoader and passes it JSON lines from the managed client (CardFeed / DuelFeed).
// The Java side shows them on the second (bottom) screen as a Presentation owned by the game's activity.
#include <android/log.h>
#include <dlfcn.h>
#include <jni.h>
#include <pthread.h>
#include <stdio.h>
#include <string.h>
#include <atomic>
#include <mutex>
#include <vector>

#define LOGI(...) __android_log_print(ANDROID_LOG_INFO, "YgoMaster", __VA_ARGS__)
#define LOGE(...) __android_log_print(ANDROID_LOG_ERROR, "YgoMaster", __VA_ARGS__)
#define EXPORT extern "C" __attribute__((visibility("default")))

static JavaVM *g_vm;
static jclass g_companion;    // global ref
static jmethodID g_post;      // static void post(byte[] utf8)
static std::mutex g_lock;
static pthread_key_t g_detachKey;
static std::atomic<int> g_request{0};  // card id tapped in the companion

static std::atomic<int> g_active{0};   // companion currently shown on a second screen

static void JNICALL nativeRequest(JNIEnv *, jclass, jint cardId) { g_request.store(cardId); }
static void JNICALL nativeSetActive(JNIEnv *, jclass, jboolean on) { g_active.store(on ? 1 : 0); }

static void detachThread(void *) {
    if (g_vm) g_vm->DetachCurrentThread();
}

static JavaVM *findVm() {
    typedef jint (*fn_get_vms)(JavaVM **, jsize, jsize *);
    const char *libs[] = {"libnativehelper.so", "libart.so"};
    for (const char *lib : libs) {
        void *h = dlopen(lib, RTLD_NOW | RTLD_NOLOAD);
        if (!h) continue;
        auto f = (fn_get_vms)dlsym(h, "JNI_GetCreatedJavaVMs");
        JavaVM *vm = nullptr;
        jsize n = 0;
        if (f && f(&vm, 1, &n) == JNI_OK && n > 0) return vm;
    }
    return nullptr;
}

/** JNIEnv for this thread; threads attached here detach themselves when they exit. */
static JNIEnv *env() {
    JNIEnv *e = nullptr;
    if (!g_vm) return nullptr;
    if (g_vm->GetEnv((void **)&e, JNI_VERSION_1_6) == JNI_OK) return e;
    JavaVMAttachArgs args{JNI_VERSION_1_6, "ygom-companion", nullptr};
    if (g_vm->AttachCurrentThread(&e, &args) != JNI_OK) return nullptr;
    pthread_setspecific(g_detachKey, (void *)1);
    return e;
}

static bool check(JNIEnv *e, const char *what) {
    if (!e->ExceptionCheck()) return true;
    LOGE("companion: %s failed", what);
    e->ExceptionDescribe();
    e->ExceptionClear();
    return false;
}

static bool readFile(const char *path, std::vector<char> &out) {
    FILE *f = fopen(path, "rb");
    if (!f) return false;
    char buf[65536];
    size_t n;
    while ((n = fread(buf, 1, sizeof(buf), f)) > 0) out.insert(out.end(), buf, buf + n);
    fclose(f);
    return !out.empty();
}

/** Loads the dex and calls Companion.start(activity). Returns 1 on success. */
EXPORT int ygom_companion_start(const char *dexPath) {
    std::lock_guard<std::mutex> lock(g_lock);
    if (g_companion) return 1;
    static bool keyMade;
    if (!keyMade) { pthread_key_create(&g_detachKey, detachThread); keyMade = true; }
    g_vm = findVm();
    JNIEnv *e = env();
    if (!e) { LOGE("companion: no JavaVM"); return 0; }
    std::vector<char> dex;
    if (!readFile(dexPath, dex)) { LOGE("companion: can't read %s", dexPath); return 0; }
    e->PushLocalFrame(32);
    int ok = 0;
    do {
        // The app's class loader (FindClass on an attached native thread only sees the boot class path)
        jclass at = e->FindClass("android/app/ActivityThread");
        jmethodID curApp = e->GetStaticMethodID(at, "currentApplication", "()Landroid/app/Application;");
        jobject app = e->CallStaticObjectMethod(at, curApp);
        if (!check(e, "currentApplication") || !app) break;
        jclass ctxCls = e->FindClass("android/content/Context");
        jobject appLoader = e->CallObjectMethod(app, e->GetMethodID(ctxCls, "getClassLoader", "()Ljava/lang/ClassLoader;"));
        if (!check(e, "getClassLoader")) break;
        jclass clCls = e->FindClass("java/lang/ClassLoader");
        jmethodID loadClass = e->GetMethodID(clCls, "loadClass", "(Ljava/lang/String;)Ljava/lang/Class;");

        // Unity's current activity
        jclass unity = (jclass)e->CallObjectMethod(appLoader, loadClass, e->NewStringUTF("com.unity3d.player.UnityPlayer"));
        if (!check(e, "UnityPlayer")) break;
        jfieldID curAct = e->GetStaticFieldID(unity, "currentActivity", "Landroid/app/Activity;");
        if (!check(e, "currentActivity field")) break;
        jobject activity = e->GetStaticObjectField(unity, curAct);
        if (!activity) { LOGE("companion: no activity yet"); break; }

        // new InMemoryDexClassLoader(ByteBuffer.wrap(dex), appLoader)
        jbyteArray bytes = e->NewByteArray((jsize)dex.size());
        e->SetByteArrayRegion(bytes, 0, (jsize)dex.size(), (const jbyte *)dex.data());
        jclass bbCls = e->FindClass("java/nio/ByteBuffer");
        jobject bb = e->CallStaticObjectMethod(bbCls, e->GetStaticMethodID(bbCls, "wrap", "([B)Ljava/nio/ByteBuffer;"), bytes);
        jclass imCls = e->FindClass("dalvik/system/InMemoryDexClassLoader");
        jobject loader = e->NewObject(imCls, e->GetMethodID(imCls, "<init>", "(Ljava/nio/ByteBuffer;Ljava/lang/ClassLoader;)V"), bb, appLoader);
        if (!check(e, "InMemoryDexClassLoader")) break;
        jclass comp = (jclass)e->CallObjectMethod(loader, loadClass, e->NewStringUTF("dev.renae.duelcompanion.Companion"));
        if (!check(e, "load Companion")) break;
        jmethodID start = e->GetStaticMethodID(comp, "start", "(Landroid/app/Activity;)V");
        jmethodID post = e->GetStaticMethodID(comp, "post", "([B)V");
        if (!check(e, "Companion methods")) break;
        JNINativeMethod natives[] = {{"nativeRequest", "(I)V", (void *)nativeRequest},
                                     {"nativeSetActive", "(Z)V", (void *)nativeSetActive}};
        e->RegisterNatives(comp, natives, 2);
        if (!check(e, "RegisterNatives")) break;
        e->CallStaticVoidMethod(comp, start, activity);
        if (!check(e, "Companion.start")) break;
        g_companion = (jclass)e->NewGlobalRef(comp);
        g_post = post;
        ok = 1;
    } while (false);
    e->PopLocalFrame(nullptr);
    LOGI("companion %s", ok ? "started" : "not started");
    return ok;
}

/** One JSON line (UTF-8) for the companion. Any thread. */
EXPORT void ygom_companion_post(const char *utf8, int len) {
    if (!g_companion || !utf8 || len <= 0) return;
    JNIEnv *e = env();
    if (!e) return;
    jbyteArray a = e->NewByteArray(len);
    if (!a) { check(e, "post alloc"); return; }
    e->SetByteArrayRegion(a, 0, len, (const jbyte *)utf8);
    e->CallStaticVoidMethod(g_companion, g_post, a);
    check(e, "Companion.post");
    e->DeleteLocalRef(a);
}

/** 1 while the companion is on a second screen; single-screen devices stay 0 and the feeds idle. */
EXPORT int ygom_companion_active() { return g_active.load(); }

/** The card id last tapped in the companion (0 = none); clears it. */
EXPORT int ygom_companion_take_request() { return g_request.exchange(0); }
