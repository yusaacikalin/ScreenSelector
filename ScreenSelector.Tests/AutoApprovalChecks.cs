using Microsoft.Data.Sqlite;
using System.Text.Json;
using ScreenSelector;

internal static class AutoApprovalChecks
{
    internal static void Run()
    {
        var now = new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);
        var path = Path.Combine(Path.GetTempPath(), "ScreenSelector-approval-test-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            using (var db = new SqliteConnection($"Data Source={path}"))
            {
                db.Open();
                using var command = db.CreateCommand();
                command.CommandText = """
                    CREATE TABLE urls(id INTEGER PRIMARY KEY, url TEXT NOT NULL);
                    CREATE TABLE visits(url INTEGER NOT NULL, visit_time INTEGER NOT NULL);
                    """;
                command.ExecuteNonQuery();
                Insert(db, 1, "https://giris.turkiye.gov.tr.evil.example/Giris/", now.AddSeconds(-10));
                Insert(db, 2, "http://giris.turkiye.gov.tr/Giris/", now.AddSeconds(-20));
                Insert(db, 3, "https://www.turkiye.gov.tr/", now.AddSeconds(-30));
                Insert(db, 4, "https://giris.turkiye.gov.tr/Giris/gir", now.AddMinutes(-4));
            }
            Require(EDevletLoginHistory.FindRecentVisit(now, [path], 3) is null,
                "A spoofed host, HTTP URL, main site or stale visit authorized approval.");
            Require(EDevletLoginHistory.FindRecentVisit(now, [path], 5) == now.AddMinutes(-4),
                "A configured five-minute window did not include the older login visit.");
            Require(EDevletLoginHistory.FindRecentVisit(now, [path], 0) is null,
                "An invalid window authorized approval.");
            using (var db = new SqliteConnection($"Data Source={path}"))
            {
                db.Open();
                Insert(db, 5, "https://giris.turkiye.gov.tr/Giris/gir", now.AddSeconds(-75));
            }
            var found = EDevletLoginHistory.FindRecentVisit(now, [path], 3);
            Require(found == now.AddSeconds(-75), "A fresh login visit was not detected.");
            Require(EDevletLoginHistory.FindRecentVisit(now.AddMinutes(3), [path], 3) is null,
                "An expired visit still authorized approval.");
            using (var db = new SqliteConnection($"Data Source={path}"))
            {
                db.Open();
                using var command = db.CreateCommand();
                command.CommandText = """
                    CREATE TABLE moz_places(id INTEGER PRIMARY KEY, url TEXT NOT NULL);
                    CREATE TABLE moz_historyvisits(place_id INTEGER NOT NULL, visit_date INTEGER NOT NULL);
                    INSERT INTO moz_places(id,url) VALUES(1,'https://giris.turkiye.gov.tr/Giris/gir');
                    """;
                command.ExecuteNonQuery();
                command.CommandText = "INSERT INTO moz_historyvisits(place_id,visit_date) VALUES(1,$visit)";
                command.Parameters.AddWithValue("$visit", now.AddSeconds(-45).ToUnixTimeMilliseconds() * 1000);
                command.ExecuteNonQuery();
            }
            Require(EDevletLoginHistory.FindFirefoxVisit(now, [path], 3) == now.AddSeconds(-45),
                "A fresh Firefox login visit was not detected.");
            var settings = new AppSettings();
            Require(!settings.AutoApproveEDevlet && settings.AutoApprovalMinutes == 3,
                "Automatic approval must be off with a three-minute default.");
            settings.AutoApprovalMinutes = 5;
            Require(JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings))?.AutoApprovalMinutes == 5,
                "The selected approval window was not persisted.");
            settings.AutoApprovalMinutes = 0;
            Require(settings.AutoApprovalMinutes == 1, "A low approval window was not clamped.");
            settings.AutoApprovalMinutes = 100;
            Require(settings.AutoApprovalMinutes == 15, "A high approval window was not clamped.");
            Require(!EDevletLoginHistory.IsLoginUrl("https://giris.turkiye.gov.tr@evil.example/Giris/"),
                "URL user-info spoofing was accepted.");
            Console.WriteLine("PASS: e-Devlet browser history age, origin and default-off policy");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    private static void Insert(SqliteConnection db, long id, string url, DateTimeOffset at)
    {
        using var command = db.CreateCommand();
        command.CommandText = "INSERT INTO urls(id,url) VALUES($id,$url); INSERT INTO visits(url,visit_time) VALUES($id,$visit);";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$url", url);
        command.Parameters.AddWithValue("$visit",
            (at.UtcDateTime - new DateTime(1601, 1, 1, 0, 0, 0, DateTimeKind.Utc)).Ticks / 10);
        command.ExecuteNonQuery();
    }

    private static void Require(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }
}
