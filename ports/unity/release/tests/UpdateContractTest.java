import ru.moblg.arena.updater.UpdateContract;

public final class UpdateContractTest {
    private static int checks;
    private static final String COMMIT = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static final String HASH = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private static final String TOKEN = "0123456789abcdef0123456789abcdef";

    private static void check(boolean value) {
        if (!value) throw new AssertionError("contract regression " + checks);
        checks++;
    }

    private static void rejects(Runnable action) {
        try {
            action.run();
            throw new AssertionError("malformed update accepted");
        } catch (IllegalArgumentException expected) { checks++; }
    }

    private static UpdateContract item(long schema, String pkg, long code, String version,
                                       String commit, long size, String hash, String apk) {
        return new UpdateContract(schema, pkg, code, version, commit, size, hash, apk);
    }

    public static void main(String[] args) {
        String name = "arena-qa-100-aaaaaaaaaaaa.apk";
        UpdateContract good = item(1, UpdateContract.PACKAGE, 100, "0.1.100", COMMIT, 74080271, HASH, name);
        check(good.isNewerThan(99));
        check(!good.isNewerThan(100) && !good.isNewerThan(101));
        check(good.downloadUrl(TOKEN).equals("https://moblg.ru/arena-updates/" + TOKEN + "/" + name));
        rejects(() -> good.downloadUrl(""));
        rejects(() -> good.downloadUrl("../" + TOKEN));
        rejects(() -> good.downloadUrl("https://another.example/"));
        rejects(() -> item(2, UpdateContract.PACKAGE, 100, "0.1.100", COMMIT, 1, HASH, name));
        rejects(() -> item(1, "ru.moblg.app", 100, "0.1.100", COMMIT, 1, HASH, name));
        rejects(() -> item(1, UpdateContract.PACKAGE, 0, "0.1.0", COMMIT, 1, HASH, name));
        rejects(() -> item(1, UpdateContract.PACKAGE, 2100000001L, "0.1.1", COMMIT, 1, HASH, name));
        rejects(() -> item(1, UpdateContract.PACKAGE, 100, "0.1", COMMIT, 1, HASH, name));
        rejects(() -> item(1, UpdateContract.PACKAGE, 100, "0.1.100", "abc", 1, HASH, name));
        rejects(() -> item(1, UpdateContract.PACKAGE, 100, "0.1.100", COMMIT, 0, HASH, name));
        rejects(() -> item(1, UpdateContract.PACKAGE, 100, "0.1.100", COMMIT, UpdateContract.MAX_BYTES + 1, HASH, name));
        rejects(() -> item(1, UpdateContract.PACKAGE, 100, "0.1.100", COMMIT, 1, "bad", name));
        rejects(() -> item(1, UpdateContract.PACKAGE, 100, "0.1.100", COMMIT, 1, HASH, "../" + name));
        rejects(() -> item(1, UpdateContract.PACKAGE, 100, "0.1.100", COMMIT, 1, HASH, "https://evil.example/x.apk"));
        rejects(() -> item(1, UpdateContract.PACKAGE, 100, "0.1.100", COMMIT, 1, HASH, "arena-qa-99-aaaaaaaaaaaa.apk"));
        System.out.println("PASS: " + checks + " update contract assertions");
    }
}
