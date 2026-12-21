using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ScreenSelector;

internal sealed record PhoneSms(long Id, long ReceivedAt, string Sender);

internal sealed class AdbPhoneSms(string executable)
{
    internal string Executable => executable;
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

    internal async Task<string> RunAsync(CancellationToken cancellationToken, string[] arguments, string? input = null,
        int timeoutSeconds = 5)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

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
                throw new UnauthorizedAccessException("Android bu ADB işlemine izin vermedi.");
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
