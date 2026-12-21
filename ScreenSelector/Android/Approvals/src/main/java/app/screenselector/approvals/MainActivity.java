package app.screenselector.approvals;

import android.app.Activity;
import android.app.NotificationManager;
import android.content.ComponentName;
import android.content.Intent;
import android.os.Bundle;
import android.provider.Settings;
import android.view.Display;
import android.view.View;
import android.view.WindowInsets;
import android.widget.Button;
import android.widget.TextView;

public final class MainActivity extends Activity {
    private TextView title, message, status;
    private Button primary;
    private ApprovalListener listener;
    private LoginNotice shown;

    @Override protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        setContentView(R.layout.review);
        View panel = findViewById(R.id.panel);
        int padding = panel.getPaddingLeft();
        panel.setOnApplyWindowInsetsListener((v, insets) -> {
            android.graphics.Insets bars = insets.getInsets(WindowInsets.Type.systemBars());
            v.setPadding(padding + bars.left, padding + bars.top, padding + bars.right, padding + bars.bottom);
            return insets;
        });
        title = findViewById(R.id.title);
        message = findViewById(R.id.message);
        status = findViewById(R.id.status);
        primary = findViewById(R.id.primary);
        findViewById(R.id.close).setOnClickListener(v -> finish());
    }

    @Override protected void onResume() {
        super.onResume();
        if (getDisplay() == null || getDisplay().getDisplayId() == Display.DEFAULT_DISPLAY) {
            boolean granted = getSystemService(NotificationManager.class).isNotificationListenerAccessGranted(
                    new ComponentName(this, ApprovalListener.class));
            title.setText(R.string.setup_title);
            message.setText(R.string.setup_info);
            status.setText(granted ? R.string.access_ready : R.string.access_needed);
            primary.setText(R.string.settings);
            primary.setOnClickListener(v -> startActivity(new Intent(Settings.ACTION_NOTIFICATION_LISTENER_SETTINGS)));
            return;
        }

        listener = ApprovalListener.connected;
        shown = listener == null ? null : listener.offered;
        if (!valid()) {
            finish();
            return;
        }
        title.setText(shown.title.isEmpty() ? "e-Devlet Kapısı" : shown.title);
        message.setText(shown.text);
        status.setText(shown.action == null ? R.string.phone_only : R.string.verify);
        primary.setVisibility(shown.action == null ? View.GONE : View.VISIBLE);
        primary.setText(shown.label);
        primary.setOnClickListener(v -> {
            v.setEnabled(false);
            boolean sent = false;
            try {
                if (hasWindowFocus() && valid()) sent = listener.approveFromButton(shown);
            } catch (RuntimeException ignored) {
                // Never retry a user action when its outcome is unknown.
            }
            status.removeCallbacks(validate);
            primary.setVisibility(View.GONE);
            status.setText(sent ? R.string.sent : R.string.failed);
            status.postDelayed(this::finish, 1800);
        });
        status.postDelayed(validate, 500);
    }

    private boolean valid() {
        try { return listener != null && listener.current(shown); }
        catch (RuntimeException ignored) { return false; }
    }

    private final Runnable validate = new Runnable() {
        @Override public void run() {
            if (valid()) status.postDelayed(this, 500);
            else finish();
        }
    };

    @Override protected void onPause() {
        status.removeCallbacks(validate);
        super.onPause();
    }

    @Override protected void onDestroy() {
        if (listener != null && listener.offered == shown) listener.offered = null;
        super.onDestroy();
    }
}
