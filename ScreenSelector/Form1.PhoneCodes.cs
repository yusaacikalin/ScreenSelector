using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;

namespace ScreenSelector;

public partial class Form1
{
    private readonly Button _phoneCodesNav = new() { Name = "btnNavPhoneCodes" };
    private readonly FlowLayoutPanel _phoneCodesPage = new() { Name = "pagePhoneCodes" };
    private readonly CheckBox _copyPhoneCodes = new();
    private readonly CheckBox _dismissPhoneCodeNotification = new();
    private readonly NumericUpDown _phoneCodeNotificationDuration = new();
    private readonly TextBox _phoneCodeSenders = new();
    private readonly Label _phoneCodeConnection = new();
    private readonly Label _phoneCodeActivity = new();
    private readonly System.Windows.Forms.Timer _phoneCodeTimer = new() { Interval = 2000 };
    private CancellationTokenSource? _phoneCodePoll;
    private PhoneCodeInbox? _phoneCodeInbox;
    private PhoneCodeToastForm? _phoneCodeToast;
    private bool _phoneCodesClosed;

    private void ConfigurePhoneCodesPage()
    {
        _phoneCodesNav.Click += (_, _) => ShowPage(_phoneCodesPage, _phoneCodesNav, "Telefon Kodları",
            "Android telefonunuza gelen SMS doğrulama kodlarını panoya alın.");
        panelSidebar.Controls.Add(_phoneCodesNav);

        _phoneCodesPage.Dock = DockStyle.Fill;
        _phoneCodesPage.FlowDirection = FlowDirection.TopDown;
        _phoneCodesPage.WrapContents = false;
        _phoneCodesPage.AutoScroll = true;
        _phoneCodesPage.Padding = new Padding(24, 14, 24, 28);
        _phoneCodesPage.Visible = false;
        _phoneCodesPage.VisibleChanged += (_, _) => UpdatePhoneCodeMonitoring();
        panelPages.Controls.Add(_phoneCodesPage);

        var card = new Panel { BackColor = Color.White, Size = new Size(682, 374) };
        _phoneCodesPage.Controls.Add(card);

        var title = new Label();
        StyleCardTitle(title, "SMS kodunu kopyala", 28, 20);
        card.Controls.Add(title);
        AddPhoneCodeDescription(card, new Label(),
            "Telefon ADB ile bağlıyken yeni SMS’lerdeki 4, 5 ve 6 haneli doğrulama kodları panoya kopyalanır. Kodu Ctrl+V ile yapıştırabilirsiniz.", 54);

        _copyPhoneCodes.AutoSize = true;
        _copyPhoneCodes.Font = new Font("Segoe UI Semibold", 10);
        _copyPhoneCodes.Location = new Point(28, 107);
        _copyPhoneCodes.TabIndex = 0;
        _copyPhoneCodes.Text = "Kodları otomatik kopyala";
        _copyPhoneCodes.CheckedChanged += (_, _) => PhoneCodeSettingChanged();
        card.Controls.Add(_copyPhoneCodes);

        _dismissPhoneCodeNotification.AutoSize = true;
        _dismissPhoneCodeNotification.Font = _copyPhoneCodes.Font;
        _dismissPhoneCodeNotification.Location = new Point(282, 107);
        _dismissPhoneCodeNotification.TabIndex = 1;
        _dismissPhoneCodeNotification.Text = "Kopyalayınca telefondaki bildirimi kapat";
        _dismissPhoneCodeNotification.CheckedChanged += (_, _) =>
        {
            if (_loadingSettings) return;
            _settings.DismissPhoneCodeNotification = _dismissPhoneCodeNotification.Checked;
            SaveSettings();
            if (!_settings.DismissPhoneCodeNotification) _phoneCodePoll?.Cancel();
        };
        card.Controls.Add(_dismissPhoneCodeNotification);

        var durationLabel = new Label { TabIndex = 2 };
        StyleFieldLabel(durationLabel, "PC bildirimi (saniye)", 28, 154);
        card.Controls.Add(durationLabel);
        _phoneCodeNotificationDuration.SetBounds(183, 149, 70, 29);
        _phoneCodeNotificationDuration.Font = new Font("Segoe UI", 10);
        _phoneCodeNotificationDuration.Minimum = AppSettings.MinPhoneCodeNotificationSeconds;
        _phoneCodeNotificationDuration.Maximum = AppSettings.MaxPhoneCodeNotificationSeconds;
        _phoneCodeNotificationDuration.TabIndex = 3;
        _phoneCodeNotificationDuration.AccessibleName = durationLabel.Text;
        _phoneCodeNotificationDuration.ValueChanged += (_, _) =>
        {
            if (_loadingSettings) return;
            _settings.PhoneCodeNotificationSeconds = (int)_phoneCodeNotificationDuration.Value;
            SaveSettings();
        };
        card.Controls.Add(_phoneCodeNotificationDuration);

        var senderLabel = new Label { TabIndex = 4 };
        StyleFieldLabel(senderLabel, "Göndericiler (isteğe bağlı)", 28, 198);
        card.Controls.Add(senderLabel);
        _phoneCodeSenders.SetBounds(28, 222, 620, 29);
        _phoneCodeSenders.Font = new Font("Segoe UI", 10);
        _phoneCodeSenders.BorderStyle = BorderStyle.FixedSingle;
        _phoneCodeSenders.BackColor = Color.FromArgb(247, 248, 252);
        _phoneCodeSenders.TabIndex = 5;
        _phoneCodeSenders.AccessibleName = senderLabel.Text;
        _phoneCodeSenders.PlaceholderText = "BANKAADI, VPN, +905…";
        _phoneCodeSenders.TextChanged += (_, _) =>
        {
            if (_loadingSettings) return;
            _settings.PhoneCodeSenders = _phoneCodeSenders.Text.Trim();
            SaveSettings();
        };
        card.Controls.Add(_phoneCodeSenders);
        AddPhoneCodeDescription(card, new Label(),
            "Gönderici adlarını veya numaralarını virgülle ayırın. Boş bırakırsanız tüm göndericiler kontrol edilir.", 258);

        AddPhoneCodeDescription(card, _phoneCodeConnection, "ADB bağlantısı kontrol ediliyor…", 306);
        AddPhoneCodeDescription(card, _phoneCodeActivity, "Otomatik kopyalama kapalı.", 338);

        components.Add(_phoneCodeTimer);
        _phoneCodeTimer.Tick += async (_, _) => await RefreshPhoneCodesAsync();
        Disposed += (_, _) =>
        {
            _phoneCodePoll?.Cancel();
            _phoneCodeToast?.Dispose();
        };
    }

    private static void AddPhoneCodeDescription(Control parent, Label label, string text, int top)
    {
        StyleDescription(label, text, 28, top);
        label.MaximumSize = new Size(620, 0);
        parent.Controls.Add(label);
    }

    private void LoadPhoneCodeSettings()
    {
        _phoneCodeSenders.Text = _settings.PhoneCodeSenders;
        _phoneCodeNotificationDuration.Value = _settings.PhoneCodeNotificationSeconds;
        _dismissPhoneCodeNotification.Checked = _settings.DismissPhoneCodeNotification;
        _dismissPhoneCodeNotification.Enabled = _settings.CopyPhoneCodes;
        _copyPhoneCodes.Checked = _settings.CopyPhoneCodes;
        _phoneCodeActivity.Text = _settings.CopyPhoneCodes ? "Yeni bir doğrulama kodu bekleniyor." : "Otomatik kopyalama kapalı.";
    }

    private void PhoneCodeSettingChanged()
    {
        if (_loadingSettings) return;
        _settings.CopyPhoneCodes = _copyPhoneCodes.Checked;
        _dismissPhoneCodeNotification.Enabled = _settings.CopyPhoneCodes;
        SaveSettings();
        _phoneCodeActivity.Text = _settings.CopyPhoneCodes ? "Yeni bir doğrulama kodu bekleniyor." : "Otomatik kopyalama kapalı.";
        if (!_settings.CopyPhoneCodes)
        {
            _phoneCodeInbox = null;
            _phoneCodePoll?.Cancel();
        }
        UpdatePhoneCodeMonitoring();
    }

    private void UpdatePhoneCodeMonitoring()
    {
        if (!_settingsLoaded || _phoneCodesClosed) return;

        _phoneCodeTimer.Enabled = _settings.CopyPhoneCodes || _phoneCodesPage.Visible;
        if (_phoneCodeTimer.Enabled)
            _ = RefreshPhoneCodesAsync();
        else
            _phoneCodePoll?.Cancel();
    }

    private async Task RefreshPhoneCodesAsync()
    {
        if (_phoneCodePoll is not null || _phoneCodesClosed || !_phoneCodeTimer.Enabled) return;
        using var poll = new CancellationTokenSource();
        _phoneCodePoll = poll;
        try
        {
            var adb = AdbPhoneSms.Find();
            if (adb is null)
            {
                _phoneCodeConnection.Text = "ADB bulunamadı. Android SDK Platform-Tools kurulumunu kontrol edin.";
                return;
            }

            var (serial, status) = await adb.FindPhoneAsync(poll.Token);
            poll.Token.ThrowIfCancellationRequested();
            if (serial is null || !_settings.CopyPhoneCodes)
            {
                _phoneCodeConnection.Text = status;
                return;
            }

            if (_phoneCodeInbox?.Serial != serial)
            {
                var phoneTime = await adb.ReadPhoneTimeAsync(serial, poll.Token);
                poll.Token.ThrowIfCancellationRequested();
                _phoneCodeInbox = new PhoneCodeInbox(serial, phoneTime);
            }

            if (_translatingSelection) return;
            var senderFilter = _settings.PhoneCodeSenders;
            var code = await _phoneCodeInbox.FindLatestAsync(adb, senderFilter, poll.Token);
            poll.Token.ThrowIfCancellationRequested();
            _phoneCodeConnection.Text = "Telefon ADB ile bağlı. Yeni SMS’ler izleniyor.";
            if (code is null || senderFilter != _settings.PhoneCodeSenders || _translatingSelection) return;

            CopyPhoneCode(code.Value.Code);
            _phoneCodeInbox.MarkCopied(code.Value.Message);
            _phoneCodeActivity.Text = $"Son kod panoya kopyalandı ({DateTime.Now:t}).";
            ShowPhoneCodeToast();
            if (_settings.DismissPhoneCodeNotification)
            {
                var dismissed = await adb.TryDismissNotificationAsync(serial, code.Value.Message, code.Value.Body, poll.Token);
                poll.Token.ThrowIfCancellationRequested();
                _phoneCodeActivity.Text += dismissed ? " Telefon bildirimi kapatıldı." : " Telefon bildirimi kapatılmadı.";
            }
        }
        catch (OperationCanceledException) when (poll.IsCancellationRequested) { }
        catch (Win32Exception)
        {
            _phoneCodeConnection.Text = "ADB başlatılamadı. Platform-Tools kurulumunu kontrol edin.";
        }
        catch (ExternalException)
        {
            _phoneCodeActivity.Text = "Pano meşgul. Kopyalama yeniden denenecek.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException)
        {
            _phoneCodeConnection.Text = ex.Message;
        }
        finally
        {
            _phoneCodePoll = null;
        }
    }

    private static void CopyPhoneCode(string code)
    {
        using var privacyMarker = new MemoryStream(new byte[] { 0 }, writable: false);
        var data = new DataObject();
        data.SetText(code, TextDataFormat.UnicodeText);
        data.SetData("ExcludeClipboardContentFromMonitorProcessing", false, privacyMarker);
        Clipboard.SetDataObject(data, true, 1, 0);
    }

    private void ShowPhoneCodeToast()
    {
        _phoneCodeToast?.Close();
        var foreground = NativeMethods.GetForegroundWindow();
        var screen = foreground == IntPtr.Zero ? Screen.FromPoint(Cursor.Position) : Screen.FromHandle(foreground);
        var toast = new PhoneCodeToastForm(screen, _settings.PhoneCodeNotificationSeconds);
        _phoneCodeToast = toast;
        toast.FormClosed += (_, _) => _phoneCodeToast = null;
        toast.Show();
    }

    private void ClosePhoneCodes()
    {
        _phoneCodesClosed = true;
        _phoneCodeTimer.Stop();
        _phoneCodePoll?.Cancel();
        _phoneCodeToast?.Close();
    }
}
