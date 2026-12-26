package ru.moblg.arena.updater;

import android.app.Activity;
import android.app.PendingIntent;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageInfo;
import android.content.pm.PackageInstaller;
import android.content.pm.PackageManager;
import android.content.pm.Signature;
import android.net.Uri;
import android.os.Build;
import android.os.SystemClock;
import android.provider.Settings;
import android.util.Log;

import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.URL;
import java.net.URI;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.util.Arrays;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

import javax.net.ssl.HttpsURLConnection;

/**
 * Direct-distribution QA updates. No background installation, no redirects,
 * no external-storage permission, no custom trust manager, no alternate package.
 */
public final class ArenaUpdater {
    private static final String TAG = "ArenaUpdate";
    private static final String INSTALL_ACTION = "ru.moblg.arena.unityqa.INSTALL_RESULT";
    private static final String STORE = "arena_updater";
    private static final String SESSION = "session_id";
    private static final long CHECK_INTERVAL_MS = 6L * 60L * 60L * 1000L;
    private static final int MAX_MANIFEST_BYTES = 16384;
    private static final ExecutorService IO = Executors.newSingleThreadExecutor();
    private static volatile String state = "IDLE";
    private static volatile int progress;
    private static volatile UpdateContract manifest;
    private static volatile String channel;
    private static volatile File verifiedApk;
    private static volatile Intent confirmation;
    private static long lastCheck = -CHECK_INTERVAL_MS;

    private ArenaUpdater() {}

    public static String snapshot() {
        UpdateContract update = manifest;
        return state + ";" + (update == null ? "" : update.versionName) + ";" + progress;
    }

    private static boolean ours(Context c) {
        return c != null && UpdateContract.PACKAGE.equals(c.getPackageName());
    }

    private static boolean busy() {
        return state.equals("CHECKING") || state.equals("DOWNLOADING") ||
                state.equals("VERIFYING") || state.equals("INSTALLING") ||
                state.equals("CONFIRM") || state.equals("WAITING");
    }

    public static synchronized void check(Activity activity, boolean force, String token) {
        if (!ours(activity) || busy() || state.equals("READY") || state.equals("PERMISSION")) return;
        final String origin;
        try { origin = UpdateContract.channelOrigin(token); }
        catch (IllegalArgumentException e) { state = "UNAVAILABLE"; return; }
        long now = SystemClock.elapsedRealtime();
        if (!force && now - lastCheck < CHECK_INTERVAL_MS) return;
        lastCheck = now;
        final Context app = activity.getApplicationContext();
        state = "CHECKING";
        manifest = null;
        channel = token;
        progress = 0;
        IO.execute(() -> {
            try {
                // A restart may leave a session awaiting approval. Abandon only
                // the one this updater recorded, never other installation sessions.
                int stale = app.getSharedPreferences(STORE, Context.MODE_PRIVATE).getInt(SESSION, -1);
                if (stale != -1) {
                    try { app.getPackageManager().getPackageInstaller().abandonSession(stale); }
                    catch (RuntimeException ignored) {}
                    app.getSharedPreferences(STORE, Context.MODE_PRIVATE).edit().remove(SESSION).apply();
                }
                PackageInfo installed = packageInfo(app, null);
                HttpsURLConnection connection = connect(origin + "manifest.json");
                byte[] json;
                try (InputStream input = connection.getInputStream()) {
                    ByteArrayOutputStream output = new ByteArrayOutputStream();
                    byte[] buf = new byte[4096];
                    for (int n; (n = input.read(buf)) != -1; ) {
                        if (output.size() + n > MAX_MANIFEST_BYTES)
                            throw new IllegalArgumentException("Manifest exceeds limit");
                        output.write(buf, 0, n);
                    }
                    json = output.toByteArray();
                } finally { connection.disconnect(); }
                JSONObject obj = new JSONObject(new String(json, StandardCharsets.UTF_8));
                UpdateContract update = new UpdateContract(integer(obj, "schema"), string(obj, "packageId"),
                        integer(obj, "versionCode"), string(obj, "versionName"), string(obj, "commit"),
                        integer(obj, "size"), string(obj, "sha256"), string(obj, "apk"));
                manifest = update;
                state = update.isNewerThan(code(installed)) ? "AVAILABLE" : "CURRENT";
            } catch (Exception e) {
                manifest = null;
                state = "UNAVAILABLE"; // Offline matches are never blocked.
                Log.w(TAG, "Update check unavailable: " + e.getClass().getSimpleName());
            }
        });
    }

    private static long integer(JSONObject object, String key) throws Exception {
        Object value = object.get(key);
        if (!(value instanceof Integer) && !(value instanceof Long))
            throw new IllegalArgumentException("Manifest integer expected");
        return ((Number)value).longValue();
    }

    private static String string(JSONObject object, String key) throws Exception {
        Object value = object.get(key);
        if (!(value instanceof String)) throw new IllegalArgumentException("Manifest string expected");
        return (String)value;
    }

    private static HttpsURLConnection connect(String fixedUrl) throws Exception {
        URL url = URI.create(fixedUrl).toURL();
        if (!"https".equals(url.getProtocol()) || !"moblg.ru".equals(url.getHost()) ||
                !url.getPath().startsWith("/arena-updates/") || url.getPort() != -1 ||
                url.getUserInfo() != null || url.getQuery() != null || url.getRef() != null)
            throw new IllegalArgumentException("Unexpected Arena update origin");
        HttpsURLConnection c = (HttpsURLConnection) url.openConnection();
        c.setConnectTimeout(15000);
        c.setReadTimeout(20000);
        c.setInstanceFollowRedirects(false);
        c.setUseCaches(false);
        c.setRequestProperty("Accept-Encoding", "identity");
        try {
            if (c.getResponseCode() != 200)
                throw new IllegalStateException("Arena update HTTP error");
            return c;
        } catch (Exception e) {
            c.disconnect();
            throw e;
        }
    }

    @SuppressWarnings("deprecation")
    private static PackageInfo packageInfo(Context app, String path) throws Exception {
        PackageManager pm = app.getPackageManager();
        int flags = Build.VERSION.SDK_INT >= 28 ?
                PackageManager.GET_SIGNING_CERTIFICATES : PackageManager.GET_SIGNATURES;
        PackageInfo info = path == null ? pm.getPackageInfo(UpdateContract.PACKAGE, flags) :
                pm.getPackageArchiveInfo(path, flags);
        if (info == null) throw new IllegalArgumentException("Invalid APK");
        return info;
    }

    @SuppressWarnings("deprecation")
    private static long code(PackageInfo info) {
        return Build.VERSION.SDK_INT >= 28 ? info.getLongVersionCode() : info.versionCode;
    }

    @SuppressWarnings("deprecation")
    private static String[] signers(PackageInfo info) throws Exception {
        Signature[] sigs = Build.VERSION.SDK_INT >= 28 ?
                (info.signingInfo == null ? null : info.signingInfo.getApkContentsSigners()) : info.signatures;
        if (sigs == null || sigs.length == 0) throw new IllegalArgumentException("No APK signature");
        String[] result = new String[sigs.length];
        for (int i = 0; i < sigs.length; i++)
            result[i] = hex(MessageDigest.getInstance("SHA-256").digest(sigs[i].toByteArray()));
        Arrays.sort(result);
        return result;
    }

    private static String hex(byte[] data) {
        final char[] table = "0123456789abcdef".toCharArray();
        char[] result = new char[data.length * 2];
        for (int i = 0; i < data.length; i++) {
            result[i * 2] = table[(data[i] >>> 4) & 15];
            result[i * 2 + 1] = table[data[i] & 15];
        }
        return new String(result);
    }

    private static void verifyArchive(Context app, File apk, UpdateContract update) throws Exception {
        if (apk.length() != update.size) throw new IllegalArgumentException("APK size mismatch");
        MessageDigest hash = MessageDigest.getInstance("SHA-256");
        try (FileInputStream in = new FileInputStream(apk)) {
            byte[] buf = new byte[65536];
            for (int n; (n = in.read(buf)) != -1;) hash.update(buf, 0, n);
        }
        if (!MessageDigest.isEqual(hex(hash.digest()).getBytes(StandardCharsets.US_ASCII),
                update.sha256.getBytes(StandardCharsets.US_ASCII)))
            throw new IllegalArgumentException("APK hash mismatch");
        PackageInfo installed = packageInfo(app, null);
        PackageInfo archive = packageInfo(app, apk.getAbsolutePath());
        if (!UpdateContract.PACKAGE.equals(archive.packageName) ||
                code(archive) != update.versionCode || !update.versionName.equals(archive.versionName) ||
                !update.isNewerThan(code(installed)) ||
                !Arrays.equals(signers(installed), signers(archive)))
            throw new IllegalArgumentException("APK package, version or signer mismatch");
    }

    public static synchronized void download(Activity activity) {
        if (!ours(activity) || !state.equals("AVAILABLE") || manifest == null) return;
        final UpdateContract update = manifest;
        final String token = channel;
        final Context app = activity.getApplicationContext();
        state = "DOWNLOADING";
        progress = 0;
        verifiedApk = null;
        IO.execute(() -> {
            File dir = new File(app.getCacheDir(), "arena-updater");
            File part = new File(dir, "pending.part.apk");
            File complete = new File(dir, "pending.apk");
            try {
                if (!dir.exists() && !dir.mkdirs()) throw new IllegalStateException("Cannot create update cache");
                if (complete.exists() && !complete.delete()) throw new IllegalStateException("Cannot clear update");
                if (part.exists() && !part.delete()) throw new IllegalStateException("Cannot clear partial update");
                if (dir.getUsableSpace() < update.size + 16 * 1024 * 1024L)
                    throw new IllegalStateException("Not enough storage");
                HttpsURLConnection connection = connect(update.downloadUrl(token));
                try (InputStream in = connection.getInputStream(); FileOutputStream out = new FileOutputStream(part)) {
                    String declared = connection.getHeaderField("Content-Length");
                    if (declared != null && Long.parseLong(declared) != update.size)
                        throw new IllegalArgumentException("Unexpected HTTP APK length");
                    byte[] buf = new byte[65536];
                    long count = 0;
                    for (int n; (n = in.read(buf)) != -1;) {
                        count += n;
                        if (count > update.size) throw new IllegalArgumentException("APK exceeds declared size");
                        out.write(buf, 0, n);
                        progress = (int)(100L * count / update.size);
                    }
                    if (count != update.size) throw new IllegalArgumentException("Incomplete APK");
                    out.getFD().sync();
                } finally { connection.disconnect(); }
                state = "VERIFYING";
                verifyArchive(app, part, update);
                if (!part.renameTo(complete)) throw new IllegalStateException("Cannot finalize APK");
                verifiedApk = complete;
                state = "READY";
                progress = 100;
            } catch (Exception e) {
                part.delete();
                complete.delete();
                verifiedApk = null;
                state = "FAILED";
                Log.w(TAG, "Update download rejected: " + e.getClass().getSimpleName());
            }
        });
    }

    public static synchronized void install(Activity activity) {
        if (!ours(activity) || !(state.equals("READY") || state.equals("PERMISSION")) ||
                verifiedApk == null || manifest == null) return;
        boolean canInstall;
        try { canInstall = Build.VERSION.SDK_INT < 26 || activity.getPackageManager().canRequestPackageInstalls(); }
        catch (RuntimeException e) { state = "FAILED"; return; }
        if (!canInstall) {
            state = "PERMISSION";
            activity.runOnUiThread(() -> {
                try {
                    activity.startActivity(new Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES,
                            Uri.parse("package:" + UpdateContract.PACKAGE)));
                } catch (RuntimeException e) { state = "READY"; }
            });
            return;
        }
        final Context app = activity.getApplicationContext();
        final File apk = verifiedApk;
        final UpdateContract update = manifest;
        state = "INSTALLING";
        IO.execute(() -> {
            PackageInstaller installer = app.getPackageManager().getPackageInstaller();
            int sessionId = -1;
            try {
                verifyArchive(app, apk, update);
                PackageInstaller.SessionParams params = new PackageInstaller.SessionParams(
                        PackageInstaller.SessionParams.MODE_FULL_INSTALL);
                params.setAppPackageName(UpdateContract.PACKAGE);
                params.setSize(update.size);
                if (Build.VERSION.SDK_INT >= 31)
                    params.setRequireUserAction(PackageInstaller.SessionParams.USER_ACTION_REQUIRED);
                sessionId = installer.createSession(params);
                if (!app.getSharedPreferences(STORE, Context.MODE_PRIVATE).edit()
                        .putInt(SESSION, sessionId).commit())
                    throw new IllegalStateException("Cannot persist install session");
                try (PackageInstaller.Session session = installer.openSession(sessionId);
                     FileInputStream in = new FileInputStream(apk)) {
                    try (OutputStream out = session.openWrite("base.apk", 0, update.size)) {
                        byte[] buf = new byte[65536];
                        for (int n; (n = in.read(buf)) != -1;) out.write(buf, 0, n);
                        session.fsync(out);
                    }
                    Intent result = new Intent(app, ArenaInstallReceiver.class).setAction(INSTALL_ACTION);
                    int flags = PendingIntent.FLAG_UPDATE_CURRENT;
                    if (Build.VERSION.SDK_INT >= 31) flags |= PendingIntent.FLAG_MUTABLE;
                    PendingIntent pending = PendingIntent.getBroadcast(app, sessionId, result, flags);
                    session.commit(pending.getIntentSender());
                }
            } catch (Exception e) {
                if (sessionId != -1) {
                    try { installer.abandonSession(sessionId); } catch (RuntimeException ignored) {}
                }
                app.getSharedPreferences(STORE, Context.MODE_PRIVATE).edit().remove(SESSION).apply();
                state = "FAILED";
                Log.w(TAG, "Update installation failed: " + e.getClass().getSimpleName());
            }
        });
    }

    @SuppressWarnings("deprecation")
    static synchronized void onInstallResult(Context context, Intent result) {
        if (!ours(context) || result == null || !INSTALL_ACTION.equals(result.getAction())) return;
        int session = result.getIntExtra(PackageInstaller.EXTRA_SESSION_ID, -1);
        int expected = context.getSharedPreferences(STORE, Context.MODE_PRIVATE).getInt(SESSION, -1);
        if (session == -1 || session != expected) return;
        int status = result.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE);
        if (status == PackageInstaller.STATUS_PENDING_USER_ACTION) {
            confirmation = result.getParcelableExtra(Intent.EXTRA_INTENT);
            state = confirmation != null ? "CONFIRM" : "FAILED";
            return;
        }
        confirmation = null;
        context.getSharedPreferences(STORE, Context.MODE_PRIVATE).edit().remove(SESSION).apply();
        if (verifiedApk != null) verifiedApk.delete();
        verifiedApk = null;
        state = status == PackageInstaller.STATUS_SUCCESS ? "CURRENT" : "FAILED";
    }

    public static synchronized void confirm(Activity activity) {
        if (!ours(activity) || !state.equals("CONFIRM") || confirmation == null) return;
        final Intent intent = confirmation;
        state = "WAITING";
        activity.runOnUiThread(() -> {
            try { activity.startActivity(intent); }
            catch (RuntimeException e) { state = "CONFIRM"; }
        });
    }
}
