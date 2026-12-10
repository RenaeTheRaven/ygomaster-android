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
   later bundle it on the Thor (now in-process: companion.dex, see Milestone 6).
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

## Milestone 3 (2026-12-10): YgoMaster-TCG campaign
- Source: vngudu/YgoMaster-TCG, pinned checkout in third_party/YgoMaster-TCG (8b9c493, git-ignored;
  sparse: YgoMaster/Data only). Fork base is upstream 5dfdd090 (~1.60), 109 commits behind v1.81.
- Code: the fork's only gameplay-relevant code changes are in the server -> patches/tcg.patch
  (shop full description shows set/era text, default name "TCG Player", default CPU 97). The fork's
  client changes are bool->int delegate churn already handled upstream (csbool), a Windows icon and
  a Windows SettingsEditor: not ported. Its GetCardRarities rewrite is an older form of v1.81 logic: kept v1.81.
- Data: tools/merge-tcg.py (run by build-module.sh; NO_TCG=1 to skip) = v1.81 Data + TCG solo/shop/
  regulation/structure decks/custom duel wholesale + TCG Settings keys (progressive card list/rarities,
  craft, rewards, default items, ban list off) + TCG ClientData (1099 pack images, gate art/cards).
  Game-build offsets (MultiplayerPvp*) stay v1.81. Data/Players is never shipped.
- tools/deploy-dev.sh keeps Data/Players; RESET_PLAYERS=1 moves it aside (done once for the TCG
  start: old save at YgoMaster/Players.pre-20261209-235908 on the Thor).
- Android fixes found on the way (patches/android.patch):
  - CustomBackground.Init NRE'd (BGManager.instance null at init) and skipped AssetHelper.Init, so
    custom solo gate thumbs never loaded -> FILE LOAD ERROR Card/Images/Illust/0000 in Stories.
    Null check + each init in its own try.
  - UnityPlayer.dll RVA functions (AudioClip/DownloadHandlerTexture _CUSTOM_) were base 0 + RVA ->
    SIGSEGV at pc 0x2748e0 opening the Shop (custom pack PNGs). Now il2cpp_resolve_icall
    ("..._Injected" names from libunity.so). AudioClip SetData/CreateUserSound are stripped on
    Android -> custom MP3 audio unavailable (logged, no crash).
- Verified on the Thor: home shows "TCG Player"; Solo > Stories lists the TCG gate ("Progressive TCG
  campaign from Legend of Blue Eyes White Dragon (01) up to Flaming Eternity (14)"); Play opens the
  "Yu-Gi-Oh! TCG DM Era" duel map with pack art; Shop shows only "01-Core: Legend of Blue Eyes"
  (March 07 2002, 0/126) with custom art. No crashes. Custom home background not applied (BG not
  ready at init; cosmetic). Not yet played: a campaign duel.

## Milestone 4 (2026-12-10): gameplay verified on the Thor
- Shop: bought 1 x "01-Core: Legend of Blue Eyes" (Shop.purchase), TCG pack art in the opening
  animation, 8 LOB cards; save (Data/Players/Local/Player.json) has the cards, gems 2000->1900.
- Duel (libduel): Solo > Tutorial > Practice (loaner deck; TCG SoloRemoveDuelTutorials makes it a
  normal duel). Normal Summon, Battle phase, attack (LP 2000->1700), surrender -> DEFEAT screen,
  Duel.end, Duel Results (+200 gems per TCG rewards), Return to menu. Chapter marked cleared and the
  next node unlocked. No crashes the whole session.
- Deck editor: opens, TCG progressive card list (LOB cards), card detail shows owned counts.
- TCG campaign duels need a 40-card deck of your own: buy LOB packs (or clear Tutorial/Training
  gates for gems) and build one. That is the fork's intended start.
- Known gap: Duel Starter "Load deck from File/Folder" uses WinForms dialogs (shim returns Cancel).
  Fixed in Milestone 5.

## Milestone 5 (2026-12-10): Duel Starter deck browser
- DuelStarter.cs (ANDROID): "Load deck from" File / Folder open an in-game action-sheet browser
  (AndroidDeckBrowser) rooted at Data/Players/Local/Decks: subfolders, [..] Up (stops at Data),
  paging (40 per page), .json/.ydk files; Folder mode adds "> Use this folder (N decks)".
- Crash fixed on the way: every il2cpp -> managed callback (DelegateHelper: action sheets, UnityAction
  buttons) aborted with "Cannot transition thread ... from STATE_BLOCKING with DO_BLOCKING" at its
  first P/Invoke, because upstream gives il2cpp the raw JIT code pointer and Mono coop suspend
  never enters managed mode. Shims/NativeCallable.cs makes a native-callable wrapper
  (Marshal.GetFunctionPointerForDelegate on an emitted non-generic delegate type per signature) and
  DelegateHelper uses it under ANDROID.
- Verified on the Thor: Deck1 from "Test YDK deck.ydk" (YdkHelper), Deck2 from
  StructureDecks/Structure 1120002.json, duel started; Folder mode Deck1 = Random (StructureDecks),
  duel started with a deck from that folder. No crashes.
- merge-tcg.py no longer deletes v1.81 Regulation.d / SoloMovies (only StructureDecks, which TCG
  removes on purpose); jsonc.py tolerates the TCG files' empty list elements.
- Decks go in /sdcard/Android/data/jp.konami.masterduel/files/YgoMaster/Data/Players/Local/Decks
  (tested by pushing to /data/local/tmp and copying with su, keeping the folder's owner and
  SELinux label; plain adb push into Android/data is not tried).

## Milestone 6 (2026-12-10): Thor controller support + Duel Companion (bottom screen)
Controller (managed/YgoMasterClient.Android/Shims/ThorPad.cs, ticked from the EventSystem.Update hook):
- Master Duel's console UI (SelectorManager: focus cursor, D-pad navigation, button prompts) ships in
  the Android build but is off. ThorPad sets SelectorManager.useGamePadInput every frame (its static
  ctor resets it) and hooks GamePad_Mobile UpdateFrame/GetKey/GetKeyDown/GetAnalog to read Unity's
  legacy Input (the Input System has 0 devices on Android). Positional mapping: bottom = accept
  (FUNC_DECISION), right = back (FUNC_CANCEL), left = □, top = △, L1/R1/L2/R2/L3/R3, Start = OPTIONS,
  Select = the other option button; D-pad = arrows. Data/pad-swap-ab.flag swaps accept/back.
- Sticks: the game's InputManager defines PCPad1_Axis_X/Y (left) and PCPad1_Axis_3/4 (right) for
  joystick 1; the left stick also drives the focus cursor past 0.5. Triggers are buttons on the Thor.
- D-pad navigation (PadNav.cs, 2026-12-10 follow-up after "doesn't move to all of the options"): the
  mobile prefabs block directions (TransitionMode None), point Manual links at console-only items, split
  screens into several SelectorClusters the game's search won't cross (home: menu at priority 0, top bar
  at 2000), and the game's Automatic search jumps around on them (SHOP down -> SOLO). The old
  None->Automatic trick made that worse. Now, for the focused item, every direction the game doesn't
  handle itself (no input/transition-failed/selector callbacks, no working Manual link) is set to None
  and moved by PadNav: nearest usable RectSelectionItem that way by viewPoints (half-res px, y up),
  across all activated clusters; entering another selector prefers its preSelectedItem (settings: back
  to the active category). The direction is then hidden from the game until released (no double move);
  with no target the press still reaches the game (slider/toggle key callbacks). Game-handled presses get
  a 2-frame "did focus move?" fallback. Stale focus (destroyed item from the last screen) is left to
  the game. Behaviour.isActiveAndEnabled is inlined in this build: called via the _Injected binding.
- Verified on the Thor (after PadNav): every home item incl. player/banner/mission/gem/menu/Ranked Duel
  shortcut, ☰ menu, Game Settings (categories <-> options), Duel Starter list scroll, Solo portal,
  Stories, chapter map, Shop tabs/side list/products, deck list, Deck Menu dialog (focus stays inside),
  deck editor grid, Missions, Profile buttons (blocked before), left stick. Earlier: Missions, a duel (hand focus, Summon/Set menu, zone
  select, □ phase menu, end turn, opponent turn, Select = settings, surrender, results), deck editor
  card detail, exit dialog. Touch keeps working alongside. Glyphs stay PlayStation-style (positional,
  so they match the Thor's buttons by position).
- Known gaps: no Xbox glyphs; buttons the console UI puts on shortcuts (Play, filters, Receive All,
  Public Deck Search...) are reached by their prompt button, not by focus; offline Gem store fails to
  load products (YgoMaster, not the pad).
- Button badges (Shims/PadGlyphs.cs): the Thor is labelled Nintendo-style (A right/red, B bottom/yellow,
  X top/blue, Y left/green), the game draws PlayStation symbols. GamePadIconUtil.GetButtonIconSprite
  (button_id, variation) is hooked to return our badges (assets/padglyphs/*.png from
  tools/make-pad-glyphs.py, shipped as YgoMaster/PadGlyphs), sized to the 64x64@100 ppu glyph they
  replace; kept with HideFlags.DontUnloadUnusedAsset. FUNC_DECISION/CANCEL (1001/1002) badge the
  configured physical button (pad-swap-ab.flag aware; the game itself always used button001/002).
  Sprite.rect/pixelsPerUnit and Object.hideFlags are inlined: their _Injected bindings are called.
  On only when ro.product.model contains "Thor"; Data/pad-glyphs-thor.flag forces on,
  pad-glyphs-off.flag off. Shoulder/stick badges already match; Start still shows "OPTIONS".
- Data/pad-debug.flag logs every focus change ("[ThorPad] focus <item>@x,y up/down/right/left=<modes>")
  and PadNav moves ("[PadNav] own right A@x,y -> B@x,y"); R3 dumps all clusters/selectors/items.

Duel Companion (companion/, in-game since 2026-12-10; the separate APK was retired and uninstalled):
- companion/build.sh: javac + d8 -> companion/out/companion.dex; build-module.sh ships it next to Data
  (files/YgoMaster/companion.dex).
- native/src/companion.cpp (in libygomaster.so): JNI_GetCreatedJavaVMs, app class loader via
  ActivityThread.currentApplication, UnityPlayer.currentActivity, InMemoryDexClassLoader(dex) ->
  dev.renae.duelcompanion.Companion.start(activity). Exports ygom_companion_start/post/take_request;
  Companion.nativeRequest(int) is registered with RegisterNatives (taps -> card requests).
- Java: Companion shows CompanionView as a Presentation of the game's own activity on the presentation
  display (Thor bottom screen, display 4, 1240x1080 ≈ 540x470 dp), FLAG_NOT_FOCUSABLE so the pad stays
  with the game; follows display add/remove. Art JPGs are decoded on the sender thread.
- Managed: Shims/Companion.cs (queue + sender thread, retries start until the activity exists, sticky
  "card"/"art"/"duel" lines replayed on start); Shims/CardFeed.cs (GetDesc* hooks as before, plus
  tapped-card requests and a cached Name(id)); Shims/DuelFeed.cs (below). Data/companion-off.flag turns
  it all off.
- Optional / single-screen safe: the companion only runs while there is a second (presentation)
  display. Java reports it through Companion.nativeSetActive -> ygom_companion_active(); Companion.Update()
  (once per frame) gates CardFeed and DuelFeed, so single-screen devices do no card lookups, art
  encoding, JSON or engine polling (verified with Companion.FORCE_SINGLE_SCREEN = true: duel runs, 0 feed
  activity, nothing on the second screen). A screen that appears later (hotplug) gets the current card,
  and DuelFeed re-snapshots mid-duel. Note: any presentation display counts, e.g. an external monitor.
- CardFeed: hooks YgomGame.Card.Content GetDesc / GetDescWithoutPendulum /
  GetDescWithoutPendulumForCardInfo to note the card id; next frame looks up name, texts, frame,
  attribute, type/kind, level/rank/link, ATK/DEF, scale; after 15 frames on a card it sends the art
  (Card/Images/Illust/{tcg,ocg}/<id> via AssetHelper.TextureToJPG, 48-card cache).
- DuelFeed: DuelDll.RunEffect (patched) forwards every engine effect. While DuelClient.instance exists
  and DuelStart was seen it snapshots every card (uid -> player/zone/index/face/cardId) through the
  libduel DLL_Duel* exports on frames with new effects (every 30 frames otherwise), and diffs: draws,
  adds to hand, summons/sets/activations/flips, to GY/banished/deck/Extra, LP changes, turns. Engine
  events add chain activations (ChainSet: p1&0xFF player, p3 = uid<<16 | link), attacks
  (BattleAttack p3==-1: p1 = player | zone<<8) and the result (DuelEnd). Polls pause between
  CpuThinking p2=0 and p2=1: the CPU plays moves out on the engine and queries return that simulation.
  Zones: 0-4 monster, 5-6 Extra Monster, 7-11 S/T, 12 Field, 13 hand, 14 Extra, 15 Deck, 16 GY, 17
  banished. TurnNum is 0-based. Only visible cards are named (opponent hand/sets/deck stay anonymous).
  Data/duelfeed-debug.flag logs raw events + snapshots.
- View: outside duels the card panel (drawn face with art, full text) + RECENT list. In a duel: player
  strips (LP + bar, ▶ turn/phase, chips Hand/Deck/Extra/GY/Ban), DUEL LOG (newest first, coloured by
  player; chains green, attacks gold, damage red), tabs from chips: YOUR HAND, YOUR EXTRA DECK, both
  GYs and banished piles. Tap any name to read the card. ◐ blacks the screen out (tap to restore).
- Verified on the Thor: card view in menus, Player and CPU-vs-CPU duels (Duel Starter P1 = CPU),
  hand tab + tap-to-read, chain/attack/LP/summon/GY lines, 0 crashes.
- Il2CppDump.cs (research aid): Data/dump-il2cpp.flag -> Data/il2cpp-dump.txt (classes, fields with
  offsets, methods with absolute addresses), flag deleted after.

## Next
1. YDKe clipboard import/export via Android ClipboardManager (Duel Starter + deck editor).
1b. Companion ideas: live ATK/DEF of field monsters, attack targets in the log; controller glyph set
   closer to the Thor.
2. Custom home background: retry CustomBackground.Init once BGManager exists.
3. Android equivalents for the 4 failing PC types if anything depends on them (billing UI, storage IO).

## Old next list
1. Port YgoMasterClient to net10.0 (Android define): drop GameLauncher, shim kernel32/user32
   (module base via /proc/self/maps, console -> logcat), file dialogs -> fixed folders, clipboard,
   MessageBox -> log, Bitmap -> Unity ImageConversion. Bootstrap.Start -> Program.DllMain.
2. Server: build YgoMasterServer for net10 and run on the PC first (ServerUrl -> PC LAN IP), then
   in-process on the Thor.
3. Full game data download on the Thor (user, via the tutorial) before real play.
4. Layer YgoMaster-TCG data (it targets YgoMaster 1.60) onto upstream v1.81.
