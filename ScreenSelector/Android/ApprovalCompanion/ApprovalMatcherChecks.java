package com.screenselector.approvals;

public final class ApprovalMatcherChecks {
    public static void main(String[] args) {
        check(ApprovalListener.isLoginText("e-Devlet Mobil Onay"), "login text");
        check(ApprovalListener.isLoginText("Hesabınıza giriş isteği"), "Turkish login text");
        check(!ApprovalListener.isLoginText("Belge indirme işlemi"), "unrelated request");
        check(ApprovalListener.isApprovalAction("ONAYLA"), "approval action");
        check(!ApprovalListener.isApprovalAction("Reddet"), "reject action");
        check(!ApprovalListener.isApprovalAction("Uygulamayı Aç"), "open action");
        check(ApprovalListener.windowMillis(1) == 60000L, "one-minute window");
        check(ApprovalListener.windowMillis(3) == 180000L, "default window");
        check(ApprovalListener.windowMillis(15) == 900000L, "maximum window");
        check(ApprovalListener.windowMillis(0) < 0 && ApprovalListener.windowMillis(16) < 0,
                "out-of-range window");
        check(ApprovalListener.isBonusText("1906 TL tutarındaki alışverişinizi 3D Secure ile onaylayınız."),
                "BonusFlaş 3D Secure request");
        check(!ApprovalListener.isBonusText("Kampanya bildirimlerini açın."),
                "Unrelated BonusFlaş notification");
        System.out.println("PASS: Android e-Devlet notification action matching");
    }

    private static void check(boolean value, String label) {
        if (!value) throw new AssertionError(label);
    }
}
