using Microsoft.Data.Sqlite;

namespace ScreenSelector;

internal static class EDevletLoginHistory
{
    internal const string LoginHost = "giris.turkiye.gov.tr";

    internal static DateTimeOffset? FindRecentVisit(DateTimeOffset now, int minutes) =>
        Max(FindRecentVisit(now, ChromiumHistoryPaths(), minutes),
            FindFirefoxVisit(now, FirefoxHistoryPaths(), minutes));

    internal static DateTimeOffset? FindRecentVisit(DateTimeOffset now, IEnumerable<string> paths, int minutes)
        => FindVisit(now, paths, minutes, false);

    internal static DateTimeOffset? FindFirefoxVisit(DateTimeOffset now, IEnumerable<string> paths, int minutes)
        => FindVisit(now, paths, minutes, true);

    private static DateTimeOffset? FindVisit(DateTimeOffset now, IEnumerable<string> paths, int minutes, bool firefox)
    {
        if (minutes is < AppSettings.MinAutoApprovalMinutes or > AppSettings.MaxAutoApprovalMinutes)
            return null;
        var window = TimeSpan.FromMinutes(minutes);
        DateTimeOffset? latest = null;
        foreach (var path in paths)
        {
            var snapshot = Path.Combine(Path.GetTempPath(), "ScreenSelector-History-" + Guid.NewGuid().ToString("N"));
            try
            {
                File.Copy(path, snapshot);
                foreach (var suffix in new[] { "-wal", "-shm" })
                    if (File.Exists(path + suffix)) File.Copy(path + suffix, snapshot + suffix);
                using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
                {
                    DataSource = snapshot,
                    Mode = SqliteOpenMode.ReadOnly,
                    Pooling = false
                }.ToString());
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = firefox
                    ? """
                      SELECT moz_places.url, moz_historyvisits.visit_date
                      FROM moz_historyvisits JOIN moz_places ON moz_places.id = moz_historyvisits.place_id
                      WHERE moz_historyvisits.visit_date >= $since
                        AND moz_places.url LIKE 'https://giris.turkiye.gov.tr%'
                      ORDER BY moz_historyvisits.visit_date DESC LIMIT 40
                      """
                    : """
                      SELECT urls.url, visits.visit_time
                      FROM visits JOIN urls ON urls.id = visits.url
                      WHERE visits.visit_time >= $since
                        AND urls.url LIKE 'https://giris.turkiye.gov.tr%'
                      ORDER BY visits.visit_time DESC LIMIT 40
                      """;
                command.Parameters.AddWithValue("$since",
                    firefox ? (now - window).ToUnixTimeMilliseconds() * 1000 : ToChromeTime(now - window));
                using var rows = command.ExecuteReader();
                while (rows.Read())
                {
                    if (!IsLoginUrl(rows.GetString(0))) continue;
                    var visit = firefox
                        ? DateTimeOffset.FromUnixTimeMilliseconds(rows.GetInt64(1) / 1000)
                        : FromChromeTime(rows.GetInt64(1));
                    if (visit > now || now - visit > window) continue;
                    if (latest is null || visit > latest) latest = visit;
                    break;
                }
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException
                                         or ArgumentOutOfRangeException or OverflowException)
            {
                // A locked or unavailable browser profile must not authorize anything.
            }
            finally
            {
                foreach (var suffix in new[] { "", "-wal", "-shm" })
                    try { File.Delete(snapshot + suffix); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        return latest;
    }

    internal static bool IsLoginUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps &&
        uri.Host.Equals(LoginHost, StringComparison.OrdinalIgnoreCase) &&
        (uri.IsDefaultPort || uri.Port == 443) &&
        (uri.AbsolutePath == "/" || uri.AbsolutePath.StartsWith("/Giris/", StringComparison.OrdinalIgnoreCase));

    private static long ToChromeTime(DateTimeOffset value) =>
        (value.UtcDateTime - new DateTime(1601, 1, 1, 0, 0, 0, DateTimeKind.Utc)).Ticks / 10;

    private static DateTimeOffset FromChromeTime(long value) =>
        new DateTimeOffset(new DateTime(1601, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddTicks(checked(value * 10)));

    private static DateTimeOffset? Max(DateTimeOffset? left, DateTimeOffset? right) =>
        left is null ? right : right is null || left > right ? left : right;

    private static IEnumerable<string> ChromiumHistoryPaths()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach (var browser in new[] { Path.Combine(local, "Google", "Chrome", "User Data"),
                     Path.Combine(local, "Microsoft", "Edge", "User Data"),
                     Path.Combine(local, "BraveSoftware", "Brave-Browser", "User Data") })
        {
            if (!Directory.Exists(browser)) continue;
            foreach (var profile in Directory.EnumerateDirectories(browser))
            {
                var name = Path.GetFileName(profile);
                if (name != "Default" && !name.StartsWith("Profile ", StringComparison.Ordinal)) continue;
                var history = Path.Combine(profile, "History");
                if (File.Exists(history)) yield return history;
            }
        }
    }

    private static IEnumerable<string> FirefoxHistoryPaths()
    {
        var profiles = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Mozilla", "Firefox", "Profiles");
        if (!Directory.Exists(profiles)) yield break;
        foreach (var profile in Directory.EnumerateDirectories(profiles))
        {
            var history = Path.Combine(profile, "places.sqlite");
            if (File.Exists(history)) yield return history;
        }
    }
}
