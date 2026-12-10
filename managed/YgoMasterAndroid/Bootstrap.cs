using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace YgoMasterAndroid
{
    // Entry point called by libygomaster.so right after il2cpp_init (on an il2cpp-attached
    // helper thread; the game's own thread waits until Start returns, like the PC loader).
    public static class Bootstrap
    {
        public static IntPtr Il2Cpp, Duel, Loader;
        public static string BaseDir;
        static object server;  // keep the in-process GameServer alive

        public static void Start(string args)
        {
            ParseArgs(args);
            Console.SetOut(new LogcatWriter(4));
            Console.SetError(new LogcatWriter(6));
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
            Log.Info("Bootstrap il2cpp=0x" + Il2Cpp.ToString("x") + " duel=0x" + Duel.ToString("x") + " dir=" + BaseDir);

            // Upstream resolves Data relative to the current directory (server) and to its own
            // assembly folder (client): both are the YgoMaster folder here.
            Environment.CurrentDirectory = BaseDir;

            if (!File.Exists(Path.Combine(BaseDir, "NoServer.txt")))
            {
                StartServer();
            }
            StartClient();
        }

        static void StartServer()
        {
            try
            {
                Assembly asm = Assembly.Load("YgoMaster");
                Type type = asm.GetType("YgoMaster.GameServer", true);
                server = Activator.CreateInstance(type, true);
                type.GetMethod("Start", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Invoke(server, null);
                Log.Info("in-process YgoMaster server started");
            }
            catch (Exception e)
            {
                Log.Error("server failed: " + e);
            }
        }

        static void StartClient()
        {
            Assembly asm = Assembly.Load("YgoMasterClient");
            Type program = asm.GetType("YgoMasterClient.Program", true);
            MethodInfo dllMain = program.GetMethod("DllMain", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            object result = dllMain.Invoke(null, new object[] { null });  // null = offline (not "live")
            Log.Info("YgoMasterClient.DllMain returned " + result);
        }

        static void ParseArgs(string args)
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
        }

        static IntPtr ParsePtr(string s)
        {
            if (s.StartsWith("0x")) s = s.Substring(2);
            return (IntPtr)long.Parse(s, NumberStyles.HexNumber);
        }
    }

    public static class Log
    {
        [DllImport("liblog.so")] static extern int __android_log_write(int prio, string tag, string text);
        public static void Write(int priority, string text)
        {
            const int chunk = 3000;  // logcat truncates long lines
            if (string.IsNullOrEmpty(text)) return;
            for (int i = 0; i < text.Length; i += chunk)
            {
                __android_log_write(priority, "YgoMaster", text.Length - i > chunk ? text.Substring(i, chunk) : text.Substring(i));
            }
        }
        public static void Info(string text) { Write(4, text); }
        public static void Error(string text) { Write(6, text); }
    }

    // Console.Out/Error -> logcat, one entry per line.
    sealed class LogcatWriter : TextWriter
    {
        readonly int priority;
        readonly StringBuilder line = new StringBuilder();
        public LogcatWriter(int priority) { this.priority = priority; }
        public override Encoding Encoding { get { return Encoding.UTF8; } }
        public override void Write(char value)
        {
            lock (line)
            {
                if (value == '\n') { Log.Write(priority, line.ToString().TrimEnd('\r')); line.Clear(); }
                else line.Append(value);
            }
        }
        public override void Write(string value) { if (value != null) foreach (char c in value) Write(c); }
        public override void WriteLine(string value) { Write(value); Write('\n'); }
    }
}
