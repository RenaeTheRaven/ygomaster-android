using System;
using System.Runtime.InteropServices;
namespace Hello
{
    public static class Entry
    {
        [DllImport("liblog.so")] static extern int __android_log_write(int prio, string tag, string text);
        public static int Run() { return Step(int.Parse(Environment.GetEnvironmentVariable("STEP") ?? "0")); }
        static int Step(int s)
        {
            switch (s)
            {
                case 0: return 100;
                case 1: return __android_log_write(4, "YgoMasterTest", "pinvoke ok");
                case 2: return Environment.Version.Major;
                case 3: return RuntimeInformation.OSDescription.Length;
                case 4: return System.Threading.Tasks.Task.Run(() => 42).Result;
                case 5: Console.WriteLine("console ok"); return 5;
            }
            return -1;
        }
    }
}
