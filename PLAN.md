# YgoMaster (+ TCG campaign) on the native Android Master Duel — AYN Thor

Goal: run pixeltris/YgoMaster's offline server + client mods with the arm64 Android
build of Master Duel (jp.konami.masterduel), then layer vngudu/YgoMaster-TCG content on top.
No Android port exists upstream (pixeltris, issue #80: "client mods would need to be
created for Android ... different hooks and a different hooking library").

## What the PC client is
- YgoMasterLoader.dll (C++, ~330 lines): hosts .NET in the game, wraps MinHook (WL_CreateHook).
- YgoMasterClient (C#, ~27k lines): calls the il2cpp API via DllImport("GameAssembly"),
  hooks game methods through Hook<T> -> WL_CreateHook. ~240 hooks proxy the duel engine
  (DuelDll.ProxyFunctions.cs). ~40 kernel32/user32/psapi calls are Windows-only.
- Server (YgoMaster.exe, C#) is plain HTTP; client redirects ServerUrl/ServerPollUrl to it.

## Port design
1. Injection: Zygisk module (Magisk 31.1 on the Thor; Zygisk currently OFF -> enable + reboot)
   loading libygomaster.so into jp.konami.masterduel only.
2. libygomaster.so: replaces YgoMasterLoader — Dobby/ShadowHook instead of MinHook,
   exports the same WL_* functions, embeds a Mono runtime (Android libmonosgen) to run
   YgoMasterClient.dll unchanged where possible.
3. C# shim: DllImport "GameAssembly" -> "libil2cpp.so"; replace kernel32/psapi
   (module base via /proc/self/maps, no console/folder picker/window code).
4. Duel engine: check what the APK ships (libduel.so? or in libil2cpp) and re-map DuelDll.
5. Server: first run YgoMaster.exe on the PC (mono/dotnet) with ServerUrl=http://<pc-ip>;
   later bundle it on the Thor (in-process or a small companion app).
6. Content: YgoMaster-TCG targets YgoMaster 1.60 (June 2025) — rebase its Data onto
   the upstream version matching the Android game build.

## Prerequisites (user)
- Install Master Duel from Play Store on the Thor, finish the tutorial and the full
  data download (needs Konami/Google login, several GB).
- OK to enable Zygisk (reboot).

## Risks
- Android build may have root/hook detection (DenyList can't apply to a process we inject into).
- arm64 il2cpp method set may differ slightly from PC (ReflectionValidator helps find gaps).
- Mono-in-process on Android with an il2cpp Unity game is the riskiest piece; fallback is
  rewriting the hooks natively (C++) against il2cpp, reusing the C# as the spec.

## Feasibility findings (2026-12-08, Master Duel 2.9.0 / versionCode 94 on the Thor)
- APKs pulled to apk-2.9.0/ (git-ignored, never commit): base + split_config.arm64_v8a + split_UnityDataAssetPack.
- Upstream YgoMaster v1.80+ supports game client 2.9.0 (SupportedGameVersion) -> versions match. Latest v1.81.
- global-metadata.dat is UNENCRYPTED (magic af1bb1fa, v39). libil2cpp.so exports 241 il2cpp_* APIs;
  only 5 of the client's 231 il2cpp_* names are missing on Android and none are called (unused externs).
- libduel.so exists (like duel.dll on PC) with 205 DLL_* exports; all 134 duel functions the client
  references are present. DuelDll.cs LoadLibrary path -> libduel.so (already loaded in process).
- No separate anti-tamper .so seen (Firebase, swappy, unity, il2cpp, duel, main, c++_shared).
- No hardcoded x64 offsets in the client; UnityPlayerPdb only used by a debug console command.
- Windows-only: GameLauncher.cs (process creation/injection -> replaced by Zygisk, drop),
  console APIs (-> logcat), file dialogs (YDK import/export, replays -> fixed /sdcard folders),
  clipboard (YDKe -> Android clipboard via JNI), MessageBox (-> log/toast), Bitmap.FromStream in
  AssetHelper (custom images -> Unity ImageConversion.LoadImage).
- Game data on device is only 17 MB: the full in-game download (after tutorial) is still needed.

## Toolchain
- NDK 27.2 at ~/Android/Sdk/ndk. No .NET on the PC yet: needs a .NET SDK (for retargeting the
  client) + the Mono android-arm64 runtime pack (libmonosgen-2.0.so + BCL) to embed in the loader.

## Milestone 1 (2026-12-09): runtime proven inside the real game
- Zygisk enabled on the Thor (Magisk 31.1), module `ygomaster` installed (build-module.sh -> out/ygomaster-module.zip).
- Chain verified in jp.konami.masterduel 2.9.0: Zygisk preloads libs by fd (pre-specialize) ->
  ShadowHook 2.0.1 hooks il2cpp_init -> Mono (.NET 10.0.16 android-arm64, coop suspend) starts on a
  helper thread attached to il2cpp -> YgoMasterAndroid.Bootstrap.Start -> C# calls libil2cpp
  (93 assemblies listed: Assembly-CSharp, YgomSystem.*, YgomGame.*) and resolves libduel.so.
- Gotchas solved:
  * ShadowHook init dlopens libshadowhook_nothing.so by name and needs a FRESH load ->
    shipped in module system/lib64 (Magisk overlay), not preloaded.
  * Mono steals SIGPWR/SIGXCPU (il2cpp Boehm GC suspend signals) even in coop mode ->
    saved before init and restored after (verified handlers back in libil2cpp.so).
  * Managed NativeLibrary resolver aborted in coop mode (STATE_BLOCKING/DO_BLOCKING) ->
    native PINVOKE_OVERRIDE runtime property maps GameAssembly / duel.dll / YgoMasterLoader.dll
    to handles from the linker's __loader_dlopen with a caller inside libil2cpp (game namespace).
  * Mono marshal-ilgen component must be preloaded (string P/Invoke crashed without it).
  * Unity won't reach il2cpp_init while the Thor screen is asleep: wake it before tests.
  * libduel.so card data is not loaded at il2cpp_init time; don't call into it that early.
- Dev loop: native/build + managed/out -> tools/deploy-dev.sh (no reboot needed for libygomaster.so
  or managed files; zygisk stub / module layout changes need module reinstall + reboot).

## Milestone 2 (2026-12-09): YgoMaster client + server running in Android Master Duel
- upstream/YgoMaster = pixeltris/YgoMaster v1.81 (submodule, 9b6b7fa), patches/android.patch applied by
  tools/apply-patches.sh: Win32Hooks pumps the main-thread action queue from UGUI EventSystem.Update
  (no PeekMessage on Android); GameServer skips SetApartmentState(STA); client type init logs and continues
  on PC/Steam-only types (Billing_Steam, WindowsStorageIO, SteamAPI, SteamUtils fail; ~90 others OK).
- managed/YgoMasterClient.Android + YgoMasterServer.Android build upstream sources unmodified for net10.0;
  Shims/ provide WinForms (MessageBox->logcat, dialogs, clipboard), Drawing, FolderPicker, GameLauncher.
- libygomaster.so answers kernel32/user32 P/Invokes (LoadLibrary/GetProcAddress/console...) and exports
  the PC loader API: WL_*, SetTimeMultiplier (CLOCK_MONOTONIC scaling, lazy), CreateVSyncHook, minimp3.
- Server runs in-process (Bootstrap -> YgoMaster.GameServer.Start on localhost:4989), client DllMain(null).
- Verified on the Thor: DllMain returned 0, server answered System.info, title shows Player ID 1111-111-111
  and plays the title loop. Mono helper thread is parked forever after init (detach aborts under coop).
- On/off: tools/ygomaster-toggle.sh on|off (module file /data/adb/modules/ygomaster/off; zero footprint
  when off, no reboot). Left OFF so the official game can download its data.
- Deploy gotcha: never overwrite a mapped .so in place; tools/deploy-dev.sh stops the game and renames.

## Next
1. User: with YgoMaster OFF, finish the tutorial + full data download in the official game.
2. Turn ON and go past the title: home screen, deck editor, solo, CPU duel (libduel), packs.
3. Android equivalents for the 4 failing PC types if anything depends on them (billing UI, storage IO).
4. Clipboard (YDKe) via Android ClipboardManager; deck/replay folders under YgoMaster/Data.
5. Layer YgoMaster-TCG data (built for YgoMaster 1.60) onto v1.81.

## Old next list
1. Port YgoMasterClient to net10.0 (Android define): drop GameLauncher, shim kernel32/user32
   (module base via /proc/self/maps, console -> logcat), file dialogs -> fixed folders, clipboard,
   MessageBox -> log, Bitmap -> Unity ImageConversion. Bootstrap.Start -> Program.DllMain.
2. Server: build YgoMasterServer for net10 and run on the PC first (ServerUrl -> PC LAN IP), then
   in-process on the Thor.
3. Full game data download on the Thor (user, via the tutorial) before real play.
4. Layer YgoMaster-TCG data (it targets YgoMaster 1.60) onto upstream v1.81.
