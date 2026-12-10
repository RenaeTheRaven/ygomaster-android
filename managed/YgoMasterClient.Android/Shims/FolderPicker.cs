// Android has no folder picker in-game: accept the folder the caller starts at
// (e.g. YgoMaster/Data/Replays or the deck folder), which users manage from a file manager.
namespace YgoMasterClient
{
    class FolderPicker
    {
        public string InputPath { get; set; }
        public string ResultPath { get; set; }
        public string Title { get; set; }
        public bool? ShowDialog(System.IntPtr owner = default(System.IntPtr), bool throwOnError = false)
        {
            ResultPath = InputPath;
            return !string.IsNullOrEmpty(ResultPath);
        }
    }

    static class UnityPlayerPdb
    {
        // PC-only: reads symbols from UnityPlayer.pdb (debug console command).
        public static void Update() { System.Console.WriteLine("UnityPlayerPdb is not available on Android"); }
    }
}
