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
