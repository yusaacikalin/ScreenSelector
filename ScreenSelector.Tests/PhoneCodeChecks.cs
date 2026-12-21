using System.IO;
using System.Text.Json;
using ScreenSelector;

internal static class PhoneCodeChecks
{
    internal static void Run()
    {
        var checks = new (string Message, string? Code)[]
        {
            ("VPN doğrulama KODUNUZ: 001234", "001234"),
            ("4285 kodu ile VPN oturumunuzu açabilirsiniz.", "4285"),
            ("Doğrulama kodunuz aşağıdadır:\r\n02345", "02345"),
            ("4.980,50 TL tutarındaki alışverişiniz için 3D Secure şifreniz: 0714. B001", "0714"),
            ("38400 TL tutarındaki işlem için tek kullanımlık onay kodu: 01234. Sipariş no: 54678.", "01234"),
            ("Alışveriş onay kodu (OTP): 08642", "08642"),
            ("654321 kodlu işleminizi onaylamak için bu şifreyi girin.", "654321"),
            ("[012345] is your verification code.", "012345"),
            ("Your one-time passcode is 007-419. Do not share it.", "007419"),
            ("OTP: ٠١٢٣٤", "01234"),
            ("  0901 \r\n", "0901"),
            ("Onay kodunuz: 0123. Onay kodunuz: 0123.", "0123"),
            ("Onay kodunuz: 0123. Kampanya kodunuz: 5432.", "0123"),
            ("Onay kodu 1234 veya güvenlik kodu 56789.", null),
            ("Takip kodunuz: 01735. Tutar: 4599 TL.", null),
            ("Your order code is 54211.", null),
            ("SİPARİŞ KODU 0852", null),
            ("Kartınızla 12345,00 TL harcama yapıldı. Tarih 03.12.2026.", null),
            ("Kod: 1234,50 TL", null),
            ("Kod: 1234 TL", null),
            ("Onay kodunuz: B12345", null),
            ("Onay kodunuz: 1234567", null)
        };

        for (var i = 0; i < checks.Length; i++)
            Require(PhoneCodeParser.Find(checks[i].Message) == checks[i].Code, $"SMS format check {i + 1} failed.");

        var phones = AdbPhoneSms.ParseDeviceList(
            "List of devices attached\r\nemulator-5554\tdevice\r\nphone-one\tdevice\r\nphone-two\tunauthorized\r\n");
        Require(phones.SequenceEqual(new[] { ("phone-one", "device"), ("phone-two", "unauthorized") }),
            "ADB device states were parsed incorrectly.");

        var messages = AdbPhoneSms.ParseInbox(
            "Row: 0 _id=42, date=1796274756000, address=TESTBANK\r\nRow: 1 _id=41, date=1796274726000, address=+905551234567");
        Require(messages.SequenceEqual(new[] { new PhoneSms(42, 1796274756000, "TESTBANK"),
            new PhoneSms(41, 1796274726000, "+905551234567") }), "SMS metadata was parsed incorrectly.");
        Require(AdbPhoneSms.ParseInbox("No result found.").Count == 0, "ADB's empty result was not recognized.");
        Require(PhoneCodeInbox.ParseSenders(" Banka , VPN;  +90555  ").SequenceEqual(new[] { "Banka", "VPN", "+90555" }),
            "Sender settings were parsed incorrectly.");
        var oldSettings = JsonSerializer.Deserialize<AppSettings>("""{"CopyPhoneCodes":true}""");
        Require(oldSettings?.PhoneCodeNotificationSeconds == 4, "Existing settings did not get the four-second default.");
        Require(oldSettings?.DismissPhoneCodeNotification == true, "The phone dismissal default was not applied.");
        var customSettings = new AppSettings { PhoneCodeNotificationSeconds = 12, DismissPhoneCodeNotification = false };
        var saved = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(customSettings));
        Require(saved is { PhoneCodeNotificationSeconds: 12, DismissPhoneCodeNotification: false },
            "Notification settings did not survive serialization.");
        using var helper = typeof(AdbPhoneSms).Assembly.GetManifestResourceStream("DismissSmsNotification.dex");
        Require(helper is not null && helper.ReadByte() == 'd' && helper.ReadByte() == 'e' && helper.ReadByte() == 'x',
            "The Android notification helper was not embedded.");
        customSettings.PhoneCodeNotificationSeconds = int.MinValue;
        Require(customSettings.PhoneCodeNotificationSeconds == 1, "An invalid low duration was not clamped.");
        customSettings.PhoneCodeNotificationSeconds = int.MaxValue;
        Require(customSettings.PhoneCodeNotificationSeconds == 60, "An invalid high duration was not clamped.");

        Console.WriteLine("PASS: SMS formats, sender settings, phone notification settings, Android helper and ADB parsing");
    }

    internal static async Task ProbeConnectedPhoneAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var adb = AdbPhoneSms.Find() ?? throw new IOException("ADB is unavailable for the live probe.");
        var (serial, status) = await adb.FindPhoneAsync(timeout.Token);
        if (serial is null) throw new IOException(status);

        var timestamp = await adb.ReadPhoneTimeAsync(serial, timeout.Token);
        Require(timestamp > 0, "ADB could not read the phone clock.");
        var emptyInbox = await adb.ReadInboxAsync(serial, long.MaxValue, timeout.Token);
        Require(emptyInbox.Count == 0, "The probe used an out-of-range inbox timestamp.");
        Require(await adb.ReadBodyAsync(serial, long.MaxValue, timeout.Token) is null,
            "The probe used an out-of-range SMS ID.");
        Console.WriteLine("PASS: connected Android phone accepts empty SMS queries");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
