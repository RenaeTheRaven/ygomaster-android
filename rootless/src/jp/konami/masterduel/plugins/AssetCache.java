package jp.konami.masterduel.plugins;

import android.content.ContentResolver;
import android.net.Uri;
import java.io.BufferedInputStream;
import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.util.regex.Pattern;

final class AssetCache {
    private static final int BLOCK = 512;
    private static final Pattern BUCKET = Pattern.compile("[0-9a-f]{2}");
    private static final Pattern BUNDLE = Pattern.compile("[0-9a-f]{8}");

    static boolean hasAssets(File cache) {
        File[] buckets = cache.listFiles(file -> BUCKET.matcher(file.getName()).matches());
        if (buckets == null) return false;
        for (File bucket : buckets) {
            String[] files = bucket.list();
            if (files != null && files.length > 20) return true;
        }
        return false;
    }

    static void install(ContentResolver resolver, Uri archive, File parent) throws IOException {
        directory(parent);
        File stage = Files.createTempDirectory(parent.toPath(), ".import.").toFile();
        try {
            InputStream source = resolver.openInputStream(archive);
            if (source == null) throw new IOException("The archive could not be opened.");
            try (InputStream input = new BufferedInputStream(source)) {
                extract(input, stage);
            }
            if (!hasAssets(stage)) throw new IOException("The archive does not contain a full game cache.");
            File target = new File(parent, "0000");
            File backup = null;
            if (target.exists()) {
                backup = Files.createTempDirectory(parent.toPath(), ".previous.").toFile();
                Files.move(target.toPath(), new File(backup, "0000").toPath());
            }
            try {
                Files.move(stage.toPath(), target.toPath());
            } catch (IOException failure) {
                if (backup != null) Files.move(new File(backup, "0000").toPath(), target.toPath());
                throw failure;
            }
        } finally {
            delete(stage);
        }
    }

    private static void extract(InputStream input, File stage) throws IOException {
        byte[] header = new byte[BLOCK];
        byte[] buffer = new byte[65536];
        while (true) {
            read(input, header, BLOCK);
            if (empty(header)) {
                read(input, header, BLOCK);
                if (!empty(header)) throw new IOException("Invalid archive ending.");
                return;
            }
            long checksum = 0;
            for (int i = 0; i < BLOCK; i++) checksum += i >= 148 && i < 156 ? 32 : header[i] & 255;
            if (checksum != octal(header, 148, 8) || !text(header, 345, 155).isEmpty())
                throw new IOException("Invalid or unsupported TAR header.");
            String name = text(header, 0, 100);
            if (name.startsWith("./")) name = name.substring(2);
            if (name.endsWith("/")) name = name.substring(0, name.length() - 1);
            long size = octal(header, 124, 12);
            int type = header[156];
            String[] parts = name.split("/", -1);
            if (type == '5' && size == 0 && (name.isEmpty() || name.equals(".")
                    || name.equals("root") || BUCKET.matcher(name).matches())) {
                directory(new File(stage, name));
                continue;
            }
            if ((type != '0' && type != 0) || parts.length != 2
                    || !BUCKET.matcher(parts[0]).matches() || !BUNDLE.matcher(parts[1]).matches()
                    || !parts[1].startsWith(parts[0]))
                throw new IOException("Expected an archive of the contents of files/cache/0000.");
            File bucket = new File(stage, parts[0]);
            directory(bucket);
            File destination = new File(bucket, parts[1]);
            if (!destination.createNewFile()) throw new IOException("Duplicate asset in the archive.");
            try (FileOutputStream output = new FileOutputStream(destination)) {
                for (long remaining = size; remaining > 0;) {
                    int count = (int) Math.min(remaining, buffer.length);
                    read(input, buffer, count);
                    output.write(buffer, 0, count);
                    remaining -= count;
                }
            }
            read(input, buffer, (int) ((BLOCK - size % BLOCK) % BLOCK));
        }
    }

    private static boolean empty(byte[] block) {
        for (byte value : block) if (value != 0) return false;
        return true;
    }

    private static String text(byte[] bytes, int offset, int width) {
        int end = offset;
        while (end < offset + width && bytes[end] != 0) end++;
        return new String(bytes, offset, end - offset, StandardCharsets.US_ASCII);
    }

    private static long octal(byte[] bytes, int offset, int width) throws IOException {
        try {
            return Long.parseLong(text(bytes, offset, width).trim(), 8);
        } catch (NumberFormatException invalid) {
            throw new IOException("Invalid TAR number.", invalid);
        }
    }

    private static void read(InputStream input, byte[] bytes, int count) throws IOException {
        for (int position = 0; position < count;) {
            int got = input.read(bytes, position, count - position);
            if (got < 0) throw new IOException("The TAR archive ended early.");
            position += got;
        }
    }

    private static void directory(File file) throws IOException {
        if (!file.isDirectory() && !file.mkdirs()) throw new IOException("Cannot create the cache directory.");
    }

    private static void delete(File file) {
        File[] children = file.listFiles();
        if (children != null) for (File child : children) delete(child);
        file.delete();
    }
}
