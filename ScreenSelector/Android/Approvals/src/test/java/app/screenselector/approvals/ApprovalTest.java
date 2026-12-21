package app.screenselector.approvals;

import android.app.KeyguardManager;
import android.app.Notification;
import android.app.PendingIntent;
import android.content.Intent;
import android.os.Process;
import android.service.notification.StatusBarNotification;
import org.junit.Before;
import org.junit.Test;
import org.junit.runner.RunWith;
import org.robolectric.Robolectric;
import org.robolectric.RobolectricTestRunner;
import org.robolectric.annotation.Config;
import org.robolectric.shadows.ShadowSystemClock;
import java.time.Duration;

import static org.junit.Assert.*;
import static org.robolectric.Shadows.shadowOf;

@RunWith(RobolectricTestRunner.class)
@Config(sdk = 35)
public class ApprovalTest {
    private static final int UID = 12345;
    private static final String BODY = "Giriş isteğini onaylıyor musunuz?\nÖrnek istek";
    private ApprovalListener listener;
    private PendingIntent button;

    @Before public void setup() {
        listener = Robolectric.buildService(ApprovalListener.class).create().get();
        listener.onListenerConnected();
        button = PendingIntent.getBroadcast(listener, 0, new Intent("test.approval").setPackage(listener.getPackageName()),
                PendingIntent.FLAG_IMMUTABLE);
        shadowOf(button).setCreatorPackage(LoginNotice.PACKAGE);
        shadowOf(button).setCreatorUid(UID);
    }

    private StatusBarNotification sample(String pkg, int id, int age, String body, String... labels) {
        Notification.Builder builder = new Notification.Builder(listener, "test")
                .setContentTitle("e-Devlet").setContentText(body);
        for (String label : labels) builder.addAction(new Notification.Action.Builder(null, label, button).build());
        return new StatusBarNotification(pkg, pkg, id, null, UID, 1, 0, builder.build(), Process.myUserHandle(),
                System.currentTimeMillis() - age);
    }

    private void add(StatusBarNotification item) { shadowOf(listener).addActiveNotification(item); }
    private int sent() {
        return (int)shadowOf(listener.getApplication()).getBroadcastIntents().stream()
                .filter(intent -> "test.approval".equals(intent.getAction())).count();
    }

    @Test public void exactTextAndTrustedActionOnly() {
        StatusBarNotification item = sample(LoginNotice.PACKAGE, 1, 1, BODY, "Reddet", "ONAYLA");
        LoginNotice notice = LoginNotice.from(item);
        assertEquals("e-Devlet", notice.title);
        assertEquals(BODY, notice.text);
        assertEquals("ONAYLA", notice.label);
        assertEquals(button, notice.action);
        assertNull(LoginNotice.from(sample("another.package", 2, 1, BODY, "Onayla")));
        assertNull(LoginNotice.from(sample(LoginNotice.PACKAGE, 3, 1, "Yeni bir belgeniz var", "Onayla")));
        assertNull(LoginNotice.from(sample(LoginNotice.PACKAGE, 4, 1, BODY, "Onayla", "Kabul et")));
        assertNull(LoginNotice.from(sample(LoginNotice.PACKAGE, 5, 1, BODY, "Onaylama")).action);
        assertNull(LoginNotice.from(sample(LoginNotice.PACKAGE, 6, 1, BODY)).action);
        shadowOf(button).setCreatorUid(777);
        assertNull(LoginNotice.from(item).action);
    }

    @Test public void noActionOnProbeThenExactlyOneOnClick() {
        add(sample(LoginNotice.PACKAGE, 7, 1200, BODY, "Onayla"));
        add(sample("another.package", 8, 500, BODY, "Onayla"));
        assertEquals("waiting", listener.check(1000, 180000, true));
        assertEquals("expired", listener.check(180000, 180000, true));
        assertEquals("ready", listener.check(3000, 180000, true));
        LoginNotice notice = listener.offered;
        assertEquals(0, sent());
        assertTrue(listener.approveFromButton(notice));
        assertFalse(listener.approveFromButton(notice));
        assertEquals(1, sent());
        assertEquals(1, listener.getActiveNotifications().length);
        assertEquals("another.package", listener.getActiveNotifications()[0].getPackageName());
    }

    @Test public void lockedExpiredAndReplacedAreNotSent() {
        add(sample(LoginNotice.PACKAGE, 1, 100, BODY, "Onayla"));
        assertEquals("ready", listener.check(2000, 3000, true));
        LoginNotice notice = listener.offered;
        shadowOf(listener.getSystemService(KeyguardManager.class)).setIsDeviceLocked(true);
        assertFalse(listener.approveFromButton(notice));
        shadowOf(listener.getSystemService(KeyguardManager.class)).setIsDeviceLocked(false);
        ShadowSystemClock.advanceBy(Duration.ofSeconds(2));
        assertFalse(listener.approveFromButton(notice));
        assertEquals("ready", listener.check(4000, 180000, true));
        notice = listener.offered;
        listener.cancelNotification(notice.key);
        add(sample(LoginNotice.PACKAGE, 1, 1, BODY + " B", "Onayla"));
        assertFalse(listener.approveFromButton(notice));
        assertEquals(0, sent());
    }

    @Test public void multipleAndCancelledAreNotSentOrCleared() {
        add(sample(LoginNotice.PACKAGE, 1, 100, BODY, "Onayla"));
        add(sample(LoginNotice.PACKAGE, 2, 100, BODY, "Onayla"));
        assertEquals("multiple", listener.check(1000, 180000, true));
        listener.cancelNotification(listener.getActiveNotifications()[0].getKey());
        assertEquals("ready", listener.check(1000, 180000, true));
        button.cancel();
        assertFalse(listener.approveFromButton(listener.offered));
        assertEquals(1, listener.getActiveNotifications().length);
        assertEquals(0, sent());
    }

    @Test public void optionalDismissalAndReplayProtection() {
        add(sample(LoginNotice.PACKAGE, 1, 100, BODY, "Onayla"));
        assertEquals("ready", listener.check(1000, 180000, false));
        assertTrue(listener.approveFromButton(listener.offered));
        assertEquals(1, listener.getActiveNotifications().length);
        assertEquals("waiting", listener.check(2000, 180000, true));
    }
}
