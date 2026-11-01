using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace ScreenSelector;

// The public website runs on its own STA/message loop. Callers never block the
// application UI or activate a browser window while translating selected text.
internal sealed class GoogleTranslateWebsite : IDisposable
{
    private static readonly Lazy<GoogleTranslateWebsite> Shared = new(() => new());
    private readonly TaskCompletionSource<Form> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Thread _thread;
    private WebView2? _view;
    private System.Windows.Forms.Timer? _idleTimer;
    private DateTimeOffset _blockedUntil;
    private bool _busy;
    private bool _exiting;
    private bool _interactive;

    private GoogleTranslateWebsite()
    {
        _thread = new Thread(() =>
        {
            try
            {
                using var host = new BrowserHost
                {
                    Text = "Google Çeviri — ScreenSelector", ShowInTaskbar = false,
                    Size = new Size(1100, 760), StartPosition = FormStartPosition.CenterScreen, Opacity = 0
                };
                _ = host.Handle;
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                using var timer = new System.Windows.Forms.Timer { Interval = 30_000 };
                _idleTimer = timer;
                timer.Tick += (_, _) => CloseBrowser();
                host.FormClosing += (_, e) =>
                {
                    if (_exiting) return;
                    e.Cancel = true;
                    host.Hide();
                    _interactive = false;
                    CloseBrowser();
                    _blockedUntil = DateTimeOffset.MinValue;
                };
                _ready.TrySetResult(host);
                Application.Run();
                CloseBrowser();
            }
            catch (Exception ex) { _ready.TrySetException(ex); }
        }) { IsBackground = true, Name = "Google Translate website" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    internal static Task<TranslationResult> TranslateAsync(string text, string source, string target,
        CancellationToken ct) => Shared.Value.DispatchAsync(host =>
            Shared.Value.TranslateOnBrowserThreadAsync(host, text, source, target, ct), ct);

    internal static Task ShowPageAsync() => Shared.Value.DispatchAsync(async host =>
    {
        var browser = Shared.Value;
        if (browser._busy) throw new InvalidOperationException("Devam eden çevirinin bitmesini bekleyin.");
        browser._idleTimer!.Stop();
        browser._interactive = true;
        browser._busy = true;
        try
        {
            await browser.EnsureBrowserAsync(host);
            // Preserve a consent/challenge page so the user can complete it.
            if (string.IsNullOrEmpty(browser._view!.CoreWebView2.Source) ||
                browser._view.CoreWebView2.Source == "about:blank")
                browser._view.CoreWebView2.Navigate("https://translate.google.com.tr/?hl=en&sl=auto&tl=tr&op=translate");
            host.ShowInTaskbar = true;
            host.Opacity = 1;
            host.Show();
            host.Activate();
            return true;
        }
        catch { browser._interactive = false; browser.CloseBrowser(); host.Hide(); throw; }
        finally { browser._busy = false; }
    }, CancellationToken.None);

    internal static void Shutdown()
    {
        if (Shared.IsValueCreated) Shared.Value.Dispose();
    }

    internal static Task<bool> IsBrowserOpenAsync() => !Shared.IsValueCreated
        ? Task.FromResult(false)
        : Shared.Value.DispatchAsync(_ => Task.FromResult(Shared.Value._view != null), CancellationToken.None);

    private async Task<T> DispatchAsync<T>(Func<Form, Task<T>> action, CancellationToken ct)
    {
        var host = await _ready.Task.WaitAsync(ct).ConfigureAwait(false);
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        host.BeginInvoke(async () =>
        {
            try { ct.ThrowIfCancellationRequested(); completion.TrySetResult(await action(host)); }
            catch (OperationCanceledException) { completion.TrySetCanceled(ct); }
            catch (Exception ex) { completion.TrySetException(ex); }
        });
        // Wait for cleanup before the next queued request, including on cancellation.
        return await completion.Task.ConfigureAwait(false);
    }

    private async Task EnsureBrowserAsync(Form host, CancellationToken ct = default)
    {
        if (_view != null) return;
        // Google only paints the result once its viewport is laid out. An
        // invisible, non-activating host provides that without stealing focus.
        host.Opacity = 0;
        host.ShowInTaskbar = false;
        host.Show();
        _view = new WebView2 { Dock = DockStyle.Fill };
        host.Controls.Add(_view);
        _ = _view.Handle;
        try
        {
            var environment = await CoreWebView2Environment.CreateAsync(null,
                Path.Combine(AppSettings.SettingsDirectory, "TranslationBrowser")).WaitAsync(ct);
            await _view.EnsureCoreWebView2Async(environment).WaitAsync(ct);
            _view.CoreWebView2.Settings.IsStatusBarEnabled = false;
            _view.CoreWebView2.NewWindowRequested += (_, e) => e.Handled = true;
            _view.CoreWebView2.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        }
        catch (WebView2RuntimeNotFoundException ex)
        {
            CloseBrowser();
            throw new InvalidOperationException("Web çevirisi için Microsoft Edge WebView2 Runtime kurulmalıdır.", ex);
        }
    }

    private async Task<TranslationResult> TranslateOnBrowserThreadAsync(Form host, string text,
        string source, string target, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_interactive || _busy)
            throw new InvalidOperationException("Google Çeviri penceresini kapatıp tekrar çeviri yapın.");
        if (DateTimeOffset.UtcNow < _blockedUntil)
            throw new InvalidOperationException("Google Çeviri geçici olarak istekleri sınırladı. Birkaç dakika sonra tekrar deneyin.");
        _busy = true;
        _idleTimer!.Stop();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        var ct = timeout.Token;
        try
        {
            await EnsureBrowserAsync(host, ct);
            // A new document prevents stale results from being returned. Put text
            // in the page's input instead of creating an oversized request URL.
            await NavigateAsync("about:blank", ct);
            await NavigateAsync("https://translate.google.com.tr/?hl=en&sl=" + Uri.EscapeDataString(WebsiteLanguage(source)) +
                                "&tl=" + Uri.EscapeDataString(WebsiteLanguage(target)) + "&op=translate", ct);
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var state = await ReadPageAsync();
                ThrowIfBlocked(state);
                if (state.HasInput) break;
                await Task.Delay(200, ct);
            }

            // JSON encoding prevents quotes/newlines/source text becoming code.
            await _view!.CoreWebView2.ExecuteScriptAsync("""
                (() => {
                    const input = document.querySelector('textarea[aria-label="Source text"]');
                    Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value').set.call(input,
                """ + JsonSerializer.Serialize(text) + """
                    );
                    input.dispatchEvent(new Event('input', { bubbles: true }));
                })()
                """);

            string? previous = null;
            var stableReads = 0;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var state = await ReadPageAsync();
                ThrowIfBlocked(state);
                if (state.SourceText == text && MatchesLanguage(state.TargetLanguage, target) &&
                    state.CanCopy && !string.IsNullOrWhiteSpace(state.Text))
                {
                    stableReads = state.Text == previous ? stableReads + 1 : 0;
                    previous = state.Text;
                    if (stableReads >= 2)
                        return new TranslationResult(state.Text, source == "auto"
                            ? state.SourceLanguage ?? "auto" : source);
                }
                else { previous = null; stableReads = 0; }
                await Task.Delay(250, ct);
            }
        }
        catch (WebsiteInteractionRequiredException) { throw; }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            CloseBrowser();
            throw new InvalidOperationException("Google Çeviri sayfasından zamanında sonuç alınamadı. İnternet bağlantısını kontrol edip tekrar deneyin.");
        }
        catch { CloseBrowser(); throw; }
        finally { _busy = false; if (_view != null) _idleTimer.Start(); }
    }

    private async Task NavigateAsync(string url, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            if (e.IsSuccess) completed.TrySetResult();
            else completed.TrySetException(new InvalidOperationException(
                "Google Çeviri sayfası açılamadı. İnternet bağlantısını kontrol edin (" + e.WebErrorStatus + ")."));
        }
        var core = _view!.CoreWebView2;
        core.NavigationCompleted += OnCompleted;
        try { core.Navigate(url); await completed.Task.WaitAsync(ct); }
        finally { core.NavigationCompleted -= OnCompleted; }
    }

    private async Task<PageState> ReadPageAsync()
    {
        var json = await _view!.CoreWebView2.ExecuteScriptAsync(ReadPageScript);
        return JsonSerializer.Deserialize<PageState>(json, new JsonSerializerOptions
            { PropertyNameCaseInsensitive = true }) ?? new PageState();
    }

    private static bool MatchesLanguage(string? actual, string requested) =>
        string.Equals(actual, requested, StringComparison.OrdinalIgnoreCase) ||
        (actual?.StartsWith(requested + "-", StringComparison.OrdinalIgnoreCase) ?? false);

    private static string WebsiteLanguage(string code) => code == "zh" ? "zh-CN" : code;

    private void ThrowIfBlocked(PageState state)
    {
        if (state.Blocked == "consent")
            throw new WebsiteInteractionRequiredException("Google bir çerez onayı istiyor. Çeviri ayarlarındaki Google sayfasını açıp tamamlayın.");
        if (state.Blocked == "verification")
        {
            _blockedUntil = DateTimeOffset.UtcNow.AddMinutes(2);
            throw new WebsiteInteractionRequiredException("Google doğrulama istiyor veya istekleri sınırladı. Biraz bekleyin; gerekirse çeviri ayarlarından Google sayfasını açın.");
        }
    }

    private void CloseBrowser()
    {
        _idleTimer?.Stop();
        _view?.Dispose();
        _view = null;
        if (!_interactive && _ready.Task.IsCompletedSuccessfully) _ready.Task.Result.Hide();
    }

    public void Dispose()
    {
        if (_ready.Task.IsCompletedSuccessfully && !_ready.Task.Result.IsDisposed)
        {
            _ready.Task.Result.BeginInvoke(() => { _exiting = true; CloseBrowser(); Application.ExitThread(); });
            if (Thread.CurrentThread != _thread) _thread.Join(TimeSpan.FromSeconds(2));
        }
    }

    private sealed class WebsiteInteractionRequiredException(string message) : InvalidOperationException(message);

    private sealed class BrowserHost : Form
    {
        protected override bool ShowWithoutActivation => true;
    }

    internal sealed record PageState
    {
        public bool HasInput { get; init; }
        public string? SourceText { get; init; }
        public string? Text { get; init; }
        public string? SourceLanguage { get; init; }
        public string? TargetLanguage { get; init; }
        public bool CanCopy { get; init; }
        public string? Blocked { get; init; }
    }

    internal const string ReadPageScript = """
        (() => {
            const visible = el => !!el && el.getClientRects().length > 0;
            if (location.hostname.startsWith('consent.')) return {blocked: 'consent'};
            if (location.pathname.startsWith('/sorry') ||
                Array.from(document.querySelectorAll('iframe')).some(el =>
                    visible(el) && /recaptcha|challenge/i.test(el.title))) return {blocked: 'verification'};
            const input = document.querySelector('textarea[aria-label="Source text"]');
            const result = Array.from(document.querySelectorAll('[jsname="jqKxS"][lang]')).find(visible);
            // Preserve inter-segment spaces and paragraph breaks; exclude the
            // hidden alternatives tooltip, which repeats each translated phrase.
            const readText = node => {
                if (node.nodeType === Node.TEXT_NODE) return node.textContent;
                if (node.nodeType !== Node.ELEMENT_NODE || node.getAttribute('jsname') === 'HyaQwf') return '';
                if (node.tagName === 'BR') return '\n';
                return Array.from(node.childNodes).map(readText).join('');
            };
            const selected = Array.from(document.querySelectorAll('[role="tab"][aria-selected="true"]')).filter(visible);
            const source = selected[0];
            let sourceLanguage = source?.getAttribute('data-language-code');
            if (sourceLanguage === 'auto') {
                const name = source.innerText.replace(/\s*-\s*Detected\s*$/, '').trim();
                const language = Array.from(document.querySelectorAll('[data-language-code]')).find(el =>
                    el.getAttribute('data-language-code') !== 'auto' && el.innerText.trim() === name);
                sourceLanguage = language?.getAttribute('data-language-code');
            }
            const copy = document.querySelector('button[aria-label="Copy translation"]');
            return {
                hasInput: !!input, sourceText: input?.value,
                text: result ? readText(result) : '',
                sourceLanguage, targetLanguage: result?.lang,
                canCopy: visible(copy) && !copy.disabled
            };
        })()
        """;
}
