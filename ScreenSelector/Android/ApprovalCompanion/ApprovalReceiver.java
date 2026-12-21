package com.screenselector.approvals;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.util.Base64;
import java.nio.charset.StandardCharsets;

public final class ApprovalReceiver extends BroadcastReceiver {
    @Override public void onReceive(Context context, Intent intent) {
        ApprovalListener listener = ApprovalListener.active;
        if (listener == null) { setResultCode(3); return; }
        if ("com.screenselector.approvals.BONUS_PREVIEW".equals(intent.getAction())) {
            try {
                ApprovalListener.BonusPreview preview = listener.previewBonus(System.currentTimeMillis());
                if (preview == null) { setResultCode(2); return; }
                setResultData("B1." + preview.posted + "." + preview.token + "." +
                        encode(preview.title) + "." + encode(preview.body));
                setResultCode(1);
            } catch (RuntimeException ignored) { setResultCode(5); }
            return;
        }
        if ("com.screenselector.approvals.BONUS_APPROVE".equals(intent.getAction())) {
            try {
                setResultCode(listener.approveBonus(intent.getStringExtra("token"), System.currentTimeMillis()));
            } catch (RuntimeException ignored) { setResultCode(5); }
            return;
        }
        if (!"com.screenselector.approvals.CHECK".equals(intent.getAction())) {
            setResultCode(2);
            return;
        }
        long visit = intent.getLongExtra("visit", 0);
        int minutes = intent.getIntExtra("minutes", 3);
        long now = System.currentTimeMillis();
        try {
            setResultCode(listener.approve(visit, now, minutes));
        } catch (RuntimeException ignored) {
            setResultCode(5);
        }
    }

    private static String encode(String text) {
        return Base64.encodeToString(text.getBytes(StandardCharsets.UTF_8),
                Base64.URL_SAFE | Base64.NO_WRAP | Base64.NO_PADDING);
    }
}
