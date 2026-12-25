using Microsoft.Data.Sqlite;

namespace Xi;

internal sealed record ReplayPoint(long Stamp, int SpanMs, int Reason, bool Legacy, int Alert = 0);
internal sealed record ReplayGroup(Software Product, ReplayMember[] Members, double Cpu, long Ram, bool Foreground);
internal sealed record ReplayMember(string Exe, int Pid, double Cpu, long Ram, bool Foreground);

internal static class ReplayStore
{
    static bool HasTable(SqliteConnection db, string name)
    {
        using var query = db.CreateCommand();
        query.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name=$name";
        query.Parameters.AddWithValue("$name", name);
        return query.ExecuteScalar() != null;
    }

    // Scan both time indexes backwards. Only the chosen instant needs app, path
    // and PID data. Don't group by t/60 in SQL: that would sort a year's rows.
    public static List<ReplayPoint> Points(SqliteConnection db, long from, long until, int limit = 0)
    {
        var points = new List<ReplayPoint>();
        if (until <= from) return points;
        if (HasTable(db, "replay"))
        {
            using var q = db.CreateCommand();
            q.CommandText = """
                SELECT t,max(span_ms),max(reason) FROM replay
                WHERE t >= $from AND t < $until GROUP BY t ORDER BY t DESC LIMIT $limit
                """;
            q.Parameters.AddWithValue("$from", from);
            q.Parameters.AddWithValue("$until", until);
            q.Parameters.AddWithValue("$limit", limit > 0 ? limit : -1);
            using var r = q.ExecuteReader();
            while (r.Read())
                points.Add(new(r.GetInt64(0), r.GetInt32(1), r.GetInt32(2), false));
        }
        if (HasTable(db, "snapshot"))
        {
            var covered = points.Select(p => p.Stamp / 60).ToHashSet();
            using var q = db.CreateCommand();
            // If a timed snapshot and an alert share a second, keep one
            // (prefer the alert) so their working sets cannot be counted twice.
            q.CommandText = """
                SELECT t,coalesce(max(alert),0) FROM snapshot
                WHERE t >= $from AND t < $until GROUP BY t ORDER BY t DESC
                """;
            q.Parameters.AddWithValue("$from", limit > 0 && points.Count == limit ? points[^1].Stamp : from);
            q.Parameters.AddWithValue("$until", until);
            using var r = q.ExecuteReader();
            int added = 0;
            while (r.Read())
            {
                long t = r.GetInt64(0);
                if (covered.Contains(t / 60)) continue;
                int alert = r.GetInt32(1);
                points.Add(new(t, 0, alert == 1 ? 2 : 0, true, alert));
                if (++added == limit) break;
            }
            if (added > 0)
            {
                points.Sort((a, b) => b.Stamp.CompareTo(a.Stamp));
                if (limit > 0 && points.Count > limit) points.RemoveRange(limit, points.Count - limit);
            }
        }
        return points;
    }

    // Called on a worker with its own connection. Release the SQLite cursor
    // before catalog lookups (file metadata and icon paths can involve I/O).
    public static List<ReplayGroup> Read(SqliteConnection db, ReplayPoint point, SoftwareCatalog catalog, bool memory)
    {
        var rows = new List<(ReplayMember Item, string? Path)>();
        using (var q = db.CreateCommand())
        {
            if (point.Legacy)
            {
                // Legacy cpu is cumulative CPU time, never a CPU percentage.
                bool images = SoftwareLedger.HasImages(db, "snapshot");
                string join = images ? "LEFT JOIN process_image p ON p.id=s.image_id" : "";
                string identity = images ? "p.pid,p.path" : "NULL,NULL";
                q.CommandText = $"SELECT s.app,s.ram,0,0,{identity} FROM snapshot s {join} WHERE s.t=$t AND coalesce(s.alert,0)=$alert";
                q.Parameters.AddWithValue("$alert", point.Alert);
            }
            else q.CommandText = "SELECT app,ram,cpu,fg,pid,path FROM replay WHERE t=$t";
            q.Parameters.AddWithValue("$t", point.Stamp);
            using var r = q.ExecuteReader();
            while (r.Read())
            {
                long Number(int i) => r.IsDBNull(i) ? 0 : r.GetInt64(i);
                var item = new ReplayMember(r.IsDBNull(0) ? "" : r.GetString(0), (int)Number(4),
                    Number(2) / 100d, Number(1), Number(3) != 0);
                rows.Add((item, r.IsDBNull(5) ? null : r.GetString(5)));
            }
        }
        bool byRam = point.Legacy || memory;
        // Overflow totals have no path. Reuse an unambiguous path from this
        // very sample, never a different process running at review time.
        var paths = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (item, path) in rows)
        {
            if (string.IsNullOrEmpty(path)) continue;
            if (!paths.TryAdd(item.Exe, path) && !StringComparer.OrdinalIgnoreCase.Equals(paths[item.Exe], path))
                paths[item.Exe] = null;
        }
        var groups = rows.Select(x => (x.Item, App: catalog.Identify(x.Item.Exe,
                string.IsNullOrEmpty(x.Path) ? paths.GetValueOrDefault(x.Item.Exe) : x.Path)))
            .GroupBy(x => x.App.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var app = g.MaxBy(x => x.App.Priority).App;
                var members = g.Select(x => x.Item).OrderByDescending(x => byRam ? x.Ram : x.Cpu)
                    .ThenBy(x => x.Exe, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Pid).ToArray();
                return new ReplayGroup(app, members, Math.Round(members.Sum(x => x.Cpu), 2),
                    members.Sum(x => x.Ram), members.Any(x => x.Foreground));
            });
        return groups.OrderByDescending(x => byRam ? x.Ram : x.Cpu)
            .ThenBy(x => x.Product.Key, StringComparer.OrdinalIgnoreCase).ToList();
    }

    // In-memory fixture for --feature-test. Do not read or modify the user database.
    public static void Check()
    {
        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        var catalog = new SoftwareCatalog();
        using var q = db.CreateCommand();
        q.CommandText = """
            CREATE TABLE snapshot(t,app,ram,cpu,alert);
            CREATE INDEX st ON snapshot(t);
            INSERT INTO snapshot VALUES (61,'Weixin.exe',4,200000,0),(61,'Weixin.exe',8,300000,1),
                (129,'chrome.exe',7,500000,1),(181,'chrome.exe',10,700000,0);
            """;
        q.ExecuteNonQuery();
        var old = Points(db, 60, 120).Single();
        var oldApp = Read(db, old, catalog, false).Single();
        if (!old.Legacy || old.Alert != 1 || oldApp.Cpu != 0 || oldApp.Ram != 8)
            throw new InvalidOperationException("Legacy snapshot units or overlapping alerts");
        q.CommandText = """
            CREATE TABLE replay(t,span_ms,app,pid,cpu,ram,fg,path,reason);
            CREATE INDEX replay_t ON replay(t);
            INSERT INTO replay VALUES (120,2000,'Weixin.exe',10,1000,50,0,NULL,1),
                (120,2000,'WeChatAppEx.exe',11,4501,33,1,NULL,1),
                (120,2000,'Weixin.exe',0,20,2,0,NULL,1),
                (120,2000,'chrome.exe',12,1200,200,0,NULL,1),
                (140,1000,'chrome.exe',13,0,42,0,NULL,2);
            """;
        q.ExecuteNonQuery();
        if (!Points(db, 60, 181).Select(p => p.Stamp).SequenceEqual(new long[] {140,120,61})
            || !Points(db, 60, 240, 2).Select(p => p.Stamp).SequenceEqual(new long[] {181,140}))
            throw new InvalidOperationException("Replay boundaries or legacy overlap");
        var first = Points(db, 120, 140).Single();
        var cpu = Read(db, first, catalog, false);
        var ram = Read(db, first, catalog, true);
        if (first.Legacy || first.SpanMs != 2000 || first.Reason != 1 || cpu.Count != 2
            || cpu[0].Members.Length != 3 || cpu[0].Members[0].Pid != 11 || !cpu[0].Foreground
            || cpu[0].Cpu != 55.21 || cpu[0].Ram != 85 || ram[0].Ram != 200 || ram[1].Members[0].Pid != 10)
            throw new InvalidOperationException("Replay grouping, foreground or rankings");
    }
}
