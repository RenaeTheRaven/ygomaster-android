package dev.renae.duelcompanion;

import android.os.SystemClock;
import android.view.InputDevice;
import android.view.KeyEvent;
import android.view.MotionEvent;
import android.view.Window;

import java.lang.reflect.InvocationHandler;
import java.lang.reflect.InvocationTargetException;
import java.lang.reflect.Method;
import java.lang.reflect.Proxy;

/** Forward joystick hats as D-pad keys for Unity's legacy arrow-key input. */
final class Dpad implements InvocationHandler {
    private final Window.Callback target;
    private int device = -1;
    private int held;
    private final long[] downTime = new long[4];

    private Dpad(Window.Callback target) {
        this.target = target;
    }

    static void install(Window window) {
        Window.Callback original = window.getCallback();
        if (original == null) return;
        window.setCallback((Window.Callback) Proxy.newProxyInstance(Dpad.class.getClassLoader(),
                new Class<?>[]{Window.Callback.class}, new Dpad(original)));
    }

    @Override
    public Object invoke(Object proxy, Method method, Object[] args) throws Throwable {
        if (method.getName().equals("dispatchGenericMotionEvent")) {
            MotionEvent event = (MotionEvent) args[0];
            if (event.isFromSource(InputDevice.SOURCE_JOYSTICK)) {
                float x = event.getAxisValue(MotionEvent.AXIS_HAT_X);
                float y = event.getAxisValue(MotionEvent.AXIS_HAT_Y);
                int mask = (y < -.5f ? 1 : y > .5f ? 2 : 0) | (x < -.5f ? 4 : x > .5f ? 8 : 0);
                if (event.getActionMasked() == MotionEvent.ACTION_CANCEL) mask = 0;
                if (device == event.getDeviceId() || mask != 0) {
                    if (device != event.getDeviceId()) update(0);
                    device = event.getDeviceId();
                    update(mask);
                }
            }
        } else if (method.getName().equals("onWindowFocusChanged") && Boolean.FALSE.equals(args[0])) {
            update(0);
        }
        // Preserve the activity's own handling of sticks, triggers, keys and window events.
        try {
            return method.invoke(target, args);
        } catch (InvocationTargetException e) {
            throw e.getCause();
        }
    }

    private void update(int next) {
        if (next == held) return;
        long now = SystemClock.uptimeMillis();
        for (int i = 0; i < 4; i++) {
            int bit = 1 << i;
            if (((held ^ next) & bit) == 0) continue;
            boolean down = (next & bit) != 0;
            if (down) downTime[i] = now;
            target.dispatchKeyEvent(new KeyEvent(downTime[i], now,
                    down ? KeyEvent.ACTION_DOWN : KeyEvent.ACTION_UP,
                    KeyEvent.KEYCODE_DPAD_UP + i, 0, 0, device, 0, 0, InputDevice.SOURCE_GAMEPAD));
        }
        held = next;
    }
}
