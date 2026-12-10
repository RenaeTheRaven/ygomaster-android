package dev.renae.duelcompanion;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.app.Service;
import android.content.Context;
import android.content.Intent;
import android.graphics.PixelFormat;
import android.hardware.display.DisplayManager;
import android.os.Handler;
import android.os.IBinder;
import android.os.Looper;
import android.provider.Settings;
import android.util.Log;
import android.view.Display;
import android.view.WindowManager;

import org.json.JSONObject;

import java.io.BufferedReader;
import java.io.InputStreamReader;
import java.net.InetAddress;
import java.net.ServerSocket;
import java.net.Socket;
import java.nio.charset.StandardCharsets;

/**
 * Listens on 127.0.0.1:47290 for the YgoMaster client running inside Master Duel and shows what it sends
 * on the second (bottom) screen. The overlay window is not focusable, so the game keeps the controller
 * and keyboard focus; it is only shown while the game is connected.
 */
public class CompanionService extends Service {
    static final String TAG = "DuelCompanion";
    static final int PORT = 47290;
    static final String CHANNEL = "companion";
    static final String ACTION_STOP = "dev.renae.duelcompanion.STOP";
    static final String ACTION_TOGGLE = "dev.renae.duelcompanion.TOGGLE";

    static volatile boolean running;
    static volatile boolean gameConnected;

    final Handler main = new Handler(Looper.getMainLooper());
    ServerSocket server;
    Thread serverThread;
    WindowManager overlayWm;
    CompanionView view;
    boolean hiddenByUser;

    final Runnable hideAfterDisconnect = () -> {
        if (!gameConnected) {
            removeOverlay();
        }
    };

    @Override
    public void onCreate() {
        super.onCreate();
        running = true;
        NotificationManager nm = getSystemService(NotificationManager.class);
        nm.createNotificationChannel(new NotificationChannel(CHANNEL, "Duel Companion", NotificationManager.IMPORTANCE_LOW));
        startForeground(1, buildNotification("Waiting for Master Duel"));
        serverThread = new Thread(this::serve, "companion-server");
        serverThread.start();
    }

    @Override
    public int onStartCommand(Intent intent, int flags, int startId) {
        if (intent != null && ACTION_STOP.equals(intent.getAction())) {
            stopSelf();
            return START_NOT_STICKY;
        }
        if (intent != null && ACTION_TOGGLE.equals(intent.getAction())) {
            hiddenByUser = !hiddenByUser;
            if (hiddenByUser) {
                removeOverlay();
            } else if (gameConnected) {
                showOverlay();
            }
            updateNotification();
        }
        return START_STICKY;
    }

    @Override
    public void onDestroy() {
        running = false;
        gameConnected = false;
        try {
            if (server != null) server.close();
        } catch (Exception ignored) {
        }
        main.removeCallbacksAndMessages(null);
        removeOverlay();
        super.onDestroy();
    }

    @Override
    public IBinder onBind(Intent intent) {
        return null;
    }

    Notification buildNotification(String text) {
        PendingIntent open = PendingIntent.getActivity(this, 0, new Intent(this, MainActivity.class), PendingIntent.FLAG_IMMUTABLE);
        PendingIntent toggle = PendingIntent.getService(this, 1,
                new Intent(this, CompanionService.class).setAction(ACTION_TOGGLE), PendingIntent.FLAG_IMMUTABLE);
        PendingIntent stop = PendingIntent.getService(this, 2,
                new Intent(this, CompanionService.class).setAction(ACTION_STOP), PendingIntent.FLAG_IMMUTABLE);
        return new Notification.Builder(this, CHANNEL)
                .setSmallIcon(R.drawable.ic_launcher)
                .setContentTitle("Duel Companion")
                .setContentText(text)
                .setContentIntent(open)
                .setOngoing(true)
                .addAction(new Notification.Action.Builder(null, hiddenByUser ? "Show" : "Hide", toggle).build())
                .addAction(new Notification.Action.Builder(null, "Stop", stop).build())
                .build();
    }

    void updateNotification() {
        String text = !gameConnected ? "Waiting for Master Duel"
                : hiddenByUser ? "Connected (hidden)" : "Connected";
        getSystemService(NotificationManager.class).notify(1, buildNotification(text));
    }

    // ---- socket ----

    void serve() {
        try {
            server = new ServerSocket(PORT, 1, InetAddress.getByName("127.0.0.1"));
            server.setReuseAddress(true);
        } catch (Exception e) {
            Log.e(TAG, "listen failed", e);
            return;
        }
        while (running) {
            try (Socket s = server.accept()) {
                s.setSoTimeout(20000); // the game pings every 5 s
                BufferedReader in = new BufferedReader(new InputStreamReader(s.getInputStream(), StandardCharsets.UTF_8));
                String line;
                while ((line = in.readLine()) != null) {
                    handleLine(line);
                }
            } catch (Exception e) {
                if (running) Log.i(TAG, "connection ended: " + e);
            }
            main.post(() -> {
                gameConnected = false;
                updateNotification();
                main.removeCallbacks(hideAfterDisconnect);
                main.postDelayed(hideAfterDisconnect, 2000);
            });
        }
    }

    void handleLine(String line) {
        final JSONObject msg;
        try {
            msg = new JSONObject(line);
        } catch (Exception e) {
            Log.w(TAG, "bad line: " + line);
            return;
        }
        String type = msg.optString("type");
        if (type.equals("ping")) {
            return;
        }
        main.post(() -> {
            if (!gameConnected) {
                gameConnected = true;
                main.removeCallbacks(hideAfterDisconnect);
                updateNotification();
            }
            if (!hiddenByUser) {
                showOverlay();
            }
            if (view != null) {
                view.onMessage(msg);
            } else {
                pending = msg;
            }
        });
    }

    JSONObject pending;

    // ---- overlay on the second screen ----

    static Display findCompanionDisplay(Context ctx) {
        DisplayManager dm = ctx.getSystemService(DisplayManager.class);
        Display[] presentation = dm.getDisplays(DisplayManager.DISPLAY_CATEGORY_PRESENTATION);
        if (presentation.length > 0) {
            return presentation[0];
        }
        for (Display d : dm.getDisplays()) {
            if (d.getDisplayId() != Display.DEFAULT_DISPLAY) {
                return d;
            }
        }
        return null;
    }

    void showOverlay() {
        if (view != null) {
            return;
        }
        if (!Settings.canDrawOverlays(this)) {
            Log.w(TAG, "no overlay permission");
            return;
        }
        Display d = findCompanionDisplay(this);
        if (d == null) {
            Log.w(TAG, "no second display");
            return;
        }
        Context wctx = createDisplayContext(d).createWindowContext(WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY, null);
        overlayWm = wctx.getSystemService(WindowManager.class);
        view = new CompanionView(wctx, () -> {
            hiddenByUser = true;
            removeOverlay();
            updateNotification();
        });
        WindowManager.LayoutParams lp = new WindowManager.LayoutParams(
                WindowManager.LayoutParams.MATCH_PARENT,
                WindowManager.LayoutParams.MATCH_PARENT,
                WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
                WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE
                        | WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN
                        | WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON,
                PixelFormat.OPAQUE);
        lp.setTitle("DuelCompanion");
        overlayWm.addView(view, lp);
        if (pending != null) {
            view.onMessage(pending);
            pending = null;
        }
    }

    void removeOverlay() {
        if (view != null) {
            try {
                overlayWm.removeView(view);
            } catch (Exception ignored) {
            }
            view = null;
        }
    }
}
