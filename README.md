# YgoMaster on Android

A Thor-first Android port of [YgoMaster](https://github.com/pixeltris/YgoMaster), the offline
Yu-Gi-Oh! Master Duel client and server. This project adapts pixeltris's work to the native
arm64 Android game and layers the [YgoMaster-TCG campaign](https://github.com/vngudu/YgoMaster-TCG)
on top. The Android integration uses Magisk/Zygisk, ShadowHook and an embedded Mono runtime;
the YgoMaster server runs locally inside the game process.

The AYN Thor was the design target: the game runs on its main display, uses its built-in
controller, and can show a live Duel Companion on its second display.

![Master Duel and the Duel Companion running side by side on an AYN Thor](screenshots/thor-dual-screen.png)

![The Duel Companion showing card details, life points and duel state](screenshots/duel-companion.png)

## Duel Companion

On the second display, the companion shows the card being viewed, including its artwork,
description and stats, with a list of recently viewed cards. During a duel it adds both players'
life points, whose turn and phase it is, hand/deck/Extra Deck/graveyard/banished counts, and a
live duel log. You can browse the graveyards, banished piles and your Extra Deck, then tap a card
name to read its details. The companion can be dimmed when you want a dark second screen.

The companion is an Android presentation window marked non-focusable, so it leaves controller
focus with the game. It only starts when Android exposes a second presentation display; on a
single-screen device it stays idle and skips its card and duel polling.

## Handheld support

The port is built and tested on the AYN Thor with Master Duel 2.9.0. The Thor-specific work
includes D-pad navigation for the game's menus, controller button badges that match the Thor's
physical A/B/X/Y layout, and the second-screen companion.
The D-pad works with both directional key events and joystick hat axes. Hat support
loads through companion.dex even on a single screen. Keep the companion enabled
if your controller sends hat events.

Other rooted arm64 Android handhelds may work if they run a compatible Master Duel build and
support Magisk/Zygisk. Devices with one screen can use the game and handheld controls without
the companion. The Thor is the only device tested so far; compatibility with other handhelds is
not yet confirmed.

## What works

- YgoMaster v1.81's client and local server run inside the native Android game.
- The YgoMaster-TCG solo campaign, shop, packs and deck editor are integrated.
- Tested on the Thor: shop purchases and rewards, solo duels through results, and the live
  companion's card and duel information.
- An Android deck browser supports choosing a local deck file or folder in Duel Starter.

This is an experimental port for Master Duel 2.9.0 on ARM64 Android. Game updates can
change the native code and may require port updates.

## Installers

Version 0.2.2 adds joystick hat support for D-pad navigation and includes the offline startup fix.
[Download the rooted or rootless installer](https://github.com/RenaeTheRaven/ygomaster-android/releases/tag/v0.2.2).

- [Rooted Magisk installer](docs/install-rooted.md). Install a legitimate copy of Master
  Duel 2.9.0 and complete the full in-game data download before installing the module.
- [Rootless installer kit](docs/install-rootless.md). Supply your own 2.9.0 APK splits and
  downloaded asset archive. The kit builds a separately named app locally, then installs
  it over USB. The app can import the archive from the Android file picker.

## Build and project notes

`build-module.sh` assembles the Magisk module and managed files. It expects the Android NDK,
the Android Mono runtime pack, .NET 10, ShadowHook, and the YgoMaster-TCG data checkout for the
campaign. See [PLAN.md](PLAN.md) for the tested setup, implementation details, known limitations
and development workflow.

After building the native and managed components, run `./build-module.sh` followed by
`python3 tools/build-installers.py` to produce both installer ZIPs under `out/installers`.
The rootless kit also needs the previously built port bootstrap and native runtime
from the local `out/rootless/apks` seed. The packager extracts only the mod components
from that seed. It excludes the game APKs, downloaded cache, and campaign artwork.

### Side-by-side rootless test

`tools/build-rootless-test.py --build-tools /path/to/android/build-tools/VERSION`
repackages the local APKs in `out/rootless/apks` as the separate, debug-signed
`dev.renae.masterduel` app. Install all three APKs from `out/rootless-side-by-side`
in one `adb install-multiple` command. This is a local test build.

On a fresh install, put an uncompressed TAR of the **contents** of
`files/cache/0000` from your own working Master Duel 2.9.0 installation in
Downloads or another location accessible to Android's file picker. Tap
**Import asset cache** at startup, select the archive, and reopen the test app
when the import finishes. This requires no root or USB debugging on the
receiving device.

For USB setup, `sh tools/import-rootless-cache.sh DEVICE_SERIAL CACHE.tar`
is also available. It uses Android's `run-as` for the debug build. Obtaining
the archive from a stock installation still requires access to that
installation's private cache.

No Master Duel APK, game binaries, or game data are included in this repository. Install the
official game separately. The project is unofficial and is not affiliated with or endorsed by
Konami.

## Credits

- **YgoMaster:** [pixeltris](https://github.com/pixeltris/YgoMaster), original author of the
  offline client and server that this Android port adapts.
- **YgoMaster-TCG:** [vngudu](https://github.com/vngudu/YgoMaster-TCG), source of the TCG campaign
  content and related changes.
- Android port, Thor controls and Duel Companion: **RenaeTheRaven**.
