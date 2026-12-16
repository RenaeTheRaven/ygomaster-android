# YgoMaster for rooted Android

Requires an ARM64 Android device with Magisk 24+ and Zygisk enabled, and a
legitimate, installed copy of Master Duel **2.9.0**. Open official Master Duel
and complete its full in-game asset download before installing YgoMaster.
Verify that the official game reaches its home screen. The initial Play Store
install alone does not include the full game data.

1. In Magisk, select **Modules → Install from storage**.
2. Select **YgoMaster-rooted-magisk.zip**. The module installs the YgoMaster
   runtime and mod files into the existing game installation.
3. Reboot and open Master Duel.

This ZIP contains the mod and its runtime. Master Duel APKs, game artwork,
downloaded game assets, and player saves are excluded.

## Updating and playing offline

For an existing YgoMaster installation, leave the game and module installed.
Back up the YgoMaster/Data/Players folder under Android/data/jp.konami.masterduel/files
before updating. Install the new ZIP through Magisk as above and reboot.
The installer keeps existing settings and player files.

With Zygisk and the module enabled, open the usual Master Duel icon.
The local server starts automatically. With the default localhost settings,
you can turn off Wi-Fi before launch and continue from the title screen.
If the game still shows a server error, verify both switches in Magisk,
reboot, and confirm the installed game is 2.9.0.
