using System.Diagnostics;

namespace ScreenSelector
{
    public partial class Form1 : Form
    {
        private const int HotkeyId = 0x5343;
        private const int TranslateHotkeyId = 0x5344;
        private enum ShortcutCapture { None, Selection, Translation, Music }
        private readonly bool _launchMinimized;
        private readonly Icon _applicationIcon;
        private AppSettings _settings = new();
        private bool _loadingSettings;
        private ShortcutCapture _capturingShortcut;
        private bool _selectionHotkeyRegistered;
        private bool _translationHotkeyRegistered;
        private bool _translatingSelection;
        private readonly Panel cardTranslateShortcut = new();
        private readonly Label lblTranslateShortcutState = new();
        private readonly TextBox txtTranslateShortcut = new();
        private readonly Button btnChangeTranslateShortcut = new();
        private readonly ComboBox cmbTranslateShortcutLanguage = new();
        private bool _selectionOpen;
        private SelectionSession? _selectionSession;
        private bool _allowExit;
        private bool _settingsLoaded;

        private static readonly LanguageOption[] Languages =
        {
            new("Otomatik algıla", "auto", string.Empty),
            new("Türkçe", "tr", "tr-TR"), new("İngilizce", "en", "en-US"),
            new("Almanca", "de", "de-DE"), new("Fransızca", "fr", "fr-FR"),
            new("İspanyolca", "es", "es-ES"), new("İtalyanca", "it", "it-IT"),
            new("Portekizce", "pt", "pt-BR"), new("Rusça", "ru", "ru-RU"),
            new("Arapça", "ar", "ar-SA"), new("Japonca", "ja", "ja-JP"),
            new("Korece", "ko", "ko-KR"), new("Çince (Basitleştirilmiş)", "zh", "zh-CN")
        };

        public Form1() : this(false)
        {
        }

        public Form1(bool launchMinimized)
        {
            _launchMinimized = launchMinimized;
            InitializeComponent();
            _applicationIcon = LoadApplicationIcon();
            Icon = _applicationIcon;
            notifyIcon.Icon = _applicationIcon;
            Text = "Screen Selector";
            ModernWindowBehavior.EnableDragging(this, panelHeader);
            ApplyInterfaceLayout();
            toolTip.SetToolTip(btnSelectNow, "Atanmış kısayol ile aynı seçim ekranını açar.");
            toolTip.SetToolTip(btnSwapLanguages, "Kaynak ve hedef dili değiştir");
            toolTip.SetToolTip(btnHeaderWindowMinimize, "Görev çubuğuna küçült");
            toolTip.SetToolTip(btnHeaderClose, "Bildirim alanına küçült");
        }

        private static Icon LoadApplicationIcon()
        {
            try
            {
                return Icon.ExtractAssociatedIcon(Application.ExecutablePath)
                    ?? (Icon)SystemIcons.Application.Clone();
            }
            catch
            {
                return (Icon)SystemIcons.Application.Clone();
            }
        }

        private void ApplyInterfaceLayout()
        {
            var sidebarText = Color.FromArgb(174, 181, 201);
            var sidebarBackground = Color.FromArgb(20, 24, 38);

            ConfigureNavButton(btnNavSelection, "▣  Seçim", 126, sidebarText, sidebarBackground);
            ConfigureNavButton(btnNavTranslation, "文  Çeviri", 178, sidebarText, sidebarBackground);
            ConfigureNavButton(btnNavMusic, "♫  Şarkı", 230, sidebarText, sidebarBackground);
            ConfigureNavButton(_phoneCodesNav, "▤  Telefon Kodları", 282, sidebarText, sidebarBackground);
            ConfigureNavButton(_autoApprovalsNav, "✓  Otomatik Bildirim Onayları", 334, sidebarText, sidebarBackground);
            _autoApprovalsNav.Font = new Font("Segoe UI Semibold", 8.5F);
            ConfigureNavButton(btnNavSettings, "⚙  Ayarlar", 386, sidebarText, sidebarBackground);
            btnNavSelection.TabIndex = 0;
            btnNavTranslation.TabIndex = 1;
            btnNavMusic.TabIndex = 2;
            _phoneCodesNav.TabIndex = 3;
            _autoApprovalsNav.TabIndex = 4;
            btnNavSettings.TabIndex = 5;
            ConfigurePhoneCodesPage();
            ConfigureAutoApprovalsPage();

            StyleCardTitle(lblHotkeyTitle, "Seçim kısayolu", 28, 20);
            StyleFieldLabel(lblShortcutLabel, "Etkin kısayol", 345, 65);

            StyleCardTitle(lblFeaturesTitle, "Tek seçim, üç işlem", 28, 20);
            StyleDescription(lblFeaturesDescription,
                "Seçtiğiniz alanı ihtiyacınıza göre anında işleyin.", 28, 53);
            ConfigureFeature(featureText, lblFeatureTextIcon, lblFeatureTextTitle,
                lblFeatureTextDescription, 28, "T", "Metni çıkar",
                "Ekrandaki yazıyı seçip panoya kopyalayın.", Color.FromArgb(91, 76, 230));
            ConfigureFeature(featureTranslate, lblFeatureTranslateIcon, lblFeatureTranslateTitle,
                lblFeatureTranslateDescription, 241, "文", "Çevir",
                "Seçili metni tercih ettiğiniz dile çevirin.", Color.FromArgb(31, 154, 132));
            ConfigureFeature(featureMusic, lblFeatureMusicIcon, lblFeatureMusicTitle,
                lblFeatureMusicDescription, 454, "♫", "Şarkıyı bul",
                "Bilgisayarınızda çalan parçayı tanıyın.", Color.FromArgb(232, 117, 64));

            StyleCardTitle(lblTranslationTitle, "Çeviri ayarları", 28, 20);
            StyleDescription(lblTranslationDescription,
                "Metin çevirilerinde kullanılacak dilleri belirleyin.", 28, 53);
            StyleFieldLabel(lblSourceLanguage, "Kaynak dil", 28, 87);
            StyleFieldLabel(lblTargetLanguage, "Hedef dil", 387, 87);
            ConfigureLanguageCombo(cmbSourceLanguage, 28);
            ConfigureLanguageCombo(cmbTargetLanguage, 387);
            ConfigureTranslateShortcutCard();
            cardTranslation.Height = 224;
            lblTranslationHint.Text = "Çeviri, Google Translate web sayfasından alınır. İnternet bağlantısı gerekir.";
            var googlePageLink = new LinkLabel
            {
                Text = "Google sayfasını aç", AutoSize = true, Location = new Point(28, 185),
                Font = new Font("Segoe UI", 9F), LinkColor = Color.FromArgb(91, 76, 230)
            };
            googlePageLink.LinkClicked += async (_, _) =>
            {
                try { await GoogleTranslateWebsite.ShowPageAsync(); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "Google Çeviri", MessageBoxButtons.OK, MessageBoxIcon.Information); }
            };
            cardTranslation.Controls.Add(googlePageLink);

            StyleCardTitle(lblStartupTitle, "Başlangıç davranışı", 28, 20);
            StyleDescription(lblStartupDescription,
                "ScreenSelector'ın Windows ile nasıl başlayacağını seçin.", 28, 53);
            ConfigureCheck(chkStartWithWindows, "Windows ile başlat", 28);
            ConfigureCheck(chkStartMinimized, "Bildirim alanında başlat", 340);

            StyleCardTitle(lblMusicTitle, "Şarkı tanıma", 28, 20);
            StyleDescription(lblMusicDescription,
                "AudD erişim anahtarınızı girerek bilgisayarınızda çalan parçayı bulun.", 28, 53);
            StyleFieldLabel(lblToken, "AudD API anahtarı", 28, 91);
            ConfigureMusicPage();

            btnNavSelection_Click(this, EventArgs.Empty);
        }

        private static void ConfigureNavButton(Button button, string text, int top, Color foreColor, Color backColor)
        {
            button.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            button.BackColor = backColor;
            button.Cursor = Cursors.Hand;
            button.FlatAppearance.BorderSize = 0;
            button.FlatAppearance.MouseDownBackColor = Color.FromArgb(48, 54, 76);
            button.FlatAppearance.MouseOverBackColor = Color.FromArgb(35, 41, 61);
            button.FlatStyle = FlatStyle.Flat;
            button.Font = new Font("Segoe UI Semibold", 10F);
            button.ForeColor = foreColor;
            button.Location = new Point(18, top);
            button.Padding = new Padding(9, 0, 0, 0);
            button.Size = new Size(190, 44);
            button.Text = text;
            button.TextAlign = ContentAlignment.MiddleLeft;
            button.UseVisualStyleBackColor = false;
        }

        private static void StyleCardTitle(Label label, string text, int left, int top)
        {
            label.AutoSize = true;
            label.Font = new Font("Segoe UI Semibold", 14F, FontStyle.Bold);
            label.ForeColor = Color.FromArgb(29, 35, 54);
            label.Location = new Point(left, top);
            label.Text = text;
        }

        private static void StyleDescription(Label label, string text, int left, int top)
        {
            label.AutoSize = true;
            label.Font = new Font("Segoe UI", 9.5F);
            label.ForeColor = Color.FromArgb(94, 103, 124);
            label.Location = new Point(left, top);
            label.Text = text;
        }

        private static void StyleFieldLabel(Label label, string text, int left, int top)
        {
            label.AutoSize = true;
            label.Font = new Font("Segoe UI Semibold", 9F);
            label.ForeColor = Color.FromArgb(75, 84, 106);
            label.Location = new Point(left, top);
            label.Text = text;
        }

        private static void ConfigureFeature(Panel panel, Label icon, Label title, Label description,
            int left, string iconText, string titleText, string descriptionText, Color accent)
        {
            panel.BackColor = Color.FromArgb(246, 248, 252);
            panel.Controls.Add(description);
            panel.Controls.Add(title);
            panel.Controls.Add(icon);
            panel.Location = new Point(left, 86);
            panel.Size = new Size(199, 112);

            icon.AutoSize = true;
            icon.Font = new Font("Segoe UI", 17F, FontStyle.Bold);
            icon.ForeColor = accent;
            icon.Location = new Point(14, 17);
            icon.Text = iconText;

            title.AutoSize = true;
            title.Font = new Font("Segoe UI Semibold", 10F, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(35, 42, 62);
            title.Location = new Point(52, 27);
            title.Text = titleText;

            description.Font = new Font("Segoe UI", 8.5F);
            description.ForeColor = Color.FromArgb(101, 111, 133);
            description.Location = new Point(16, 68);
            description.Size = new Size(169, 34);
            description.Text = descriptionText;
        }

        private void ConfigureLanguageCombo(ComboBox combo, int left)
        {
            combo.DropDownStyle = ComboBoxStyle.DropDownList;
            combo.Font = new Font("Segoe UI", 10F);
            combo.Location = new Point(left, 110);
            combo.Size = new Size(267, 25);
            combo.SelectedIndexChanged += language_SelectedIndexChanged;
        }

        private void ConfigureTranslateShortcutCard()
        {
            cardTranslateShortcut.BackColor = Color.White;
            cardTranslateShortcut.Size = new Size(682, 213);
            cardTranslateShortcut.Margin = new Padding(3, 3, 3, 14);
            cardTranslateShortcut.Name = nameof(cardTranslateShortcut);
            cardTranslateShortcut.TabIndex = 1;
            pageTranslation.Controls.Add(cardTranslateShortcut);

            var title = new Label();
            StyleCardTitle(title, "Seçili metni yerinde çevir", 28, 20);
            cardTranslateShortcut.Controls.Add(title);
            var description = new Label();
            StyleDescription(description, "Bir uygulamada metin seçin; kısayol çevirip seçimin yerine yapıştırsın.", 28, 53);
            cardTranslateShortcut.Controls.Add(description);
            var shortcutLabel = new Label();
            StyleFieldLabel(shortcutLabel, "Çeviri kısayolu", 28, 87);
            cardTranslateShortcut.Controls.Add(shortcutLabel);
            var languageLabel = new Label();
            StyleFieldLabel(languageLabel, "Çevrilecek dil", 387, 87);
            cardTranslateShortcut.Controls.Add(languageLabel);

            txtTranslateShortcut.BackColor = Color.FromArgb(247, 248, 252);
            txtTranslateShortcut.BorderStyle = BorderStyle.FixedSingle;
            txtTranslateShortcut.Font = new Font("Segoe UI Semibold", 11F);
            txtTranslateShortcut.ForeColor = Color.FromArgb(31, 37, 56);
            txtTranslateShortcut.Location = new Point(28, 114);
            txtTranslateShortcut.ReadOnly = true;
            txtTranslateShortcut.Size = new Size(158, 27);
            txtTranslateShortcut.TextAlign = HorizontalAlignment.Center;
            cardTranslateShortcut.Controls.Add(txtTranslateShortcut);

            btnChangeTranslateShortcut.BackColor = Color.FromArgb(238, 236, 255);
            btnChangeTranslateShortcut.Cursor = Cursors.Hand;
            btnChangeTranslateShortcut.FlatAppearance.BorderSize = 0;
            btnChangeTranslateShortcut.FlatStyle = FlatStyle.Flat;
            btnChangeTranslateShortcut.Font = new Font("Segoe UI Semibold", 9F);
            btnChangeTranslateShortcut.ForeColor = Color.FromArgb(82, 68, 221);
            btnChangeTranslateShortcut.Location = new Point(198, 110);
            btnChangeTranslateShortcut.Size = new Size(158, 36);
            btnChangeTranslateShortcut.Text = "Kısayolu değiştir";
            btnChangeTranslateShortcut.Click += btnChangeTranslateShortcut_Click;
            cardTranslateShortcut.Controls.Add(btnChangeTranslateShortcut);

            cmbTranslateShortcutLanguage.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbTranslateShortcutLanguage.Font = new Font("Segoe UI", 10F);
            cmbTranslateShortcutLanguage.Location = new Point(387, 114);
            cmbTranslateShortcutLanguage.Size = new Size(263, 25);
            cmbTranslateShortcutLanguage.SelectedIndexChanged += translateShortcutLanguage_SelectedIndexChanged;
            cardTranslateShortcut.Controls.Add(cmbTranslateShortcutLanguage);

            lblTranslateShortcutState.Font = new Font("Segoe UI", 8.5F);
            lblTranslateShortcutState.ForeColor = Color.FromArgb(90, 102, 126);
            lblTranslateShortcutState.Location = new Point(28, 159);
            lblTranslateShortcutState.Size = new Size(622, 39);
            lblTranslateShortcutState.Text = "Kaynak dil otomatik algılanır. Tek tuş veya bir değiştirici + bir tuş atayın.";
            cardTranslateShortcut.Controls.Add(lblTranslateShortcutState);
        }

        private void ConfigureCheck(CheckBox check, string text, int left)
        {
            check.AutoSize = true;
            check.Font = new Font("Segoe UI", 9.5F);
            check.ForeColor = Color.FromArgb(56, 64, 84);
            check.Location = new Point(left, 102);
            check.Text = text;
            check.UseVisualStyleBackColor = true;
            check.CheckedChanged += startup_CheckedChanged;
        }

        private void Form1_Load(object? sender, EventArgs e)
        {
            _loadingSettings = true;
            _settings = AppSettings.Load();
            cmbSourceLanguage.DataSource = Languages.ToArray();
            cmbSourceLanguage.DisplayMember = nameof(LanguageOption.Name);
            cmbTargetLanguage.DataSource = Languages.Where(language => language.Code != "auto").ToArray();
            cmbTargetLanguage.DisplayMember = nameof(LanguageOption.Name);
            cmbTranslateShortcutLanguage.DataSource = Languages.Where(language => language.Code != "auto").ToArray();
            cmbTranslateShortcutLanguage.DisplayMember = nameof(LanguageOption.Name);
            SelectLanguage(cmbSourceLanguage, _settings.SourceLanguage);
            SelectLanguage(cmbTargetLanguage, _settings.TargetLanguage);
            SelectLanguage(cmbTranslateShortcutLanguage, _settings.TranslateHotkeyLanguage);
            chkStartWithWindows.Checked = _settings.StartWithWindows;
            chkStartMinimized.Checked = _settings.StartMinimized;
            txtAudDToken.Text = _settings.AudDToken;
            txtShortcut.Text = FormatShortcut(_settings.HotkeyModifiers, _settings.HotkeyKey);
            txtTranslateShortcut.Text = FormatShortcut(_settings.TranslateHotkeyModifiers, _settings.TranslateHotkeyKey);
            LoadMusicSettings();
            LoadPhoneCodeSettings();
            LoadAutoApprovalSettings();
            _loadingSettings = false;
            _settingsLoaded = true;
            UpdatePhoneCodeMonitoring();
            UpdateAutoApprovalMonitoring();
            UpdateBonusMonitoring();

            RegisterCurrentHotkey(showError: true);
            RegisterTranslateHotkey(showError: true);
            RegisterMusicHotkey();
            if (_spotifyConnection?.HasSavedConnection == true)
                BeginInvoke((Action)(async () => await RefreshPlaylistsAsync()));
            if (_launchMinimized)
            {
                BeginInvoke(MinimizeToTray);
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // RegisterHotKey is tied to the native window handle. If WinForms ever
            // recreates that handle, immediately bind the configured shortcut again.
            if (_settingsLoaded && !_allowExit)
            {
                RegisterCurrentHotkey(showError: false);
                RegisterTranslateHotkey(showError: false);
                RegisterMusicHotkey();
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WmHotkey && _capturingShortcut != ShortcutCapture.None)
                return;
            if (m.Msg == NativeMethods.WmHotkey && m.WParam.ToInt32() == MusicHotkeyId)
            {
                BeginInvoke(StartMusicCapture);
                return;
            }
            if (m.Msg == NativeMethods.WmHotkey && m.WParam.ToInt32() == HotkeyId)
            {
                BeginInvoke(StartSelection);
                return;
            }
            if (m.Msg == NativeMethods.WmHotkey && m.WParam.ToInt32() == TranslateHotkeyId)
            {
                var targetWindow = NativeMethods.GetForegroundWindow();
                BeginInvoke((Action)(() => TranslateSelectedTextAsync(targetWindow)));
                return;
            }
            base.WndProc(ref m);
        }

        private bool RegisterCurrentHotkey(bool showError)
        {
            if (IsHandleCreated) NativeMethods.UnregisterHotKey(Handle, HotkeyId);
            var registered = NativeMethods.RegisterHotKey(Handle, HotkeyId,
                _settings.HotkeyModifiers | HotkeyModifiers.NoRepeat, _settings.HotkeyKey);
            _selectionHotkeyRegistered = registered;
            UpdateHotkeyStatus();
            if (!registered && showError)
            {
                MessageBox.Show("Seçtiğiniz kısayol başka bir uygulama tarafından kullanılıyor. Lütfen farklı bir kısayol seçin.",
                    "Kısayol kaydedilemedi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            return registered;
        }

        private bool RegisterTranslateHotkey(bool showError)
        {
            if (IsHandleCreated) NativeMethods.UnregisterHotKey(Handle, TranslateHotkeyId);
            var registered = NativeMethods.RegisterHotKey(Handle, TranslateHotkeyId,
                _settings.TranslateHotkeyModifiers | HotkeyModifiers.NoRepeat, _settings.TranslateHotkeyKey);
            _translationHotkeyRegistered = registered;
            UpdateHotkeyStatus();
            if (!registered && showError)
            {
                MessageBox.Show("Çeviri kısayolu başka bir uygulama tarafından kullanılıyor. Lütfen farklı bir kısayol seçin.",
                    "Çeviri kısayolu kaydedilemedi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            return registered;
        }

        private void UpdateHotkeyStatus()
        {
            var bothRegistered = _selectionHotkeyRegistered && _translationHotkeyRegistered && _musicHotkeyRegistered;
            lblReady.Text = bothRegistered ? "Kısayollar dinleniyor" : "Kısayol kullanılamıyor";
            lblReadyDot.ForeColor = bothRegistered ? Color.FromArgb(75, 220, 160) : Color.FromArgb(248, 104, 116);
        }

        private async void TranslateSelectedTextAsync(IntPtr targetWindow)
        {
            if (_translatingSelection || targetWindow == IntPtr.Zero) return;
            _translatingSelection = true;
            try
            {
                var shortcutKey = _settings.TranslateHotkeyKey;
                var targetLanguage = _settings.TranslateHotkeyLanguage;
                var selectedText = await SelectedTextTranslation.ReadSelectionAsync(targetWindow,
                    shortcutKey);
                if (string.IsNullOrWhiteSpace(selectedText))
                {
                    ShowTranslationNotice("Çevrilecek seçili metin bulunamadı.");
                    return;
                }

                var translated = await TranslationService.TranslateAsync(selectedText, "auto",
                    targetLanguage, CancellationToken.None);
                var currentSelection = await SelectedTextTranslation.ReadSelectionAsync(targetWindow,
                    shortcutKey);
                if (currentSelection != selectedText)
                    throw new InvalidOperationException("Çeviri sırasında metin seçimi değişti; metin değiştirilmedi.");
                await SelectedTextTranslation.ReplaceSelectionAsync(targetWindow, translated.Text);
            }
            catch (Exception ex)
            {
                ShowTranslationNotice($"Çeviri yapılamadı: {ex.Message}");
            }
            finally
            {
                _translatingSelection = false;
            }
        }

        private void ShowTranslationNotice(string message)
        {
            if (!IsDisposed && notifyIcon.Visible)
                notifyIcon.ShowBalloonTip(3500, "ScreenSelector", message, ToolTipIcon.Info);
        }

        private void StartSelection()
        {
            if (_selectionOpen) return;
            _selectionOpen = true;
            // Starting a capture also enters tray mode. Completing or cancelling
            // the selection must never bring the main window to the foreground.
            MinimizeToTray();
            try
            {
                var selectionSession = new SelectionSession(_settings);
                _selectionSession = selectionSession;
                selectionSession.Closed += SelectionSession_Closed;
                selectionSession.Show();
            }
            catch (Exception ex)
            {
                _selectionSession?.Dispose();
                _selectionSession = null;
                _selectionOpen = false;
                MessageBox.Show($"Alan seçme ekranı açılamadı.\n\n{ex.Message}", "ScreenSelector",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void SelectionSession_Closed(object? sender, EventArgs e)
        {
            if (sender is not SelectionSession selectionSession || selectionSession != _selectionSession) return;

            selectionSession.Closed -= SelectionSession_Closed;
            selectionSession.Dispose();
            _selectionSession = null;
            _selectionOpen = false;
        }

        private void ShowMainWindow()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        private void SaveSettings()
        {
            if (!_loadingSettings) _settings.Save();
        }

        private static void SelectLanguage(ComboBox combo, string code)
        {
            for (var i = 0; i < combo.Items.Count; i++)
            {
                if (combo.Items[i] is LanguageOption option && option.Code == code)
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
            combo.SelectedIndex = 0;
        }

        private void btnChangeShortcut_Click(object? sender, EventArgs e)
        {
            EndShortcutCapture();
            _capturingShortcut = ShortcutCapture.Selection;
            txtShortcut.Text = "Yeni kısayola basın…";
            txtShortcut.BackColor = Color.FromArgb(255, 250, 224);
            lblHotkeyState.Text = "Tek bir tuşa veya istediğiniz tuş birleşimine basın. Esc: iptal";
            btnChangeShortcut.Text = "Dinliyor…";
            Focus();
        }

        private void btnChangeTranslateShortcut_Click(object? sender, EventArgs e)
        {
            EndShortcutCapture();
            _capturingShortcut = ShortcutCapture.Translation;
            txtTranslateShortcut.Text = "Yeni kısayola basın…";
            txtTranslateShortcut.BackColor = Color.FromArgb(255, 250, 224);
            lblTranslateShortcutState.Text = "Tek tuşa veya bir değiştirici + tuşa basın. Esc: iptal";
            btnChangeTranslateShortcut.Text = "Dinliyor…";
            Focus();
        }

        private void Form1_KeyDown(object? sender, KeyEventArgs e)
        {
            if (_capturingShortcut == ShortcutCapture.None) return;
            e.Handled = true;
            e.SuppressKeyPress = true;
            if (e.KeyCode == Keys.Escape) { EndShortcutCapture(); return; }
            if (e.KeyCode is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin) return;

            var modifiers = HotkeyModifiers.None;
            if (e.Control) modifiers |= HotkeyModifiers.Control;
            if (e.Shift) modifiers |= HotkeyModifiers.Shift;
            if (e.Alt) modifiers |= HotkeyModifiers.Alt;
            if ((NativeMethods.GetAsyncKeyState((int)Keys.LWin) & 0x8000) != 0 ||
                (NativeMethods.GetAsyncKeyState((int)Keys.RWin) & 0x8000) != 0) modifiers |= HotkeyModifiers.Win;
            if (_capturingShortcut == ShortcutCapture.Music)
            {
                if ((e.KeyCode == _settings.HotkeyKey && modifiers == _settings.HotkeyModifiers) ||
                    (e.KeyCode == _settings.TranslateHotkeyKey && modifiers == _settings.TranslateHotkeyModifiers))
                {
                    _musicShortcutStatus.Text = "Bu kısayol uygulamada başka bir işlem için kullanılıyor.";
                    return;
                }
                var previousMusicKey = _settings.MusicHotkeyKey;
                var previousMusicModifiers = _settings.MusicHotkeyModifiers;
                _settings.MusicHotkeyKey = e.KeyCode;
                _settings.MusicHotkeyModifiers = modifiers;
                if (!RegisterMusicHotkey())
                {
                    _settings.MusicHotkeyKey = previousMusicKey;
                    _settings.MusicHotkeyModifiers = previousMusicModifiers;
                    RegisterMusicHotkey();
                    _musicShortcutStatus.Text = "Bu kısayol kullanımda; başka bir tuş birleşimi deneyin.";
                    return;
                }
                SaveSettings();
                EndShortcutCapture();
                return;
            }
            if (_capturingShortcut == ShortcutCapture.Translation)
            {
                var modifierCount = (e.Control ? 1 : 0) + (e.Shift ? 1 : 0) + (e.Alt ? 1 : 0);
                if (modifierCount > 1)
                {
                    lblTranslateShortcutState.Text = "En fazla iki tuş kullanın: bir değiştirici ve bir ana tuş.";
                    return;
                }

                var previousTranslateKey = _settings.TranslateHotkeyKey;
                var previousTranslateModifiers = _settings.TranslateHotkeyModifiers;
                _settings.TranslateHotkeyKey = e.KeyCode;
                _settings.TranslateHotkeyModifiers = modifiers;
                if (!RegisterTranslateHotkey(showError: false))
                {
                    _settings.TranslateHotkeyKey = previousTranslateKey;
                    _settings.TranslateHotkeyModifiers = previousTranslateModifiers;
                    RegisterTranslateHotkey(showError: false);
                    lblTranslateShortcutState.Text = "Bu kısayol kullanımda; başka bir tuş veya birleşim deneyin.";
                    return;
                }
                SaveSettings();
                EndShortcutCapture();
                return;
            }
            var previousKey = _settings.HotkeyKey;
            var previousModifiers = _settings.HotkeyModifiers;
            _settings.HotkeyKey = e.KeyCode;
            _settings.HotkeyModifiers = modifiers;
            if (!RegisterCurrentHotkey(showError: false))
            {
                _settings.HotkeyKey = previousKey;
                _settings.HotkeyModifiers = previousModifiers;
                RegisterCurrentHotkey(showError: false);
                lblHotkeyState.Text = "Bu kısayol kullanımda; başka bir tuş birleşimi deneyin.";
                return;
            }
            SaveSettings();
            EndShortcutCapture();
        }

        private void EndShortcutCapture()
        {
            _capturingShortcut = ShortcutCapture.None;
            txtShortcut.Text = FormatShortcut(_settings.HotkeyModifiers, _settings.HotkeyKey);
            txtShortcut.BackColor = Color.FromArgb(247, 248, 252);
            lblHotkeyState.Text = "Tek tuş veya tuş birleşimi atayabilirsiniz. Örnek: Pause";
            btnChangeShortcut.Text = "Kısayolu değiştir";
            txtTranslateShortcut.Text = FormatShortcut(_settings.TranslateHotkeyModifiers, _settings.TranslateHotkeyKey);
            txtTranslateShortcut.BackColor = Color.FromArgb(247, 248, 252);
            lblTranslateShortcutState.Text = "Kaynak dil otomatik algılanır. Tek tuş veya bir değiştirici + bir tuş atayın.";
            btnChangeTranslateShortcut.Text = "Kısayolu değiştir";
            ResetMusicShortcutDisplay();
        }

        private static string FormatShortcut(HotkeyModifiers modifiers, Keys key)
        {
            var parts = new List<string>();
            if (modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
            if (modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
            if (modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
            if (modifiers.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");
            parts.Add(key == Keys.Space ? "Space" : key.ToString());
            return string.Join(" + ", parts);
        }

        private void language_SelectedIndexChanged(object? sender, EventArgs e)
        {
            if (_loadingSettings) return;
            if (cmbSourceLanguage.SelectedItem is LanguageOption source) _settings.SourceLanguage = source.Code;
            if (cmbTargetLanguage.SelectedItem is LanguageOption target) _settings.TargetLanguage = target.Code;
            SaveSettings();
        }

        private void translateShortcutLanguage_SelectedIndexChanged(object? sender, EventArgs e)
        {
            if (_loadingSettings || cmbTranslateShortcutLanguage.SelectedItem is not LanguageOption language) return;
            _settings.TranslateHotkeyLanguage = language.Code;
            SaveSettings();
        }

        private void btnSwapLanguages_Click(object? sender, EventArgs e)
        {
            if (cmbSourceLanguage.SelectedItem is not LanguageOption source ||
                cmbTargetLanguage.SelectedItem is not LanguageOption target)
                return;

            if (source.Code == "auto")
            {
                lblTranslationHint.Text = "Dilleri değiştirmek için önce kaynak dili açıkça seçin.";
                return;
            }

            SelectLanguage(cmbSourceLanguage, target.Code);
            SelectLanguage(cmbTargetLanguage, source.Code);
            lblTranslationHint.Text = "Çeviri, Google Translate web sayfasından alınır. İnternet bağlantısı gerekir.";
        }

        private void startup_CheckedChanged(object? sender, EventArgs e)
        {
            if (_loadingSettings) return;
            _settings.StartWithWindows = chkStartWithWindows.Checked;
            _settings.StartMinimized = chkStartMinimized.Checked;
            try
            {
                StartupManager.SetEnabled(_settings.StartWithWindows, _settings.StartMinimized);
                SaveSettings();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Windows başlangıç ayarı değiştirilemedi.\n\n{ex.Message}",
                    "Başlangıç ayarı", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void txtAudDToken_TextChanged(object? sender, EventArgs e)
        {
            if (_loadingSettings) return;
            _settings.AudDToken = txtAudDToken.Text.Trim();
            SaveSettings();
        }

        private void linkAudD_LinkClicked(object? sender, LinkLabelLinkClickedEventArgs e) =>
            Process.Start(new ProcessStartInfo("https://audd.io/") { UseShellExecute = true });

        private void ShowPage(FlowLayoutPanel page, Button navigationButton, string title, string hint)
        {
            // Leaving a shortcut editor must not keep capturing keys on another page.
            if (_capturingShortcut != ShortcutCapture.None) EndShortcutCapture();

            panelPages.SuspendLayout();
            foreach (Control candidate in panelPages.Controls)
                candidate.Visible = candidate == page;
            page.BringToFront();
            panelPages.ResumeLayout(true);

            foreach (var button in new[] { btnNavSelection, btnNavTranslation, btnNavMusic, _phoneCodesNav, _autoApprovalsNav, btnNavSettings })
            {
                var selected = button == navigationButton;
                button.BackColor = selected ? Color.FromArgb(45, 51, 77) : Color.FromArgb(20, 24, 38);
                button.ForeColor = selected ? Color.White : Color.FromArgb(174, 181, 201);
                button.FlatAppearance.MouseOverBackColor = selected
                    ? Color.FromArgb(53, 59, 87) : Color.FromArgb(35, 41, 61);
                button.AccessibleDescription = selected ? "Açık menü" : "Menüyü aç";
            }
            lblHeaderTitle.Text = title;
            lblHeaderHint.Text = hint;
        }

        private void btnNavSelection_Click(object? sender, EventArgs e) =>
            ShowPage(pageSelection, btnNavSelection, "Seçim", "Alan seçimini ve seçim kısayolunuzu yönetin.");
        private void btnNavTranslation_Click(object? sender, EventArgs e) =>
            ShowPage(pageTranslation, btnNavTranslation, "Çeviri", "Çeviri dillerini ve metin çevirisi kısayolunu ayarlayın.");
        private void btnNavMusic_Click(object? sender, EventArgs e)
        {
            ShowPage(pageMusic, btnNavMusic, "Şarkı", "Kısayolla yakalayın; Yerli / Yabancı listelerine ekleyin ve işlem günlüğünü izleyin.");
            pageMusic.AutoScrollPosition = Point.Empty;
            _musicShortcut.Focus();
        }
        private void btnNavSettings_Click(object? sender, EventArgs e) =>
            ShowPage(pageSettings, btnNavSettings, "Ayarlar", "Windows başlangıç tercihlerinizi yönetin.");
        private void btnSelectNow_Click(object? sender, EventArgs e) => BeginInvoke(StartSelection);
        private void menuSelect_Click(object? sender, EventArgs e) => BeginInvoke(StartSelection);
        private void btnHeaderWindowMinimize_Click(object? sender, EventArgs e) =>
            WindowState = FormWindowState.Minimized;
        private void btnHeaderClose_Click(object? sender, EventArgs e) => MinimizeToTray();
        private void notifyIcon_DoubleClick(object? sender, EventArgs e) => ShowMainWindow();
        private void menuOpen_Click(object? sender, EventArgs e) => ShowMainWindow();

        private void MinimizeToTray()
        {
            Hide();
            // Hide() already removes the window from the taskbar. Keeping
            // ShowInTaskbar unchanged prevents handle recreation, which would
            // invalidate the global hotkey registration.
        }

        private void menuExit_Click(object? sender, EventArgs e) { _allowExit = true; Close(); }

        private void Form1_FormClosing(object? sender, FormClosingEventArgs e)
        {
            if (!_allowExit && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                MinimizeToTray();
                return;
            }
            NativeMethods.UnregisterHotKey(Handle, HotkeyId);
            NativeMethods.UnregisterHotKey(Handle, TranslateHotkeyId);
            CloseMusicServices();
            ClosePhoneCodes();
            CloseAutoApprovals();
            _selectionSession?.Dispose();
            _selectionSession = null;
            notifyIcon.Visible = false;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            _applicationIcon.Dispose();
        }
    }

    public sealed record LanguageOption(string Name, string Code, string OcrTag)
    {
        public override string ToString() => Name;

        public static string GetOcrTag(string code) => LanguageLookup.TryGetValue(code, out var tag) ? tag : string.Empty;

        private static readonly IReadOnlyDictionary<string, string> LanguageLookup =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["tr"] = "tr-TR", ["en"] = "en-US", ["de"] = "de-DE", ["fr"] = "fr-FR",
                ["es"] = "es-ES", ["it"] = "it-IT", ["pt"] = "pt-BR", ["ru"] = "ru-RU",
                ["ar"] = "ar-SA", ["ja"] = "ja-JP", ["ko"] = "ko-KR", ["zh"] = "zh-CN"
            };
    }
}
