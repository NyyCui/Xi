using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Path = System.IO.Path;

namespace Xi;

internal sealed record Software(string Key, string OriginalTitle, string Category, string? Path, int Priority)
{
    // Translate built-in aliases only. Titles read from other programs are data.
    public string Title => Loc.English && (Key == "unknown" || Key.StartsWith("app:", StringComparison.Ordinal))
        ? Loc.T(OriginalTitle) : OriginalTitle;
}

// Used only by background work in the statistics center. No registry enumeration,
// network lookup, recursive disk scanning or loading of application code.
internal sealed class SoftwareCatalog
{
    static readonly StringComparer CI = StringComparer.OrdinalIgnoreCase;
    sealed record Alias(string Main, string Title, string Category);
    static readonly Dictionary<string, Alias> Aliases = MakeAliases();
    static Dictionary<string, Alias> MakeAliases()
    {
        var result = new Dictionary<string, Alias>(CI);
        void Add(string label, string category, string main, params string[] helpers)
        {
            var alias = new Alias(main, label, category);
            result.Add(main, alias);
            foreach (var helper in helpers) result.Add(helper, alias);
        }
        Add("微信", "沟通", "Weixin.exe", "WeChat.exe", "WeChatAppEx.exe", "WeChatAppHost.exe",
            "WeChatPlayer.exe", "WeixinAppEx.exe", "WeixinAppHost.exe", "WeChatOCR.exe", "WeChatUtility.exe");
        Add("企业微信", "沟通", "WXWork.exe", "WXWorkWeb.exe", "WXWorkExternal.exe");
        Add("QQ", "沟通", "QQ.exe", "QQApp.exe");
        Add("钉钉", "沟通", "DingTalk.exe", "DingTalkApp.exe");
        Add("飞书", "沟通", "Feishu.exe", "FeishuHelper.exe");
        Add("腾讯会议", "沟通", "wemeetapp.exe", "wemeetlauncher.exe");
        Add("Microsoft Teams", "沟通", "ms-teams.exe", "Teams.exe");
        Add("Visual Studio Code", "开发", "Code.exe", "Code Helper.exe", "CodeHelper.exe");
        Add("Visual Studio", "开发", "devenv.exe");
        Add("Android Studio", "开发", "studio64.exe", "studio.exe");
        Add("IntelliJ IDEA", "开发", "idea64.exe", "idea.exe");
        Add("Windows 终端", "开发", "WindowsTerminal.exe");
        Add("Codex", "开发", "Codex.exe", "codex-windows-sandbox-setup.exe", "codex-command-runner.exe");
        Add("ChatGPT", "其他", "ChatGPT.exe");
        Add("Google Chrome", "浏览", "chrome.exe", "chrome_proxy.exe");
        Add("Microsoft Edge", "浏览", "msedge.exe", "msedge_proxy.exe");
        Add("Firefox", "浏览", "firefox.exe");
        Add("Brave", "浏览", "brave.exe");
        Add("Adobe Photoshop", "设计", "Photoshop.exe");
        Add("Adobe Illustrator", "设计", "Illustrator.exe");
        Add("Figma", "设计", "Figma.exe", "figma_agent.exe");
        Add("VLC", "娱乐", "vlc.exe");
        Add("mpv", "娱乐", "mpv.exe");
        Add("PotPlayer", "娱乐", "PotPlayerMini64.exe", "PotPlayerMini.exe");
        Add("Steam", "娱乐", "steam.exe", "steamwebhelper.exe");
        Add("网易云音乐", "娱乐", "cloudmusic.exe", "cloudmusic_reporter.exe");
        Add("文件资源管理器", "系统", "explorer.exe");
        Add("任务管理器", "系统", "Taskmgr.exe");
        Add("Windows 设置", "系统", "SystemSettings.exe");
        Add("记事本", "系统", "notepad.exe");
        Add("计算器", "系统", "CalculatorApp.exe", "calc.exe");
        Add("Microsoft Word", "办公", "WINWORD.EXE");
        Add("Microsoft Excel", "办公", "EXCEL.EXE");
        Add("Microsoft PowerPoint", "办公", "POWERPNT.EXE");
        Add("WPS Office", "办公", "wps.exe", "wpp.exe", "et.exe", "wpscloudsvr.exe", "wpspdf.exe");
        Add("汐", "其他", "Xi.exe", "XiCenter.exe");
        return result;
    }

    // Shared hosts are never assigned to an arbitrary client of the host.
    static readonly HashSet<string> Hosts = new(CI)
    {
        "msedgewebview2.exe","ApplicationFrameHost.exe","dllhost.exe","svchost.exe","rundll32.exe",
        "RuntimeBroker.exe","conhost.exe","taskhostw.exe","WebViewHost.exe","electron.exe","node.exe",
        "python.exe","pythonw.exe","java.exe","javaw.exe","dotnet.exe","update.exe","helper.exe",
        "crashpad_handler.exe","setup.exe","powershell.exe","pwsh.exe","cmd.exe","wscript.exe"
    };
    readonly Dictionary<string, Software> cache = new(CI);
    readonly Dictionary<string, string?> legacy = new(CI);
    Dictionary<string, string?>? running;
    readonly object sync = new();
    public static readonly Software Unknown = new("unknown", "未分类", "其他", null, 0);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool QueryFullProcessImageNameW(nint process, uint flags, [Out] char[] path, ref int length);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern nint OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(nint handle);
    public static string? ImagePath(int pid)
    {
        nint handle = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
        if (handle == 0) return null;
        char[]? path = null;
        try
        {
            path = System.Buffers.ArrayPool<char>.Shared.Rent(1024);
            int n = path.Length;
            return QueryFullProcessImageNameW(handle, 0, path, ref n) ? new string(path, 0, n) : null;
        }
        finally
        {
            CloseHandle(handle);
            if (path != null) System.Buffers.ArrayPool<char>.Shared.Return(path, clearArray: true);
        }
    }
    static bool LocalExe(string? path) => path is {Length: >= 7 and < 32768}
        && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\'
        && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
        && !path.AsSpan(2).ContainsAny(':', '\0') && !path.Contains(@"\..\", StringComparison.Ordinal)
        && GetDriveTypeW(path[..3]) == 3;
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern uint GetDriveTypeW(string root);

    // Old rows only contain the executable name. Look up unambiguous local paths
    // on demand, once per center lifetime. Never invent a PID for those rows.
    static Dictionary<string, string?> RunningImages()
    {
        var paths = new Dictionary<string, string?>(CI);
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                var path = ImagePath(p.Id);
                if (!LocalExe(path)) continue;
                string name = Path.GetFileName(path!);
                if (!paths.TryAdd(name, path) && !CI.Equals(paths[name], path)) paths[name] = null;
            }
        }
        return paths;
    }
    string? LegacyPath(string exe)
    {
        if (legacy.TryGetValue(exe, out var cached)) return cached;
        if (legacy.Count >= 384 || exe.Length > 250 || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            || exe.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        string? found = null;
        try
        {
            running ??= RunningImages();
            if (running.TryGetValue(exe, out var live)) return legacy[exe] = live;
            string key = @"\Software\Microsoft\Windows\CurrentVersion\App Paths\" + exe;
            foreach (var hive in new[] { "HKEY_CURRENT_USER", "HKEY_LOCAL_MACHINE" })
            {
                var file = (Registry.GetValue(hive + key, "", null) as string)?.Trim('"');
                if (LocalExe(file) && CI.Equals(Path.GetFileName(file), exe) && File.Exists(file)) { found = file; break; }
            }
            if (found == null && CI.Equals(exe, "explorer.exe")) found = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), exe);
            if (found == null && CI.Equals(exe, "Xi.exe")) found = Path.Combine(App.InstallDir, exe);
            if (found == null && CI.Equals(exe, "XiCenter.exe")) found = Path.Combine(AppContext.BaseDirectory, exe);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        return legacy[exe] = found;
    }
    public Software Identify(string exe, string? path, bool historical = false)
    {
        if (string.IsNullOrWhiteSpace(exe)) return Unknown;
        lock (sync)
        {
            if (historical && string.IsNullOrEmpty(path)) path = LegacyPath(exe);
            string lookup = string.IsNullOrEmpty(path) ? "exe:" + exe : exe + "|" + path;
            if (cache.TryGetValue(lookup, out var item)) return item;
            if (!LocalExe(path) || !CI.Equals(Path.GetFileName(path), exe)) path = null;
            if (cache.Count >= 512) cache.Clear();
            return cache[lookup] = Describe(exe, path);
        }
    }
    public static IEnumerable<string> LimitImages(SoftwareUse app)
    {
        // Known aliases remain grouped when another helper is first seen tomorrow.
        // Unrelated executables with the same file name keep their separate paths.
        bool known = app.Product.Key.StartsWith("app:", StringComparison.OrdinalIgnoreCase);
        if (known)
            foreach (var pair in Aliases)
                if (CI.Equals("app:" + pair.Value.Main, app.Product.Key)) yield return pair.Key;
        foreach (var member in app.Members)
        {
            var image = member.Image;
            if (image.Exe.Length == 0) continue;
            yield return known || image.Pid == 0 ? image.Exe : image.Software.Path ?? image.Exe;
        }
    }

    static string Clean(string? value)
    {
        var text = (value ?? "").Trim().Replace('\n',' ').Replace('\r',' ');
        return text.Length > 90 ? "" : text;
    }
    // Match a vendor as well as the exact product name before joining an
    // unfamiliar helper to a known product. Generic hosts bypass this entirely.
    static Alias? ProductAlias(string product, string vendor)
    {
        bool By(string company) => vendor.Contains(company, StringComparison.OrdinalIgnoreCase);
        var main = product.ToLowerInvariant() switch
        {
            "微信" or "wechat" or "weixin" when By("Tencent") || By("腾讯") => "Weixin.exe",
            "企业微信" or "wecom" when By("Tencent") || By("腾讯") => "WXWork.exe",
            "qq" or "腾讯qq" when By("Tencent") || By("腾讯") => "QQ.exe",
            "google chrome" when By("Google") => "chrome.exe",
            "firefox" when By("Mozilla") => "firefox.exe",
            "microsoft edge" when By("Microsoft") => "msedge.exe",
            "microsoft teams" when By("Microsoft") => "ms-teams.exe",
            "visual studio code" when By("Microsoft") => "Code.exe",
            "wps office" when By("Kingsoft") || By("金山") => "wps.exe",
            "steam" when By("Valve") => "steam.exe",
            _ => null
        };
        return main == null ? null : Aliases[main];
    }

    static Software Describe(string exe, string? path)
    {
        if (Aliases.TryGetValue(exe, out var a))
            return new("app:" + a.Main, a.Title, a.Category, path, (path != null ? 2 : 0) + (CI.Equals(a.Main, exe) ? 1 : 0));
        string rawKey = "exe:" + (path ?? exe);
        if (path == null || Hosts.Contains(exe)) return new(rawKey, exe, "其他", path, 0);
        try
        {
            if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0)
                return new(rawKey, exe, "其他", path, 0);
            var info = FileVersionInfo.GetVersionInfo(path);
            string product = Clean(info.ProductName), vendor = Clean(info.CompanyName), description = Clean(info.FileDescription);
            if (ProductAlias(product, vendor) is { } alias)
                return new("app:" + alias.Main, alias.Title, alias.Category, path, 2);
            bool system = product.Contains("Windows", StringComparison.OrdinalIgnoreCase) &&
                (vendor.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) || product.Contains("操作系统"));
            if (system) return new(rawKey, description.Length > 0 ? description : exe, "系统", path, 1);
            if (product.Length > 1 && vendor.Length > 1 && !product.Equals(vendor, StringComparison.OrdinalIgnoreCase)
                && !new[] { "Electron", "Chromium", "Microsoft Office", "Java", "Python", ".NET", "Microsoft 365" }.Contains(product, CI))
            {
                int rank = CI.Equals(Path.GetFileNameWithoutExtension(exe), product) ? 3 : 1;
                return new("product:" + vendor + "|" + product, product, "其他", path, rank);
            }
            if (description.Length > 0) return new(rawKey, description, "其他", path, 1);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.ComponentModel.Win32Exception or System.Security.SecurityException) { }
        return new(rawKey, exe, "其他", path, 0);
    }
}
