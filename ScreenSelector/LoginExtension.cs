using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace ScreenSelector;

internal static class LoginExtension
{
    internal const string Origin = "chrome-extension://aklkeoeppkceioienobhhmkhalafemon/";
    private const string Host = "app.screenselector.login";
    private static readonly string[] Browsers = [@"Google\Chrome", @"Microsoft\Edge"];
    internal static string Folder => Path.Combine(AppContext.BaseDirectory, "LoginExtension");

    // Register only when the feature is explicitly enabled. This does not install the extension.
    internal static void Register(bool enabled)
    {
        var manifest = Path.Combine(AppSettings.SettingsDirectory, Host + ".json");
        if (enabled)
        {
            if (!File.Exists(Path.Combine(Folder, "manifest.json")) || !File.Exists(Path.Combine(Folder, "login.js")))
                throw new IOException("LoginExtension klasörü bulunamadı.");
            Directory.CreateDirectory(AppSettings.SettingsDirectory);
            File.WriteAllText(manifest, JsonSerializer.Serialize(new
            {
                name = Host, description = "ScreenSelector", path = Application.ExecutablePath,
                type = "stdio", allowed_origins = new[] { Origin }
            }));
        }
        foreach (var browser in Browsers)
        {
            string key = $@"Software\{browser}\NativeMessagingHosts\{Host}";
            if (enabled)
            {
                using var registration = Registry.CurrentUser.CreateSubKey(key);
                registration.SetValue("", manifest);
            }
            else
            {
                using var registration = Registry.CurrentUser.OpenSubKey(key, writable: true);
                if (registration?.GetValue("") as string == manifest) registration.DeleteValue("", false);
            }
        }
    }

    // The browser starts a short-lived copy of the exe with one length-prefixed JSON number.
    internal static void Forward(Stream input, Stream output, string pipeName = Host)
    {
        try
        {
            Span<byte> length = stackalloc byte[4];
            input.ReadExactly(length);
            int count = BinaryPrimitives.ReadInt32LittleEndian(length);
            if (count is not (1 or 13)) return;
            Span<byte> data = stackalloc byte[count];
            input.ReadExactly(data);
            if (!long.TryParse(Encoding.ASCII.GetString(data), NumberStyles.None, CultureInfo.InvariantCulture,
                    out long time) || (time != 0 && count != 13)) return;
            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(1000);
            pipe.Write(BitConverter.GetBytes(time));
            BinaryPrimitives.WriteInt32LittleEndian(length, 4);
            output.Write(length);
            output.Write("true"u8);
            output.Flush();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException) { }
    }

    internal static async Task ListenAsync(Action<long> received, CancellationToken token, string pipeName = Host)
    {
        using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        byte[] data = new byte[sizeof(long)];
        while (!token.IsCancellationRequested)
        {
            await pipe.WaitForConnectionAsync(token);
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(1500);
                await pipe.ReadExactlyAsync(data, timeout.Token);
                var time = BitConverter.ToInt64(data);
                var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                if (!token.IsCancellationRequested && (time == 0 || time >= now - 10000 && time <= now))
                    received(time);
            }
            catch (IOException) { }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
            finally { pipe.Disconnect(); }
        }
    }
}
