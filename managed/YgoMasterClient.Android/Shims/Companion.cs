using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace YgoMasterClient
{
    /// <summary>
    /// The bottom-screen Duel Companion, running inside the game: libygomaster.so loads companion.dex (next to
    /// the Data folder) into Master Duel and shows it on the Thor's second screen as a Presentation of the game's
    /// own activity. Lines are JSON objects ({"type":"card"|"art"|"duel"|"log"|...}); they are queued here and
    /// handed to Java on a background thread so the game thread never waits on JSON parsing or bitmap decoding.
    /// Taps on cards in the companion come back as requests (TakeRequest), answered by CardFeed.
    /// Data/companion-off.flag turns it off.
    /// </summary>
    static class Companion
    {
        [DllImport("ygomaster")] static extern int ygom_companion_start([MarshalAs(UnmanagedType.LPUTF8Str)] string dexPath);
        [DllImport("ygomaster")] static extern void ygom_companion_post(byte[] utf8, int len);
        [DllImport("ygomaster")] static extern int ygom_companion_take_request();
        [DllImport("ygomaster")] static extern int ygom_companion_active();

        static bool initDone;
        public static bool Enabled { get; private set; }
        static volatile bool started;

        /// <summary>
        /// True while the companion is actually on a second screen. Single-screen devices never get one, so the
        /// feeds stay idle there (no card lookups, art encoding or duel polling). Updated once per frame.
        /// </summary>
        public static bool Active { get; private set; }

        static readonly object sendLock = new object();
        static readonly Queue<string> pending = new Queue<string>();
        static readonly AutoResetEvent wake = new AutoResetEvent(false);
        // latest line per "sticky" key, replayed when the companion (re)starts
        static readonly Dictionary<string, string> sticky = new Dictionary<string, string>();

        public static bool Init()
        {
            if (initDone)
            {
                return Enabled;
            }
            initDone = true;
            if (File.Exists(Path.Combine(Program.DataDir, "companion-off.flag")))
            {
                Console.WriteLine("[Companion] off (companion-off.flag)");
                return false;
            }
            string dex = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(Program.DataDir)), "companion.dex");
            if (!File.Exists(dex))
            {
                Console.WriteLine("[Companion] off (no " + dex + ")");
                return false;
            }
            Enabled = true;
            new Thread(() => SendLoop(dex)) { IsBackground = true, Name = "Companion" }.Start();
            return true;
        }

        /// <summary>Queues a line. stickyKey: remember it as the current value for that key (sent again on restart).</summary>
        public static void Post(string line, string stickyKey = null)
        {
            if (!Enabled)
            {
                return;
            }
            lock (sendLock)
            {
                if (stickyKey != null)
                {
                    sticky[stickyKey] = line;
                }
                if (started && Active)
                {
                    pending.Enqueue(line);
                    while (pending.Count > 64)
                    {
                        pending.Dequeue();
                    }
                }
            }
            wake.Set();
        }

        /// <summary>Once per frame (from CardFeed.Tick): refreshes Active; a screen that just appeared gets the current state.</summary>
        public static bool Update()
        {
            bool now = Enabled && started && ygom_companion_active() != 0;
            if (now && !Active)
            {
                Console.WriteLine("[Companion] second screen active");
                lock (sendLock)
                {
                    foreach (string line in sticky.Values)
                    {
                        pending.Enqueue(line);
                    }
                }
                wake.Set();
            }
            else if (!now && Active)
            {
                Console.WriteLine("[Companion] second screen gone, idle");
            }
            Active = now;
            return now;
        }

        public static void Forget(string stickyKey)
        {
            lock (sendLock)
            {
                sticky.Remove(stickyKey);
            }
        }

        /// <summary>A card id the player tapped in the companion, or 0.</summary>
        public static int TakeRequest()
        {
            return started ? ygom_companion_take_request() : 0;
        }

        static void SendLoop(string dex)
        {
            // the activity may not exist yet while the game boots
            for (int attempt = 0; !started; attempt++)
            {
                try
                {
                    if (ygom_companion_start(dex) != 0)
                    {
                        lock (sendLock)
                        {
                            started = true;
                            pending.Clear();
                        }
                        Console.WriteLine("[Companion] on");
                        break;
                    }
                }
                catch (Exception e)
                {
                    Console.WriteLine("[Companion] start: " + e.Message);
                }
                if (attempt == 30)
                {
                    Console.WriteLine("[Companion] still not started, retrying slowly");
                }
                Thread.Sleep(attempt < 30 ? 2000 : 10000);
            }
            while (true)
            {
                string line;
                lock (sendLock)
                {
                    line = pending.Count > 0 ? pending.Dequeue() : null;
                }
                if (line == null)
                {
                    wake.WaitOne(1000);
                    continue;
                }
                try
                {
                    byte[] b = Encoding.UTF8.GetBytes(line);
                    ygom_companion_post(b, b.Length);
                }
                catch (Exception e)
                {
                    Console.WriteLine("[Companion] post: " + e.Message);
                }
            }
        }

        /// <summary>Appends ,"name":"value" with JSON escaping.</summary>
        public static void Field(StringBuilder sb, string name, string value)
        {
            sb.Append(",\"").Append(name).Append("\":");
            Quote(sb, value);
        }

        public static void Quote(StringBuilder sb, string value)
        {
            sb.Append('"');
            foreach (char ch in value ?? "")
            {
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 0x20) sb.Append("\\u").Append(((int)ch).ToString("x4"));
                        else sb.Append(ch);
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
