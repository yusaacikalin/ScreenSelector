package app.screenselector.approvals;

import android.app.Notification;
import android.app.PendingIntent;
import android.os.Bundle;
import android.os.Process;
import android.service.notification.StatusBarNotification;
import java.text.Normalizer;
import java.util.LinkedHashSet;
import java.util.Locale;
import java.util.Objects;
import java.util.Set;

/** A snapshot of one published notification. No identifiers or text are persisted. */
final class LoginNotice {
    static final String PACKAGE = "tr.gov.turkiye.edevlet.kapisi";
    final String key, title, text, label;
    final long posted;
    final PendingIntent action;
    final boolean clearable;

    private LoginNotice(StatusBarNotification item, String title, String text, Notification.Action button) {
        key = item.getKey();
        posted = item.getPostTime();
        clearable = item.isClearable();
        this.title = title;
        this.text = text;
        label = button == null ? "" : button.title.toString();
        action = button == null ? null : button.actionIntent;
    }

    static LoginNotice from(StatusBarNotification item) {
        if (!PACKAGE.equals(item.getPackageName()) || !Process.myUserHandle().equals(item.getUser())) return null;
        Notification n = item.getNotification();
        if ((n.flags & Notification.FLAG_GROUP_SUMMARY) != 0 || n.extras == null) return null;
        Bundle extras = n.extras;
        String title = extras.getCharSequence(Notification.EXTRA_TITLE, "").toString();
        Set<String> lines = new LinkedHashSet<>();
        CharSequence big = extras.getCharSequence(Notification.EXTRA_BIG_TEXT, "");
        lines.add((big.length() > 0 ? big : extras.getCharSequence(Notification.EXTRA_TEXT, "")).toString());
        CharSequence[] more = extras.getCharSequenceArray(Notification.EXTRA_TEXT_LINES);
        if (more != null) for (CharSequence line : more) if (line != null) lines.add(line.toString());
        lines.add(extras.getCharSequence(Notification.EXTRA_SUB_TEXT, "").toString());
        lines.remove("");
        String text = String.join("\n", lines);
        Notification.Action button = null;
        if (n.actions != null) for (Notification.Action candidate : n.actions) {
            if (candidate == null || candidate.title == null || !isApproval(candidate.title.toString())) continue;
            if (button != null) return null;
            button = candidate;
        }
        String message = normalize(title + " " + text);
        boolean login = message.contains("giris") || message.contains("mobil onay") || message.contains("oturum ac") || message.contains("login")
                || message.contains("sign in") || message.contains("log in");
        boolean request = message.contains("onay") || message.contains("iste") || message.contains("taleb")
                || message.contains("talep") || message.contains("dogrula") || message.contains("approve")
                || message.contains("request") || message.contains("confirm");
        if (!login || (!request && button == null)) return null;
        if (button != null && (button.actionIntent == null || button.getRemoteInputs() != null
                || button.actionIntent.getCreatorUid() != item.getUid()
                || !PACKAGE.equals(button.actionIntent.getCreatorPackage()))) button = null;
        return new LoginNotice(item, title, text, button);
    }

    private static String normalize(String text) {
        return Normalizer.normalize(text.toLowerCase(Locale.ROOT), Normalizer.Form.NFD)
                .replaceAll("[\\p{M}\\p{Cf}]", "").replace('ı', 'i').replaceAll("\\s+", " ").trim();
    }

    private static boolean isApproval(String label) {
        return normalize(label).matches("onayla|onayliyorum|girisi onayla|giris istegini onayla|kabul et|approve|approve login");
    }

    boolean sameAs(LoginNotice other) {
        return other != null && posted == other.posted && key.equals(other.key) && title.equals(other.title)
                && text.equals(other.text) && label.equals(other.label) && Objects.equals(action, other.action);
    }
}
