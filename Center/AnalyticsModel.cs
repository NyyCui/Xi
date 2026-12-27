using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace Xi;

internal readonly record struct AppCategory(string Name, int Kind)
{
    // 0 other, 1 work, 2 entertainment. Browsing and messaging alone do not
    // indicate purpose. Users can override both the label and its grouping.
    public static AppCategory Default(string name) => new(Loc.T(name), Purpose(name));
    public static int Purpose(string name) => name switch
    {
        "工作" or "办公" or "开发" or "设计" or "学习" => 1,
        "娱乐" or "游戏" or "影音" => 2,
        _ => 0
    };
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

    // Resolve each distinct product once before its first minute is classified.
    internal static Func<Software,AppCategory?> CategoryResolver(string? ini)
    {
        var overrides = ini == null ? null : ReadSection(ini, CategorySection);
        return product =>
        {
            if (overrides == null || overrides.Count == 0 || product == SoftwareCatalog.Unknown ||
                !overrides.TryGetValue(Token(product.Key), out var data) ||
                data.Length is < 3 or > 180 || data[0] is < '0' or > '2' || data[1] != '.') return null;
            try
            {
                var name = Encoding.UTF8.GetString(Convert.FromBase64String(data[2..])).Trim();
                if (name.Length is >= 1 and <= 16 && !name.Any(char.IsControl))
                    return new AppCategory(name, data[0] - '0');
            }
            catch (FormatException) { /* Ignore a malformed setting, retain the auto category. */ }
            return null;
        };
    }
    public static void Apply(string ini, List<SoftwareUse> apps)
    {
        var resolve = CategoryResolver(ini);
        foreach (var app in apps) app.CustomCategory = resolve(app.Product);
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
    public string Caption => Loc.English
        ? Start.ToString("MMM d, yyyy", Loc.Culture) + (End == Start.AddDays(1) ? ""
          : End.Date == Start.Date ? $" · until {End:HH:mm}"
          : " – " + (End.TimeOfDay == TimeSpan.Zero ? End.AddDays(-1).ToString("MMM d, yyyy", Loc.Culture)
              : End.ToString("MMM d, yyyy HH:mm", Loc.Culture)))
        : End.TimeOfDay == TimeSpan.Zero && End.Date == Start.AddDays(1)
        ? $"{Start:yyyy/M/d}" : End.Date == Start.Date ?  $"{Start:yyyy/M/d} {End:HH:mm} 前"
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
            daily.Parameters.AddWithValue("$lo",HistoryIndex.Boundary(dates.Start));
            daily.Parameters.AddWithValue("$hi",HistoryIndex.Boundary(dates.End.Date));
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
        command.Parameters.AddWithValue("$lo", HistoryIndex.Boundary(dates.Start));
        command.Parameters.AddWithValue("$hi", HistoryIndex.Boundary(dates.End));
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
        if (!known) return Loc.T("暂无对照");
        if (reference == 0) return value == 0 ? Loc.T("持平") : Loc.T("对照为零");
        double diff = (value - reference) * 100d / reference;
        return Math.Abs(diff) < .05 ? Loc.T("持平") : (diff > 0 ? "↑ " : "↓ ") + Math.Abs(diff).ToString("N1") + "%";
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

// Export and the report use the same local-day boundaries. A short, unindexed
// tail after a monitor flush must not trigger a rescan of several years.
internal static class DailyExport
{
    public static List<string> Rows(SqliteConnection db, long from, long to)
    {
        var lines = new List<string>();
        if (from >= to) return lines;
        void Append(DateTime date, SqliteDataReader row, int first)
        {
            var line = new StringBuilder(HeatmapData.Day(date));
            for (int i = first; i < first + 8; i++)
            {
                line.Append(',');
                if (!row.IsDBNull(i)) line.Append(row.GetInt64(i).ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            lines.Add(line.ToString());
        }

        using var snapshot = db.CreateCommand();
        snapshot.CommandText = "BEGIN";
        snapshot.ExecuteNonQuery();
        try
        {
            // The public ranges are whole local days or all history. Use the
            // raw path for partial ranges so a boundary never leaks a full day.
            long lo = from;
            static long Midnight(long t) => HistoryIndex.Boundary(DateTimeOffset.FromUnixTimeSeconds(t).LocalDateTime.Date);
            if ((from == 0 || from == Midnight(from)) && to == Midnight(to))
            {
                long covered = Math.Min(to, HistoryIndex.CompleteUntil(db));
                if (covered > from)
                {
                    using var cached = db.CreateCommand();
                    cached.CommandText = """
                        SELECT t,
                            CASE WHEN uses>0 THEN ms END, CASE WHEN uses>0 THEN k END,
                            CASE WHEN uses>0 THEN clicks END, CASE WHEN uses>0 THEN entries END,
                            CASE WHEN net_n>0 THEN rx END, CASE WHEN net_n>0 THEN tx END,
                            CASE WHEN n>0 THEN rd END, CASE WHEN n>0 THEN wr END
                        FROM xi_day WHERE t >= $lo AND t < $hi ORDER BY t
                        """;
                    cached.Parameters.AddWithValue("$lo", from);
                    cached.Parameters.AddWithValue("$hi", covered);
                    using var row = cached.ExecuteReader();
                    while (row.Read()) Append(DateTimeOffset.FromUnixTimeSeconds(row.GetInt64(0)).LocalDateTime.Date, row, 1);
                    lo = covered;
                }
            }
            if (lo < to)
            {
                using var cmd = db.CreateCommand();
                cmd.CommandText = """
                    SELECT min(stamp) FROM (
                        SELECT min(t) AS stamp FROM usage WHERE t >= $lo
                        UNION ALL SELECT min(t) FROM metrics WHERE t >= $lo
                    )
                    """;
                var low = cmd.Parameters.AddWithValue("$lo", lo);
                if (cmd.ExecuteScalar() is long first && first < to)
                {
                    lo = first;
                    cmd.CommandText = """
                        SELECT sum(ms),sum(k),sum(clicks),sum(entries),sum(rx),sum(tx),sum(rd),sum(wr)
                        FROM (
                            SELECT sum(ms) AS ms,sum(k) AS k,sum(l+r+mid) AS clicks,sum(entries) AS entries,
                                NULL AS rx,NULL AS tx,NULL AS rd,NULL AS wr
                            FROM usage WHERE t >= $lo AND t < $hi HAVING count(*)>0
                            UNION ALL
                            SELECT NULL,NULL,NULL,NULL,sum(rx),sum(tx),sum(rd),sum(wr)
                            FROM metrics WHERE t >= $lo AND t < $hi HAVING count(*)>0
                        ) HAVING count(*)>0
                        """;
                    var high = cmd.Parameters.AddWithValue("$hi", to);
                    cmd.Prepare();
                    while (lo < to)
                    {
                        var day = DateTimeOffset.FromUnixTimeSeconds(lo).LocalDateTime.Date;
                        long hi = Math.Min(HistoryIndex.Boundary(day.AddDays(1)), to);
                        if (hi <= lo) throw new InvalidDataException(Loc.T("日期边界无效"));
                        low.Value = lo;
                        high.Value = hi;
                        using var row = cmd.ExecuteReader();
                        if (row.Read()) Append(day, row, 0);
                        lo = hi;
                    }
                }
            }
            return lines;
        }
        finally
        {
            snapshot.CommandText = "COMMIT";
            snapshot.ExecuteNonQuery();
        }
    }
}
