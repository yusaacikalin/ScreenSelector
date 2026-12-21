public final class DismissSmsNotificationChecks {
    private static final long RECEIVED = 1797838450785L;
    private static final String BODY = "Doğrulama kodunuz:\n007-419 (test)";
    private static final String RECORD =
            "NotificationRecord(...)\n  flags=SHOW_LIGHTS|AUTO_CANCEL\n  notification=\n" +
            "    number=0\n    when=1797838450990/1797838450990\n    extras={\n" +
            "        android.title=String (TestBank)\n" +
            "        android.text=SpannableString (Doğrulama kodunuz: 007-419 (test))\n" +
            "        android.messages=Bundle[] (1)\n" +
            "        android.conversationUnreadMessageCount=Integer (1)\n" +
            "        android.isGroupConversation=Boolean (false)\n    }\n  publicNotification=\n    None";

    public static void main(String[] args) {
        check(RECORD, true);
        check(RECORD.replace("SHOW_LIGHTS|AUTO_CANCEL", "0x10").replace(": 007", ":\n007"), true);
        check(RECORD.replace("android.text", "android.bigText"), true);
        if (!DismissSmsNotification.matches(RECORD.replace("TestBank", "\u202a+90 (555) 123-45-67\u202c"),
                RECEIVED, "+905551234567", BODY)) throw new AssertionError("Formatted phone number");
        check(RECORD.replace("TestBank", "Other"), false);
        check(RECORD.replace("007-419", "007-418"), false);
        check(RECORD.replace("Doğrulama", "Başka bir doğrulama"), false);
        check(RECORD.replace("1797838450990", "1797838550990"), false);
        check(RECORD.replace("AUTO_CANCEL", "GROUP_SUMMARY"), false);
        check(RECORD.replace("SHOW_LIGHTS|AUTO_CANCEL", "0x210"), false);
        check(RECORD.replace("AUTO_CANCEL", "NO_CLEAR"), false);
        check(RECORD.replace("number=0", "number=2"), false);
        check(RECORD.replace("Bundle[] (1)", "Bundle[] (2)"), false);
        check(RECORD.replace("Integer (1)", "Integer (2)"), false);
        check(RECORD.replace("Boolean (false)", "Boolean (true)"), false);
        check(RECORD.replace("android.text", "android.hidden"), false);
        check("error: no active notification", false);
        System.out.println("PASS: single SMS, sender, time, full text, protected and grouped notifications");
    }

    private static void check(String record, boolean expected) {
        if (DismissSmsNotification.matches(record, RECEIVED, "TESTBANK", BODY) != expected)
            throw new AssertionError(record);
    }
}
