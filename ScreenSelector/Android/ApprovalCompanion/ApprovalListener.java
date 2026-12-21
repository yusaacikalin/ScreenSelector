package com.screenselector.approvals;

import android.app.Notification;
import android.app.PendingIntent;
import android.app.ActivityOptions;
import android.content.SharedPreferences;
import android.os.Build;
import android.os.Bundle;
import android.service.notification.NotificationListenerService;
import android.service.notification.StatusBarNotification;
import java.security.SecureRandom;
import java.util.Locale;

public final class ApprovalListener extends NotificationListenerService {
    private static final String EDEVLET_PACKAGE = "tr.gov.turkiye.edevlet.kapisi";
    private static final int MIN_MINUTES = 1;
    private static final int MAX_MINUTES = 15;
    private static final String BONUS_PACKAGE = "com.garanti.bonusapp";
    private static final long BONUS_MAX_AGE = 5 * 60000L;
    static volatile ApprovalListener active;
    private String bonusToken;
    private String bonusMarker;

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
        } catch (PendingIntent.CanceledException | SecurityException | IllegalArgumentException ex) {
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

    static boolean isBonusText(String text) {
        String value = text.toLowerCase(Locale.ROOT);
        return value.contains("3d secure") && value.contains("onay");
    }

    private static final class BonusCandidate {
        final StatusBarNotification item;
        final Notification.Action action;
        final String title;
        final String body;
        final String marker;
        final String seenKey;

        BonusCandidate(StatusBarNotification item, Notification.Action action, String title, String body) {
            this.item = item;
            this.action = action;
            this.title = title;
            this.body = body;
            this.marker = item.getKey() + "|" + item.getPostTime() + "|" + title + "|" + body;
            this.seenKey = item.getKey() + "|" + item.getPostTime();
        }
    }

    private BonusCandidate findBonus(long now) {
        BonusCandidate match = null;
        for (StatusBarNotification item : getActiveNotifications()) {
            if (!BONUS_PACKAGE.equals(item.getPackageName()) || item.getPostTime() > now ||
                    now - item.getPostTime() > BONUS_MAX_AGE) continue;
            Notification notification = item.getNotification();
            if (notification == null || notification.extras == null || notification.actions == null) continue;
            int blocked = Notification.FLAG_ONGOING_EVENT | Notification.FLAG_NO_CLEAR |
                    Notification.FLAG_FOREGROUND_SERVICE | Notification.FLAG_GROUP_SUMMARY;
            if ((notification.flags & blocked) != 0) continue;
            CharSequence big = notification.extras.getCharSequence(Notification.EXTRA_BIG_TEXT);
            CharSequence plain = notification.extras.getCharSequence(Notification.EXTRA_TEXT);
            String body = String.valueOf(big == null ? plain == null ? "" : plain : big).trim();
            if (body.isEmpty() || body.length() > 2048 || !isBonusText(body)) continue;
            CharSequence heading = notification.extras.getCharSequence(Notification.EXTRA_TITLE);
            String title = heading == null || heading.length() == 0 ? "BonusFlaş" : heading.toString();
            if (title.length() > 200) continue;
            for (Notification.Action action : notification.actions) {
                if (action == null || action.actionIntent == null ||
                        !String.valueOf(action.title).trim().equalsIgnoreCase("Onayla")) continue;
                if (match != null) return null; // More than one approval request is ambiguous.
                match = new BonusCandidate(item, action, title, body);
            }
        }
        return match;
    }

    synchronized BonusPreview previewBonus(long now) {
        BonusCandidate match = findBonus(now);
        if (match == null) {
            bonusToken = null;
            bonusMarker = null;
            return null;
        }
        if (getSharedPreferences("sent", MODE_PRIVATE).getBoolean(match.seenKey, false)) return null;
        if (!match.marker.equals(bonusMarker) || bonusToken == null) {
            byte[] nonce = new byte[16];
            new SecureRandom().nextBytes(nonce);
            StringBuilder token = new StringBuilder(32);
            for (byte value : nonce) token.append(String.format(Locale.ROOT, "%02x", value & 0xff));
            bonusToken = token.toString();
            bonusMarker = match.marker;
        }
        return new BonusPreview(bonusToken, match.title, match.body, match.item.getPostTime());
    }

    synchronized int approveBonus(String token, long now) {
        if (bonusToken == null || token == null || !bonusToken.equals(token)) return 2;
        BonusCandidate match = findBonus(now);
        if (match == null || !match.marker.equals(bonusMarker)) return 2;
        bonusToken = null;
        bonusMarker = null;
        SharedPreferences seen = getSharedPreferences("sent", MODE_PRIVATE);
        if (seen.getBoolean(match.seenKey, false) || !seen.edit().putBoolean(match.seenKey, true).commit()) return 2;
        try {
            boolean opensActivity = match.action.actionIntent.isActivity();
            Bundle options = null;
            if (Build.VERSION.SDK_INT >= 34)
                options = ActivityOptions.makeBasic()
                        .setPendingIntentBackgroundActivityStartMode(ActivityOptions.MODE_BACKGROUND_ACTIVITY_START_ALLOWED)
                        .toBundle();
            match.action.actionIntent.send(this, 0, null, null, null, null, options);
            if (opensActivity) return 7; // BonusFlaş requires its own in-app approval step.
        } catch (PendingIntent.CanceledException | SecurityException ex) {
            seen.edit().remove(match.seenKey).commit();
            return 5;
        }
        try {
            cancelNotification(match.item.getKey());
            Thread.sleep(150);
            for (StatusBarNotification item : getActiveNotifications())
                if (match.item.getKey().equals(item.getKey())) return 6;
            return 1;
        } catch (RuntimeException | InterruptedException ex) {
            return 6;
        }
    }

    static final class BonusPreview {
        final String token;
        final String title;
        final String body;
        final long posted;
        BonusPreview(String token, String title, String body, long posted) {
            this.token = token;
            this.title = title;
            this.body = body;
            this.posted = posted;
        }
    }
}
