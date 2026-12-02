package android.os;

import java.util.ArrayList;
import java.util.Comparator;
import java.util.List;

public class Handler {
    private record Task(Handler owner, Runnable callback, long deadline) {}
    private static final List<Task> tasks = new ArrayList<>();
    private static long now;

    public Handler(Looper looper) {}

    public void removeCallbacks(Runnable callback) {
        tasks.removeIf(task -> task.owner == this && task.callback == callback);
    }

    public void postDelayed(Runnable callback, long delay) {
        tasks.add(new Task(this, callback, now + delay));
    }

    public static void advance(long delta) {
        long target = now + delta;
        while (!tasks.isEmpty()) {
            Task next = tasks.stream().min(Comparator.comparingLong(Task::deadline)).orElseThrow();
            if (next.deadline > target) break;
            now = next.deadline;
            tasks.remove(next);
            next.callback.run();
        }
        now = target;
    }

    public static void assertIdle() {
        if (!tasks.isEmpty()) throw new AssertionError("Callbacks remaining: " + tasks.size());
    }
}
