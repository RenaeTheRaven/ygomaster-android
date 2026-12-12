package jp.konami.masterduel.plugins;

import android.app.AlertDialog;
import android.content.Intent;
import android.net.Uri;
import android.os.Bundle;
import android.view.Gravity;
import android.widget.Button;
import android.widget.FrameLayout;
import java.io.File;
import java.io.IOException;

public final class YgomdSeedActivity extends YgomdMainActivity {
    private static final int PICK_CACHE = 6029;
    private Button importButton;
    private boolean importing;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        File cache = new File(getFilesDir(), "cache/0000");
        if (AssetCache.hasAssets(cache)) return;

        FrameLayout overlay = new FrameLayout(this);
        importButton = new Button(this);
        importButton.setText("Import asset cache");
        FrameLayout.LayoutParams position = new FrameLayout.LayoutParams(
                FrameLayout.LayoutParams.WRAP_CONTENT, FrameLayout.LayoutParams.WRAP_CONTENT,
                Gravity.TOP | Gravity.END);
        overlay.addView(importButton, position);
        addContentView(overlay, new FrameLayout.LayoutParams(
                FrameLayout.LayoutParams.MATCH_PARENT, FrameLayout.LayoutParams.MATCH_PARENT));
        importButton.setOnClickListener(view -> {
            Intent picker = new Intent(Intent.ACTION_OPEN_DOCUMENT);
            picker.addCategory(Intent.CATEGORY_OPENABLE);
            picker.setType("*/*");
            startActivityForResult(picker, PICK_CACHE);
        });
    }

    @Override protected void onActivityResult(int request, int result, Intent data) {
        super.onActivityResult(request, result, data);
        if (request != PICK_CACHE || result != RESULT_OK || data == null || importing) return;
        Uri archive = data.getData();
        if (archive == null) return;
        importing = true;
        importButton.setEnabled(false);
        importButton.setText("Importing asset cache…");
        new Thread(() -> {
            String error = null;
            try {
                AssetCache.install(getContentResolver(), archive, new File(getFilesDir(), "cache"));
            } catch (IOException | SecurityException failure) {
                error = failure.getMessage();
                if (error == null) error = "The archive could not be read.";
            }
            String message = error;
            runOnUiThread(() -> {
                importing = false;
                if (isFinishing() || isDestroyed()) return;
                if (message == null) {
                    importButton.setText("Asset cache imported");
                    new AlertDialog.Builder(this)
                            .setMessage("Asset cache imported. Close and reopen the game to use it.")
                            .setPositiveButton("Close game", (dialog, which) -> SystemQuit())
                            .setCancelable(false)
                            .show();
                } else {
                    importButton.setText("Import asset cache");
                    importButton.setEnabled(true);
                    new AlertDialog.Builder(this).setTitle("Import failed").setMessage(message)
                            .setPositiveButton("OK", null).show();
                }
            });
        }, "Asset cache import").start();
    }
}
