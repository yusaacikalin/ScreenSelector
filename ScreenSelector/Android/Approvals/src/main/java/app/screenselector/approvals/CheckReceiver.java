package app.screenselector.approvals;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;

/** Protected by android.permission.DUMP. Only return a status, never notification data. */
public final class CheckReceiver extends BroadcastReceiver {
    @Override public void onReceive(Context context, Intent intent) {
        ApprovalListener service = ApprovalListener.connected;
        String result = "access";
        try {
            if (service != null) {
                if (intent.hasExtra("elapsed")) {
                    result = service.check(intent.getIntExtra("elapsed", -1),
                            intent.getIntExtra("lifetime", 0), intent.getBooleanExtra("dismiss", false));
                } else {
                    result = service.current(service.offered) ? "open" : "idle";
                }
            }
        } catch (RuntimeException e) {
            result = "unavailable";
        }
        setResultData(result);
    }
}
