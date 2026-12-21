package com.screenselector.approvals;

import android.app.Notification;
import android.app.PendingIntent;
import android.content.SharedPreferences;
import android.service.notification.NotificationListenerService;
import android.service.notification.StatusBarNotification;
import java.util.Locale;

public final class ApprovalListener extends NotificationListenerService {
    private static final String EDEVLET_PACKAGE = "tr.gov.turkiye.edevlet.kapisi";
    private static final int MIN_MINUTES = 1;
    private static final int MAX_MINUTES = 15;
    static volatile ApprovalListener active;

    @Override public void onListenerConnected() { active = this; }
    @Override public void onListenerDisconnected() { active = null; }
    @Override public void onDestroy() { active = null; super.onDestroy(); }

    // 1 = dispatched, 2 = no matching action, 4 = ambiguous, 5 = send failed.
    int approve(long visit, long now, int minutes) {
        long window = windowMillis(minutes);
        if (window < 0 || visit <= 0 || visit > now || now - visit > window) return 2;
        StatusBarNotification match = null;
        Notification.Action selected = null;
        for (StatusBarNotification item : getActiveNotifications()) {
            if (!EDEVLET_PACKAGE.equals(item.getPackageName())) continue;
            if (item.getPostTime() < visit - 5000 || item.getPostTime() > now ||
                    now - item.getPostTime() > window) continue;
            Notification notification = item.getNotification();
            if (notification == null || notification.actions == null || notification.extras == null) continue;
            int blocked = Notification.FLAG_ONGOING_EVENT | Notification.FLAG_NO_CLEAR |
                    Notification.FLAG_FOREGROUND_SERVICE | Notification.FLAG_GROUP_SUMMARY;
            if ((notification.flags & blocked) != 0) continue;
            String title = String.valueOf(notification.extras.getCharSequence(Notification.EXTRA_TITLE, ""));
            String body = String.valueOf(notification.extras.getCharSequence(Notification.EXTRA_TEXT, ""));
            if (!isLoginText(title + " " + body)) continue;
            for (Notification.Action action : notification.actions) {
                if (action == null || action.actionIntent == null || !isApprovalAction(String.valueOf(action.title)))
                    continue;
                if (match != null || selected != null) return 4;
                match = item;
                selected = action;
            }
        }
        if (match == null || selected == null) return 2;
        SharedPreferences seen = getSharedPreferences("sent", MODE_PRIVATE);
        String marker = match.getKey() + "|" + match.getPostTime();
        if (seen.getBoolean(marker, false)) return 2;
        if (!seen.edit().putBoolean(marker, true).commit()) return 5;
        try {
            selected.actionIntent.send();
        } catch (PendingIntent.CanceledException | SecurityException ex) {
            seen.edit().remove(marker).commit();
            return 5;
        }
        try {
            cancelNotification(match.getKey());
            Thread.sleep(150);
            for (StatusBarNotification item : getActiveNotifications())
                if (match.getKey().equals(item.getKey())) return 6;
            return 1;
        } catch (RuntimeException | InterruptedException ex) {
            return 6;
        }
    }

    static long windowMillis(int minutes) {
        return minutes < MIN_MINUTES || minutes > MAX_MINUTES ? -1 : minutes * 60000L;
    }

    static boolean isLoginText(String text) {
        String value = text.toLowerCase(new Locale("tr", "TR"));
        return value.contains("giriş") || value.contains("giris") || value.contains("mobil onay");
    }

    static boolean isApprovalAction(String text) {
        String value = text.trim().toLowerCase(new Locale("tr", "TR"));
        return value.equals("onayla") || value.equals("onay ver") ||
                value.equals("approve") || value.equals("confirm");
    }
}
