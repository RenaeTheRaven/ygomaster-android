// Zygisk entry: for jp.konami.masterduel only, preload the loader core and its native
// dependencies from the module folder while still privileged (pre-specialize), then
// hand over to libygomaster.so after specialization.
#include <android/dlext.h>
#include <android/log.h>
#include <dlfcn.h>
#include <fcntl.h>
#include <stdio.h>
#include <string.h>
#include <unistd.h>
#include "zygisk.hpp"

#define LOGI(...) __android_log_print(ANDROID_LOG_INFO, "YgoMaster", __VA_ARGS__)
#define LOGE(...) __android_log_print(ANDROID_LOG_ERROR, "YgoMaster", __VA_ARGS__)

static const char *kPackage = "jp.konami.masterduel";

// Load order matters: dependencies first. Optional libraries may be missing.
static const struct { const char *name; bool required; } kLibs[] = {
    {"libshadowhook.so", true},
    {"libmonosgen-2.0.so", true},
    {"libmono-component-marshal-ilgen.so", true},
    {"libSystem.Native.so", true},
    {"libSystem.Globalization.Native.so", false},
    {"libSystem.IO.Compression.Native.so", false},
    {"libygomaster.so", true},
};

class YgoMasterModule : public zygisk::ModuleBase {
public:
    void onLoad(zygisk::Api *api, JNIEnv *env) override { api_ = api; env_ = env; }

    void preAppSpecialize(zygisk::AppSpecializeArgs *args) override {
        bool target = false;
        if (args->nice_name) {
            const char *name = env_->GetStringUTFChars(args->nice_name, nullptr);
            target = name && strcmp(name, kPackage) == 0;
            env_->ReleaseStringUTFChars(args->nice_name, name);
        }
        if (!target) {
            api_->setOption(zygisk::Option::DLCLOSE_MODULE_LIBRARY);
            return;
        }
        int dir = api_->getModuleDir();
        if (dir < 0) { LOGE("getModuleDir failed"); return; }
        // Off switch with zero footprint (nothing loaded, nothing hooked): the file
        // /data/adb/modules/ygomaster/off. Checked at every launch, no reboot needed.
        if (faccessat(dir, "off", F_OK, 0) == 0) {
            LOGI("YgoMaster is off (module file 'off' exists): %s runs unmodified", kPackage);
            close(dir);
            api_->setOption(zygisk::Option::DLCLOSE_MODULE_LIBRARY);
            return;
        }
        for (auto &lib : kLibs) {
            void *h = loadFromModule(dir, lib.name);
            if (!h && lib.required) { LOGE("required %s failed, YgoMaster disabled", lib.name); core_ = nullptr; close(dir); return; }
            if (h && strcmp(lib.name, "libygomaster.so") == 0) core_ = h;
        }
        close(dir);
        LOGI("preloaded native libraries for %s", kPackage);
    }

    void postAppSpecialize(const zygisk::AppSpecializeArgs *) override {
        if (!core_) return;
        auto start = (void (*)())dlsym(core_, "ygom_post_specialize");
        if (start) start(); else LOGE("ygom_post_specialize missing");
    }

private:
    void *loadFromModule(int dir, const char *name) {
        char rel[256];
        snprintf(rel, sizeof rel, "lib/%s", name);
        int fd = openat(dir, rel, O_RDONLY | O_CLOEXEC);
        if (fd < 0) { LOGE("open %s failed", rel); return nullptr; }
        android_dlextinfo info = {};
        info.flags = ANDROID_DLEXT_USE_LIBRARY_FD;
        info.library_fd = fd;
        void *h = android_dlopen_ext(name, RTLD_NOW | RTLD_GLOBAL, &info);
        close(fd);
        if (!h) LOGE("dlopen %s: %s", name, dlerror());
        return h;
    }

    zygisk::Api *api_ = nullptr;
    JNIEnv *env_ = nullptr;
    void *core_ = nullptr;
};

REGISTER_ZYGISK_MODULE(YgoMasterModule)
