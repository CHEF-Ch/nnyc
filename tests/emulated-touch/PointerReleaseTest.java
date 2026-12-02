import android.os.Handler;
import android.view.View;
import com.limelight.binding.input.touch.*;
import com.limelight.nvstream.NvConnection;
import com.limelight.preferences.PreferenceConfiguration;

import java.util.List;

public class PointerReleaseTest {
    private static TouchContext create(boolean absolute, int finger, NvConnection conn) {
        return absolute ? new AbsoluteTouchContext(conn, finger, new View()) :
                new RelativeTouchContext(conn, finger, 1920, 1080, new View(), new PreferenceConfiguration());
    }

    private static void down(TouchContext ctx, int fingers, long time) {
        ctx.setPointerCount(fingers);
        ctx.touchDownEvent(100, 100, time, true);
    }

    private static void tap(TouchContext ctx, int fingers, long time) {
        down(ctx, fingers, time);
        ctx.touchUpEvent(100, 100, time + 5);
    }

    private static void expect(NvConnection conn, String... events) {
        if (!conn.buttons.equals(List.of(events))) {
            throw new AssertionError(conn.buttons + " expected " + List.of(events));
        }
    }

    private static void switchDuringTap(boolean oldAbsolute) {
        NvConnection conn = new NvConnection();
        TouchContext old = create(oldAbsolute, 0, conn);
        TouchContext next = create(true, 0, conn);
        tap(old, 1, 1000);
        expect(conn, "down1");
        old.cancelTouch();
        Handler.assertIdle();
        expect(conn, "down1", "up1");

        // Motion from a finger that was already down when contexts changed.
        next.touchMoveEvent(200, 200, 1007);
        next.touchUpEvent(200, 200, 1008);
        expect(conn, "down1", "up1");

        down(next, 1, 1020);
        next.touchMoveEvent(180, 100, 1030);
        old.cancelTouch();
        Handler.advance(200);
        expect(conn, "down1", "up1", "down1");
        next.cancelTouch();
        next.cancelTouch();
        expect(conn, "down1", "up1", "down1", "up1");
        Handler.assertIdle();
    }

    private static void rapidTaps(boolean absolute) {
        NvConnection conn = new NvConnection();
        TouchContext ctx = create(absolute, 0, conn);
        tap(ctx, 1, 2000);
        Handler.advance(30);
        tap(ctx, 1, 2030);
        Handler.advance(70);
        expect(conn, "down1", "up1", "down1");
        Handler.advance(30);
        expect(conn, "down1", "up1", "down1", "up1");
        ctx.cancelTouch();
        expect(conn, "down1", "up1", "down1", "up1");
        Handler.assertIdle();
    }

    private static void pendingHold(boolean absolute) {
        NvConnection conn = new NvConnection();
        TouchContext ctx = create(absolute, 0, conn);
        down(ctx, 1, 3000);
        ctx.cancelTouch();
        Handler.assertIdle();
        Handler.advance(700);
        expect(conn);

        down(ctx, 1, 4000);
        Handler.advance(650);
        ctx.cancelTouch();
        ctx.cancelTouch();
        if (absolute) expect(conn, "down1", "up1", "down3", "up3");
        else expect(conn, "down1", "up1");
        Handler.assertIdle();
    }

    private static void secondaryTap() {
        NvConnection conn = new NvConnection();
        TouchContext secondary = create(false, 1, conn);
        tap(secondary, 2, 2000);
        expect(conn, "down3");
        secondary.cancelTouch();
        Handler.advance(100);
        expect(conn, "down3", "up3");
        Handler.assertIdle();
    }

    public static void main(String[] args) {
        for (boolean absolute : new boolean[] { true, false }) {
            switchDuringTap(absolute);
            rapidTaps(absolute);
            pendingHold(absolute);
        }
        secondaryTap();
        System.out.println("Pointer release checks passed");
    }
}
