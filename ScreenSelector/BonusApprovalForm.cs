namespace ScreenSelector;

internal sealed class BonusApprovalForm : Form
{
    private readonly Button _approve = new();
    private readonly Button _dismiss = new();
    private readonly Label _status = new();
    private bool _busy;
    internal bool ApprovalAttempted { get; private set; }

    internal BonusApprovalForm(BonusApprovalNotice notice, Func<Task<string>> approve)
    {
        Text = "BonusFlaş mobil onayı";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        TopMost = true;
        ClientSize = new Size(574, 323);
        BackColor = Color.White;
        Font = new Font("Segoe UI", 10);

        Controls.Add(new Label
        {
            Text = notice.Title, Font = new Font("Segoe UI Semibold", 14, FontStyle.Bold),
            AutoSize = true, Location = new Point(24, 19)
        });
        Controls.Add(new Label
        {
            Text = "Tutarı ve işyerini kontrol ederek karar verin.",
            AutoSize = true, Location = new Point(24, 54), ForeColor = Color.FromArgb(70, 78, 98)
        });
        var body = new TextBox
        {
            Text = notice.Body, ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.FixedSingle, BackColor = Color.FromArgb(247, 248, 252),
            Location = new Point(24, 84), Size = new Size(526, 113), TabStop = false
        };
        Controls.Add(body);
        _status.Text = "Yalnızca “Telefonda onayla” düğmesine basarsanız eylem gönderilir. BonusFlaş ek doğrulama isteyebilir.";
        _status.SetBounds(24, 208, 526, 38);
        _status.ForeColor = Color.FromArgb(70, 78, 98);
        Controls.Add(_status);

        _approve.Text = "Telefonda onayla";
        _approve.SetBounds(294, 263, 156, 36);
        _approve.BackColor = Color.FromArgb(34, 112, 84);
        _approve.ForeColor = Color.White;
        _approve.FlatStyle = FlatStyle.Flat;
        _approve.Click += async (_, _) =>
        {
            ApprovalAttempted = true;
            _busy = true;
            _approve.Enabled = false;
            _dismiss.Enabled = false;
            _status.Text = "Telefona onay gönderiliyor…";
            try { _status.Text = await approve(); }
            catch (Exception) { _status.Text = "Onay gönderilemedi; isteği telefondan kontrol edin."; }
            finally
            {
                _busy = false;
                _dismiss.Text = "Kapat";
                _dismiss.Enabled = true;
            }
        };
        Controls.Add(_approve);
        _dismiss.Text = "Vazgeç";
        _dismiss.SetBounds(460, 263, 90, 36);
        _dismiss.Click += (_, _) => Close();
        Controls.Add(_dismiss);
        CancelButton = _dismiss;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_busy) e.Cancel = true;
        base.OnFormClosing(e);
    }
}
