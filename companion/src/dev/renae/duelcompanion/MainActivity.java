package dev.renae.duelcompanion;

import android.app.Activity;
import android.content.Context;
import android.content.Intent;
import android.graphics.Color;
import android.net.Uri;
import android.os.Bundle;
import android.provider.Settings;
import android.view.Gravity;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.TextView;

/** Setup screen: overlay permission, start/stop. The companion itself runs in CompanionService. */
public class MainActivity extends Activity {
    static final String PREFS = "companion";

    TextView status;
    Button permission, toggle;

    static boolean isEnabled(Context ctx) {
        return ctx.getSharedPreferences(PREFS, MODE_PRIVATE).getBoolean("enabled", false);
    }

    static void setEnabled(Context ctx, boolean on) {
        ctx.getSharedPreferences(PREFS, MODE_PRIVATE).edit().putBoolean("enabled", on).apply();
    }

    @Override
    protected void onCreate(Bundle b) {
        super.onCreate(b);
        float dp = getResources().getDisplayMetrics().density;
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setGravity(Gravity.CENTER_HORIZONTAL);
        root.setPadding((int) (32 * dp), (int) (32 * dp), (int) (32 * dp), (int) (32 * dp));
        root.setBackgroundColor(0xFF0E1320);

        TextView title = new TextView(this);
        title.setText("Duel Companion");
        title.setTextColor(Color.WHITE);
        title.setTextSize(28);
        root.addView(title);

        TextView about = new TextView(this);
        about.setText("Shows the card you are looking at in Master Duel (YgoMaster) on the Thor's bottom screen. "
                + "It appears while the game is running and hides when it closes. The game keeps the controller.");
        about.setTextColor(0xFFB8C2D9);
        about.setTextSize(16);
        about.setPadding(0, (int) (12 * dp), 0, (int) (20 * dp));
        root.addView(about);

        status = new TextView(this);
        status.setTextColor(0xFFE8C547);
        status.setTextSize(16);
        status.setPadding(0, 0, 0, (int) (16 * dp));
        root.addView(status);

        permission = new Button(this);
        permission.setText("Allow display over other apps");
        permission.setOnClickListener(v -> startActivity(new Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION,
                Uri.parse("package:" + getPackageName()))));
        root.addView(permission);

        toggle = new Button(this);
        toggle.setOnClickListener(v -> {
            boolean on = !CompanionService.running;
            setEnabled(this, on);
            Intent i = new Intent(this, CompanionService.class);
            if (on) {
                startForegroundService(i);
            } else {
                stopService(i);
            }
            toggle.postDelayed(this::refresh, 300);
        });
        root.addView(toggle);

        setContentView(root);
        if (b == null && isEnabled(this) && !CompanionService.running && Settings.canDrawOverlays(this)) {
            startForegroundService(new Intent(this, CompanionService.class));
        }
    }

    @Override
    protected void onResume() {
        super.onResume();
        refresh();
    }

    void refresh() {
        boolean canDraw = Settings.canDrawOverlays(this);
        permission.setEnabled(!canDraw);
        permission.setText(canDraw ? "Overlay permission granted" : "Allow display over other apps");
        toggle.setText(CompanionService.running ? "Stop companion" : "Start companion");
        toggle.setEnabled(canDraw);
        status.setText(!canDraw ? "Needs the overlay permission first."
                : !CompanionService.running ? "Stopped."
                : CompanionService.gameConnected ? "Running, Master Duel connected."
                : "Running, waiting for Master Duel.");
    }
}
