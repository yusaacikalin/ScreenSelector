using System.Runtime.InteropServices;

namespace ScreenSelector;

public partial class Form1
{
    private const string ApprovalPageTitle = "Otomatik Bildirim Onayları";
    private readonly Button _approvalsNav = new() { Name = "btnNavApprovals" };
    private readonly FlowLayoutPanel _approvalsPage = new()
    {
        Name = "pageApprovals", Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown,
        WrapContents = false, AutoScroll = true, Padding = new Padding(24, 14, 24, 28), Visible = false
    };
    private readonly CheckBox _enableApprovals = new();
    private readonly CheckBox _dismissApproval = new();
    private readonly NumericUpDown _approvalMinutes = new();
    private readonly Label _browserState = new();
    private readonly Label _approvalState = new();
    private readonly Button _installCompanion = new();
    private readonly Button _checkCompanion = new();
    private CancellationTokenSource? _browserListener, _approvalSession, _companionSetup;

    internal void ShowApprovalsPage() => ShowPage(_approvalsPage, _approvalsNav, ApprovalPageTitle,
        "e-Devlet giriş isteğini bilgisayarınızda inceleyin ve kendiniz yanıtlayın.");

    private void ConfigureApprovalsPage()
    {
        _approvalsNav.Click += (_, _) => ShowApprovalsPage();
        panelSidebar.Controls.Add(_approvalsNav);
        panelPages.Controls.Add(_approvalsPage);

        Panel Card(string title, int height)
        {
            var card = new Panel { BackColor = Color.White, Size = new Size(682, height), Margin = new Padding(3, 3, 3, 12) };
            _approvalsPage.Controls.Add(card);
            var heading = new Label();
            StyleCardTitle(heading, title, 26, 15);
            card.Controls.Add(heading);
            return card;
        }
        static void Description(Panel card, int top, string text, Label? label = null)
        {
            label ??= new Label();
            StyleDescription(label, text, 27, top);
            label.MaximumSize = new Size(625, 0);
            card.Controls.Add(label);
        }
        static void AddButton(Panel card, Button button, string text, int left, int width, EventHandler click)
        {
            button.SetBounds(left, 99, width, 34);
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.Font = new Font("Segoe UI Semibold", 9.5f);
            button.ForeColor = Color.FromArgb(77, 63, 196);
            button.BackColor = Color.FromArgb(239, 237, 255);
            button.Cursor = Cursors.Hand;
            button.Text = text;
            button.Click += click;
            card.Controls.Add(button);
        }

        var options = Card("e-Devlet giriş onayı", 184);
        Description(options, 51, "Giriş sayfasını açtıktan sonra ADB ile bağlı tek telefona gelen isteği gösterir. Bildirimde onay düğmesi varsa doğrudan bu bilgisayarda tıklayabilirsiniz.");
        _enableApprovals.Location = new Point(28, 98);
        _enableApprovals.Text = "İstekleri bilgisayarda göster";
        _enableApprovals.AutoSize = true;
        _enableApprovals.Font = new Font("Segoe UI Semibold", 10);
        var duration = new Label();
        StyleFieldLabel(duration, "Bekleme süresi (dakika)", 396, 102);
        _approvalMinutes.SetBounds(570, 97, 74, 28);
        _approvalMinutes.AccessibleName = duration.Text;
        _approvalMinutes.Minimum = 1;
        _approvalMinutes.Maximum = AppSettings.MaxApprovalMinutes;
        _dismissApproval.Location = new Point(28, 139);
        _dismissApproval.AutoSize = true;
        _dismissApproval.Font = new Font("Segoe UI", 9.5f);
        _dismissApproval.Text = "Onayı ilettikten sonra telefondaki aynı bildirimi kapat";
        options.Controls.AddRange([_enableApprovals, duration, _approvalMinutes, _dismissApproval]);
        _enableApprovals.CheckedChanged += ApprovalSettingsChanged;
        _approvalMinutes.ValueChanged += ApprovalSettingsChanged;
        _dismissApproval.CheckedChanged += ApprovalSettingsChanged;

        var browser = Card("1. Tarayıcı uzantısı", 182);
        Description(browser, 50, "Chrome veya Edge’in Uzantılar sayfasında Geliştirici modunu açın. “Paketlenmemiş öğe yükle” ile aşağıdaki klasörü seçin. Bağlantıyı sınamak için uzantı simgesine tıklayın.");
        AddButton(browser, new Button(), "Klasör yolunu kopyala", 28, 189, (_, _) =>
        {
            try
            {
                Clipboard.SetText(LoginExtension.Folder);
                _browserState.Text = "Klasör yolu kopyalandı. Klasör seçiminde Ctrl+V ile yapıştırın.";
            }
            catch (ExternalException) { _browserState.Text = "Pano meşgul. Yeniden deneyin."; }
        });
        Description(browser, 144, "Uzantı yalnızca giris.turkiye.gov.tr sayfasının açılış zamanını iletir.", _browserState);

        var phone = Card("2. Android telefonu bağlayın", 199);
        Description(phone, 50, "Android 12 veya üzeri bir telefonu ADB ile bağlayın. Yardımcıyı yükleyip telefonda bildirim erişimi verin. İstekleri görmek için telefonun kilidi açık olmalı.");
        AddButton(phone, _installCompanion, "Yardımcıyı yükle", 28, 153, async (_, _) => await SetupCompanionAsync(true));
        AddButton(phone, _checkCompanion, "Bağlantıyı sına", 191, 143, async (_, _) => await SetupCompanionAsync(false));
        _installCompanion.Enabled = ApprovalSession.CanInstall;
        Description(phone, 145, ApprovalSession.CanDisplay ? "İstekleri gösterme kapalı." :
            @"Uygulama klasöründe scrcpy\scrcpy.exe bulunamadı.", _approvalState);
        Disposed += (_, _) => StopApprovalMonitoring();
    }

    private void LoadApprovalSettings()
    {
        _enableApprovals.Checked = _settings.ShowEDevletApprovals;
        _approvalMinutes.Value = _settings.ApprovalMinutes;
        _dismissApproval.Checked = _settings.DismissAfterApproval;
    }

    private void ApprovalSettingsChanged(object? sender, EventArgs e)
    {
        if (_loadingSettings) return;
        _settings.ShowEDevletApprovals = _enableApprovals.Checked;
        _settings.ApprovalMinutes = (int)_approvalMinutes.Value;
        _settings.DismissAfterApproval = _dismissApproval.Checked;
        SaveSettings();
        if (_approvalSession != null)
        {
            _approvalSession.Cancel();
            _approvalState.Text = "Ayar değişti. Giriş sayfasını yeniden açın.";
        }
        if (sender == _enableApprovals) UpdateApprovalMonitoring();
    }

    private async void UpdateApprovalMonitoring()
    {
        _browserListener?.Cancel();
        using var listener = new CancellationTokenSource();
        _browserListener = listener;
        try
        {
            LoginExtension.Register(_settings.ShowEDevletApprovals);
            _browserState.Text = "Uzantı yalnızca giris.turkiye.gov.tr sayfasının açılış zamanını iletir.";
            if (!_settings.ShowEDevletApprovals)
            {
                _approvalState.Text = "İstekleri gösterme kapalı.";
                return;
            }
            _approvalState.Text = ApprovalSession.CanDisplay ? "Giriş sayfasının açılması bekleniyor." :
                @"Uygulama klasöründe scrcpy\scrcpy.exe bulunamadı.";
            await LoginExtension.ListenAsync(time =>
            {
                _browserState.Text = time == 0 ? "Tarayıcı uzantısı bağlı." : $"Giriş sayfası açıldı ({DateTime.Now:T}).";
                if (time != 0 && _approvalSession == null) _ = WatchLoginAsync(time, listener.Token);
            }, listener.Token);
        }
        catch (OperationCanceledException) when (listener.IsCancellationRequested) { }
        catch (Exception e) when (ApprovalSession.IsExpectedError(e) || e is System.Security.SecurityException)
        {
            _browserState.Text = "Uzantı bağlantısı kurulamadı. Dosyaları ve kullanıcı izinlerini kontrol edin.";
        }
        finally
        {
            if (_browserListener == listener) _browserListener = null;
        }
    }

    private async Task WatchLoginAsync(long time, CancellationToken token)
    {
        using var session = CancellationTokenSource.CreateLinkedTokenSource(token);
        _approvalSession = session;
        try
        {
            var login = new ApprovalSession(time, _settings.ApprovalMinutes, _settings.DismissAfterApproval);
            await login.RunAsync(text => _approvalState.Text = text, session.Token);
        }
        catch (OperationCanceledException) when (session.IsCancellationRequested) { }
        catch (Exception e) when (ApprovalSession.IsExpectedError(e))
        {
            _approvalState.Text = e.Message;
            if (!session.IsCancellationRequested)
                notifyIcon.ShowBalloonTip(5000, "e-Devlet giriş isteği", e.Message, ToolTipIcon.Warning);
        }
        finally { _approvalSession = null; }
    }

    private async Task SetupCompanionAsync(bool install)
    {
        using var setup = new CancellationTokenSource();
        _companionSetup = setup;
        _installCompanion.Enabled = _checkCompanion.Enabled = false;
        _approvalState.Text = install ? "Yardımcı yükleniyor…" : "Bağlantı kontrol ediliyor…";
        try { _approvalState.Text = await ApprovalSession.SetupAsync(install, setup.Token); }
        catch (OperationCanceledException) when (setup.IsCancellationRequested) { }
        catch (Exception e) when (ApprovalSession.IsExpectedError(e)) { _approvalState.Text = e.Message; }
        finally
        {
            _companionSetup = null;
            _installCompanion.Enabled = ApprovalSession.CanInstall;
            _checkCompanion.Enabled = true;
        }
    }

    private void StopApprovalMonitoring()
    {
        _companionSetup?.Cancel();
        _approvalSession?.Cancel();
        _browserListener?.Cancel();
    }
}
