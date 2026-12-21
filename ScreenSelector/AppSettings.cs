using System.Text.Json;
using System.Text.Json.Serialization;

namespace ScreenSelector;

[Flags]
public enum HotkeyModifiers : uint
{
    None = 0,
    Alt = 1,
    Control = 2,
    Shift = 4,
    Win = 8,
    NoRepeat = 0x4000
}

public sealed class AppSettings
{
    internal const int DefaultPhoneCodeNotificationSeconds = 4;
    internal const int MinPhoneCodeNotificationSeconds = 1;
    internal const int MaxPhoneCodeNotificationSeconds = 60;
    internal const int DefaultAutoApprovalMinutes = 3;
    internal const int MinAutoApprovalMinutes = 1;
    internal const int MaxAutoApprovalMinutes = 15;
    private int _phoneCodeNotificationSeconds = DefaultPhoneCodeNotificationSeconds;
    private int _autoApprovalMinutes = DefaultAutoApprovalMinutes;

    public int SettingsSchema { get; set; } = 2;
    public Keys HotkeyKey { get; set; } = Keys.Space;
    public HotkeyModifiers HotkeyModifiers { get; set; } = HotkeyModifiers.Control | HotkeyModifiers.Shift;
    public Keys TranslateHotkeyKey { get; set; } = Keys.F8;
    public HotkeyModifiers TranslateHotkeyModifiers { get; set; } = HotkeyModifiers.Control;
    public string TranslateHotkeyLanguage { get; set; } = "tr";
    public bool StartWithWindows { get; set; }
    public bool StartMinimized { get; set; } = true;
    public bool CopyPhoneCodes { get; set; }
    public bool DismissPhoneCodeNotification { get; set; } = true;
    public bool AutoApproveEDevlet { get; set; }
    public bool ShowBonusFlashApprovals { get; set; }
    public string AutoApprovalPhoneSerial { get; set; } = string.Empty;
    public int AutoApprovalMinutes
    {
        get => _autoApprovalMinutes;
        set => _autoApprovalMinutes = Math.Clamp(value, MinAutoApprovalMinutes, MaxAutoApprovalMinutes);
    }
    public string PhoneCodeSenders { get; set; } = string.Empty;
    public int PhoneCodeNotificationSeconds
    {
        get => _phoneCodeNotificationSeconds;
        set => _phoneCodeNotificationSeconds = Math.Clamp(value, MinPhoneCodeNotificationSeconds, MaxPhoneCodeNotificationSeconds);
    }
    public string SourceLanguage { get; set; } = "auto";
    public string TargetLanguage { get; set; } = "tr";
    public string AudDToken { get; set; } = string.Empty;
    public Keys MusicHotkeyKey { get; set; } = Keys.F9;
    public HotkeyModifiers MusicHotkeyModifiers { get; set; } = HotkeyModifiers.Control | HotkeyModifiers.Shift;
    public string SpotifyClientId { get; set; } = string.Empty;
    public string SpotifyLocalPlaylistId { get; set; } = string.Empty;
    public string SpotifyForeignPlaylistId { get; set; } = string.Empty;

    [JsonIgnore]
    public static string SettingsDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScreenSelector");

    [JsonIgnore]
    public static string SettingsPath => Path.Combine(SettingsDirectory, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
                return new AppSettings();

            var json = File.ReadAllText(SettingsPath);
            var settings = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty(nameof(SettingsSchema), out _))
            {
                settings.SettingsSchema = 2;
                settings.SourceLanguage = "auto";
                settings.TargetLanguage = "tr";
                settings.Save();
            }

            return settings;
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(SettingsDirectory);
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(this, new JsonSerializerOptions
        {
            WriteIndented = true
        }));
    }
}
