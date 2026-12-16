# YgoMaster for rootless Android

This installer builds a separate app (dev.renae.masterduel) on your computer
from your own Master Duel **2.9.0** ARM64 APK splits. It leaves the official
Master Duel package in place. The installer contains only the mod runtime,
installer code, and settings. We do not provide Master Duel APKs, game
artwork, or downloaded game assets. You must supply compatible files you
are authorized to use.

## What to supply

- Your original 2.9.0 split APKs in one directory, named base.apk,
  split_UnityDataAssetPack.apk, and split_config.arm64_v8a.apk.
- An uncompressed TAR containing the **contents** of the downloaded
  files/cache/0000 directory from a working Master Duel 2.9.0 installation.
  A rooted source device can export that cache after completing the official
  in-game download. A stock unrooted source normally cannot export the
  private cache. The receiving device does not need root.
- Python 3.11+, JDK 17+, Android SDK Platform 36, Android SDK Build Tools,
  current Android SDK Command-line Tools in cmdline-tools/latest, and ADB.

## Install

1. Extract the installer ZIP on your computer. Enable USB debugging on the
   receiving ARM64 device and connect it to your computer.
2. From the extracted directory run:

   ```sh
   sh install-rootless.sh /path/to/stock-apks /path/to/sdk/build-tools/36.1.0 DEVICE_SERIAL
   ```

   Use the serial from adb devices. The installer builds and signs the app
   locally. It uses your Android debug keystore if available, otherwise it
   creates out/rootless-debug.keystore. Keep the same key for app updates.
3. Put your TAR archive in Downloads on the receiving device. Start the
   side-by-side app, tap **Import asset cache**, and select the archive.
4. Reopen the app after the import finishes.

These steps may temporarily use space for both the archive and its extracted
contents. The mod package contains no game media. Custom artwork from a local
campaign setup must be supplied separately if you want to use it.

## Updating and playing offline

Keep the signing key from the previous build. If the installer created
out/rootless-debug.keystore, copy it into the new kit at the same relative
path or set YGOMASTER_KEYSTORE to its absolute path. Run the install command
again with the original splits. It updates the separate app in place.
If Android reports a signature mismatch, locate the original signing key.
Uninstalling the app can erase its local data.

Once the matching game cache is installed, open the separate app with Wi-Fi
off. The default localhost configuration starts the server on your device.
