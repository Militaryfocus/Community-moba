package ru.moblg.arena.updater;

import java.util.regex.Pattern;

/** Fail closed: this updater only understands the canonical QA game channel. */
public final class UpdateContract {
    public static final String PACKAGE = "ru.moblg.arena.unityqa";
    public static final String ORIGIN = "https://moblg.ru/arena-updates/";
    private static final Pattern CHANNEL = Pattern.compile("[0-9a-f]{32}");
    public static final long MAX_BYTES = 512L * 1024 * 1024;
    private static final Pattern HEX40 = Pattern.compile("[0-9a-f]{40}");
    private static final Pattern HEX64 = Pattern.compile("[0-9a-f]{64}");
    private static final Pattern VERSION = Pattern.compile("[0-9]{1,6}\\.[0-9]{1,6}\\.[0-9]{1,10}");

    public final long versionCode;
    public final String versionName;
    public final String commit;
    public final long size;
    public final String sha256;
    public final String apk;

    public UpdateContract(long schema, String packageId, long versionCode, String versionName,
                          String commit, long size, String sha256, String apk) {
        if (schema != 1L || !PACKAGE.equals(packageId) || versionCode < 1L || versionCode > 2100000000L ||
                versionName == null || !VERSION.matcher(versionName).matches() ||
                commit == null || !HEX40.matcher(commit).matches() ||
                size <= 0L || size > MAX_BYTES || sha256 == null || !HEX64.matcher(sha256).matches())
            throw new IllegalArgumentException("Invalid Arena update manifest");
        String expected = "arena-qa-" + versionCode + "-" + commit.substring(0, 12) + ".apk";
        if (!expected.equals(apk))
            throw new IllegalArgumentException("Unexpected Arena APK path");
        this.versionCode = versionCode;
        this.versionName = versionName;
        this.commit = commit;
        this.size = size;
        this.sha256 = sha256;
        this.apk = expected;
    }

    public boolean isNewerThan(long installedCode) { return versionCode > installedCode; }
    public static String channelOrigin(String token) {
        if (token == null || !CHANNEL.matcher(token).matches())
            throw new IllegalArgumentException("Invalid Arena update channel");
        return ORIGIN + token + "/";
    }
    public String downloadUrl(String token) { return channelOrigin(token) + apk; }
}
