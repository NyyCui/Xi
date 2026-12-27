using System.Diagnostics.Eventing.Reader;
using Microsoft.Data.Sqlite;

namespace Xi;

internal enum HealthKind
{
    Crash, Hang, Restart, BugCheck, Cpu, Ram, SystemError, Boot, Stop, ShutdownRequest, Sleep, Resume, Update, UpdateFailed
}

internal sealed record HealthItem(long Time, HealthKind Kind, string Source, int Id = 0,
    string Detail = "", Software? Product = null, string Evidence = "")
{
    public bool Failure => Kind is HealthKind.Restart or HealthKind.BugCheck;
    public bool Load => Kind is HealthKind.Cpu or HealthKind.Ram;
    public bool Alert => Failure || Load || Product != null || Kind is HealthKind.SystemError or HealthKind.UpdateFailed;
    public string Label => Kind switch
    {
        HealthKind.Crash => Loc.English ? "App crash" : "应用崩溃",
        HealthKind.Hang => Loc.English ? "App hang" : "应用无响应",
        HealthKind.Restart => Loc.T("异常关机后重启"), HealthKind.BugCheck => Loc.T("系统错误检查"),
        HealthKind.Boot => Loc.T("系统启动"), HealthKind.Stop => Loc.T("系统关闭"),
        HealthKind.ShutdownRequest => Loc.T("关机或重启请求"),
        HealthKind.Sleep => Loc.T("进入睡眠"), HealthKind.Resume => Loc.T("唤醒"),
        HealthKind.Update => Loc.T("更新已安装"), HealthKind.UpdateFailed => Loc.T("更新安装失败"),
        HealthKind.Cpu => Loc.T("CPU 持续高负载"), HealthKind.Ram => Loc.T("内存占用提醒"),
        _ => Loc.T("系统错误")
    };
    public string Origin => Id == 0 ? Source : $"{Source} · {Id}";
}

internal sealed record HealthIncident(HealthItem Main, List<HealthItem> Reports);
internal sealed record HealthRank(Software Product, int Crashes, int Hangs, long Last)
{
    public int Total => Crashes + Hangs;
}

// One bounded scan on opening the page or changing the time range. Event payloads and
// machine/user names are never exported, persisted or passed to the application catalog.
internal sealed class HealthLog
{
    const int Limit = 4096;
    public List<string> Warnings { get; } = [];
    public List<HealthItem> Items { get; } = [];
    public int SystemRead, AppsRead;
    readonly SoftwareCatalog catalog = new();
    static string ImageName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        string file = Path.GetFileName(value.Trim().Trim('"'));
        return file.Length <= 255 && file.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
               !file.Any(char.IsControl) ? file : "";
    }

    internal HealthItem? Decode(long time, string source, int id, string? name = null)
    {
        if ((source == "Application Error" && id == 1000) || (source == "Application Hang" && id == 1002))
        {
            var file = ImageName(name);
            return new(time, id == 1000 ? HealthKind.Crash : HealthKind.Hang, source, id, file,
                file == "" ? SoftwareCatalog.Unknown : catalog.Identify(file, null));
        }
        HealthKind? kind = (source, id) switch
        {
            ("Microsoft-Windows-Kernel-Power", 41) or ("EventLog", 6008) => HealthKind.Restart,
            ("Microsoft-Windows-WER-SystemErrorReporting", 1001) or ("BugCheck", 1001) => HealthKind.BugCheck,
            ("Microsoft-Windows-Kernel-General", 12) => HealthKind.Boot,
            ("Microsoft-Windows-Kernel-General", 13) => HealthKind.Stop,
            ("User32" or "USER32", 1074) => HealthKind.ShutdownRequest,
            ("Microsoft-Windows-Kernel-Power", 42) => HealthKind.Sleep,
            ("Microsoft-Windows-Kernel-Power", 107) or ("Microsoft-Windows-Power-Troubleshooter", 1) => HealthKind.Resume,
            ("Microsoft-Windows-WindowsUpdateClient", 19) => HealthKind.Update,
            ("Microsoft-Windows-WindowsUpdateClient", 20) => HealthKind.UpdateFailed,
            _ => null
        };
        return kind is { } k ? new(time,k,source,id) : null;
    }

    // Use named event properties, never offsets in a localized message. Copy only
    // the module basename, an exact 32-bit error code or a KB number into the UI.
    internal static string Evidence(HealthKind kind, string? module, string? exceptionCode, string? updateTitle)
    {
        if (kind == HealthKind.Crash)
        {
            string fault = Path.GetFileName(module ?? "");
            bool valid = fault.Length is > 4 and <= 255 && fault.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
                (fault.EndsWith(".dll",StringComparison.OrdinalIgnoreCase) || fault.EndsWith(".exe",StringComparison.OrdinalIgnoreCase));
            string text = valid ? Loc.T("故障模块 ") + fault : "";
            string code = exceptionCode ?? "";
            if (code.StartsWith("0x",StringComparison.OrdinalIgnoreCase)) code = code[2..];
            if (code.Length == 8 && code.All(char.IsAsciiHexDigit))
                text += (valid ? "   ·   " : "") + Loc.T("异常代码 0x") + code.ToUpperInvariant();
            return text;
        }
        if (kind is HealthKind.Update or HealthKind.UpdateFailed && updateTitle is { Length: <= 1024 })
            return System.Text.RegularExpressions.Regex.Match(updateTitle, @"\bKB[0-9]{6,8}\b").Value;
        return "";
    }

    public void Windows(long from, long until, CancellationToken token)
    {
        string range = $"TimeCreated[@SystemTime>='{DateTimeOffset.FromUnixTimeSeconds(from).UtcDateTime:O}' and @SystemTime<'{DateTimeOffset.FromUnixTimeSeconds(until).UtcDateTime:O}']";
        Scan("Application", Loc.T("应用日志"), "(EventID=1000 and Provider[@Name='Application Error']) or (EventID=1002 and Provider[@Name='Application Hang'])");
        // Keep noisy service errors from crowding out power, boot and update events.
        Scan("System", Loc.T("系统活动"), "EventID=41 or EventID=6008 or EventID=1001 or EventID=12 or EventID=13 or EventID=1074 or EventID=42 or EventID=107 or (EventID=1 and Provider[@Name='Microsoft-Windows-Power-Troubleshooter']) or EventID=19 or EventID=20");
        Scan("System", Loc.T("系统错误"), "Level=1 or Level=2", true);

        void Scan(string channel, string group, string filter, bool other = false)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                using var fields = other ? null : new EventLogPropertySelector(new string[] {
                    "Event/EventData/Data[@Name='ModuleName']",
                    "Event/EventData/Data[@Name='ExceptionCode']",
                    "Event/EventData/Data[@Name='updateTitle']" });
                using var reader = new EventLogReader(new EventLogQuery(channel, PathType.LogName,
                    $"*[System[({filter}) and {range}]]") { ReverseDirection = true }) { BatchSize = 64 };
                for (int i = 0; ; i++)
                {
                    token.ThrowIfCancellationRequested();
                    using var item = reader.ReadEvent();
                    if (item == null) break;
                    if (i == Limit)
                    {
                        Warnings.Add((Loc.English ? $"{group} limited to the latest {Limit:N0} matches" : $"{group}仅读取最近 {Limit:N0} 条匹配日志"));
                        break;
                    }
                    if (item.TimeCreated is not { } local) continue;
                    long time = new DateTimeOffset(local).ToUnixTimeSeconds();
                    var provider = item.ProviderName ?? channel;
                    string? name = null;
                    if (channel == "Application")
                    {
                        ++AppsRead;
                        if (provider is "Application Error" or "Application Hang")
                        {
                            try { name = item.Properties.FirstOrDefault()?.Value as string; }
                            catch (EventLogException) { /* still count the event under 未分类 */ }
                        }
                    }
                    else ++SystemRead;
                    var decoded = Decode(time, provider, item.Id, name);
                    if (other)
                    {
                        if (decoded == null) Items.Add(new(time, HealthKind.SystemError, provider, item.Id));
                    }
                    else if (decoded != null)
                    {
                        if (fields != null && item is EventLogRecord record &&
                            decoded.Kind is HealthKind.Crash or HealthKind.Update or HealthKind.UpdateFailed)
                        {
                            try
                            {
                                var values = record.GetPropertyValues(fields);
                                if (values.Count == 3)
                                    decoded = decoded with { Evidence = Evidence(decoded.Kind,values[0] as string,
                                        values[1] as string,values[2] as string) };
                            }
                            catch (EventLogException) { /* Named fields are optional on older event templates. */ }
                        }
                        Items.Add(decoded);
                    }
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                Warnings.Add(group + (e is UnauthorizedAccessException ? Loc.T("无读取权限") : Loc.T("未能完整读取")));
            }
        }
    }

    public void LocalEvents(SqliteConnection db, long from, long until, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT t,kind FROM events WHERE t >= $from AND t < $until
            AND (kind LIKE '持续高负载%' OR kind = '内存达到提醒阈值') ORDER BY t DESC LIMIT $take
            """;
        command.Parameters.AddWithValue("$from",from);
        command.Parameters.AddWithValue("$until",until);
        command.Parameters.AddWithValue("$take",Limit + 1);
        using var reader = command.ExecuteReader();
        for (int i = 0; reader.Read(); i++)
        {
            token.ThrowIfCancellationRequested();
            if (i == Limit)
            {
                Warnings.Add((Loc.English ? $"Showing the latest {Limit:N0} load alerts" : $"负载仅读取最近 {Limit:N0} 条记录"));
                break;
            }
            string label = reader.GetString(1);
            Items.Add(new(reader.GetInt64(0), label.StartsWith("持续高负载") ? HealthKind.Cpu : HealthKind.Ram, Loc.T("汐"), 0, label));
        }
    }

    public HealthIncident[] Timeline()
    {
        var timeline = new List<HealthIncident>();
        HealthIncident? reboot = null, resume = null;
        foreach (var item in Items.OrderBy(i => i.Time))
        {
            var previous = item.Failure ? reboot : item.Kind == HealthKind.Resume ? resume : null;
            // Only combine distinct corroborating records. Repeated IDs, a new
            // boot or another sleep start a fresh cluster even in the same minute.
            if (previous != null && item.Time - previous.Main.Time <= (item.Failure ? 180 : 60) &&
                previous.Reports.All(r => r.Id != item.Id))
            {
                previous.Reports.Add(item);
                continue;
            }
            var row = new HealthIncident(item, [item]);
            if (item.Failure) reboot = row;
            if (item.Kind == HealthKind.Boot) reboot = null;
            if (item.Kind == HealthKind.Resume) resume = row;
            if (item.Kind is HealthKind.Sleep or HealthKind.Boot) resume = null;
            timeline.Add(row);
        }
        return timeline.Select(row => row.Reports.Find(x => x.Kind == HealthKind.BugCheck) is { } crash
            ? row with { Main = crash } : row).OrderByDescending(row => row.Main.Time).ToArray();
    }

    public HealthRank[] Ranking() => Items.Where(x => x.Product != null)
        .GroupBy(x => x.Product!.Key, StringComparer.OrdinalIgnoreCase)
        .Select(g => new HealthRank(g.First().Product!, g.Count(i => i.Kind == HealthKind.Crash),
            g.Count(i => i.Kind == HealthKind.Hang), g.Max(i => i.Time)))
        .OrderByDescending(g => g.Total).ThenByDescending(g => g.Last).ToArray();
}
