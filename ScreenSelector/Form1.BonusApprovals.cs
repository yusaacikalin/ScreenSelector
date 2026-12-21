using System.ComponentModel;
using System.IO;

namespace ScreenSelector;

public partial class Form1
{
    private readonly CheckBox _enableBonusApprovals = new();
    private readonly Label _bonusActivity = new();
    private readonly System.Windows.Forms.Timer _bonusTimer = new() { Interval = 2000 };
    private CancellationTokenSource? _bonusPoll;
    private BonusApprovalForm? _bonusPrompt;
    private string? _bonusDisplayedToken;
    private string? _bonusLastAction;
    private DateTimeOffset? _bonusLastActionAt;
    private bool _bonusClosed;

    private void ConfigureBonusApprovalsPage()
    {
        var card = new Panel { BackColor = Color.White, Size = new Size(682, 245) };
        _autoApprovalsPage.Controls.Add(card);
        var title = new Label();
        StyleCardTitle(title, "BonusFlaş mobil onayı", 28, 20);
        card.Controls.Add(title);
        ApprovalText(card, new Label(),
            "3D Secure alışveriş bildiriminin tutarı ve işyeri bilgisini bilgisayarda gösterir. Telefonda sürdür seçildiğinde BonusFlaş açılır; işlem uygulamada tamamlanır.", 55);
        _enableBonusApprovals.AutoSize = true;
        _enableBonusApprovals.Font = new Font("Segoe UI Semibold", 10);
        _enableBonusApprovals.Location = new Point(28, 117);
        _enableBonusApprovals.Text = "BonusFlaş onaylarını bilgisayarda göster";
        _enableBonusApprovals.CheckedChanged += (_, _) =>
        {
            if (_loadingSettings) return;
            _settings.ShowBonusFlashApprovals = _enableBonusApprovals.Checked;
            SaveSettings();
            UpdateBonusMonitoring();
        };
        card.Controls.Add(_enableBonusApprovals);
        ApprovalText(card, new Label(),
            "Yukarıdaki ADB telefonunu kullanır. Pencereyi kapatmanız veya reddetmeniz telefondaki bildirimi onaylamaz.", 153);
        ApprovalText(card, _bonusActivity, "BonusFlaş onayları kapalı.", 193);

        components.Add(_bonusTimer);
        _bonusTimer.Tick += async (_, _) => await RefreshBonusApprovalsAsync();
        Disposed += (_, _) => _bonusPoll?.Cancel();
    }

    private void LoadBonusApprovalSettings()
    {
        _enableBonusApprovals.Checked = _settings.ShowBonusFlashApprovals;
        _bonusActivity.Text = _settings.ShowBonusFlashApprovals
            ? "BonusFlaş 3D Secure bildirimi bekleniyor." : "BonusFlaş onayları kapalı.";
    }

    private void UpdateBonusMonitoring()
    {
        if (!_settingsLoaded || _bonusClosed) return;
        _bonusTimer.Enabled = _settings.ShowBonusFlashApprovals;
        if (_bonusTimer.Enabled) _ = RefreshBonusApprovalsAsync();
        else
        {
            _bonusPoll?.Cancel();
            _bonusPrompt?.Close();
            _bonusActivity.Text = "BonusFlaş onayları kapalı.";
        }
    }

    private async Task RefreshBonusApprovalsAsync()
    {
        if (_bonusPoll is not null || _bonusClosed || !_bonusTimer.Enabled) return;
        using var poll = new CancellationTokenSource();
        _bonusPoll = poll;
        try
        {
            var adb = AdbPhoneSms.Find();
            if (adb is null) { _bonusActivity.Text = "ADB bulunamadı."; return; }
            var (serial, status) = await adb.FindPhoneAsync(poll.Token);
            poll.Token.ThrowIfCancellationRequested();
            if (serial is null) { _bonusActivity.Text = status; return; }
            if (string.IsNullOrWhiteSpace(_settings.AutoApprovalPhoneSerial) ||
                serial != _settings.AutoApprovalPhoneSerial)
            {
                _bonusActivity.Text = "Bağlı telefonun seri numarası yukarıdaki ayarla eşleşmiyor.";
                return;
            }
            var (notice, state) = await adb.ReadBonusApprovalAsync(serial, poll.Token);
            poll.Token.ThrowIfCancellationRequested();
            if (!_settings.ShowBonusFlashApprovals || serial != _settings.AutoApprovalPhoneSerial) return;
            if (notice is null)
            {
                if (_bonusLastActionAt is not null &&
                    DateTimeOffset.Now - _bonusLastActionAt < TimeSpan.FromMinutes(5))
                {
                    _bonusActivity.Text = _bonusLastAction ?? string.Empty;
                    return;
                }
                _bonusActivity.Text = state switch
                {
                    3 => "Telefon yardımcısının bildirim erişimi yok.",
                    5 => "BonusFlaş bildirimi okunamadı. Telefon yardımcısını yeniden kurun.",
                    _ => "BonusFlaş 3D Secure bildirimi bekleniyor."
                };
                return;
            }
            if (_bonusPrompt is not null || notice.Token == _bonusDisplayedToken) return;
            _bonusActivity.Text = "BonusFlaş onay isteği bilgisayarda gösterildi.";
            _bonusDisplayedToken = notice.Token;
            var prompt = new BonusApprovalForm(notice,
                () => ApproveBonusFromComputerAsync(serial, notice.Token));
            _bonusPrompt = prompt;
            prompt.FormClosed += (_, _) =>
            {
                if (_bonusPrompt == prompt) _bonusPrompt = null;
                if (!prompt.ApprovalAttempted && _settings.ShowBonusFlashApprovals)
                    _bonusActivity.Text = "İstek bilgisayarda kapatıldı; telefona onay gönderilmedi.";
                prompt.Dispose();
            };
            prompt.Show();
        }
        catch (OperationCanceledException) when (poll.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or Win32Exception)
        {
            _bonusActivity.Text = ex.Message;
        }
        finally { _bonusPoll = null; }
    }

    private async Task<string> ApproveBonusFromComputerAsync(string serial, string token)
    {
        if (!_settings.ShowBonusFlashApprovals || serial != _settings.AutoApprovalPhoneSerial)
            return ReportBonus("Ayarlar değişti; onay gönderilmedi.");
        try
        {
            var adb = AdbPhoneSms.Find();
            if (adb is null) return ReportBonus("ADB bulunamadı; onay gönderilmedi.");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var (connected, status) = await adb.FindPhoneAsync(timeout.Token);
            if (connected != serial) return ReportBonus(status);
            var result = await adb.ApproveBonusAsync(serial, token, timeout.Token);
            var message = result switch
            {
                1 => "Telefondaki Onayla eylemi açıldı ve bildirim kaldırıldı. Ödeme sonucunu bankadan kontrol edin.",
                6 => "Telefondaki Onayla eylemi açıldı; bildirim kaldırılamadı. Ödeme sonucunu bankadan kontrol edin.",
                7 => "BonusFlaş açıldı. İşlemi telefondaki onay ekranında tamamlayın; ScreenSelector bildirimi kaldırmadı.",
                2 => "İstek değişti veya süresi doldu; onay gönderilmedi.",
                3 => "Telefon yardımcısının bildirim erişimi yok; onay gönderilmedi.",
                _ => "Telefondaki onay eylemi çalıştırılamadı."
            };
            return ReportBonus(message);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException
                                     or Win32Exception or OperationCanceledException)
        {
            return ReportBonus("Onay gönderilemedi: " + ex.Message);
        }
    }

    private string ReportBonus(string message)
    {
        _bonusLastAction = message;
        _bonusLastActionAt = DateTimeOffset.Now;
        _bonusActivity.Text = message;
        return message;
    }

    private void CloseBonusApprovals()
    {
        _bonusClosed = true;
        _bonusTimer.Stop();
        _bonusPoll?.Cancel();
        _bonusPrompt?.Close();
    }
}
