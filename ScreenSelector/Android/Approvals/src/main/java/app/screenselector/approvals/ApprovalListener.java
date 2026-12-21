package app.screenselector.approvals;

import android.app.KeyguardManager;
import android.app.ActivityOptions;
import android.app.PendingIntent;
import android.os.SystemClock;
import android.service.notification.NotificationListenerService;
import android.service.notification.StatusBarNotification;
import android.view.Display;

// Listener callbacks, the receiver and the activity all run on the main thread.
public final class ApprovalListener extends NotificationListenerService {
    static ApprovalListener connected;
    LoginNotice offered;
    private long deadline;
    private boolean dismiss;
    private String lastKey;
    private long lastPost;

    @Override public void onListenerConnected() { connected = this; }
    @Override public void onListenerDisconnected() {
        if (connected == this) connected = null;
        offered = null;
    }

    private boolean locked() {
        KeyguardManager manager = getSystemService(KeyguardManager.class);
        return manager.isDeviceLocked() || manager.isKeyguardLocked();
    }

    // No external command can send an action. A probe can only prepare an offer for the UI.
    String check(int elapsed, int lifetime, boolean clear) {
        if (lifetime < 1 || lifetime > 180000 || elapsed < 0 || elapsed >= lifetime) return "expired";
        if (locked()) return "locked";
        StatusBarNotification[] active = getActiveNotifications();
        if (active == null) return "access";
        LoginNotice match = null;
        long now = System.currentTimeMillis();
        for (StatusBarNotification item : active) {
            long age = now - item.getPostTime();
            if (age < 0 || age > elapsed) continue;
            LoginNotice notice = LoginNotice.from(item);
            if (notice == null) continue;
            if (match != null) return "multiple";
            match = notice;
        }
        if (match == null || (match.posted == lastPost && match.key.equals(lastKey))) return "waiting";
        offered = match;
        deadline = SystemClock.elapsedRealtime() + lifetime - elapsed;
        dismiss = clear;
        return "ready";
    }

    boolean current(LoginNotice notice) {
        if (connected != this || offered != notice || notice == null || locked()
                || SystemClock.elapsedRealtime() >= deadline) return false;
        StatusBarNotification[] items = getActiveNotifications(new String[] { notice.key });
        return items != null && items.length == 1 && notice.sameAs(LoginNotice.from(items[0]));
    }

    boolean approveFromButton(LoginNotice notice) {
        if (!current(notice) || notice.action == null) return false;
        lastPost = notice.posted;
        lastKey = notice.key;
        try {
            if (notice.action.isActivity()) {
                // Do not destroy an additional verification screen with the temporary display.
                ActivityOptions options = ActivityOptions.makeBasic().setLaunchDisplayId(Display.DEFAULT_DISPLAY);
                notice.action.send(this, 0, null, null, null, null, options.toBundle());
            } else {
                notice.action.send();
                if (dismiss && notice.clearable && current(notice)) cancelNotification(notice.key);
            }
            return true;
        } catch (PendingIntent.CanceledException | SecurityException e) {
            return false;
        } finally {
            offered = null;
        }
    }
}
