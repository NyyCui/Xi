using Microsoft.Data.Sqlite;

namespace Xi;

internal sealed record ProcessImage(string Exe, int Pid, long Born, Software Software, string? RecordedPath = null)
{
    public string Label => Exe.Length == 0 ? Loc.T("未记录进程") : Pid > 0 ? $"{Exe}  ·  PID {Pid}" : Exe + Loc.T("  ·  历史汇总");
}

internal class UseTotals
{
    public long Ms, Keys, Clicks, Entries;
    public void Add(long ms, long keys, long clicks, long entries)
    {
        Ms += ms;
        Keys += keys;
        Clicks += clicks;
        Entries += entries;
    }
}
internal sealed class ProcessUse(ProcessImage image) : UseTotals
{
    public ProcessImage Image { get; } = image;
    public long Last;
}
internal readonly record struct MinuteUse(long Stamp, long Ms, ProcessUse? Source);

internal sealed class SoftwareUse(Software product) : UseTotals
{
    public Software Product = product;
    public AppCategory? CustomCategory;
    public int Purpose => CustomCategory?.Kind ?? AppCategory.Purpose(Product.Category);
    public AppCategory Category => CustomCategory ?? AppCategory.Default(Product.Category);
    public readonly long[] Hours = new long[24];
    public readonly List<ProcessUse> Members = [];
    public long Longest, First, Last, PriorMs, Focus;
    public int ShortSessions, SessionCount;
    public readonly long[] EntriesByBin = new long[31];
    public readonly long[] DurationByBin = new long[31];
    public readonly Queue<MinuteUse> RecentMinutes = new();
    public string Subtitle
    {
        get
        {
            if (Product == SoftwareCatalog.Unknown) return Loc.T("未记录进程");
            var main = Members[0].Image;
            var count = Members.Count;
            if (count == 1) return main.Exe;
            int pidCount = Members.Count(m => m.Image.Pid > 0);
            string suffix = pidCount == count ? count + Loc.T(" 个进程") : count + Loc.T(" 项明细");
            return main.Exe + "  ·  " + suffix;
        }
    }
}

internal readonly record struct UsagePoint(long Stamp, SoftwareUse Group, ProcessUse Member,
    long Ms, long Keys, long Clicks, long Entries);

// One shared period, one source for the ranking, totals, donut, chart and report.
// The log is streamed once. No duplicate path strings on every minute of history.
internal sealed partial class SoftwareLedger : UseTotals
{
    public readonly List<UsagePoint> Points = [];
    public readonly List<SoftwareUse> Apps = [];
    public long Focus, Longest, Night, PeakKeys;
    public bool HasSamples;
    public int TypingMinutes;
    public readonly long[] Hours = new long[24];
    public long Received, Sent, Written;
    public bool HasTraffic, HasDisk;
    public int ActiveCount => Apps.Count(a => a.Ms > 0 && a.Product != SoftwareCatalog.Unknown);
    public PeriodTotals Prior = new();
    public ComparisonRange PreviousDates;
    public readonly long[] Mouse = new long[5];
    // Maximum month length. Columns contain duration, input counts and the
    // three foreground stacks. Created once on the ledger's worker thread.
    public readonly long[,] Bins = new long[31, 6];
    public static bool HasImages(SqliteConnection db, string table)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT EXISTS(SELECT 1 FROM pragma_table_info($table) WHERE name='image_id') AND EXISTS(SELECT 1 FROM sqlite_master WHERE type='table' AND name='process_image')";
        cmd.Parameters.AddWithValue("$table", table);
        return Convert.ToInt32(cmd.ExecuteScalar()) == 1;
    }
    public static SoftwareLedger Read(SqliteConnection db, SoftwareCatalog catalog, long from, long to,
        CancellationToken cancel, int period = 0, string? ini = null, int focusMinutes = 30)
    {
        var ledger = new SoftwareLedger { FocusMinutes = Math.Clamp(focusMinutes, 10, 90) };
        var resolve = AnalyticsPreferences.CategoryResolver(ini);
        var groups = new Dictionary<string, SoftwareUse>(StringComparer.OrdinalIgnoreCase);
        var known = new Dictionary<long, (SoftwareUse, ProcessUse)>();
        var legacy = new Dictionary<string, (SoftwareUse, ProcessUse)>(StringComparer.OrdinalIgnoreCase);
        (SoftwareUse, ProcessUse) Member(string exe, string? path, int pid, long born)
        {
            var product = catalog.Identify(exe, path, historical: path == null);
            if (!groups.TryGetValue(product.Key, out var group))
                groups.Add(product.Key, group = new(product) { CustomCategory = resolve(product) });
            if (product.Priority > group.Product.Priority) group.Product = product;
            var part = new ProcessUse(new(exe, pid, born, product, path));
            group.Members.Add(part);
            return (group, part);
        }
        using var query = db.CreateCommand();
        bool modern = HasImages(db, "usage");
        var analysis = new FocusAnalysis(ledger, db, catalog, resolve, modern, from, to, period, cancel);
        string fields = modern ? "p.id,p.path,p.pid,p.born" : "NULL,NULL,NULL,NULL";
        string join = modern ? "LEFT JOIN process_image p ON p.id=u.image_id" : "";
        query.CommandText = $"""
            SELECT u.t, u.app, u.ms, u.k, u.l, u.r, u.mid, u.wheel, u.px, u.entries, {fields}
            FROM usage u {join}
            WHERE u.t >= $from AND u.t < $to ORDER BY u.t,u.rowid
            """;
        query.Parameters.AddWithValue("$from", from);
        query.Parameters.AddWithValue("$to", to);
        using var r = query.ExecuteReader();
        long minute = -1, minuteKeys = 0, lastStamp = -1;
        var start = DateTimeOffset.FromUnixTimeSeconds(from).LocalDateTime.Date;
        int bin = -1, hour = 0;
        bool night = false;
        DateTime local = default;
        long minuteEntries = 0;
        var session = new Sessions(ledger);
        var sample = new Dictionary<SoftwareUse, long>();
        var activities = new Dictionary<SoftwareUse, MinuteUse>();
        void FinishMinute()
        {
            if (minuteKeys > 0) ledger.TypingMinutes++;
            if (minute >= 0) analysis.Minute(minute * 60, local, bin, minuteEntries, activities);
            minuteEntries = 0;
            foreach (var (software, value) in activities)
            {
                var recent = software.RecentMinutes;
                if (recent.Count == 30) recent.Dequeue();
                recent.Enqueue(value);
            }
            activities.Clear();
        }
        while (r.Read())
        {
            cancel.ThrowIfCancellationRequested();
            long N(int i) => r.IsDBNull(i) ? 0 : r.GetInt64(i);
            long stamp = N(0), ms = N(2), keys = N(3), left = N(4), right = N(5), middle = N(6);
            long clicks = left + right + middle, entries = N(9), id = N(10);
            ledger.HasSamples = true;
            ledger.Mouse[0] += left;
            ledger.Mouse[1] += right;
            ledger.Mouse[2] += middle;
            ledger.Mouse[3] += N(7);
            ledger.Mouse[4] += N(8);
            if (stamp / 60 != minute)
            {
                FinishMinute();
                minute = stamp / 60;
                minuteKeys = 0;
                local = DateTimeOffset.FromUnixTimeSeconds(minute * 60).LocalDateTime;
                bin = period switch { 0 => local.Hour, 3 => local.Month - 1, _ => (local.Date - start).Days };
                hour = local.Hour;
                night = local.Hour is >= 22 or < 6;
            }
            minuteKeys += keys;
            minuteEntries += entries;
            ledger.PeakKeys = Math.Max(ledger.PeakKeys, minuteKeys);
            if (ms == 0 && keys == 0 && clicks == 0 && entries == 0) continue;
            (SoftwareUse app, ProcessUse process) pair;
            if (id > 0)
            {
                if (!known.TryGetValue(id, out pair))
                    known[id] = pair = Member(r.IsDBNull(1) ? "" : r.GetString(1), r.IsDBNull(11) ? null : r.GetString(11), (int)N(12), N(13));
            }
            else
            {
                string exe = r.IsDBNull(1) ? "" : r.GetString(1);
                if (!legacy.TryGetValue(exe, out pair))
                    legacy[exe] = pair = Member(exe, null, 0, 0);
            }
            var (group, member) = pair;
            member.Last = stamp;
            member.Add(ms, keys, clicks, entries);
            group.Add(ms, keys, clicks, entries);
            ledger.Add(ms, keys, clicks, entries);
            // Only the day view can drill into individual hours. For longer
            // ranges keep totals, chart buckets and the last 30 active minutes.
            if (period == 0) ledger.Points.Add(new(stamp, group, member, ms, keys, clicks, entries));
            if (night) ledger.Night += ms;
            ledger.Hours[hour] += ms;
            group.Hours[hour] += ms;
            if ((uint)bin < 31)
            {
                ledger.Bins[bin, 0] += ms;
                ledger.Bins[bin, 1] += keys;
                ledger.Bins[bin, 2] += clicks;
                group.DurationByBin[bin] += ms;
                group.EntriesByBin[bin] += entries;
                ledger.EntriesByBin[bin] += entries;
            }
            if (ms <= 0) continue;
            if (group.First == 0) group.First = minute * 60;
            group.Last = minute * 60;
            if (stamp != lastStamp)
            {
                session.AddSample(lastStamp, sample);
                lastStamp = stamp;
            }
            sample[group] = sample.GetValueOrDefault(group) + ms;
            activities[group] = activities.TryGetValue(group, out var previous)
                ? new(minute * 60, previous.Ms + ms, previous.Source == member ? member : null)
                : new(minute * 60, ms, member);
        }
        session.AddSample(lastStamp, sample);
        session.Finish();
        FinishMinute();
        analysis.Complete();
        ledger.Apps.AddRange(groups.Values.OrderByDescending(a => a.Ms).ThenBy(a => a.Product.Title, StringComparer.OrdinalIgnoreCase));
        foreach (var group in ledger.Apps) group.Members.Sort((a,b) => b.Ms.CompareTo(a.Ms));
        for (int i = 0; i < 31; i++)
        {
            var a = ledger.Apps;
            ledger.Bins[i, 3] = a.Count > 0 ? a[0].DurationByBin[i] : 0;
            ledger.Bins[i, 4] = a.Count > 1 ? a[1].DurationByBin[i] : 0;
            ledger.Bins[i, 5] = ledger.Bins[i, 0] - ledger.Bins[i, 3] - ledger.Bins[i, 4];
        }
        return ledger;
    }

    // These summaries are shared by overview and reports. Keep them off the
    // dispatch thread and read them once per refresh, alongside the app list.
    public void ReadSummaries(SqliteConnection db, long from, long to, ComparisonRange comparison,
        CancellationToken token, bool indexed = false, SoftwareCatalog? catalog = null, string? ini = null)
    {
        token.ThrowIfCancellationRequested();
        PreviousDates = comparison;
        Prior = PeriodTotals.Read(db, comparison,indexed);
        PriorWork = PriorEntertainment = 0;
        foreach (var app in Apps) app.PriorMs = 0;
        if (Prior.HasUsage) ReadPriorApps(db, comparison, catalog ?? new SoftwareCatalog(), ini, token);
        token.ThrowIfCancellationRequested();
        using var totals = db.CreateCommand();
        totals.CommandText = indexed ? "SELECT sum(rx),sum(tx),sum(wr),sum(net_n) FROM xi_day WHERE t >= $lo AND t < $hi AND n>0" : "SELECT sum(rx),sum(tx),sum(wr),count(rx) FROM metrics WHERE t >= $lo AND t < $hi";
        totals.Parameters.AddWithValue("$lo", from);
        totals.Parameters.AddWithValue("$hi", to);
        using var row = totals.ExecuteReader();
        HasDisk = row.Read() && !row.IsDBNull(2);
        HasTraffic = !row.IsDBNull(3) && row.GetInt64(3)>0;
        Received = HasTraffic ? row.GetInt64(0) : 0;
        Sent = row.IsDBNull(1) ? 0 : row.GetInt64(1);
        Written = row.IsDBNull(2) ? 0 : row.GetInt64(2);
    }

    sealed class Sessions(SoftwareLedger ledger)
    {
        SoftwareUse? previous;
        long elapsed, last;
        public void Finish()
        {
            if (previous != null && previous.Product != SoftwareCatalog.Unknown)
            {
                previous.Longest = Math.Max(previous.Longest, elapsed);
                ledger.Longest = Math.Max(ledger.Longest, elapsed);
                previous.SessionCount++;
                if (elapsed < 300000) { ledger.ShortSessions++; previous.ShortSessions++; }
                if (elapsed >= 1800000) ledger.SingleAppFocus += elapsed;
            }
            elapsed = 0;
        }
        public void AddSample(long stamp, Dictionary<SoftwareUse, long> sample)
        {
            foreach (var (app, duration) in sample)
            {
                if (previous != app || stamp - last > 75) Finish();
                previous = app;
                last = stamp;
                elapsed += duration;
            }
            sample.Clear();
        }
    }
}
