// Standalone test: embed the .NET Mono runtime (android-arm64) and call Hello.Entry.Run().
#include <dlfcn.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <dirent.h>

typedef void *(*fn_jit_init_version)(const char *, const char *);
typedef int (*fn_monovm_initialize)(int, const char **, const char **);
typedef void *(*fn_domain_assembly_open)(void *, const char *);
typedef void *(*fn_assembly_get_image)(void *);
typedef void *(*fn_class_from_name)(void *, const char *, const char *);
typedef void *(*fn_class_get_method_from_name)(void *, const char *, int);
typedef void *(*fn_runtime_invoke)(void *, void *, void **, void **);
typedef void *(*fn_object_unbox)(void *);

static char tpa[65536];

int main(int argc, char **argv) {
    const char *dir = argc > 1 ? argv[1] : "/data/local/tmp/ygom";
    char path[512];
    snprintf(path, sizeof path, "%s/libmonosgen-2.0.so", dir);
    void *m = dlopen(path, RTLD_NOW | RTLD_GLOBAL);
    if (!m) { printf("dlopen: %s\n", dlerror()); return 1; }

    // Trusted platform assemblies: every .dll in <dir>/bcl plus Hello.dll
    char bcl[512]; snprintf(bcl, sizeof bcl, "%s/bcl", dir);
    DIR *d = opendir(bcl); struct dirent *e;
    while (d && (e = readdir(d))) {
        size_t n = strlen(e->d_name);
        if (n > 4 && !strcmp(e->d_name + n - 4, ".dll")) {
            strcat(tpa, bcl); strcat(tpa, "/"); strcat(tpa, e->d_name); strcat(tpa, ":");
        }
    }
    if (d) closedir(d);
    char native[600]; snprintf(native, sizeof native, "%s", dir);
    const char *keys[] = {"TRUSTED_PLATFORM_ASSEMBLIES", "NATIVE_DLL_SEARCH_DIRECTORIES", "APP_PATHS"};
    const char *vals[] = {tpa, native, dir};
    ((fn_monovm_initialize)dlsym(m, "monovm_initialize"))(3, keys, vals);

    void *domain = ((fn_jit_init_version)dlsym(m, "mono_jit_init_version"))("ygom", "v4.0.30319");
    printf("domain=%p\n", domain);
    snprintf(path, sizeof path, "%s/Hello.dll", dir);
    void *asm_ = ((fn_domain_assembly_open)dlsym(m, "mono_domain_assembly_open"))(domain, path);
    void *img = ((fn_assembly_get_image)dlsym(m, "mono_assembly_get_image"))(asm_);
    void *cls = ((fn_class_from_name)dlsym(m, "mono_class_from_name"))(img, "Hello", "Entry");
    void *meth = ((fn_class_get_method_from_name)dlsym(m, "mono_class_get_method_from_name"))(cls, "Run", 0);
    void *exc = NULL;
    void *ret = ((fn_runtime_invoke)dlsym(m, "mono_runtime_invoke"))(meth, NULL, NULL, &exc);
    printf("asm=%p cls=%p meth=%p exc=%p ret=%d\n", asm_, cls, meth, exc,
           ret ? *(int *)((fn_object_unbox)dlsym(m, "mono_object_unbox"))(ret) : -1);
    return 0;
}
