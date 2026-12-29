package ru.moblg.arena.updater;

import android.app.Activity;
import android.os.SystemClock;
import android.view.MotionEvent;
import android.view.View;
import android.view.Window;

import java.lang.reflect.InvocationHandler;
import java.lang.reflect.InvocationTargetException;
import java.lang.reflect.Method;
import java.lang.reflect.Proxy;

/**
 * Local QA, attached only during gameplay in the Unity activity. The original
 * callback remains the only consumer. No view listeners or input flags change.
 * Never retain MotionEvents. Only a timestamp leaves this in-memory sampler.
 */
public final class ArenaTouchClock {
    private ArenaTouchClock() {}
    private static volatile Times times;
    private static int generation;

    public static synchronized int start(Activity activity) {
        final int owner = ++generation;
        activity.runOnUiThread(() -> attach(activity, owner));
        return owner;
    }

    private static synchronized void attach(Activity activity, int owner) {
        if (owner != generation) return;
        try {
            Window window = activity.getWindow();
            Window.Callback previous = window.getCallback();
            // Reuse our wrapper across a rapid scene reload. Never replace
            // another plug-in's callback or install nested observers.
            if (previous != null && Proxy.isProxyClass(previous.getClass()) &&
                    Proxy.getInvocationHandler(previous) instanceof Observer) {
                times = new Times();
                return;
            }
            if (previous != activity) return;
            Window.Callback listener = (Window.Callback) Proxy.newProxyInstance(
                    ArenaTouchClock.class.getClassLoader(), new Class<?>[]{Window.Callback.class},
                    new Observer(window, previous));
            window.setCallback(listener);
            times = new Times();
        } catch (RuntimeException | LinkageError unavailable) {
            times = null;
        }
    }

    public static synchronized void stop(Activity activity, int owner) {
        if (owner != generation) return;
        times = null;
        activity.runOnUiThread(() -> detach(activity, owner));
    }

    private static synchronized void detach(Activity activity, int owner) {
        if (owner != generation) return;
        times = null;
        try {
            Window window = activity.getWindow();
            Window.Callback current = window.getCallback();
            if (current != null && Proxy.isProxyClass(current.getClass())) {
                InvocationHandler handler = Proxy.getInvocationHandler(current);
                if (handler instanceof Observer) window.setCallback(((Observer)handler).next);
            }
        } catch (RuntimeException | LinkageError ignored) { /* already passive */ }
    }

    public static void reset() {
        Times active = times;
        if (active != null) active.clear();
    }

    // High bits: event time in ms since boot. Low ten bits: age at Unity
    // consumption. Both use the same Android uptime clock, excluding sleep.
    public static long read(int finger, int phase, float x, float y) {
        Times active = times;
        return active == null ? 0 : active.take(finger, phase, x, y, SystemClock.uptimeMillis());
    }

    private static final class Observer implements InvocationHandler {
        final Window window;
        final Window.Callback next;
        Observer(Window window, Window.Callback next) { this.window = window; this.next = next; }

        @Override public Object invoke(Object proxy, Method method, Object[] args) throws Throwable {
            if (method.getDeclaringClass() == Object.class) {
                if (method.getName().equals("equals")) return proxy == args[0];
                if (method.getName().equals("hashCode")) return System.identityHashCode(proxy);
            }
            Times active = times;
            if (active != null && method.getName().equals("dispatchTouchEvent")) {
                try {
                    View view = window.peekDecorView();
                    if (view != null) active.record((MotionEvent)args[0], view.getWidth(), view.getHeight());
                } catch (RuntimeException | LinkageError ignored) { /* preserve dispatch */ }
            }
            try { return method.invoke(next, args); }
            catch (InvocationTargetException e) { throw e.getCause(); }
        }
    }

    // Phase numbers are explicit, independent of the Unity enum ABI.
    static final class Times {
        private static final int CAP = 128;
        private final long[] at = new long[CAP];
        private final int[] key = new int[CAP];
        private final float[] u = new float[CAP], v = new float[CAP];
        private int cursor;
        private final boolean[] down = new boolean[32];
        private final float[] previousX = new float[32], previousY = new float[32];

        synchronized void clear() {
            java.util.Arrays.fill(at, 0);
            java.util.Arrays.fill(key, 0);
            java.util.Arrays.fill(u, 0);
            java.util.Arrays.fill(v, 0);
            java.util.Arrays.fill(down, false);
            java.util.Arrays.fill(previousX, 0);
            java.util.Arrays.fill(previousY, 0);
            cursor = 0;
        }

        synchronized void record(MotionEvent event, int width, int height) {
            if (width <= 0 || height <= 0) return;
            int phase;
            switch (event.getActionMasked()) {
                case MotionEvent.ACTION_DOWN:
                case MotionEvent.ACTION_POINTER_DOWN: phase = 0; break;
                case MotionEvent.ACTION_MOVE: phase = 1; break;
                case MotionEvent.ACTION_UP:
                case MotionEvent.ACTION_POINTER_UP: phase = 2; break;
                case MotionEvent.ACTION_CANCEL: phase = 3; break;
                default: return;
            }
            boolean all = phase == 1 || phase == 3;
            int first = all ? 0 : event.getActionIndex();
            int end = all ? event.getPointerCount() : first + 1;
            for (int i = first; i < end; i++) {
                int id = event.getPointerId(i);
                if (id < 0 || id >= down.length) continue;
                float x = event.getX(i)/width, y = event.getY(i)/height;
                // MOVE reports every pointer even when only one moved.
                if (phase == 1 && down[id] && x == previousX[id] && y == previousY[id]) continue;
                down[id] = phase < 2;
                previousX[id] = x; previousY[id] = y;
                put(id, phase, x, y, event.getEventTime());
            }
        }

        synchronized void put(int id, int phase, float x, float y, long when) {
            int k = cursor;
            cursor = (cursor+1)%CAP;
            key[k] = (id<<2)|phase;
            u[k] = x; v[k] = y; at[k] = when;
        }

        synchronized long take(int id, int phase, float x, float y, long now) {
            if (id < 0 || id >= 32 || phase < 0 || phase > 3) return 0;
            int wanted = (id<<2)|phase;
            for (int n = 1; n <= CAP; n++) {
                int k = (cursor+CAP-n)%CAP;
                if (at[k] == 0 || key[k] != wanted) continue;
                long age = now-at[k];
                if (age < 0 || age > 500) return 0;
                // Finger IDs can differ on a device with remapped pointers.
                // Discard uncertain samples instead of attributing a nearby tap.
                if (Math.abs(x-u[k]) > .003f || Math.abs(y-v[k]) > .003f) continue;
                long result = (at[k]<<10)|age;
                at[k] = 0;
                return result;
            }
            return 0;
        }
    }
}
