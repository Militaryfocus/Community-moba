# Unity reaches this entry point via JNI (AndroidJavaClass).
-keep class ru.moblg.arena.updater.ArenaUpdater { public static *; }
-keep class ru.moblg.arena.updater.ArenaInstallReceiver { *; }
-keep class ru.moblg.arena.updater.ArenaCrashDiagnostics { public static *; }
-keep class ru.moblg.arena.updater.ArenaTouchClock { public static *; }
