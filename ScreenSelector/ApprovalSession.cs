using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace ScreenSelector;

internal sealed class ApprovalSession(long openedAt, int minutes, bool dismiss)
{
    private const string Package = "app.screenselector.approvals";
    private static readonly string Mirror = Path.Combine(AppContext.BaseDirectory, "scrcpy", "scrcpy.exe");
    private static readonly string App = Path.Combine(AppContext.BaseDirectory, "ScreenSelector-Onay.apk");
    private readonly int _lifetime = Math.Clamp(minutes, 1, AppSettings.MaxApprovalMinutes) * 60000;
    private readonly long _started = Environment.TickCount64;

    internal static bool CanInstall => File.Exists(App);
    internal static bool CanDisplay => File.Exists(Mirror);
    internal static bool IsExpectedError(Exception e) =>
        e is IOException or Win32Exception or TimeoutException or UnauthorizedAccessException;

    internal int Elapsed(long now)
    {
        long age = now - openedAt;
        return age < 0 || age >= _lifetime || Environment.TickCount64 - _started >= _lifetime ? -1 : (int)age;
    }

    private int ElapsedNow => Elapsed(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

    private static AdbPhoneSms FindAdb() => AdbPhoneSms.Find()
        ?? throw new IOException("ADB bulunamadı. Android SDK Platform-Tools kurulumunu kontrol edin.");

    internal static async Task<string> SetupAsync(bool install, CancellationToken token)
    {
        var adb = FindAdb();
        var (serial, status) = await adb.FindPhoneAsync(token);
        if (serial is null) return status;
        if (install)
        {
            var result = await adb.RunAsync(token, ["-s", serial, "install", "-r", App], timeoutSeconds: 90);
            if (!result.EndsWith("Success", StringComparison.Ordinal))
                return "Yardımcı yüklenemedi. Android sürümünü ve USB yükleme iznini kontrol edin.";
            try
            {
                var launch = await adb.RunAsync(token, ["-s", serial, "shell", "am", "start", "-W",
                    "-n", Package + "/.MainActivity"], timeoutSeconds: 15);
                if (launch.Contains("Status: ok", StringComparison.Ordinal))
                    return "Yardımcı yüklendi ve açıldı. Telefonda bildirim erişimini etkinleştirin.";
            }
            catch (Exception e) when (IsExpectedError(e)) { }
            return "Yardımcı yüklendi. Telefonda ScreenSelector Onay uygulamasını açın.";
        }
        var state = await ProbeAsync(adb, serial, [], token);
        return state is "idle" or "open" ? "Telefon bağlı ve bildirim erişimi açık." : Describe(state);
    }

    internal async Task RunAsync(Action<string> report, CancellationToken token)
    {
        if (!CanDisplay) throw new IOException("Uygulama klasöründe scrcpy\\scrcpy.exe bulunamadı.");
        var adb = FindAdb();
        string? device = null;
        while (ElapsedNow >= 0)
        {
            var (serial, status) = await adb.FindPhoneAsync(token);
            token.ThrowIfCancellationRequested();
            if (device != null && device != serial)
            {
                report("Telefon bağlantısı değişti. Giriş sayfasını yeniden açın.");
                return;
            }
            if (serial == null) report(status);
            else
            {
                device = serial;
                int elapsed = ElapsedNow;
                if (elapsed < 0) break;
                var state = await ProbeAsync(adb, serial, [
                    "--ei", "elapsed", elapsed.ToString(CultureInfo.InvariantCulture),
                    "--ei", "lifetime", _lifetime.ToString(CultureInfo.InvariantCulture),
                    "--ez", "dismiss", dismiss ? "true" : "false"], token);
                token.ThrowIfCancellationRequested();
                if (state == "ready")
                {
                    int age = ElapsedNow;
                    if (age < 0) break;
                    report("Giriş isteğini açılan pencerede inceleyin.");
                    await DisplayAsync(adb, serial, (_lifetime - age + 999) / 1000, token);
                    report("İstek penceresi kapandı. Giriş sonucunu tarayıcıdan kontrol edin.");
                    return;
                }
                report(Describe(state));
                if (state is not ("waiting" or "locked")) return;
            }
            await Task.Delay(1500, token);
        }
        report("Süre doldu. Yeni bir giriş için giriş sayfasını yeniden açın.");
    }

    private static string Describe(string state) => state switch
    {
        "waiting" => "Giriş sayfası açıldı. e-Devlet bildirimi bekleniyor.",
        "multiple" => "Birden fazla giriş isteği var. İstekleri telefondan kontrol edin.",
        "access" => "Telefonda ScreenSelector Onay için bildirim erişimini açın.",
        "locked" => "Bildirimi görmek için telefonunuzun kilidini açın.",
        "expired" => "Giriş isteğinin süresi doldu.",
        "unavailable" => "Android bildirimleri şu anda okunamıyor.",
        _ => "Telefon yardımcısına ulaşılamadı. Kurulumu ve bildirim iznini kontrol edin."
    };

    private static async Task<string> ProbeAsync(AdbPhoneSms adb, string serial, string[] extras, CancellationToken token)
    {
        var output = await adb.RunAsync(token, ["-s", serial, "shell", "am", "broadcast", "--user", "current",
            "-n", Package + "/.CheckReceiver", ..extras]);
        return ReadState(output);
    }

    internal static string ReadState(string output) =>
        Regex.Match(output, @"(?m)^Broadcast completed: result=0, data=""([a-z]+)""\s*$").Groups[1].Value;

    internal static ProcessStartInfo WindowOptions(string adbPath, string serial, int seconds)
    {
        // The companion renders the notification on its own display and handles the user's
        // click locally. The PC never receives an intent, notification key or message text.
        var options = new ProcessStartInfo(Mirror)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(Mirror)!
        };
        options.Environment["ADB"] = adbPath;
        foreach (string argument in new[] { "--serial", serial, "--new-display=1120x800/320",
            "--no-vd-system-decorations", "--no-audio", "--no-clipboard-autosync", "--keyboard=disabled",
            "--no-power-on", "--window-width=560", "--window-title=e-Devlet • Giriş isteği",
            "--time-limit=" + seconds.ToString(CultureInfo.InvariantCulture), "--start-app=" + Package })
            options.ArgumentList.Add(argument);
        return options;
    }

    private async Task DisplayAsync(AdbPhoneSms adb, string serial, int seconds, CancellationToken token)
    {
        using var window = Process.Start(WindowOptions(adb.Executable, serial, seconds))
            ?? throw new IOException("Bildirim penceresi açılamadı.");
        try
        {
            while (!window.HasExited && ElapsedNow >= 0)
            {
                await Task.Delay(1200, token);
                if (window.HasExited) break;
                if (await ProbeAsync(adb, serial, [], token) != "open")
                {
                    await Task.Delay(1800, token);
                    return;
                }
            }
            if (window.HasExited && window.ExitCode != 0)
                throw new IOException("Bildirim penceresi açılamadı. İsteği telefondan inceleyin.");
        }
        finally
        {
            if (!window.HasExited) window.Kill();
        }
    }
}
