package dev.renae.duelcompanion;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;

/** Starts the companion after a reboot or an app update if the user had it enabled. */
public class BootReceiver extends BroadcastReceiver {
    @Override
    public void onReceive(Context context, Intent intent) {
        String a = intent.getAction();
        boolean ours = Intent.ACTION_BOOT_COMPLETED.equals(a) || Intent.ACTION_MY_PACKAGE_REPLACED.equals(a);
        if (ours && MainActivity.isEnabled(context) && android.provider.Settings.canDrawOverlays(context)) {
            context.startForegroundService(new Intent(context, CompanionService.class));
        }
    }
}
