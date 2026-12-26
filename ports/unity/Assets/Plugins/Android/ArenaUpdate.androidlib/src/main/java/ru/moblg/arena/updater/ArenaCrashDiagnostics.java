package ru.moblg.arena.updater;

import android.app.ActivityManager;
import android.app.ApplicationExitInfo;
import android.content.Context;
import android.content.SharedPreferences;
import android.os.Build;
import android.os.Debug;
import android.os.Process;
import android.util.Log;
import org.json.JSONObject;
import java.util.List;
import java.util.concurrent.ArrayBlockingQueue;
import java.util.concurrent.ThreadPoolExecutor;
import java.util.concurrent.TimeUnit;

/** Local-only QA diagnostics. No trace, message, account, or network collection. */
public final class ArenaCrashDiagnostics {
    private static final String TAG = "ArenaCrashDiag";
    private static final String PREFS = "arena_crash_diagnostics_v1";
    private static final String PACKAGE = "ru.moblg.arena.unityqa";
    private static final long HISTORY_WINDOW = 7L * 24 * 60 * 60 * 1000;
    private static final ThreadPoolExecutor WORKER = new ThreadPoolExecutor(
            1, 1, 0, TimeUnit.MILLISECONDS, new ArrayBlockingQueue<>(4),
            task -> { Thread t = new Thread(task, TAG); t.setDaemon(true); return t; },
            new ThreadPoolExecutor.DiscardPolicy());
    private static Context app;
    private static String build = "unknown";
    private static long started;
    private static volatile String report = "";
    private ArenaCrashDiagnostics() {}

    public static synchronized void begin(Context context, String version) {
        if (context == null || app != null || !PACKAGE.equals(context.getPackageName())) return;
        app = context.getApplicationContext();
        build = version != null && version.matches("0\\.1\\.[0-9]{1,10}") ? version : "unknown";
        started = System.currentTimeMillis();
        WORKER.execute(() -> {
            try {
                SharedPreferences prefs = app.getSharedPreferences(PREFS, Context.MODE_PRIVATE);
                String nextReport = prefs.getString("last_exit", "");
                long priorStart = prefs.getLong("started", 0);
                int priorPid = prefs.getInt("pid", -1);
                if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R && priorStart <= started) {
                    try {
                        JSONObject exit = readExit(prefs, priorStart, priorPid);
                        if (exit != null) nextReport = exit.toString();
                    } catch (Exception e) { Log.w(TAG, "Exit history unavailable"); }
                }
                // Rotate only after collecting the previous process marker.
                prefs.edit().putLong("started", started).putInt("pid", Process.myPid())
                    .putString("build", build).putString("checkpoint", "").commit();
                report = nextReport;
                if (!report.isEmpty()) Log.i(TAG, report);
            } catch (Exception e) { Log.w(TAG, "Local exit diagnostics unavailable"); }
        });
    }

    @android.annotation.TargetApi(Build.VERSION_CODES.R)
    private static JSONObject readExit(SharedPreferences prefs, long priorStart, int priorPid) throws Exception {
        ActivityManager manager = (ActivityManager) app.getSystemService(Context.ACTIVITY_SERVICE);
        if (manager == null) return null;
        List<ApplicationExitInfo> exits = manager.getHistoricalProcessExitReasons(PACKAGE, 0, 16);
        long previouslyCollected = prefs.getLong("collected_exit_ms", 0);
        for (ApplicationExitInfo exit : exits) {
            long stamp = exit.getTimestamp();
            if (!PACKAGE.equals(exit.getProcessName()) || stamp <= previouslyCollected ||
                stamp < started - HISTORY_WINDOW || stamp > started ||
                (priorStart > 0 && (stamp < priorStart || exit.getPid() != priorPid))) continue;
            JSONObject result = new JSONObject();
            result.put("schema", 1);
            // Do not infer the version for app deaths before marker instrumentation.
            result.put("previousVersion", priorStart > 0 ? prefs.getString("build", "unknown") : "unknown");
            result.put("matchedPreviousMarker", priorStart > 0);
            result.put("reason", exit.getReason());
            result.put("exitStatus", exit.getStatus());
            result.put("importance", exit.getImportance());
            result.put("exitAgeSecondsAtCollection", Math.max(0, (started - stamp) / 1000));
            // Android's last available sample, not the exact memory at death.
            result.put("exitSamplePssKiB", exit.getPss());
            result.put("exitSampleRssKiB", exit.getRss());
            String checkpoint = priorStart > 0 ? prefs.getString("checkpoint", "") : "";
            result.put("hasCheckpoint", !checkpoint.isEmpty());
            if (!checkpoint.isEmpty()) result.put("checkpoint", new JSONObject(checkpoint));
            prefs.edit().putLong("collected_exit_ms", stamp)
                .putString("last_exit", result.toString()).commit();
            return result;
        }
        return null;
    }

    public static void checkpoint(String phase, int exceptions, int errors, int lowMemorySignals) {
        if (app == null) return;
        final String safePhase;
        switch (phase == null ? "" : phase) {
            case "boot": case "gameplay": case "stress": case "pause": case "quit":
                safePhase = phase; break;
            default: safePhase = "unknown"; break;
        }
        WORKER.execute(() -> {
            try {
                JSONObject data = new JSONObject();
                data.put("phase", safePhase);
                data.put("secondsSinceStart", Math.max(0, (System.currentTimeMillis() - started) / 1000));
                data.put("managedExceptions", Math.max(0, exceptions));
                data.put("managedErrors", Math.max(0, errors));
                data.put("unityLowMemorySignals", Math.max(0, lowMemorySignals));
                data.put("processPssKiB", Debug.getPss());
                data.put("nativeHeapAllocatedBytes", Debug.getNativeHeapAllocatedSize());
                ActivityManager manager = (ActivityManager) app.getSystemService(Context.ACTIVITY_SERVICE);
                if (manager != null) {
                    ActivityManager.MemoryInfo m = new ActivityManager.MemoryInfo();
                    manager.getMemoryInfo(m);
                    data.put("deviceAvailableMemoryBytes", m.availMem);
                    data.put("deviceLowMemory", m.lowMemory);
                }
                app.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit()
                    .putString("checkpoint", data.toString()).commit();
            } catch (Exception e) { /* Diagnostic failures never alter gameplay. */ }
        });
    }

    /** Latest sanitized local exit report; only Unity's strict QA DTO may upload it. */
    public static String lastExitReport() { return report; }
}
