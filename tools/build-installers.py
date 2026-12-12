#!/usr/bin/env python3
"""Package two local installers without distributing Master Duel APKs or media."""

import hashlib
import shutil
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "out"
RELEASE = OUT / "installers"
RUNTIME = (
    "libygomaster.so", "libshadowhook.so", "libshadowhook_nothing.so", "libmonosgen-2.0.so",
    "libmono-component-marshal-ilgen.so", "libSystem.Native.so",
    "libSystem.Globalization.Native.so", "libSystem.IO.Compression.Native.so",
)
MONO = ROOT / "third_party/mono-android-arm64-10.0.16/pack"
NOTICES = {
    "YgoMaster-MIT.txt": ROOT / "upstream/YgoMaster/LICENSE",
    "Mono-LICENSE.txt": MONO / "LICENSE.TXT",
    "Mono-THIRD-PARTY-NOTICES.txt": MONO / "THIRD-PARTY-NOTICES.TXT",
    "minimp3-LICENSE.txt": ROOT / "third_party/minimp3/LICENSE",
}


def write_binary(archive, name, data):
    # Compiler paths can include the build machine account name. Keep offsets intact
    # for ELF and PE files while removing the home directory prefix.
    home = Path.home().as_posix()
    if home.count("/") >= 2:
        replacement = "/build".ljust(len(home), "_")
        for encoding in ("utf-8", "utf-16le"):
            data = data.replace(home.encode(encoding), replacement.encode(encoding))
    archive.writestr(name, data)


def write_payload(archive, path, name):
    if name.endswith((".so", ".dll")):
        write_binary(archive, name, path.read_bytes())
    else:
        archive.write(path, name)


def managed_payload():
    base = OUT / "YgoMaster"
    direct = ("YgoMasterAndroid.dll", "YgoMasterClient.dll", "YgoMaster.dll", "companion.dex")
    for name in direct:
        yield base / name, name
    for directory, suffixes in (
        ("mono", {".dll"}), ("PadGlyphs", {".png"}), ("Data", {".json", ".txt", ".dfymoo"}),
    ):
        for path in sorted((base / directory).rglob("*")):
            rel = path.relative_to(base)
            if path.is_file() and path.suffix in suffixes and "Players" not in rel.parts:
                yield path, rel.as_posix()


def main():
    RELEASE.mkdir(parents=True, exist_ok=True)
    payload = list(managed_payload())
    rooted = RELEASE / "YgoMaster-rooted-magisk.zip"
    with ZipFile(rooted, "w", ZIP_DEFLATED) as archive:
        module = OUT / "module"
        for path in sorted(module.rglob("*")):
            if path.is_file():
                write_payload(archive, path, path.relative_to(module).as_posix())
        archive.write(ROOT / "docs/install-rooted.md", "README.md")
        for name, path in NOTICES.items():
            archive.write(path, "notices/" + name)
        for path, name in payload:
            write_payload(archive, path, "managed-payload/" + name)

    kit = RELEASE / "rootless-kit"
    runtime = kit / "runtime"
    (runtime / "lib").mkdir(parents=True, exist_ok=True)
    (runtime / "assets").mkdir(exist_ok=True)
    rootless = OUT / "rootless/apks"
    # Copy only the port's bootstrap and runtime, never entries from stock game splits.
    with ZipFile(rootless / "base.apk") as seed:
        (runtime / "preloader.dex").write_bytes(seed.read("classes3.dex"))
    with ZipFile(rootless / "split_config.arm64_v8a.apk") as seed:
        for name in RUNTIME:
            (runtime / "lib" / name).write_bytes(seed.read("lib/arm64-v8a/" + name))

    archive_path = runtime / "assets/ygomaster-payload.zip"
    with ZipFile(archive_path, "w", ZIP_DEFLATED) as archive:
        for path, name in payload:
            write_payload(archive, path, name)
    (runtime / "assets/ygomaster-payload.size").write_text(
        str(sum(path.stat().st_size for path, _ in payload)) + "\n")
    with archive_path.open("rb") as stream:
        digest = hashlib.file_digest(stream, "sha256").hexdigest()
    (runtime / "assets/ygomaster-payload.version").write_text(digest + "\n")

    (kit / "tools").mkdir(exist_ok=True)
    shutil.copy2(ROOT / "docs/install-rootless.md", kit / "README.md")
    shutil.copy2(ROOT / "tools/install-rootless.sh", kit / "install-rootless.sh")
    for name in ("build-rootless-test.py", "import-rootless-cache.sh"):
        shutil.copy2(ROOT / "tools" / name, kit / "tools" / name)
    shutil.copytree(ROOT / "rootless", kit / "rootless", dirs_exist_ok=True)

    kit_zip = RELEASE / "YgoMaster-rootless-installer.zip"
    with ZipFile(kit_zip, "w", ZIP_DEFLATED) as archive:
        files = [kit / "README.md", kit / "install-rootless.sh"]
        for directory in (kit / "tools", kit / "rootless", runtime):
            files.extend(path for path in directory.rglob("*") if path.is_file())
        for path in sorted(files):
            write_payload(archive, path, path.relative_to(kit).as_posix())
        for name, path in NOTICES.items():
            archive.write(path, "notices/" + name)
    print(rooted)
    print(kit_zip)


if __name__ == "__main__":
    main()
