using System.Runtime.InteropServices;

namespace YgoMasterAndroid
{
    static class AndroidLog
    {
        [DllImport("liblog.so")] static extern int __android_log_write(int prio, string tag, string text);
        public static void Write(int priority, string text)
        {
            // logcat truncates long lines (~4 KB); split them.
            const int chunk = 3000;
            for (int i = 0; i < text.Length || i == 0; i += chunk)
            {
                __android_log_write(priority, "YgoMaster", text.Length - i > chunk ? text.Substring(i, chunk) : text.Substring(i));
                if (text.Length == 0) break;
            }
        }
    }
}
