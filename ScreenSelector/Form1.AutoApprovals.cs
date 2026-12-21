using System.ComponentModel;
using System.IO;

namespace ScreenSelector;

public partial class Form1
{
    private readonly Button _autoApprovalsNav = new() { Name = "btnNavAutoApprovals" };
    private readonly FlowLayoutPanel _autoApprovalsPage = new() { Name = "pageAutoApprovals" };
    private readonly CheckBox _enableAutoApprovals = new();
    private readonly NumericUpDown _approvalMinutes = new();
    private readonly TextBox _approvalSerial = new();
    private readonly Button _selectApprovalPhone = new();
    private readonly Button _installApprovalHelper = new();
    private readonly Label _approvalConnection = new();
    private readonly Label _approvalActivity = new();
    private readonly System.Windows.Forms.Timer _approvalTimer = new() { Interval = 2000 };
    private CancellationTokenSource? _approvalPoll;
    private DateTimeOffset? _lastAutoApproval;
    private bool _autoApprovalsClosed;

    private void ConfigureAutoApprovalsPage()
    {
        _autoApprovalsNav.Click += (_, _) => ShowPage(_autoApprovalsPage, _autoApprovalsNav,
            "Otomatik Bildirim Onayları", "e-Devlet mobil onayı için bağlı telefon ve son giriş ziyaretini izleyin.");
        panelSidebar.Controls.Add(_autoApprovalsNav);
        _autoApprovalsPage.Dock = DockStyle.Fill;
        _autoApprovalsPage.FlowDirection = FlowDirection.TopDown;
        _autoApprovalsPage.WrapContents = false;
        _autoApprovalsPage.AutoScroll = true;
        _autoApprovalsPage.Padding = new Padding(24, 14, 24, 28);
        _autoApprovalsPage.Visible = false;
        _autoApprovalsPage.VisibleChanged += (_, _) =>
        {
            UpdateAutoApprovalMonitoring();
            UpdateBonusMonitoring();
        };
        panelPages.Controls.Add(_autoApprovalsPage);

        var card = new Panel { BackColor = Color.White, Size = new Size(682, 514) };
        _autoApprovalsPage.Controls.Add(card);
        var title = new Label();
        StyleCardTitle(title, "e-Devlet mobil onayı", 28, 20);
        card.Controls.Add(title);
        ApprovalText(card, new Label(),
            "Bağlı telefondaki e-Devlet bildiriminin doğrudan onay eylemi, giriş sayfası Chrome, Edge, Brave veya Firefox'ta seçtiğiniz süre içinde açıldıysa çalıştırılır.", 55);

        _enableAutoApprovals.AutoSize = true;
        _enableAutoApprovals.Font = new Font("Segoe UI Semibold", 10);
        _enableAutoApprovals.Location = new Point(28, 114);
        _enableAutoApprovals.Text = "Otomatik onayı etkinleştir";
        _enableAutoApprovals.CheckedChanged += (_, _) =>
        {
            if (_loadingSettings) return;
            _settings.AutoApproveEDevlet = _enableAutoApprovals.Checked;
            SaveSettings();
            _approvalPoll?.Cancel();
            UpdateAutoApprovalMonitoring();
        };
        card.Controls.Add(_enableAutoApprovals);

        var minutesLabel = new Label();
        StyleFieldLabel(minutesLabel, "Girişten sonra onay süresi (dakika)", 28, 158);
        card.Controls.Add(minutesLabel);
        _approvalMinutes.SetBounds(314, 153, 75, 29);
        _approvalMinutes.Font = new Font("Segoe UI", 10);
        _approvalMinutes.Minimum = AppSettings.MinAutoApprovalMinutes;
        _approvalMinutes.Maximum = AppSettings.MaxAutoApprovalMinutes;
        _approvalMinutes.AccessibleName = minutesLabel.Text;
        _approvalMinutes.ValueChanged += (_, _) =>
        {
            if (_loadingSettings) return;
            _settings.AutoApprovalMinutes = (int)_approvalMinutes.Value;
            SaveSettings();
            _approvalPoll?.Cancel();
            UpdateAutoApprovalMonitoring();
        };
        card.Controls.Add(_approvalMinutes);

        var serialLabel = new Label();
        StyleFieldLabel(serialLabel, "İzin verilen telefonun ADB seri numarası", 28, 207);
        card.Controls.Add(serialLabel);
        _approvalSerial.SetBounds(28, 232, 398, 30);
        _approvalSerial.Font = new Font("Segoe UI", 10);
        _approvalSerial.BorderStyle = BorderStyle.FixedSingle;
        _approvalSerial.BackColor = Color.FromArgb(247, 248, 252);
        _approvalSerial.AccessibleName = serialLabel.Text;
        _approvalSerial.PlaceholderText = "ADB cihaz seri numarası";
        _approvalSerial.TextChanged += (_, _) =>
        {
            if (_loadingSettings) return;
            _settings.AutoApprovalPhoneSerial = _approvalSerial.Text.Trim();
            SaveSettings();
            _approvalPoll?.Cancel();
            _bonusPoll?.Cancel();
        };
        card.Controls.Add(_approvalSerial);

        _selectApprovalPhone.SetBounds(437, 231, 211, 32);
        _selectApprovalPhone.Text = "Bağlı telefonu seç";
        _selectApprovalPhone.Click += async (_, _) => await SelectApprovalPhoneAsync();
        card.Controls.Add(_selectApprovalPhone);

        _installApprovalHelper.SetBounds(28, 287, 245, 36);
        _installApprovalHelper.Text = "Telefon yardımcısını kur";
        _installApprovalHelper.Click += async (_, _) => await InstallApprovalHelperAsync();
        card.Controls.Add(_installApprovalHelper);
        ApprovalText(card, new Label(),
            "Kurulum, telefona bildirimleri okuyup onay eylemlerini çalıştırabilen bir yardımcı yükler. e-Devlet bildiriminin doğrudan onay eylemi yoksa otomatik yanıt verilmez.", 335);
        ApprovalText(card, new Label(),
            "Sabit eşleşme: https://giris.turkiye.gov.tr/Giris/ • Android paketi: tr.gov.turkiye.edevlet.kapisi", 391);
        ApprovalText(card, _approvalConnection, "ADB bağlantısı kontrol ediliyor…", 447);
        ApprovalText(card, _approvalActivity, "Otomatik onay kapalı.", 476);
        ConfigureBonusApprovalsPage();

        components.Add(_approvalTimer);
        _approvalTimer.Tick += async (_, _) => await RefreshAutoApprovalsAsync();
        Disposed += (_, _) => _approvalPoll?.Cancel();
    }

    private static void ApprovalText(Control parent, Label label, string text, int top)
    {
        StyleDescription(label, text, 28, top);
        label.MaximumSize = new Size(620, 0);
        parent.Controls.Add(label);
    }

    private void LoadAutoApprovalSettings()
    {
        _approvalSerial.Text = _settings.AutoApprovalPhoneSerial;
        _approvalMinutes.Value = _settings.AutoApprovalMinutes;
        _enableAutoApprovals.Checked = _settings.AutoApproveEDevlet;
        _approvalActivity.Text = _settings.AutoApproveEDevlet ? "e-Devlet giriş ziyareti bekleniyor." : "Otomatik onay kapalı.";
        LoadBonusApprovalSettings();
    }

    private void UpdateAutoApprovalMonitoring()
    {
        if (!_settingsLoaded || _autoApprovalsClosed) return;
        _approvalTimer.Enabled = _settings.AutoApproveEDevlet || _autoApprovalsPage.Visible;
        if (_approvalTimer.Enabled) _ = RefreshAutoApprovalsAsync();
        else _approvalPoll?.Cancel();
    }

    private async Task SelectApprovalPhoneAsync()
    {
        _selectApprovalPhone.Enabled = false;
        try
        {
            var adb = AdbPhoneSms.Find();
            if (adb is null) { _approvalConnection.Text = "ADB bulunamadı."; return; }
            var (serial, status) = await adb.FindPhoneAsync(CancellationToken.None);
            _approvalConnection.Text = status;
            if (serial is not null) _approvalSerial.Text = serial;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or Win32Exception)
        {
            _approvalConnection.Text = ex.Message;
        }
        finally { _selectApprovalPhone.Enabled = true; }
    }

    private async Task InstallApprovalHelperAsync()
    {
        _installApprovalHelper.Enabled = false;
        try
        {
            var adb = AdbPhoneSms.Find();
            if (adb is null) { _approvalConnection.Text = "ADB bulunamadı."; return; }
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(65));
            var (serial, status) = await adb.FindPhoneAsync(timeout.Token);
            if (serial is null || serial != _settings.AutoApprovalPhoneSerial)
            {
                _approvalConnection.Text = serial is null ? status : "Bağlı telefonun seri numarası ayardaki değerle eşleşmiyor.";
                return;
            }
            await adb.InstallApprovalCompanionAsync(serial, timeout.Token);
            _approvalActivity.Text = "Telefon yardımcısı kuruldu ve bildirim erişimi verildi.";
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or Win32Exception or OperationCanceledException)
        {
            _approvalActivity.Text = "Kurulum tamamlanamadı: " + ex.Message;
        }
        finally { _installApprovalHelper.Enabled = true; }
    }

    private async Task RefreshAutoApprovalsAsync()
    {
        if (_approvalPoll is not null || _autoApprovalsClosed || !_approvalTimer.Enabled) return;
        using var poll = new CancellationTokenSource();
        _approvalPoll = poll;
        try
        {
            var adb = AdbPhoneSms.Find();
            if (adb is null) { _approvalConnection.Text = "ADB bulunamadı."; return; }
            var (serial, status) = await adb.FindPhoneAsync(poll.Token);
            poll.Token.ThrowIfCancellationRequested();
            _approvalConnection.Text = status;
            if (!_settings.AutoApproveEDevlet)
            {
                _approvalActivity.Text = "Otomatik onay kapalı.";
                return;
            }
            if (serial is null) return;
            if (string.IsNullOrWhiteSpace(_settings.AutoApprovalPhoneSerial) ||
                serial != _settings.AutoApprovalPhoneSerial)
            {
                _approvalActivity.Text = "Bağlı telefonun seri numarası ayardaki değerle eşleşmiyor.";
                return;
            }
            var minutes = _settings.AutoApprovalMinutes;
            var visit = await Task.Run(() => EDevletLoginHistory.FindRecentVisit(DateTimeOffset.UtcNow, minutes), poll.Token);
            poll.Token.ThrowIfCancellationRequested();
            if (visit is null)
            {
                _approvalActivity.Text = $"Son {minutes} dakikada e-Devlet giriş sayfası açılmadı.";
                return;
            }
            if (minutes != _settings.AutoApprovalMinutes) return;
            var result = await adb.CheckEDevletApprovalAsync(serial, visit.Value, minutes, poll.Token);
            poll.Token.ThrowIfCancellationRequested();
            if (result is 1 or 6) _lastAutoApproval = DateTimeOffset.Now;
            _approvalActivity.Text = result switch
            {
                1 => $"Onay eylemi gönderildi; telefon bildirimi kaldırıldı ({DateTime.Now:t}).",
                2 when _lastAutoApproval is not null &&
                       DateTimeOffset.Now - _lastAutoApproval < TimeSpan.FromMinutes(minutes)
                    => $"Son onay eylemi gönderildi ({_lastAutoApproval.Value.LocalDateTime:t}).",
                2 => "Doğrudan onay eylemi olan yeni e-Devlet bildirimi bekleniyor.",
                3 => "Telefon yardımcısının bildirim erişimi yok. Kurulum düğmesini kullanın.",
                4 => "Birden fazla onay eylemi bulundu; işlem yapılmadı.",
                5 => "Telefon bildirim eylemini çalıştıramadı.",
                6 => "Onay eylemi gönderildi; telefon bildirimi kaldırılamadı.",
                _ => "Telefon yardımcısı bulunamadı. Kurulum düğmesini kullanın."
            };
        }
        catch (OperationCanceledException) when (poll.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or Win32Exception)
        {
            _approvalConnection.Text = ex.Message;
        }
        finally { _approvalPoll = null; }
    }

    private void CloseAutoApprovals()
    {
        _autoApprovalsClosed = true;
        _approvalTimer.Stop();
        _approvalPoll?.Cancel();
        CloseBonusApprovals();
    }
}
