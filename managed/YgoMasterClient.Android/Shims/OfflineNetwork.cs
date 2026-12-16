using System;
using IL2CPP;

namespace YgoMasterClient
{
    static class OfflineNetwork
    {
        delegate int Reachability(IntPtr method);
        static Hook<Reachability> hook;

        public static void Init()
        {
            // Unity reports no connection in airplane mode even though loopback still works.
            if (Program.IsLive || !Uri.TryCreate(ClientSettings.ServerUrl, UriKind.Absolute, out var url)
                || !url.IsLoopback) return;
            try
            {
                var app = Assembler.GetAssembly("UnityEngine.CoreModule").GetClass("Application", "UnityEngine");
                hook = new Hook<Reachability>(ForLocalServer, app.GetProperty("internetReachability").GetGetMethod());
                Console.WriteLine("[OfflineNetwork] local server enabled");
            }
            catch (Exception e) { Console.WriteLine("[OfflineNetwork] " + e.Message); }
        }

        static int ForLocalServer(IntPtr method)
        {
            int state = hook.Original(method);
            return state == 0 ? 2 : state; // NetworkReachability.ReachableViaLocalAreaNetwork
        }
    }
}
