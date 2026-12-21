package com.screenselector.approvals;

public final class ApprovalMatcherChecks {
    public static void main(String[] args) {
        check(ApprovalListener.isLoginText("e-Devlet Mobil Onay"), "login text");
        check(ApprovalListener.isLoginText("Hesabınıza giriş isteği"), "Turkish login text");
        check(!ApprovalListener.isLoginText("Belge indirme işlemi"), "unrelated request");
        check(ApprovalListener.isApprovalAction("ONAYLA"), "approval action");
        check(!ApprovalListener.isApprovalAction("Reddet"), "reject action");
        check(!ApprovalListener.isApprovalAction("Uygulamayı Aç"), "open action");
        System.out.println("PASS: Android e-Devlet notification action matching");
    }

    private static void check(boolean value, String label) {
        if (!value) throw new AssertionError(label);
    }
}
