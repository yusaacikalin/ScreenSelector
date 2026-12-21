using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ScreenSelector;

internal sealed record PhoneSms(long Id, long ReceivedAt, string Sender);
internal sealed record BonusApprovalNotice(string Token, string Title, string Body, DateTimeOffset Posted);

internal sealed class AdbPhoneSms(string executable)
{
    private const string EmptyQuery = "No result found.";
    private const string BodyPrefix = "Row: 0 body=";
    private static readonly Regex InboxRow = new(@"^Row: \d+ _id=(\d+), date=(\d+), address=(.*)$");

    internal static AdbPhoneSms? Find()
    {
        var folders = new[]
        {
            Environment.GetEnvironmentVariable("ANDROID_HOME"),
            Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk")
        };
        foreach (var folder in folders)
        {
            if (folder is not null && Path.IsPathFullyQualified(folder) &&
                File.Exists(Path.Combine(folder, "platform-tools", "adb.exe")))
                return new AdbPhoneSms(Path.Combine(folder, "platform-tools", "adb.exe"));
        }

        foreach (var entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            var folder = entry.Trim().Trim('"');
            if (Path.IsPathFullyQualified(folder) && File.Exists(Path.Combine(folder, "adb.exe")))
                return new AdbPhoneSms(Path.Combine(folder, "adb.exe"));
        }
        return null;
    }

    internal async Task<(string? Serial, string Status)> FindPhoneAsync(CancellationToken cancellationToken)
    {
        var output = await RunAsync(cancellationToken, ["devices"]).ConfigureAwait(false);
        var phones = ParseDeviceList(output);
        var ready = phones.Where(phone => phone.State == "device").ToArray();

        if (ready.Length == 1) return (ready[0].Serial, "Telefon ADB ile bağlı.");
        if (ready.Length > 1) return (null, "Birden fazla ADB cihazı bağlı. Kullanacağınız tek telefonu bağlı bırakın.");
        if (phones.Any(phone => phone.State == "unauthorized"))
            return (null, "Telefonda USB hata ayıklama iznini onaylayın.");
        if (phones.Any(phone => phone.State == "offline"))
            return (null, "ADB cihazı çevrimdışı. Bağlantıyı kontrol edin.");
        return (null, "ADB ile bağlı bir Android telefon bekleniyor.");
    }

    internal async Task<long> ReadPhoneTimeAsync(string serial, CancellationToken cancellationToken)
    {
        var output = await QueryAsync(serial, "date +%s%3N", cancellationToken).ConfigureAwait(false);
        if (output.Length == 13 && long.TryParse(output, NumberStyles.None, CultureInfo.InvariantCulture, out var milliseconds))
            return milliseconds;

        output = await QueryAsync(serial, "date +%s", cancellationToken).ConfigureAwait(false);
        if (long.TryParse(output, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) && seconds is > 0 and < 253402300800)
            return seconds * 1000 + 999;
        throw new IOException("Telefonun saati okunamadı.");
    }

    internal async Task<IReadOnlyList<PhoneSms>> ReadInboxAsync(string serial, long since,
        CancellationToken cancellationToken)
    {
        var command = FormattableString.Invariant(
            $"content query --uri content://sms/inbox --projection _id:date:address --where 'date > {since}' --sort 'date DESC, _id DESC'");
        return ParseInbox(await QueryAsync(serial, command, cancellationToken).ConfigureAwait(false));
    }

    internal async Task<string?> ReadBodyAsync(string serial, long id, CancellationToken cancellationToken)
    {
        var command = FormattableString.Invariant($"content query --uri content://sms/{id} --projection body");
        var output = await QueryAsync(serial, command, cancellationToken).ConfigureAwait(false);
        if (output == EmptyQuery) return null;
        if (output.StartsWith(BodyPrefix, StringComparison.Ordinal)) return output[BodyPrefix.Length..];
        throw new IOException("SMS içeriği ADB üzerinden alınamadı.");
    }

    internal async Task<bool> TryDismissNotificationAsync(string serial, PhoneSms message, string body,
        CancellationToken cancellationToken)
    {
        // Only the helper goes to disk. SMS text travels via stdin, never as a shell argument.
        const string command = """
            file=$(mktemp /data/local/tmp/screenselector.XXXXXXXX) || exit 1
            trap 'rm -f "$file"' EXIT
            IFS= read -r dex && printf %s "$dex" | base64 -d > "$file" &&
              chmod 400 "$file" && CLASSPATH="$file" app_process /system/bin DismissSmsNotification
            """;
        try
        {
            using var stream = typeof(AdbPhoneSms).Assembly.GetManifestResourceStream("DismissSmsNotification.dex");
            if (stream is null) return false;
            var dex = new byte[stream.Length];
            stream.ReadExactly(dex);
            var input = FormattableString.Invariant($"{Convert.ToBase64String(dex)}\n{message.ReceivedAt}\n{message.Sender}\n{body}");
            var result = await RunAsync(cancellationToken, ["-s", serial, "shell", "-T", command.ReplaceLineEndings("\n")], input)
                .ConfigureAwait(false);
            return result == "dismissed";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException or Win32Exception)
        {
            // A failed dismissal must never retry a successful clipboard copy.
            return false;
        }
    }

    internal async Task InstallApprovalCompanionAsync(string serial, CancellationToken cancellationToken)
    {
        var apk = Path.Combine(Path.GetTempPath(), "ScreenSelectorApproval-" + Guid.NewGuid().ToString("N") + ".apk");
        try
        {
            using (var resource = typeof(AdbPhoneSms).Assembly.GetManifestResourceStream("ApprovalCompanion.apk")
                   ?? throw new IOException("Telefon onay yardımcısı uygulamada bulunamadı."))
            using (var file = File.Create(apk))
                await resource.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
            var installed = await RunAsync(cancellationToken, ["-s", serial, "install", "-r", apk],
                timeoutWindow: TimeSpan.FromSeconds(45)).ConfigureAwait(false);
            if (!installed.Contains("Success", StringComparison.Ordinal))
                throw new IOException("Telefon onay yardımcısı yüklenemedi.");
            await RunAsync(cancellationToken, ["-s", serial, "shell", "cmd notification allow_listener com.screenselector.approvals/.ApprovalListener"],
                timeoutWindow: TimeSpan.FromSeconds(15)).ConfigureAwait(false);
        }
        finally
        {
            try { File.Delete(apk); } catch (IOException) { }
        }
    }

    internal async Task<int> CheckEDevletApprovalAsync(string serial, DateTimeOffset visit, int minutes,
        CancellationToken cancellationToken)
    {
        if (minutes is < AppSettings.MinAutoApprovalMinutes or > AppSettings.MaxAutoApprovalMinutes)
            throw new ArgumentOutOfRangeException(nameof(minutes));
        var command = FormattableString.Invariant(
            $"am broadcast -a com.screenselector.approvals.CHECK -n com.screenselector.approvals/.ApprovalReceiver --el visit {visit.ToUnixTimeMilliseconds()} --ei minutes {minutes}");
        var result = await RunAsync(cancellationToken, ["-s", serial, "shell", command]).ConfigureAwait(false);
        return BroadcastResultCode(result);
    }

    internal async Task<(BonusApprovalNotice? Notice, int State)> ReadBonusApprovalAsync(string serial,
        CancellationToken cancellationToken)
    {
        var result = await RunAsync(cancellationToken,
            ["-s", serial, "shell", "am broadcast -a com.screenselector.approvals.BONUS_PREVIEW -n com.screenselector.approvals/.ApprovalReceiver"])
            .ConfigureAwait(false);
        return ParseBonusPreview(result, DateTimeOffset.UtcNow);
    }

    internal static (BonusApprovalNotice? Notice, int State) ParseBonusPreview(string result, DateTimeOffset now)
    {
        var state = BroadcastResultCode(result);
        if (state != 1) return (null, state);
        var marker = "data=\"";
        var start = result.LastIndexOf(marker, StringComparison.Ordinal);
        if (start < 0) return (null, 5);
        start += marker.Length;
        var end = result.IndexOf('"', start);
        if (end < 0) return (null, 5);
        var fields = result[start..end].Split('.');
        if (fields.Length != 5 || fields[0] != "B1" ||
            !long.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out var posted) ||
            !Regex.IsMatch(fields[2], "^[0-9a-f]{32}$")) return (null, 5);
        try
        {
            var when = DateTimeOffset.FromUnixTimeMilliseconds(posted);
            if (when > now || now - when > TimeSpan.FromMinutes(5)) return (null, 2);
            var title = Decode(fields[3]);
            var body = Decode(fields[4]);
            if (title.Length is < 1 or > 200 || body.Length is < 1 or > 2048) return (null, 5);
            return (new BonusApprovalNotice(fields[2], title, body, when), 1);
        }
        catch (Exception ex) when (ex is FormatException or ArgumentOutOfRangeException or DecoderFallbackException)
        {
            return (null, 5);
        }
    }

    internal async Task<int> ApproveBonusAsync(string serial, string token, CancellationToken cancellationToken)
    {
        if (!Regex.IsMatch(token, "^[0-9a-f]{32}$")) throw new ArgumentException("Geçersiz onay isteği.", nameof(token));
        var result = await RunAsync(cancellationToken,
            ["-s", serial, "shell",
                $"am broadcast -a com.screenselector.approvals.BONUS_APPROVE -n com.screenselector.approvals/.ApprovalReceiver --es token {token}"])
            .ConfigureAwait(false);
        return BroadcastResultCode(result);
    }

    internal static int BroadcastResultCode(string result)
    {
        var marker = "result=";
        var index = result.LastIndexOf(marker, StringComparison.Ordinal);
        if (index < 0) return 0;
        var value = result[(index + marker.Length)..].Split(',', '\r', '\n')[0].Trim();
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var code) ? code : 0;
    }

    private static string Decode(string value)
    {
        var base64 = value.Replace('-', '+').Replace('_', '/');
        base64 = base64.PadRight((base64.Length + 3) / 4 * 4, '=');
        return new UTF8Encoding(false, true).GetString(Convert.FromBase64String(base64));
    }

    internal static (string Serial, string State)[] ParseDeviceList(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd('\r').Split('\t', 2))
            .Where(fields => fields.Length == 2 && !fields[0].StartsWith("emulator-", StringComparison.Ordinal))
            .Select(fields => (fields[0], fields[1]))
            .ToArray();

    internal static IReadOnlyList<PhoneSms> ParseInbox(string output)
    {
        if (output == EmptyQuery) return [];

        var messages = new List<PhoneSms>();
        foreach (var line in output.Split('\n'))
        {
            var row = InboxRow.Match(line.TrimEnd('\r'));
            if (!row.Success ||
                !long.TryParse(row.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ||
                !long.TryParse(row.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var date))
                throw new IOException("ADB, SMS sorgusuna beklenmeyen bir yanıt verdi.");
            messages.Add(new PhoneSms(id, date, row.Groups[3].Value));
        }
        return messages;
    }

    private Task<string> QueryAsync(string serial, string command, CancellationToken cancellationToken) =>
        RunAsync(cancellationToken, ["-s", serial, "shell", command]);

    private async Task<string> RunAsync(CancellationToken cancellationToken, string[] arguments, string? input = null,
        TimeSpan? timeoutWindow = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(timeoutWindow ?? TimeSpan.FromSeconds(5));

        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = input is not null,
            StandardInputEncoding = input is null ? null : new UTF8Encoding(false),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);

        using var process = Process.Start(startInfo) ?? throw new IOException("ADB başlatılamadı.");
        try
        {
            var outputTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var errorTask = process.StandardError.ReadToEndAsync(timeout.Token);
            if (input is not null)
            {
                await process.StandardInput.WriteAsync(input.AsMemory(), timeout.Token).ConfigureAwait(false);
                process.StandardInput.Close();
            }
            await Task.WhenAll(outputTask, errorTask, process.WaitForExitAsync(timeout.Token)).ConfigureAwait(false);

            var output = outputTask.Result.TrimEnd('\r', '\n');
            var error = errorTask.Result;
            if (!output.StartsWith(BodyPrefix, StringComparison.Ordinal) &&
                (IsPermissionError(output) || IsPermissionError(error)))
                throw new UnauthorizedAccessException("Android, ADB üzerinden SMS erişimine izin vermedi.");
            if (process.ExitCode != 0)
                throw new IOException("ADB isteği tamamlanamadı. Telefonun bağlantısını kontrol edin.");
            return output;
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            try { process.Kill(); }
            catch (InvalidOperationException) { }
            catch (Win32Exception) { }

            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException("ADB yanıt vermedi. Telefonun bağlantısını kontrol edin.");
        }
    }

    private static bool IsPermissionError(string output) =>
        output.Contains("java.lang.SecurityException", StringComparison.Ordinal) ||
        output.Contains("Permission Denial", StringComparison.OrdinalIgnoreCase);
}
