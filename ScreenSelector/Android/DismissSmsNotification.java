import android.app.Notification;
import android.os.IBinder;
import java.io.BufferedReader;
import java.io.IOException;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.nio.charset.StandardCharsets;
import java.util.Arrays;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

// Runs once as the ADB shell user. Only the outcome is returned to the PC.
public final class DismissSmsNotification {
    public static void main(String[] args) {
        try {
            BufferedReader input = reader(System.in);
            long received = Long.parseLong(input.readLine());
            String sender = input.readLine();
            String body = readAll(input);
            int user = Integer.parseInt(cmd("activity", "get-current-user"));
            String pkg = cmd("role", "get-role-holders", "--user", Integer.toString(user), "android.app.role.SMS");
            if (!pkg.matches("[a-zA-Z0-9_.]+")) throw new IOException();
            System.out.println(dismiss(user, pkg, received, sender, body) ? "dismissed" : "unmatched");
        } catch (Exception | LinkageError ignored) {
            System.out.println("unavailable");
        }
    }

    static boolean dismiss(int user, String pkg, long received, String sender, String body) throws Exception {
        String prefix = user + "|" + pkg + "|";
        // The inbox may be updated slightly before the messaging app posts its notification.
        for (int attempt = 0; attempt < 3; attempt++) {
            if (attempt > 0) Thread.sleep(400);
            String match = null;
            for (String key : cmd("notification", "list").split("\n")) {
                if (!key.startsWith(prefix)) continue;
                if (!matches(cmd("notification", "get", key), received, sender, body)) continue;
                if (match != null) return false;
                match = key;
            }
            if (match == null) continue;
            // Messaging apps reuse conversation keys. Recheck after scanning the other messages.
            if (!matches(cmd("notification", "get", match), received, sender, body)) return false;
            clear(pkg, user, match);
            for (int check = 0; check < 3; check++) {
                Thread.sleep(100);
                if (!Arrays.asList(cmd("notification", "list").split("\n")).contains(match)) return true;
            }
            return false;
        }
        return false;
    }

    static boolean matches(String record, long received, String sender, String body) {
        // Ignore the separate, redacted lock-screen copy of the notification.
        int end = record.indexOf("\n  publicNotification=");
        if (end >= 0) record = record.substring(0, end);
        String when = field(record, "when").split("/", 2)[0];
        if (!canDismiss(field(record, "flags")) || !when.matches("[0-9]{1,15}") ||
                Math.abs(Long.parseLong(when) - received) > 10000) return false;
        String messages = field(record, "android.messages");
        String unread = field(record, "android.conversationUnreadMessageCount");
        if (!field(record, "number").matches("[01]") ||
                (!messages.isEmpty() && !messages.endsWith(" (1)")) ||
                (!unread.isEmpty() && !unread.matches("Integer \\([01]\\)")) ||
                !field(record, "android.textLines").isEmpty() ||
                field(record, "android.isGroupConversation").equals("Boolean (true)")) return false;

        String expected = normalize(body);
        String title = extraText(record, "android.title");
        String address = normalize(sender);
        if (address.isEmpty() || expected.isEmpty()) return false;
        if (address.matches("[+0-9 ()-]+")) {
            title = title.replaceAll("[ ()-]", "");
            address = address.replaceAll("[ ()-]", "");
        }
        if (address.isEmpty() || !address.equalsIgnoreCase(title)) return false;
        String big = extraText(record, "android.bigText");
        return expected.equals(big.isEmpty() ? extraText(record, "android.text") : big);
    }

    private static boolean canDismiss(String flags) {
        if (flags.matches("0[xX][0-9a-fA-F]{1,8}|[0-9]{1,10}")) {
            int blocked = Notification.FLAG_GROUP_SUMMARY | Notification.FLAG_ONGOING_EVENT |
                    Notification.FLAG_NO_CLEAR | Notification.FLAG_FOREGROUND_SERVICE;
            return (Long.decode(flags) & blocked) == 0;
        }
        // Recent Android versions print a list of flag names instead of a bitmask.
        return flags.matches("[A-Z_]+(\\|[A-Z_]+)*") && !flags.contains("GROUP_SUMMARY") &&
                !flags.contains("ONGOING") && !flags.contains("NO_CLEAR") &&
                !flags.contains("NO_DISMISS") && !flags.contains("FOREGROUND_SERVICE");
    }

    private static String field(String record, String name) {
        Matcher m = Pattern.compile("(?m)^ +" + Pattern.quote(name) + "=(.*)$").matcher(record);
        return m.find() ? m.group(1) : "";
    }

    private static String extraText(String record, String name) {
        Matcher m = Pattern.compile("(?ms)^ +" + Pattern.quote(name)
                + "=\\w+ \\((.*?)\\)(?=\\n +(?:[\\w.]+=|\\})|\\z)").matcher(record);
        return m.find() ? normalize(m.group(1)) : "";
    }

    private static String normalize(String value) {
        return value.replaceAll("\\p{Cf}", "").replaceAll("[\\s\\p{Z}]+", " ").trim();
    }

    private static void clear(String pkg, int user, String key) throws ReflectiveOperationException {
        // Use the device's typed Binder proxy. AIDL transaction numbers vary by Android build.
        String api = "com.android.internal.statusbar.IStatusBarService";
        Object binder = Class.forName("android.os.ServiceManager").getMethod("getService", String.class)
                .invoke(null, "statusbar");
        Object service = Class.forName(api + "$Stub").getMethod("asInterface", IBinder.class).invoke(null, binder);
        Class<?> visibility = Class.forName("com.android.internal.statusbar.NotificationVisibility");
        Object info = visibility.getMethod("obtain", String.class, int.class, int.class, boolean.class)
                .invoke(null, key, 0, 1, false);
        Class<?> statusBar = Class.forName(api);
        int otherSurface = 0, unknownSentiment = -1000;
        try {
            statusBar.getMethod("onNotificationClear", String.class, int.class, String.class,
                    int.class, int.class, visibility).invoke(service, pkg, user, key, otherSurface, unknownSentiment, info);
        } catch (NoSuchMethodException samsung) {
            statusBar.getMethod("onNotificationClear", String.class, int.class, String.class,
                    int.class, int.class, visibility, boolean.class)
                    .invoke(service, pkg, user, key, otherSurface, unknownSentiment, info, false);
        }
    }

    private static String cmd(String... args) throws IOException, InterruptedException {
        String[] command = new String[args.length + 1];
        command[0] = "/system/bin/cmd";
        System.arraycopy(args, 0, command, 1, args.length);
        Process process = new ProcessBuilder(command).redirectErrorStream(true).start();
        String result = readAll(reader(process.getInputStream()));
        if (process.waitFor() != 0) throw new IOException();
        return result;
    }

    private static BufferedReader reader(InputStream stream) {
        return new BufferedReader(new InputStreamReader(stream, StandardCharsets.UTF_8));
    }

    private static String readAll(BufferedReader reader) throws IOException {
        StringBuilder text = new StringBuilder();
        try (BufferedReader input = reader) {
            String line;
            while ((line = input.readLine()) != null) text.append(line).append('\n');
        }
        return text.toString().trim();
    }
}
