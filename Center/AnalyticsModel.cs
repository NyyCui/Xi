using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace Xi;

internal readonly record struct AppCategory(string Name, int Kind)
{
    // 0 other, 1 work, 2 entertainment. Browsing and messaging alone do not
    // indicate purpose. Users can override both the label and its grouping.
    public static AppCategory Default(string name) => new(name, name switch
    {
        "工作" or "办公" or "开发" or "设计" or "学习" => 1,
        "娱乐" or "游戏" or "影音" => 2,
        _ => 0
    });
}

internal static class AnalyticsPreferences
{
    const string CategorySection = "AppCategories";
    const string CardSection = "Overview";
    public const int CardCount = 10;
    public static int[] Defaults => [0, 1, 2, 3];

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern uint GetPrivateProfileSectionW(string section, [Out] char[] text, uint length, string ini);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern bool WritePrivateProfileStringW(string section, string name, string? value, string ini);

    static Dictionary<string, string> ReadSection(string ini, string section)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int capacity = 512;
        while (capacity <= 262144)
        {
            var buffer = new char[capacity];
            int read = (int)GetPrivateProfileSectionW(section, buffer, (uint)capacity, ini);
            if (read == capacity - 2) { capacity *= 2; continue; }
            ReadOnlySpan<char> block = buffer.AsSpan(0, read);
            foreach (var range in block.Split('\0'))
            {
                var pair = block[range];
                int eq = pair.IndexOf('=');
                if (eq > 0 && eq < pair.Length - 1) result[pair[..eq].ToString()] = pair[(eq + 1)..].ToString();
            }
            break;
        }
        return result;
    }
    // No paths or executable names are written to xi.ini. Native profile
    // APIs also support legacy ANSI INIs, so values must round-trip as ASCII.
    static string Token(string key) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.ToUpperInvariant())))[..32];

    public static void Apply(string ini, List<SoftwareUse> apps)
    {
        var overrides = ReadSection(ini, CategorySection);
        if (overrides.Count == 0) return;
        foreach (var app in apps)
        {
            if (app.Product == SoftwareCatalog.Unknown || !overrides.TryGetValue(Token(app.Product.Key), out var data)) continue;
            if (data.Length is < 3 or > 180 || data[0] is < '0' or > '2' || data[1] != '.') continue;
            try
            {
                var name = Encoding.UTF8.GetString(Convert.FromBase64String(data[2..])).Trim();
                if (name.Length is >= 1 and <= 16 && !name.Any(char.IsControl))
                    app.CustomCategory = new(name, data[0] - '0');
            }
            catch (FormatException) { /* Ignore a malformed setting, retain the auto category. */ }
        }
    }
    public static bool SetCategory(string ini, SoftwareUse app, AppCategory? category)
    {
        string? encoded = category is { } value
            ? value.Kind + "." + Convert.ToBase64String(Encoding.UTF8.GetBytes(value.Name)) : null;
        if (!WritePrivateProfileStringW(CategorySection, Token(app.Product.Key), encoded, ini)) return false;
        app.CustomCategory = category;
        return true;
    }
    public static int[] Cards(string ini)
    {
        if (!ReadSection(ini, CardSection).TryGetValue("Cards", out string? raw)) return Defaults;
        var result = raw.Split(',').Select(s => int.TryParse(s, out int id) ? id : -1)
            .Where(n => n >= 0 && n < CardCount).Distinct().Take(4).ToArray();
        return result.Length == 4 ? result : Defaults;
    }
    public static bool SetCards(string ini, int[] ids) => ids.Length == 4 && ids.Distinct().Count() == 4
        && ids.All(n => n >= 0 && n < CardCount)
        && WritePrivateProfileStringW(CardSection, "Cards", string.Join(",", ids), ini);
}

internal readonly record struct ComparisonRange(DateTime Start, DateTime End)
{
    // Completed periods compare with a complete period. Unfinished ones
    // stop at the matching local time, bounded by the end of that period.
    public static ComparisonRange Prior(DateTime start, DateTime end, int mode, DateTime now, bool yearAgo)
    {
        DateTime Shift(DateTime date) => yearAgo
            ? mode == 1 ? date.AddDays(-364) : date.AddYears(-1)
            : mode switch { 3 => date.AddYears(-1), 2 => date.AddMonths(-1), 1 => date.AddDays(-7), _ => date.AddDays(-1) };
        DateTime first = Shift(start);
        DateTime finish = mode switch
        {
            3 => first.AddYears(1), 2 => first.AddMonths(1), 1 => first.AddDays(7), _ => first.AddDays(1)
        };
        if (now < end)
        {
            var cutoff = first.AddDays((now.Date - start.Date).Days).Add(now.TimeOfDay);
            if (mode == 3) cutoff = now.Month == 2 && now.Day == 29 ? new DateTime(first.Year, 3, 1) : Shift(now);
            if (cutoff < finish) finish = cutoff;
        }
        return new(first, finish > first ? finish : first);
    }
    public string Caption => End.TimeOfDay == TimeSpan.Zero && End.Date == Start.AddDays(1)
        ? $"{Start:yyyy/M/d}" : End.Date == Start.Date ? $"{Start:yyyy/M/d} {End:HH:mm} 前"
        : $"{Start:yyyy/M/d} – " + (End.TimeOfDay == TimeSpan.Zero ? $"{End.AddDays(-1):M/d}" : $"{End:M/d HH:mm}");
}

internal sealed class PeriodTotals : UseTotals
{
    public long Traffic;
    public bool HasUsage, HasTraffic;
    public static PeriodTotals Read(SqliteConnection db, ComparisonRange dates,bool indexed=false)
    {
        var result = new PeriodTotals();
        if(indexed && dates.Start.TimeOfDay==TimeSpan.Zero && dates.End.Date>dates.Start)
        {
            using var daily=db.CreateCommand();
            daily.CommandText="SELECT sum(ms),sum(k),sum(clicks),sum(entries),sum(rx+tx),sum(uses),sum(net_n) FROM xi_day WHERE t >= $lo AND t < $hi";
            daily.Parameters.AddWithValue("$lo",new DateTimeOffset(dates.Start).ToUnixTimeSeconds());
            daily.Parameters.AddWithValue("$hi",new DateTimeOffset(dates.End.Date).ToUnixTimeSeconds());
            using(var row=daily.ExecuteReader())
            {
                if(row.Read() && !row.IsDBNull(0))
                {
                    result.Add(row.GetInt64(0),row.GetInt64(1),row.GetInt64(2),row.GetInt64(3));
                    result.Traffic=row.GetInt64(4);
                    result.HasUsage=row.GetInt64(5)>0;
                    result.HasTraffic=row.GetInt64(6)>0;
                }
            }
            if(dates.End.TimeOfDay==TimeSpan.Zero) return result;
            dates=new ComparisonRange(dates.End.Date,dates.End);
        }
        using var command = db.CreateCommand();
        command.Parameters.AddWithValue("$lo", new DateTimeOffset(dates.Start).ToUnixTimeSeconds());
        command.Parameters.AddWithValue("$hi", new DateTimeOffset(dates.End).ToUnixTimeSeconds());
        command.CommandText = """
            SELECT sum(ms),sum(k),sum(l+r+mid),sum(entries),
              (SELECT sum(rx+tx) FROM metrics WHERE t >= $lo AND t < $hi)
            FROM usage WHERE t >= $lo AND t < $hi
            """;
        using var r = command.ExecuteReader();
        if (r.Read())
        {
            long N(int i) => r.IsDBNull(i) ? 0 : r.GetInt64(i);
            result.Add(N(0), N(1), N(2), N(3));
            result.HasUsage |= !r.IsDBNull(0);
            result.HasTraffic |= !r.IsDBNull(4);
            result.Traffic += N(4);
        }
        return result;
    }

    public static string Delta(long value, long reference, bool known)
    {
        if (!known) return "暂无对照";
        if (reference == 0) return value == 0 ? "持平" : "对照为零";
        double diff = (value - reference) * 100d / reference;
        return Math.Abs(diff) < .05 ? "持平" : (diff > 0 ? "↑ " : "↓ ") + Math.Abs(diff).ToString("N1") + "%";
    }
    public static (int Current, int Longest) Streaks(IEnumerable<DateTime> dates, DateTime today)
    {
        DateTime? previous = null;
        int current = 0, longest = 0;
        foreach (var date in dates.Where(d => d <= today).Order())
        {
            current = previous?.AddDays(1) == date ? current + 1 : 1;
            longest = Math.Max(longest, current);
            previous = date;
        }
        return (previous >= today.AddDays(-1) ? current : 0, longest);
    }
}
