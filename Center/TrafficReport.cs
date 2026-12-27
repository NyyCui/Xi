using System.Runtime.InteropServices;
using Windows.ApplicationModel;
using Windows.Networking.Connectivity;
using Windows.Storage.Streams;

namespace Xi;

internal sealed record Transfer(string? Id, string? Name, ulong Down, ulong Up,
    IRandomAccessStreamReference? Thumbnail = null);

internal sealed record TrafficIdentity(string Key, string Title, string? Path = null,
    IRandomAccessStreamReference? Logo = null, int Priority = 0);

internal sealed class TrafficRow(TrafficIdentity app)
{
    public TrafficIdentity App { get; private set; } = app;
    public decimal Down { get; private set; }
    public decimal Up { get; private set; }
    public decimal Total => Down + Up;
    public void Add(TrafficIdentity identity, Transfer sample)
    {
        if (identity.Priority > App.Priority) App = identity;
        Down += sample.Down;
        Up += sample.Up;
    }
}

// A Windows attribution may identify an executable, a packaged app or a
// system bucket. Probe only on an explicit query, never in the resident process.
internal sealed class TrafficReport
{
    public IReadOnlyList<TrafficRow> Rows { get; }
    public decimal Down { get; }
    public decimal Up { get; }
    public decimal Total => Down + Up;
    public string? Notice { get; }

    public TrafficReport(string? notice, IReadOnlyList<TrafficRow>? rows = null)
    {
        Notice = notice;
        Rows = rows ?? Array.Empty<TrafficRow>();
        Down = Rows.Sum(r => r.Down);
        Up = Rows.Sum(r => r.Up);
    }

    public static async Task<TrafficReport> Read(DateTime from, DateTime until, SoftwareCatalog catalog, CancellationToken cancel)
    {
        if (until <= from) return new(Loc.T("这个时段尚未开始，请选择其他日期。"));
        try
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();
            if (profile == null) return new(Loc.T("当前没有可用的网络连接，连接后可重新查询。"));
            var result = await profile.GetAttributedNetworkUsageAsync(from, until, new NetworkUsageStates()).AsTask(cancel);
            IEnumerable<Transfer> ReadRows()
            {
                foreach (var item in result)
                {
                    cancel.ThrowIfCancellationRequested();
                    // Missing optional identity fields must never discard measured bytes.
                    yield return new(TryRead(() => item.AttributionId), TryRead(() => item.AttributionName),
                        item.BytesReceived, item.BytesSent, TryRead(() => item.AttributionThumbnail));
                }
            }
            return Group(ReadRows(), catalog, cancel);
        }
        catch (OperationCanceledException) { return new(Loc.T("查询超时，请稍后重试。")); }
        catch (Exception e) when (e is UnauthorizedAccessException || e.HResult == unchecked((int)0x80070005))
        { return new(Loc.T("Windows 未授权读取当前网络的分应用流量。")); }
        catch (Exception) { return new(Loc.T("Windows 暂时无法提供流量记录，请稍后重试。")); }
    }

    public static TrafficReport Group(IEnumerable<Transfer> samples, SoftwareCatalog catalog, CancellationToken cancel = default)
    {
        var groups = new Dictionary<string, TrafficRow>(StringComparer.OrdinalIgnoreCase);
        var drives = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in samples)
        {
            cancel.ThrowIfCancellationRequested();
            if (item.Down == 0 && item.Up == 0) continue;
            var app = Identity(item, catalog, drives);
            if (!groups.TryGetValue(app.Key, out var row)) groups.Add(app.Key, row = new TrafficRow(app));
            row.Add(app, item);
        }
        if (groups.Count == 0) return new(Loc.T("Windows 没有返回这个时段的应用流量记录。"));
        return new(null, groups.Values.OrderByDescending(x => x.Total).ThenBy(x => x.App.Title).ToArray());
    }

    static T? TryRead<T>(Func<T?> read) where T : class
    {
        try { return read(); }
        catch (Exception e) when (e is COMException or ArgumentException or InvalidOperationException
            or UnauthorizedAccessException or IOException or NotSupportedException) { return null; }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern uint QueryDosDeviceW(string name, [Out] char[] target, int length);

    static string? LocalPath(string id, Dictionary<string, string> drives)
    {
        if (id.StartsWith(@"\Device\", StringComparison.OrdinalIgnoreCase))
        {
            int cut = id.IndexOf('\\', 8);
            if (cut < 0) return null;
            if (drives.Count == 0)
            {
                var buffer = new char[1024];
                foreach (string drive in Environment.GetLogicalDrives())
                {
                    if (QueryDosDeviceW(drive[..2], buffer, buffer.Length) == 0) continue;
                    int n = Array.IndexOf(buffer, '\0');
                    if (n > 0) drives.TryAdd(new string(buffer, 0, n), drive[..2]);
                }
            }
            if (!drives.TryGetValue(id[..cut], out string? letter)) return null;
            id = letter + id[cut..];
        }
        else if (id.StartsWith(@"\??\") || id.StartsWith(@"\\?\")) id = id[4..];
        // The catalog also checks for fixed drive, matching .exe and file type.
        return id.Length > 3 && char.IsAsciiLetter(id[0]) && id[1] == ':' && id[2] == '\\'
            && id.AsSpan(3).IndexOfAny(System.IO.Path.GetInvalidPathChars()) < 0 ? id : null;
    }

    static bool Readable(string label) => label.Length is > 0 and <= 100
        && label.Any(char.IsLetterOrDigit) && !label.Any(char.IsControl)
        && !label.Any(c => c is '\uFFFD' or '\u202E' or '\\' or '/' or '{' or '}' or '!' or '@' or ':')
        && !Guid.TryParse(label, out _) && !label.StartsWith("S-1-", StringComparison.OrdinalIgnoreCase);

    static TrafficIdentity Identity(Transfer sample, SoftwareCatalog catalog, Dictionary<string, string> drives)
    {
        string id = sample.Id?.Trim().Trim('"') ?? "";
        string name = sample.Name?.Trim() ?? "";
        if (!Readable(name)) name = "";
        var logo = sample.Thumbnail;
        const StringComparison ci = StringComparison.OrdinalIgnoreCase;
        if ((sample.Id != null && id.Length == 0) || id.Equals("system", ci))
            return new("system", name.Length > 0 ? name : Loc.T("系统服务"), null, logo);

        string tail = id[(id.LastIndexOf('\\') + 1)..].Trim();
        if (tail.EndsWith(".exe", ci) && Readable(tail))
        {
            string? path = TryRead(() => LocalPath(id, drives));
            var product = catalog.Identify(tail, path, historical: path == null);
            string title = product.Title;
            if (title.Equals(tail, ci)) title = name.Length > 0 ? name : tail;
            if (tail.Equals("svchost.exe", ci)) title = name.Length > 0 ? name : Loc.T("服务主机");
            return new(product.Key, title, product.Path, logo, product.Priority);
        }
        if (id.Length <= 256 && id.Contains('!') && !id.Contains('\\') && !id.Any(char.IsControl))
        {
            var app = TryRead(() => AppInfo.GetFromAppUserModelId(id)?.DisplayInfo);
            if (app != null)
            {
                var title = TryRead(() => app.DisplayName);
                if (title != null && Readable(title)) name = title;
                logo ??= TryRead(() => app.GetLogo(new Windows.Foundation.Size(64, 64)));
            }
        }
        if (name.Length > 0) return new("appId:" + (id.Length == 0 ? name : id), name, null, logo);
        // Some system buckets have an opaque prefix and only a human-readable
        // final segment. Never show that prefix or merge unrelated IDs by tail.
        if (Readable(tail) && !tail.Contains('_'))
        {
            string exe = tail + ".exe";
            // Some Windows buckets use the image stem instead of the path.
            // Only consult a local system file for safe single-component IDs.
            string? systemPath = null;
            if (tail.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.'))
            {
                var file = System.IO.Path.Combine(Environment.SystemDirectory, exe);
                if (File.Exists(file)) systemPath = file;
            }
            var hint = catalog.Identify(exe, systemPath, historical: systemPath == null);
            if (hint.Key.StartsWith("app:", StringComparison.Ordinal))
                return new(hint.Key, hint.Title, hint.Path, logo, hint.Priority);
            if (id.Contains('\\') || hint.Path != null)
            {
                string title = tail.Equals("svchost", ci) ? Loc.T("服务主机") : hint.Path != null ? hint.Title : tail;
                return new("id:" + id, title, hint.Path, logo);
            }
        }
        return new("unresolved", Loc.T("未识别应用"));
    }
}
