using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;

namespace YgoMasterAndroid
{
    // Entry point called by libygomaster.so right after il2cpp_init.
    public static class Bootstrap
    {
        public static IntPtr Il2Cpp, Duel, Loader;
        public static string BaseDir;

        static readonly Dictionary<string, Func<IntPtr>> LibraryMap = new Dictionary<string, Func<IntPtr>>(StringComparer.OrdinalIgnoreCase)
        {
            { "GameAssembly", () => Il2Cpp }, { "GameAssembly.dll", () => Il2Cpp }, { "libil2cpp.so", () => Il2Cpp },
            { "duel", () => Duel }, { "duel.dll", () => Duel }, { "libduel.so", () => Duel },
            { "YgoMasterLoader", () => Loader }, { "YgoMasterLoader.dll", () => Loader }, { "libygomaster.so", () => Loader },
        };

        public static void Start(string args)
        {
            foreach (string part in args.Split(';'))
            {
                int eq = part.IndexOf('=');
                if (eq < 0) continue;
                string key = part.Substring(0, eq), value = part.Substring(eq + 1);
                switch (key)
                {
                    case "il2cpp": Il2Cpp = ParsePtr(value); break;
                    case "duel": Duel = ParsePtr(value); break;
                    case "loader": Loader = ParsePtr(value); break;
                    case "dir": BaseDir = value; break;
                }
            }
            Log.Info("Bootstrap il2cpp=0x" + Il2Cpp.ToString("x") + " duel=0x" + Duel.ToString("x") + " loader=0x" + Loader.ToString("x") + " dir=" + BaseDir);
            // Library names are resolved natively by libygomaster.so (PINVOKE_OVERRIDE).
            SmokeTest();
        }

        // Map the PC library names onto the handles the loader captured inside the game.
        public static void RegisterResolver(Assembly assembly)
        {
            NativeLibrary.SetDllImportResolver(assembly, (name, asm, path) =>
            {
                Func<IntPtr> handle;
                return LibraryMap.TryGetValue(name, out handle) ? handle() : IntPtr.Zero;
            });
        }

        static IntPtr ParsePtr(string s)
        {
            if (s.StartsWith("0x")) s = s.Substring(2);
            return (IntPtr)long.Parse(s, NumberStyles.HexNumber);
        }

        [DllImport("GameAssembly")] static extern IntPtr il2cpp_domain_get();
        [DllImport("GameAssembly")] static extern IntPtr il2cpp_domain_get_assemblies(IntPtr domain, ref UIntPtr size);
        [DllImport("GameAssembly")] static extern IntPtr il2cpp_assembly_get_image(IntPtr assembly);
        [DllImport("GameAssembly")] static extern IntPtr il2cpp_image_get_name(IntPtr image);

        [DllImport("duel.dll")] static extern int DLL_CardGetAtk(int cardId);

        static void SmokeTest()
        {
            Log.Info("smoke: domain");
            IntPtr domain = il2cpp_domain_get();
            Log.Info("smoke: domain=0x" + domain.ToString("x"));
            UIntPtr count = UIntPtr.Zero;
            IntPtr assemblies = il2cpp_domain_get_assemblies(domain, ref count);
            Log.Info("il2cpp assemblies: " + count);
            for (int i = 0; i < (int)count; i++)
            {
                string name = Marshal.PtrToStringAnsi(il2cpp_image_get_name(il2cpp_assembly_get_image(Marshal.ReadIntPtr(assemblies, i * IntPtr.Size))));
                if (name.StartsWith("Assembly-CSharp") || name.StartsWith("Ygom")) Log.Info("  " + name);
            }
            // libduel.so resolves (verified); its card data is only loaded later by the game,
            // so don't call into it this early.
        }
    }

    public static class Log
    {
        [DllImport("liblog.so")] static extern int __android_log_write(int prio, string tag, string text);
        public static void Info(string text) { __android_log_write(4, "YgoMaster", text); }
        public static void Error(string text) { __android_log_write(6, "YgoMaster", text); }
    }
}
