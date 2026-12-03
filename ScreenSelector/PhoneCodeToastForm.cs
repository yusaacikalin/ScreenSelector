using System.Diagnostics;

namespace ScreenSelector;

internal sealed class PhoneCodeToastForm : Form
{
    private const int FadeMilliseconds = 200;
    private readonly Screen _screen;
    private readonly System.Windows.Forms.Timer _timer = new();
    private readonly Stopwatch _fade = new();

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= 0x08000000 | 0x00000080; // NOACTIVATE | TOOLWINDOW
            return parameters;
        }
    }

    internal PhoneCodeToastForm(Screen screen, int displaySeconds)
    {
        _screen = screen;
        AutoScaleDimensions = new SizeF(7, 15);
        AutoScaleMode = AutoScaleMode.Font;
        Font = new Font("Segoe UI", 9);
        ClientSize = new Size(224, 48);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = Color.FromArgb(26, 31, 47);
        Cursor = Cursors.Hand;
        Text = "Kod kopyalandı";

        var check = new Label
        {
            Bounds = new Rectangle(14, 0, 30, 48),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left,
            Text = "✓",
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI Symbol", 13, FontStyle.Bold),
            ForeColor = Color.FromArgb(100, 225, 171)
        };
        var message = new Label
        {
            Bounds = new Rectangle(52, 0, 156, 48),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            Text = Text,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font("Segoe UI Semibold", 11),
            ForeColor = Color.White
        };
        Controls.Add(message);
        Controls.Add(check);
        Click += (_, _) => StartFade();
        check.Click += (_, _) => StartFade();
        message.Click += (_, _) => StartFade();

        _timer.Interval = displaySeconds * 1000;
        _timer.Tick += (_, _) =>
        {
            if (!_fade.IsRunning)
            {
                StartFade();
                return;
            }

            Opacity = Math.Max(0, 1 - _fade.Elapsed.TotalMilliseconds / FadeMilliseconds);
            if (Opacity <= 0) Close();
        };
        PositionAtBottom();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        PositionAtBottom();
        _timer.Start();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        PositionAtBottom();
    }

    private void PositionAtBottom()
    {
        var area = _screen.WorkingArea;
        var margin = (int)Math.Round(20 * DeviceDpi / 96F);
        Location = new Point(area.Left + (area.Width - Width) / 2, area.Bottom - Height - margin);
    }

    private void StartFade()
    {
        if (_fade.IsRunning) return;
        _timer.Stop();
        _fade.Start();
        _timer.Interval = 16;
        _timer.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }
}
