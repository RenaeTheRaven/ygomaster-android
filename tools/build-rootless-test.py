#!/usr/bin/env python3
"""Build a separately installable test set from the local rootless APKs."""

import argparse
import hashlib
import shutil
import struct
import subprocess
import tempfile
import zlib
from pathlib import Path
from zipfile import ZIP_STORED, ZipFile

ORIGINAL = "jp.konami.masterduel"
TEST = "dev.renae.masterduel"
SPLITS = ("base.apk", "split_UnityDataAssetPack.apk", "split_config.arm64_v8a.apk")
DEX_PATH = f"/data/user/0/{ORIGINAL}/files/YgoMasterRootlessAssets/".encode()
LOADER_PATH = f"/storage/emulated/0/Android/data/{ORIGINAL}/files/YgoMaster\0".encode()
GAME_ACTIVITY = f"{ORIGINAL}.plugins.YgomdMainActivity"
IMPORT_ACTIVITY = f"{ORIGINAL}.plugins.YgomdSeedActivity"


def replace_expected(data, old, new, count=None):
    assert len(old) == len(new)
    found = data.count(old)
    if found == 0 or (count is not None and found != count):
        raise ValueError(f"Unexpected occurrence count for {old!r}: {found}")
    return data.replace(old, new)


def enable_debugging(manifest):
    """Replace the optional app category with android:debuggable in this test APK."""
    category_id = 0x01010545
    debug_id = 0x0101000F
    resource_id = struct.pack("<I", category_id)
    manifest = bytearray(replace_expected(
        manifest, "appCategory\0".encode("utf-16le"),
        "debuggable\0\0".encode("utf-16le"), 1))
    name = manifest.index("debuggable\0".encode("utf-16le"))
    if struct.unpack_from("<H", manifest, name - 2)[0] != len("appCategory"):
        raise ValueError("Unexpected manifest string encoding")
    struct.pack_into("<H", manifest, name - 2, len("debuggable"))

    offset = 8
    attribute_index = None
    while offset < len(manifest):
        kind, header_size, size = struct.unpack_from("<HHI", manifest, offset)
        if size < 8:
            raise ValueError("Invalid manifest chunk")
        if kind == 0x0180:
            entry = manifest.index(resource_id, offset + header_size, offset + size)
            attribute_index = (entry - offset - header_size) // 4
            struct.pack_into("<I", manifest, entry, debug_id)
            resource_map = [v[0] for v in struct.iter_unpack(
                "<I", manifest[offset + header_size:offset + size])]
        if kind == 0x0102 and attribute_index is not None:
            ext = offset + header_size
            start, width, count = struct.unpack_from("<HHH", manifest, ext + 8)
            if width != 20:
                raise ValueError("Unexpected manifest attribute layout")
            first = ext + start
            attrs = [manifest[pos:pos + width]
                     for pos in range(first, first + count * width, width)]
            names = [struct.unpack_from("<I", attr, 4)[0] for attr in attrs]
            if attribute_index in names:
                idx = names.index(attribute_index)
                if struct.unpack_from("<II", attrs[idx], 12) != (0x10000008, 0):
                    raise ValueError("Unexpected appCategory value")
                struct.pack_into("<II", attrs[idx], 12, 0x12000008, 0xFFFFFFFF)
                debug = attrs.pop(idx)
                names.pop(idx)
                target = next(i for i, n in enumerate(names) if resource_map[n] > debug_id)
                attrs.insert(target, debug)
                manifest[first:first + count * width] = b"".join(attrs)
                return manifest
        offset += size
    raise ValueError("App category attribute missing from the base manifest")


def patch_entry(name, data, base=False):
    if name == "AndroidManifest.xml":
        manifest = replace_expected(data, ORIGINAL.encode("utf-16le"), TEST.encode("utf-16le"))
        # Android component names still refer to classes in the original DEX.
        manifest = manifest.replace(f"{TEST}.plugins.".encode("utf-16le"),
                                    f"{ORIGINAL}.plugins.".encode("utf-16le"))
        if base:
            manifest = replace_expected(manifest, GAME_ACTIVITY.encode("utf-16le"),
                                        IMPORT_ACTIVITY.encode("utf-16le"), 1)
            return enable_debugging(manifest)
        return manifest
    if name == "resources.arsc":
        return data.replace((ORIGINAL + "\0").encode("utf-16le"),
                            (TEST + "\0").encode("utf-16le"))
    if name == "classes2.dex":
        dex = bytearray(replace_expected(data, DEX_PATH, DEX_PATH.replace(ORIGINAL.encode(), TEST.encode()), 1))
        dex[12:32] = hashlib.sha1(dex[32:]).digest()
        struct.pack_into("<I", dex, 8, zlib.adler32(dex[12:]))
        return dex
    if name == "lib/arm64-v8a/libygomaster.so":
        return replace_expected(data, LOADER_PATH, LOADER_PATH.replace(ORIGINAL.encode(), TEST.encode()), 1)
    return data


def build_importer(root, tools, temporary):
    platform = tools.parent.parent / "platforms/android-36/android.jar"
    stubs = temporary / "stubs"
    classes = temporary / "classes"
    dex = temporary / "dex"
    for directory in (stubs, classes, dex):
        directory.mkdir()
    javac = ["javac", "--release", "11"]
    subprocess.run([*javac, "-cp", platform, "-d", stubs,
                    *sorted((root / "rootless/stubs").rglob("*.java"))], check=True)
    subprocess.run([*javac, "-cp", f"{platform}:{stubs}", "-d", classes,
                    *sorted((root / "rootless/src").rglob("*.java"))], check=True)
    subprocess.run([tools / "d8", "--release", "--min-api", "29", "--lib", platform,
                    "--classpath", stubs, "--output", dex,
                    *sorted(classes.rglob("*.class"))], check=True)
    return dex / "classes.dex"


def patch_stock_dex(root, tools, temporary, source):
    sdk = tools.parent.parent
    jars = sorted((sdk / "cmdline-tools/latest/lib").rglob("*.jar"))
    if not any("smali-dexlib2" in jar.name for jar in jars):
        raise SystemExit("Install Android SDK Command-line Tools (latest) to patch stock APKs.")
    classpath = ":".join(map(str, jars))
    stock = temporary / "classes2.dex"
    with ZipFile(source / "base.apk") as apk:
        stock.write_bytes(apk.read("classes2.dex"))
    output = temporary / "asset-path.dex"
    subprocess.run(["javac", "-cp", classpath, "-d", temporary,
                    root / "rootless/patch/PatchAssetPackPath.java"], check=True)
    subprocess.run(["java", "-cp", f"{temporary}:{classpath}", "PatchAssetPackPath",
                    stock, output, f"/data/user/0/{TEST}/files/YgoMasterRootlessAssets/UnityDataAssetPack/assets"],
                   check=True)
    return output


def add_mod_runtime(apk, runtime, source):
    with ZipFile(source / "split_UnityDataAssetPack.apk") as assets:
        bundles = [item for item in assets.infolist()
                   if item.filename.startswith("assets/AssetBundle/") and not item.is_dir()]
    if not bundles:
        raise ValueError("No game asset bundles found in the supplied stock split")
    version = hashlib.sha256()
    for item in sorted(bundles, key=lambda item: item.filename):
        version.update(f"{item.filename}:{item.CRC:08x}\n".encode())
    apk.writestr("assets/UnityDataAssetPack.version", version.hexdigest() + "\n")
    apk.writestr("assets/UnityDataAssetPack.size", str(sum(item.file_size for item in bundles)) + "\n")
    for path in sorted((runtime / "lib").glob("*.so")):
        name = "lib/arm64-v8a/" + path.name
        apk.writestr(name, patch_entry(name, path.read_bytes()), ZIP_STORED)
    for name in ("ygomaster-payload.zip", "ygomaster-payload.size", "ygomaster-payload.version"):
        apk.write(runtime / "assets" / name, "assets/" + name, ZIP_STORED)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--build-tools", type=Path, required=True)
    parser.add_argument("--keystore", type=Path, default=Path.home() / ".android/debug.keystore")
    parser.add_argument("--stock-apks", type=Path, help="Directory with the three original 2.9.0 APKs")
    parser.add_argument("--runtime", type=Path, help="Mod-only runtime directory from the rootless installer kit")
    parser.add_argument("--output", type=Path)
    args = parser.parse_args()
    if bool(args.stock_apks) != bool(args.runtime):
        parser.error("--stock-apks and --runtime must be used together")
    root = Path(__file__).resolve().parents[1]
    source = args.stock_apks or root / "out/rootless/apks"
    output = args.output or root / "out/rootless-side-by-side"
    if args.stock_apks:
        badging = subprocess.check_output(
            [args.build_tools / "aapt", "dump", "badging", source / "base.apk"], text=True)
        if f"package: name='{ORIGINAL}' versionCode='94' versionName='2.9.0'" not in badging:
            parser.error("The stock APK must be Master Duel 2.9.0 (version code 94)")
    output.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=output) as scratch:
        temporary = Path(scratch)
        importer = build_importer(root, args.build_tools, temporary)
        stock_dex = patch_stock_dex(root, args.build_tools, temporary, source) if args.stock_apks else None
        for name in SPLITS:
            unsigned = temporary / "unsigned.apk"
            aligned = temporary / "aligned.apk"
            signed = temporary / name
            with ZipFile(source / name) as original, ZipFile(unsigned, "w") as rebuilt:
                for entry in original.infolist():
                    if entry.filename == "stamp-cert-sha256":
                        continue
                    if entry.filename.startswith("META-INF/") and entry.filename.upper().endswith(
                        (".SF", ".RSA", ".DSA", ".EC", "/MANIFEST.MF")
                    ):
                        continue
                    if entry.filename == "classes2.dex" and stock_dex:
                        rebuilt.write(stock_dex, entry.filename)
                    elif entry.filename in {"AndroidManifest.xml", "resources.arsc", "classes2.dex", "lib/arm64-v8a/libygomaster.so"}:
                        rebuilt.writestr(entry, patch_entry(
                            entry.filename, original.read(entry), base=name == "base.apk"))
                    else:
                        with original.open(entry) as reader, rebuilt.open(entry, "w") as writer:
                            shutil.copyfileobj(reader, writer)
                if name == "base.apk":
                    if "classes4.dex" in original.namelist():
                        raise ValueError("The cache importer DEX slot is already occupied")
                    rebuilt.write(importer, "classes4.dex")
                    if args.runtime:
                        if "classes3.dex" in original.namelist():
                            raise ValueError("The bootstrap DEX slot is already occupied")
                        rebuilt.write(args.runtime / "preloader.dex", "classes3.dex")
                if name == "split_config.arm64_v8a.apk" and args.runtime:
                    add_mod_runtime(rebuilt, args.runtime, source)
            subprocess.run([args.build_tools / "zipalign", "-f", "-P", "16", "4", unsigned, aligned], check=True)
            subprocess.run([args.build_tools / "apksigner", "sign", "--ks", args.keystore,
                            "--ks-pass", "pass:android", "--v4-signing-enabled", "false",
                            "--out", signed, aligned], check=True)
            subprocess.run([args.build_tools / "apksigner", "verify", signed], check=True)
        for name in SPLITS:
            (temporary / name).replace(output / name)
    print(output)


if __name__ == "__main__":
    main()
