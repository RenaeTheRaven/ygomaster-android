// Android: the game is started by Android and YgoMaster is injected by the Zygisk module,
// so the PC launcher (process creation / DLL injection) does not exist here.
namespace YgoMasterClient
{
    enum GameLauncherMode { Detours, StealEntryPoint, Inject, BepInEx }

    static class GameLauncher
    {
        public const string LoaderDll = "YgoMasterLoader.dll";
        public static bool Launch(GameLauncherMode mode, params string[] args) { return false; }
    }
}
