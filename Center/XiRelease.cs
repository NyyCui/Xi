using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace Xi;

// Parsed release metadata only. Links come from the known project and a numeric
// version; neither release notes nor returned asset URLs are passed to the shell.
internal sealed record XiRelease(Version Number, DateTimeOffset? Published, long Bytes, string[] Changes)
{
    public const string Repository = "https://github.com/NyyCui/Xi";
    const string Asset = "Xi-win-x64.zip";
    public string Page => $"{Repository}/releases/tag/v{Number}";
    public string Download => $"{Repository}/releases/download/v{Number}/{Asset}";

    public static readonly string Installed = typeof(App).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? typeof(App).Assembly.GetName().Version!.ToString(3);

    public bool NewerThan(string installed)
    {
        string[] parts = installed.Split('-', 2);
        if (!Version.TryParse(parts[0], out var local)) throw new InvalidDataException();
        return Number > local || Number == local && parts.Length > 1;
    }

    static class Session
    {
        internal static readonly HttpClient Client = new(new SocketsHttpHandler
        {
            AllowAutoRedirect = false, UseCookies = false, PooledConnectionIdleTimeout = TimeSpan.FromSeconds(20)
        }) { Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = 256 * 1024 };
    }

    public static async Task<XiRelease> Latest(CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/NyyCui/Xi/releases/latest");
        request.Headers.UserAgent.ParseAdd("XiMonitor");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var reply = await Session.Client.SendAsync(request, cancel).ConfigureAwait(false);
        reply.EnsureSuccessStatusCode();
        return Parse(await reply.Content.ReadAsByteArrayAsync(cancel).ConfigureAwait(false));
    }

    public static XiRelease Parse(ReadOnlyMemory<byte> bytes)
    {
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 24 });
        var root = document.RootElement;
        string tag = root.GetProperty("tag_name").GetString() ?? "";
        if (root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean() ||
            !tag.StartsWith('v') || !Version.TryParse(tag.AsSpan(1), out var version) ||
            version.Build < 0 || version.Revision != -1 || tag != $"v{version}")
            throw new InvalidDataException();

        long size = 0;
        if (root.TryGetProperty("assets", out var assets))
            foreach (var item in assets.EnumerateArray())
                if (item.GetProperty("name").GetString() == Asset && item.GetProperty("state").GetString() == "uploaded")
                    size = item.GetProperty("size").GetInt64();

        DateTimeOffset? date = root.TryGetProperty("published_at", out var time) && time.ValueKind == JsonValueKind.String &&
            time.TryGetDateTimeOffset(out var value) ? value : null;
        var changes = root.TryGetProperty("body", out var body) && body.GetString() is string notes
            ? Notes(notes, Loc.English) : [];
        return new(version, date, Math.Max(0, size), changes);
    }

    internal static string[] Notes(string notes, bool english)
    {
        // Older releases have one unmarked list. A bilingual release can put
        // the two sections in either order, with up to five highlights each.
        List<string> generic = new(), zh = new(), en = new();
        var current = generic;
        using var reader = new StringReader(notes);
        while (reader.ReadLine() is { } line)
        {
            line = line.Trim();
            if (line == "### English") { current = en; continue; }
            if (line == "### 简体中文") { current = zh; continue; }
            if (line.StartsWith('#')) { current = generic; continue; }
            if (current.Count >= 5 || !(line.StartsWith("- ") || line.StartsWith("* "))) continue;
            string text = line[2..].Replace("**","").Replace("`","").Trim();
            if (text.Length == 0) continue;
            if (text.Length > 170) text = text[..(char.IsHighSurrogate(text[169]) ? 169 : 170)] + "…";
            current.Add(text);
        }
        var selected = english ? en : zh;
        if (selected.Count == 0) selected = generic.Count != 0 ? generic : (english ? zh : en);
        return selected.ToArray();
    }

    public static string Error(Exception error) => error switch
    {
        OperationCanceledException => Loc.T("连接超时，请稍后重试。"),
        HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests }
            => Loc.T("GitHub 暂时限制了请求，请稍后重试。"),
        HttpRequestException { StatusCode: HttpStatusCode.NotFound } => Loc.T("暂时没有可用的正式版。"),
        HttpRequestException => Loc.T("暂时无法连接 GitHub，请检查网络或稍后重试。"),
        _ => Loc.T("未能读取正式版信息，可以前往发布页查看。")
    };
}
