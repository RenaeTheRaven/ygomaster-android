package dev.renae.duelcompanion;

import android.app.Activity;
import android.app.Presentation;
import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.hardware.display.DisplayManager;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.util.Base64;
import android.util.Log;
import android.view.Display;
import android.view.WindowManager;

import org.json.JSONObject;

import java.nio.charset.StandardCharsets;

/**
 * Entry point of companion.dex, loaded into Master Duel by libygomaster.so. Shows {@link CompanionView} on the
 * second (bottom) screen as a Presentation of the game's own activity: no separate app, service or overlay
 * permission. The window never takes focus, so the controller stays with the game; touches on the bottom screen go
 * to the companion.
 */
public final class Companion {
    static final String TAG = "DuelCompanion";
    /** Test switch: behave as on a single-screen device. */
    static final boolean FORCE_SINGLE_SCREEN = false;

    static Handler main;
    static Activity activity;
    static Host host;
    static CompanionView view;
    static final java.util.ArrayDeque<Object[]> backlog = new java.util.ArrayDeque<>();

    private Companion() {
    }

    /** Called once by the native side (any thread) with Unity's activity. */
    public static void start(Activity a) {
        activity = a;
        main = new Handler(Looper.getMainLooper());
        main.post(() -> {
            Dpad.install(a.getWindow());
            DisplayManager dm = a.getSystemService(DisplayManager.class);
            dm.registerDisplayListener(new DisplayManager.DisplayListener() {
                @Override
                public void onDisplayAdded(int id) {
                    attach();
                }

                @Override
                public void onDisplayRemoved(int id) {
                    if (host != null && host.getDisplay().getDisplayId() == id) {
                        detach();
                    }
                }

                @Override
                public void onDisplayChanged(int id) {
                }
            }, main);
            attach();
        });
    }

    /** One JSON line from the game (called on the game's sender thread). */
    public static void post(byte[] utf8) {
        final JSONObject msg;
        try {
            msg = new JSONObject(new String(utf8, StandardCharsets.UTF_8));
        } catch (Exception e) {
            Log.w(TAG, "bad message", e);
            return;
        }
        // decode artwork here, off the UI thread
        final Bitmap art;
        if ("art".equals(msg.optString("type"))) {
            Bitmap b = null;
            try {
                byte[] jpg = Base64.decode(msg.optString("jpg"), Base64.DEFAULT);
                b = BitmapFactory.decodeByteArray(jpg, 0, jpg.length);
            } catch (Exception ignored) {
            }
            if (b == null) return;
            art = b;
        } else {
            art = null;
        }
        main.post(() -> deliver(msg, art));
    }

    /** A card the player tapped; the game answers with a "card" line. */
    static native void nativeRequest(int cardId);

    /** Tells the game whether the companion is on a second screen (if not, the game skips all companion work). */
    static native void nativeSetActive(boolean active);

    static void setActive(boolean on) {
        try {
            nativeSetActive(on);
        } catch (Throwable t) {
            Log.w(TAG, "setActive", t);
        }
    }

    static void deliver(JSONObject msg, Bitmap art) {
        if (view == null) {
            backlog.add(new Object[]{msg, art});
            while (backlog.size() > 40) backlog.poll();
            return;
        }
        if (art != null) {
            view.onArt(msg.optInt("id"), art);
        } else {
            view.onMessage(msg);
        }
    }

    static Display findDisplay(Context ctx) {
        DisplayManager dm = ctx.getSystemService(DisplayManager.class);
        Display[] presentation = dm.getDisplays(DisplayManager.DISPLAY_CATEGORY_PRESENTATION);
        if (presentation.length > 0) return presentation[0];
        for (Display d : dm.getDisplays()) {
            if (d.getDisplayId() != Display.DEFAULT_DISPLAY) return d;
        }
        return null;
    }

    static void attach() {
        if (host != null || activity == null || activity.isFinishing()) return;
        Display d = findDisplay(activity);
        if (d == null || FORCE_SINGLE_SCREEN) {
            Log.i(TAG, "single screen: companion stays off (shows up if a second screen appears)");
            setActive(false);
            return;
        }
        try {
            host = new Host(activity, d);
            host.show();
            Log.i(TAG, "showing on display " + d.getDisplayId());
            setActive(true);
        } catch (Exception e) {
            Log.e(TAG, "can't show on display " + d.getDisplayId(), e);
            host = null;
            view = null;
            setActive(false);
        }
    }

    static void detach() {
        if (host != null) {
            try {
                host.dismiss();
            } catch (Exception ignored) {
            }
        }
        host = null;
        view = null;
        setActive(false);
    }

    static final class Host extends Presentation {
        Host(Activity outer, Display display) {
            super(outer, display);
        }

        @Override
        protected void onCreate(Bundle savedInstanceState) {
            super.onCreate(savedInstanceState);
            getWindow().addFlags(WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE
                    | WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
            CompanionView v = new CompanionView(getContext(), id -> {
                try {
                    nativeRequest(id);
                } catch (Throwable t) {
                    Log.w(TAG, "request", t);
                }
            });
            setContentView(v);
            view = v;
            while (!backlog.isEmpty()) {
                Object[] m = backlog.poll();
                deliver((JSONObject) m[0], (Bitmap) m[1]);
            }
        }

        @Override
        public void onDisplayRemoved() {
            super.onDisplayRemoved();
            host = null;
            view = null;
            setActive(false);
        }
    }
}
