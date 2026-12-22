package ru.moblg.arena.updater;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;

/** Only the explicit PackageInstaller PendingIntent can reach the private receiver. */
public final class ArenaInstallReceiver extends BroadcastReceiver {
    @Override public void onReceive(Context context, Intent intent) {
        ArenaUpdater.onInstallResult(context, intent);
    }
}
