using Microsoft.Data.Sqlite;

namespace Xi;

// Boundaries are minute timestamps (Unix seconds), all durations milliseconds.
// Segments use [Start, End); First and Last denote occupied minute buckets.
internal sealed record FocusSession(long Start, long End, long Ms, IReadOnlyDictionary<SoftwareUse,long> Apps, long Excluded);
internal readonly record struct ActivityMinute(long Stamp, long Ms, long Focus, SoftwareUse? App, long Entries)
{
    public long Work { get; init; }
    public long Entertainment { get; init; }
}
internal sealed class ActivityDay
{
    public long First, Last, Ms, Focus, Entries, Work, Entertainment;
    public readonly long[] Hours = new long[24];
}

internal sealed partial class SoftwareLedger
{
    public int FocusMinutes = 30, FocusCount, ShortSessions;
    public long SingleAppFocus, LongestFocus, Work, Entertainment, PriorWork, PriorEntertainment, First, Last;
    public readonly long[] FocusByBin = new long[31], WorkByBin = new long[31],
        EntertainmentByBin = new long[31], EntriesByBin = new long[31];
    public readonly List<FocusSession> FocusSessions = [];
    public readonly SortedDictionary<DateTime, ActivityDay> ActivityDays = new();
    public readonly List<ActivityMinute> Timeline = [];

    void ReadPriorApps(SqliteConnection db, ComparisonRange dates, SoftwareCatalog catalog, string? ini,
        CancellationToken cancel)
    {
        var current = Apps.ToDictionary(a => a.Product.Key, StringComparer.OrdinalIgnoreCase);
        var resolve = AnalyticsPreferences.CategoryResolver(ini);
        bool modern = HasImages(db, "usage");
        using var cmd = db.CreateCommand();
        // Only resolve the distinct images, without building a second ledger.
        cmd.CommandText = modern ? """
            SELECT a.app, p.path, a.ms FROM (
                SELECT app,image_id,sum(ms) AS ms FROM usage
                WHERE t >= $lo AND t < $hi AND ms > 0 GROUP BY image_id, app
            ) a LEFT JOIN process_image p ON a.image_id=p.id
            """ : """
            SELECT app,NULL,sum(ms) FROM usage WHERE t >= $lo AND t < $hi AND ms > 0 GROUP BY app
            """;
        // The usage(t) index lets SQLite sort small, disjoint spans instead
        // of materialising an entire previous year before the first result.
        long lo = HistoryIndex.Boundary(dates.Start), until = HistoryIndex.Boundary(dates.End);
        var lower = cmd.Parameters.AddWithValue("$lo", lo);
        var upper = cmd.Parameters.AddWithValue("$hi", until);
        cmd.Prepare();
        while (lo < until)
        {
            cancel.ThrowIfCancellationRequested();
            lower.Value = lo;
            lo = Math.Min(until, lo + 7 * 86400L);
            upper.Value = lo;
            using var row = cmd.ExecuteReader();
            while (row.Read())
            {
                cancel.ThrowIfCancellationRequested();
                string? path = row.IsDBNull(1) ? null : row.GetString(1);
                var product = catalog.Identify(row.IsDBNull(0) ? "" : row.GetString(0), path, historical: path == null);
                long ms = row.GetInt64(2);
                int kind;
                if (current.TryGetValue(product.Key, out var app))
                {
                    app.PriorMs += ms;
                    kind = app.Purpose;
                }
                else kind = resolve(product)?.Kind ?? AppCategory.Purpose(product.Category);
                if (kind == 1) PriorWork += ms;
                else if (kind == 2) PriorEntertainment += ms;
            }
        }
    }
}

// Aggregate in the same pass as the foreground ledger. No per-minute storage
// for a week/month/year. A qualifying segment is credited to its actual bins.
internal sealed class FocusAnalysis
{
    const int MaxDetails = 64;
    const string Breaks = "kind IN ('锁屏','解锁','睡眠','唤醒','熄屏','亮屏','会话结束','暂停监控','恢复监控','停止监控','开始监控')";
    readonly SoftwareLedger ledger;
    readonly SqliteConnection db;
    readonly SoftwareCatalog catalog;
    readonly Func<Software,AppCategory?> resolve;
    readonly bool modern, detail, hasEvents;
    readonly long from, to, threshold;
    readonly CancellationToken cancel;
    readonly HashSet<long> boundaries = [];
    readonly long[] slices = new long[31];
    readonly Dictionary<SoftwareUse,long> contributors = [];
    readonly Dictionary<ActivityDay,long> days = [];
    DateTime date;
    ActivityDay? day;
    long previous, start, end, duration, excluded, pendingBreak;
    int interruption, firstPoint;

    internal FocusAnalysis(SoftwareLedger ledger, SqliteConnection db, SoftwareCatalog catalog,
        Func<Software,AppCategory?> resolve, bool modern, long from, long to, int period, CancellationToken cancel)
    {
        this.ledger = ledger;
        this.db = db;
        this.catalog = catalog;
        this.resolve = resolve;
        this.modern = modern;
        this.from = from;
        this.to = to;
        this.cancel = cancel;
        threshold = 60000L * ledger.FocusMinutes;
        detail = period == 0;
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT count(*) FROM pragma_table_info('events') WHERE name IN ('t','kind')";
        hasEvents = Convert.ToInt32(cmd.ExecuteScalar()) == 2;
        if (!hasEvents) return;
        cmd.CommandText = $"SELECT t FROM events WHERE t >= $lo AND t < $hi AND {Breaks}";
        cmd.Parameters.AddWithValue("$lo", from);
        cmd.Parameters.AddWithValue("$hi", to);
        using var row = cmd.ExecuteReader();
        while (row.Read())
        {
            cancel.ThrowIfCancellationRequested();
            boundaries.Add(row.GetInt64(0) / 60 * 60);
        }
    }

    internal void Minute(long stamp, DateTime local, int bin, long entries, Dictionary<SoftwareUse,MinuteUse> apps)
    {
        if ((uint)bin >= 31) { Close(); return; }
        // An entry can land at the exact end of a flush and precede the
        // first measured foreground millisecond. Keep its count separately.
        if (apps.Count == 0 && entries == 0) { Close(); return; }
        if (previous + 60 != stamp || boundaries.Contains(stamp)) Close();
        previous = stamp;
        if (day == null || local.Date != date)
        {
            date = local.Date;
            day = new ActivityDay();
        }
        day.Entries += entries;
        if (apps.Count == 0) { Close(); return; }
        long ms = 0, work = 0, entertainment = 0, dominant = 0;
        bool unknown = false;
        SoftwareUse? main = null;
        foreach (var (app, value) in apps)
        {
            ms += value.Ms;
            if (value.Ms > dominant) { dominant = value.Ms; main = app; }
            if (app.Product == SoftwareCatalog.Unknown) unknown = true;
            else if (app.Purpose == 1) work += value.Ms;
            else if (app.Purpose == 2) entertainment += value.Ms;
        }
        if (ledger.First == 0) ledger.First = stamp;
        if (day.Ms == 0)
        {
            day.First = stamp;
            ledger.ActivityDays[date] = day;
        }
        ledger.Last = day.Last = stamp;
        day.Ms += ms;
        day.Work += work;
        day.Entertainment += entertainment;
        day.Hours[local.Hour] += ms;
        ledger.Work += work;
        ledger.Entertainment += entertainment;
        ledger.WorkByBin[bin] += work;
        ledger.EntertainmentByBin[bin] += entertainment;
        if (detail) ledger.Timeline.Add(new(stamp, ms, 0, main, entries) { Work = work, Entertainment = entertainment });

        // A minute can have several applications. Their switch order is lost,
        // so an entertainment or unidentified sample is always a hard break.
        if (unknown || entertainment > 0) { Close(); return; }
        if (work == 0)
        {
            if (duration > 0)
            {
                pendingBreak += ms;
                if (++interruption > 2) Close();
            }
            return;
        }
        interruption = 0;
        if (duration == 0)
        {
            start = stamp;
            firstPoint = ledger.Timeline.Count - 1;
        }
        end = stamp + 60;
        // Count an interruption only when work resumes. Unobserved time
        // between samples is never inferred from the wall clock.
        excluded += pendingBreak + (ms - work);
        pendingBreak = 0;
        duration += work;
        slices[bin] += work;
        days[day] = days.GetValueOrDefault(day) + work;
        foreach (var (app, value) in apps)
            if (app.Purpose == 1) contributors[app] = contributors.GetValueOrDefault(app) + value.Ms;
    }

    internal void Complete()
    {
        Close();
        ledger.FocusSessions.Sort((x, y) => x.Start.CompareTo(y.Start));
    }

    void Close()
    {
        if (duration == 0) return;
        long qualifying = duration;
        if (qualifying < threshold && start - from <= 120) qualifying += Outside(start, -1, threshold - qualifying);
        if (qualifying < threshold && to - end <= 120) qualifying += Outside(end, 1, threshold - qualifying);
        if (qualifying >= threshold)
        {
            ledger.Focus += duration;
            ledger.FocusCount++;
            ledger.LongestFocus = Math.Max(ledger.LongestFocus, duration);
            foreach (var (app, ms) in contributors) app.Focus += ms;
            foreach (var (d, ms) in days) d.Focus += ms;
            for (int i = 0; i < slices.Length; i++) ledger.FocusByBin[i] += slices[i];
            if (detail)
            {
                var points = ledger.Timeline;
                for (int i = firstPoint; i < points.Count && points[i].Stamp < end; i++)
                    points[i] = points[i] with { Focus = points[i].Work };
            }
            var best = ledger.FocusSessions;
            if (!detail && best.Count == MaxDetails)
            {
                int shortest = 0;
                for (int i = 1; i < best.Count; i++) if (best[i].Ms < best[shortest].Ms) shortest = i;
                if (best[shortest].Ms < duration) best.RemoveAt(shortest);
            }
            if (detail || best.Count < MaxDetails) best.Add(new(start, end, duration, new Dictionary<SoftwareUse,long>(contributors), excluded));
        }
        interruption = 0;
        duration = excluded = pendingBreak = 0;
        Array.Clear(slices);
        days.Clear();
        contributors.Clear();
    }

    // Probe only a boundary segment too short to qualify on its own. Read
    // outward until the first break or the threshold, never add those minutes
    // to the period totals. This keeps 23:40–00:20 consistent in day/year views.
    long Outside(long edge, int direction, long needed)
    {
        bool before = direction < 0;
        long stamp = before ? edge - 60 : edge;
        long fence = before ? long.MinValue : long.MaxValue;
        using var cmd = db.CreateCommand();
        cmd.Parameters.AddWithValue("$edge", edge);
        if (hasEvents)
        {
            cmd.CommandText = before
                ? $"SELECT max(t) FROM events WHERE t < $edge + 60 AND {Breaks}"
                : $"SELECT min(t) FROM events WHERE t >= $edge AND {Breaks}";
            if (cmd.ExecuteScalar() is long t) fence = t / 60 * 60;
        }
        string join = modern ? " LEFT JOIN process_image p ON p.id=u.image_id" : "";
        string path = modern ? "p.path" : "NULL";
        string where = before ? "u.t < $edge ORDER BY u.t DESC" : "u.t >= $edge ORDER BY u.t";
        cmd.CommandText = $"SELECT u.t,u.ms,u.app,{path} FROM usage u{join} WHERE {where}";
        using var row = cmd.ExecuteReader();
        bool more = row.Read();
        int gap = 0;
        long outside = 0;
        while (more && outside < needed && (before ? stamp >= fence : stamp < fence))
        {
            long ms = 0, work = 0;
            while (more && row.GetInt64(0) / 60 * 60 == stamp)
            {
                cancel.ThrowIfCancellationRequested();
                long value = row.IsDBNull(1) ? 0 : row.GetInt64(1);
                if (value > 0)
                {
                    var item = catalog.Identify(row.IsDBNull(2) ? "" : row.GetString(2),
                        row.IsDBNull(3) ? null : row.GetString(3), historical: row.IsDBNull(3));
                    int kind = resolve(item)?.Kind ?? AppCategory.Purpose(item.Category);
                    if (item == SoftwareCatalog.Unknown || kind == 2) return outside;
                    if (kind == 1) work += value;
                    ms += value;
                }
                more = row.Read();
            }
            if (ms == 0 || (work == 0 && ++gap > 2)) break;
            if (work > 0) gap = 0;
            outside += work;
            stamp += direction * 60;
        }
        return outside;
    }
}
