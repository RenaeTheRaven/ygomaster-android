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
