using System.Text;
using System.Text.Json;
using ScreenSelector;

internal static class BonusApprovalChecks
{
    internal static void Run()
    {
        var now = new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
        var token = new string('a', 32);
        const string body = "1906.02 TL alışverişinizi 3D Secure ile onaylayınız.";
        var payload = $"B1.{now.AddMinutes(-1).ToUnixTimeMilliseconds()}.{token}.{Encode("BonusFlaş")}.{Encode(body)}";
        var broadcast = $"Broadcast completed: result=1, data=\"{payload}\"";
        var (notice, state) = AdbPhoneSms.ParseBonusPreview(broadcast, now);
        Require(state == 1 && notice is { Title: "BonusFlaş", Body: body, Token: var parsed } && parsed == token,
            "BonusFlaş title, transaction details or token were lost.");
        Require(AdbPhoneSms.ParseBonusPreview(broadcast, now.AddMinutes(5)).Notice is null,
            "An expired payment notification was offered for approval.");
        Require(AdbPhoneSms.ParseBonusPreview(broadcast.Replace(token, "invalid"), now).State == 5,
            "An invalid approval token was accepted.");
        Require(AdbPhoneSms.BroadcastResultCode("Broadcast completed: result=6") == 6,
            "The Android dismissal result was parsed incorrectly.");
        var settings = new AppSettings();
        Require(!settings.ShowBonusFlashApprovals, "Payment prompts must be off by default.");
        settings.ShowBonusFlashApprovals = true;
        Require(JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings))?.ShowBonusFlashApprovals == true,
            "The BonusFlaş setting was not saved.");
        Console.WriteLine("PASS: BonusFlaş notice details, one-time token, expiry and setting");
    }

    private static string Encode(string value) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(value)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static void Require(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }
}
