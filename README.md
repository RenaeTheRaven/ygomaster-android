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

This is an experimental port. It requires a rooted device with Magisk and Zygisk enabled, plus
an installed, compatible arm64 build of Master Duel. Game updates can change the native code
and may require port updates.

## Build and project notes

`build-module.sh` assembles the Magisk module and managed files. It expects the Android NDK,
the Android Mono runtime pack, .NET 10, ShadowHook, and the YgoMaster-TCG data checkout for the
campaign. See [PLAN.md](PLAN.md) for the tested setup, implementation details, known limitations
and development workflow.

No Master Duel APK, game binaries, or game data are included in this repository. Install the
official game separately. The project is unofficial and is not affiliated with or endorsed by
Konami.

## Credits

- **YgoMaster:** [pixeltris](https://github.com/pixeltris/YgoMaster), original author of the
  offline client and server that this Android port adapts.
- **YgoMaster-TCG:** [vngudu](https://github.com/vngudu/YgoMaster-TCG), source of the TCG campaign
  content and related changes.
- Android port, Thor controls and Duel Companion: **RenaeTheRaven**.
