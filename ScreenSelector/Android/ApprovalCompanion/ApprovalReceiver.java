package com.screenselector.approvals;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;

public final class ApprovalReceiver extends BroadcastReceiver {
    @Override public void onReceive(Context context, Intent intent) {
        ApprovalListener listener = ApprovalListener.active;
        if (listener == null) { setResultCode(3); return; }
        long visit = intent.getLongExtra("visit", 0);
        int minutes = intent.getIntExtra("minutes", 3);
        long now = System.currentTimeMillis();
        try {
            setResultCode(listener.approve(visit, now, minutes));
        } catch (RuntimeException ignored) {
            setResultCode(5);
        }
    }
}
