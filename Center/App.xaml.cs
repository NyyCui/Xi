using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Data.Sqlite;
using System.Diagnostics;
using Windows.UI;
using Windows.Foundation;
using NavigationView = Microsoft.UI.Xaml.Controls.NavigationView;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.Win32;
using System.Text;

namespace Xi;

public partial class App : Application
{
#if XI_PORTABLE
    internal static readonly string InstallDir = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory, ".."));
#else
    internal static readonly string InstallDir = AppContext.BaseDirectory;
#endif
    public App() { InitializeComponent(); }
    Window win = null!;
    Grid root = null!;
    StackPanel content = null!;
    ScrollViewer scroll = null!;
    SqliteConnection db = null!;
    string dir = "", ini = "";
    bool test, closed;
    int page, period, metric, version;
    DateTime day = DateTime.Today, start, end;
    long From => HistoryIndex.Boundary(start);
    long To => HistoryIndex.Boundary(end);
    string filter => $" t>={From} AND t<{To} ";
    static readonly string[] PageNames = { "总览", "资源监控", "键鼠统计", "应用使用", "时间分析", "网络流量", "磁盘空间", "电池与电源", "系统诊断", "数据回顾", "我的纪录", "设置" };
    string[] pages = PageNames;
    string[] icons = { "\uE80F", "\uE9D9", "\uE765", "\uE8A9", "\uE823", "\uE839", "\uEDA2", "\uE83F", "\uEB51", "\uE81C", "\uE735", "\uE713" };
    static readonly string[] colors = { "4186FA", "976FEF", "1CBDAE", "FAAA61", "EB78A7", "638DAE" };
    bool Dark => root.ActualTheme == ElementTheme.Dark;
    string Sub => Dark ? "BDCAE1" : "50607B";
    bool dense;
    string systemAccent = "";
    string Accent => systemAccent.Length == 6 ? systemAccent : Dark ? "83C8FF" : "075DCC";
    void ReadAppearance()
    {
        dense = Opt("Density") != 0;
        content.Spacing = dense ? 9 : shortWindow ? 12 : 17;
        systemAccent = "";
        if (Opt("SystemAccent",1) == 0) return;
        try
        {
            var tone = systemUi.GetColorValue(Dark ? Windows.UI.ViewManagement.UIColorType.AccentLight2 :
                Windows.UI.ViewManagement.UIColorType.AccentDark1);
            systemAccent = $"{tone.R:X2}{tone.G:X2}{tone.B:X2}";
        }
        catch (COMException) { }
    }
    string Card => Dark ? "262F40" : "FFFFFF";
    static SolidColorBrush Brush(string s) { uint v = Convert.ToUInt32(s, 16); return new(Color.FromArgb(255, (byte)(v >> 16), (byte)(v >> 8), (byte)v)); }
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern int GetPrivateProfileInt(string section, string key, int fallback, string file);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool WritePrivateProfileString(string section, string key, string? value, string file);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern nint FindWindow(string name, string? title);
    [DllImport("user32")] static extern bool PostMessage(nint h, int msg, nint w, nint l);
    [DllImport("user32")] static extern nint SendMessageTimeout(nint h, int m, nint w, nint l, uint flags, uint timeout, out nint result);
    delegate nint Proc(nint h, uint m, nint w, nint l, nuint id, nuint data);
    [DllImport("comctl32")] static extern bool SetWindowSubclass(nint h, Proc p, nuint id, nuint data);
    [DllImport("comctl32")] static extern nint DefSubclassProc(nint h, uint m, nint w, nint l);
    Proc? handler;
    nint core => test && !lifetimeTest ? 0 : MonitorWindow();
    int Opt(string key, int d = 0) => GetPrivateProfileInt("Xi", key, d, ini);
    void Save(string key, int value)
    {
        if (moving) return;
        if (!WritePrivateProfileString("Xi", key, value.ToString(), ini))
        {
            if (!closed) Info(Loc.T("无法保存设置"), Text(Loc.T("请检查统计目录的写入权限。")));
            return;
        }
        if (key == "SidebarCollapsed") return;
        if (key == "FocusMinutes")
        {
            ResetLedger();
            renewing = true;
            Draw();
            return;
        }
        var monitor = core;
        if (monitor != 0) PostMessage(monitor, 0x8003, key == "Language" ? 1 : 0, 0);
        if (key == "Language")
        {
            ApplyLanguage();
            return;
        }
        if (key == "Low") reducedMotion = value > 0;
        ClearViews();
        if (key is "Theme" or "Glass") Theme();
        if (key is "Density" or "SystemAccent") Draw();
    }
    void Theme()
    {
        if (closed) return;
        bool glass = Opt("Glass", 1) > 0;
        if (glass != (win.SystemBackdrop != null))
            win.SystemBackdrop = glass ? new MicaBackdrop() : null;
        var requested = (ElementTheme)Math.Clamp(Opt("Theme"), 0, 2);
        if (root.RequestedTheme != requested) root.RequestedTheme = requested;
        PaintChrome();
    }
    void PaintChrome()
    {
        ApplyChrome();
        root.Background = !test && win.SystemBackdrop != null ? null : Brush(Dark ? "1B2536" : "E9F0FD");
    }
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var a = Environment.GetCommandLineArgs(); test = a.Contains("--test");
        dir = test ? System.IO.Path.Combine(InstallDir, "testdata") : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XiMonitor");
        InitStorage();
        LoadLanguage();
        UnhandledException += (_, e) => File.WriteAllText(System.IO.Path.Combine(locatorDir, "error.txt"), e.Exception.ToString());
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
        if (test && a.Contains("--year-test")) { YearCheck(); return; }
        if (test && a.Contains("--storage-test")) { StorageTest(); return; }
        int.TryParse(a.ElementAtOrDefault(1), out page);
        try { if (!PrepareMonitor(a)) { Exit(); return; } }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            File.WriteAllText(System.IO.Path.Combine(locatorDir, "error.txt"), ex.ToString());
            Exit();
            return;
        }
        win = new Window { Title = test ? "汐 · 原生界面测试" : Loc.T("汐 · 统计中心") };
        BuildShell();
        root.Language = Loc.Culture.Name;
        handler = (h, m, w, l, id, data) =>
        {
            if (m == 0x8005)
            {
                root.DispatcherQueue.TryEnqueue(() =>
                {
                    if (closed || moving || exitPending) return;
                    DismissDialogThen(() => { ResetLedger(); Go((int)w); });
                });
                return 0;
            }
            if (m == 0x02E0 && !closed) // WM_DPICHANGED
                root.DispatcherQueue.TryEnqueue(() => { if (!closed) { UpdateInsets(); UpdateWindowIcons(); } });
            return DefSubclassProc(h, m, w, l);
        };
        SetWindowSubclass(WinRT.Interop.WindowNative.GetWindowHandle(win), handler, 1, 0);
        win.Activated += (_, e) =>
        {
            if (!closed && page == 11 && !moving && e.WindowActivationState != WindowActivationState.Deactivated)
            {
                updateDisplayModes?.Invoke();
                syncTask?.Invoke();
            }
        };
        win.AppWindow.Closing += (_, e) => { if (moving) e.Cancel = true; };
        win.Closed += (_, _) => ReleaseCenter();
        Theme();
        root.ActualThemeChanged += (_, _) =>
        {
            if (!closed) root.DispatcherQueue.TryEnqueue(() =>
            {
                if (!closed && root.IsLoaded) { PaintChrome(); Draw(); }
            });
        };
        root.Loaded += WhenReady;
        if (test)
        {
            // Exercise the real window and compositor without taking keyboard focus.
            int area = GetSystemMetrics(76) + GetSystemMetrics(78); // Virtual desktop right edge.
            win.AppWindow.Move(new Windows.Graphics.PointInt32(area + 32, win.AppWindow.Position.Y));
            win.AppWindow.Show(false);
        }
        else win.Activate();
        if (root.IsLoaded && !started) WhenReady(root, null);
    }
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    bool started;
    void WhenReady(object sender, RoutedEventArgs? e)
    {
        if (closed || started) return;
        started = true;
        UpdateWindowIcons();
        root.Loaded -= WhenReady;
        PaintChrome();
        root.DispatcherQueue.TryEnqueue(Start);
    }
    async void Start()
    {
        if (closed) return;
        if (!await ConnectMonitor()) { if (!closed) win.Close(); return; }
        if (closed) return;
        if (core != 0) SendMessageTimeout(core, 0x8004, 0, 0, 2, 1200, out _);
        db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = System.IO.Path.Combine(dir, "activity.db"), Mode = SqliteOpenMode.ReadOnly, Pooling = false, DefaultTimeout = 2 }.ToString());
        try
        {
            db.Open();
            Go(page);
            if(!test) await Welcome();
            if (lifetimeTest) await LifetimeScenario();
            else if (test && Environment.GetCommandLineArgs().Contains("--soak-test")) await CheckNavigationCycles();
            else if (test && Environment.GetCommandLineArgs().Contains("--language-test")) await CheckLanguages();
            else if (test && Environment.GetCommandLineArgs().Contains("--feature-test")) await CheckFeatures();
            else if (test && Environment.GetCommandLineArgs().Contains("--traffic-test")) await CheckTraffic();
            else if (test) await Smoke();
        }
        catch (Exception e) { File.WriteAllText(System.IO.Path.Combine(locatorDir, "error.txt"), e.ToString()); if (closed) return; if (test) { win.Close(); return; } content.Children.Add(Text(Loc.T("无法打开本地统计库，请从 Xi.exe 启动。"))); }
    }
    async Task AwaitPage()
    {
        // A theme or size notification can replace the visual tree after a
        // query finishes. Validate the attached page after two stable frames.
        int stable = -1;
        for (int attempt=0; attempt<60; attempt++)
        {
            if (reading is { } pending) await pending;
            if (page == 1 && liveSample is { } live) await live;
            await Task.Delay(45);
            root.UpdateLayout();
            if (reading==null && !waiting && shown==page && content.IsLoaded &&
                content.ActualWidth>0 && content.ActualHeight>0 && (!NeedSoftware || lastPeriod==(From,To,dir)))
            {
                if (stable==version) return;
                stable=version;
            }
            else stable=-1;
        }
        throw new Exception($"Page {page} not ready, shown={shown}, waiting={waiting}, size={content.ActualWidth}x{content.ActualHeight}");
    }
    async Task Smoke()
    {
        if (!root.IsLoaded || root.XamlRoot == null) throw new InvalidOperationException("Window not ready");
        var log = new List<string>();
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(win);
        log.Add($"DPI {GetDpiForWindow(hwnd)} scale {root.XamlRoot.RasterizationScale} DIPs {root.ActualWidth}x{root.ActualHeight}");
        if (!AreDpiAwarenessContextsEqual(GetWindowDpiAwarenessContext(hwnd), -4) || Math.Abs(Scale - root.XamlRoot.RasterizationScale) > .02) throw new Exception("DPI mismatch");
        CheckWindowIcons(hwnd);
        log.Add("WM_GETICON small + large OK");
        var gpu = await Task.Run(PerfSample); log.Add("GPU / CPU probes " + gpu.Length);
        var path = System.IO.Path.Combine(dir, "smoke.txt");
        foreach (int mode in new[] { 1, 2 })
        {
            Save("Theme", mode);
            for (int i = 0; i < 60; i++)
            {
                await Task.Delay(35);
                if (closed) throw new InvalidOperationException("Test window closed");
                if (root.IsLoaded && root.ActualTheme == (ElementTheme)mode) break;
            }
            if (Opt("Theme") != mode || root.ActualTheme != (ElementTheme)mode) throw new Exception("Theme failed");
            for (int i = 0; i < pages.Length; i++)
            {
                Go(i); await AwaitPage();
                if (content.ActualHeight <= 0 || content.Children.Count < 2) throw new Exception("Empty page " + i);
                if (heading.Text != pages[i] || heading.ActualWidth <= 0 || workspace.TransformToVisual(root).TransformPoint(new Point()).Y > 1)
                    throw new Exception("Page title layout failed " + i);
                log.Add($"{root.ActualTheme} {pages[i]} {content.Children.Count} {content.ActualHeight}");
                if (i == 1)
                {
                    await ShowInfo(Loc.T("当前负载"), PerformanceReport(gpu), "\uE9D9", "load-" + mode);
                    log.Add($"Performance popup {mode} OK");
                }
                if (i == 3) await CheckSoftware(log, mode);
                if (i == 0 || i == 3 || i == 11) { await Task.Delay(175); await Capture(i + "-" + mode); }
            }
        }
        for (int j = 0; j < 4; j++)
        {
            period = j;
            Go(9);
            await AwaitPage();
            if (j > 0 && usage.Count != 0) throw new Exception("Wide-range raw rows retained");
            var totals = Query($"SELECT {sums} FROM usage WHERE {filter}")[0];
            for (int column = 0; column < 3; ++column)
            {
                long amount = Enumerable.Range(0, BinCount).Sum(i => ledger.Bins[i, column]);
                if (amount != L(totals[column])) throw new Exception("Usage timeline mismatch " + j);
            }
            for (int i = 0; i < BinCount; ++i)
            {
                if (ledger.Bins[i, 0] != ledger.Bins[i, 3] + ledger.Bins[i, 4] + ledger.Bins[i, 5])
                    throw new Exception("Stack mismatch " + j);
            }
        }
        log.Add("Day/week/month/year chart totals OK");
        foreach (int width in new[] { 865, 620 })
        {
            // Off-screen test windows may change monitor/DPI during placement.
            // Reapply the requested DIP size after the scaled frame settles.
            for (int i = 0; i < 60; i++)
            {
                if (i % 20 == 0)
                    win.AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(width * Scale), (int)(635 * Scale)));
                await Task.Delay(40);
                if (Math.Abs(root.ActualWidth - width) < 32) break;
            }
            if (Math.Abs(root.ActualWidth - width) >= 32)
                throw new Exception($"Resize to {width} failed, got {root.ActualWidth} DIP at scale {Scale}");
            Go(0); await AwaitPage(); await Task.Delay(240);
            await Capture("compact-" + width);
            log.Add($"Width={root.ActualWidth}, scroll={scroll.ViewportWidth}, content={content.ActualWidth}");
            if (scroll.ScrollableWidth > 1 || content.ActualWidth > scroll.ViewportWidth + 1) throw new Exception("Window overflow");
        }
        if (apps.Count > 0) await ShowDetails(apps[0], "detail-compact");
        CheckWindowIcons(hwnd);
        File.WriteAllLines(path, log.Append("PASS")); win.Close();
    }
    async Task CheckSoftware(List<string> log, int mode)
    {
        var sumsFromDb = Query($"SELECT {sums} FROM usage WHERE {filter}")[0];
        if (active != L(sumsFromDb[0]) || keys != L(sumsFromDb[1]) || clicks != L(sumsFromDb[2]) ||
            ledger.Entries != L(sumsFromDb[3]) || apps.Sum(a => a.Ms) != active ||
            apps.Any(a => a.Ms != a.Members.Sum(m => m.Ms) || a.Keys != a.Members.Sum(m => m.Keys) ||
                a.Clicks != a.Members.Sum(m => m.Clicks) || a.Entries != a.Members.Sum(m => m.Entries)))
            throw new Exception("Software/member totals mismatch");
        log.Add($"Software totals {active} {keys} {clicks} {ledger.Entries}");
        foreach (var app in apps.Take(24))
            log.Add($"Group {app.Product.Title} {app.Members.Count} {app.Ms} {app.Keys} {app.Clicks}");
        if (apps.Count == 0) return;
        var toggle = sampleToggle ?? throw new Exception("Missing app disclosure");
        var host = (StackPanel)toggle.Parent;
        toggle.IsChecked = true;
        await Task.Delay(200);
        if (host.Children.Count != 2) throw new Exception("Process details failed to expand");
        await Capture($"processes-{mode}");
        await ShowDetails(apps[0], "detail-" + mode);
        log.Add($"App details {mode} OK");
        toggle.IsChecked = false;
        if (host.Children.Count != 1) throw new Exception("Process details failed to collapse");
    }
    async Task Capture(string id, UIElement? target = null, Action<byte[], int, int>? inspect = null)
    {
        // Test captures can race the first layout of a dialog on a busy desktop.
        // Wait for a live visual; retry only a transient frame cancellation.
        var visual=target ?? root;
        Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap img;
        for(int attempt=0;;attempt++)
        {
            if(closed) throw new InvalidOperationException("Window closed during capture: "+id);
            if(visual is FrameworkElement e && (!e.IsLoaded || e.ActualWidth<1 || e.ActualHeight<1))
            {
                if(attempt>=25) throw new InvalidOperationException("Visual did not load: "+id);
                await Task.Delay(100);
                continue;
            }
            img=new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
            try { await img.RenderAsync(visual); break; }
            catch(System.Runtime.InteropServices.COMException ex) when(ex.HResult==unchecked((int)0x80004004) && attempt<25)
            {
                await Task.Delay(100);
            }
        }
        var data = await img.GetPixelsAsync(); var bytes = new byte[data.Length];
        using (var reader = Windows.Storage.Streams.DataReader.FromBuffer(data)) reader.ReadBytes(bytes);
        inspect?.Invoke(bytes, img.PixelWidth, img.PixelHeight);
        using var ms = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        var encoder = await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId, ms);
        encoder.SetPixelData(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Ignore, (uint)img.PixelWidth, (uint)img.PixelHeight, 96, 96, bytes);
        await encoder.FlushAsync(); ms.Seek(0);
        using var file = File.Create(System.IO.Path.Combine(dir, id + ".png")); await ms.AsStreamForRead().CopyToAsync(file);
    }
    List<object[]> Query(string s, params object[] parameters)
    {
        using var cmd = db.CreateCommand(); cmd.CommandText = s;
        for (int i = 0; i < parameters.Length; i++) cmd.Parameters.AddWithValue("$p" + i, parameters[i]);
        using var r = cmd.ExecuteReader(); var list = new List<object[]>();
        while (r.Read()) { var a = new object[r.FieldCount]; r.GetValues(a); list.Add(a); }
        return list;
    }
    static long L(object x) => x is DBNull ? 0 : Convert.ToInt64(x);
    static string Time(long ms) => ms is > 0 and < 1000 ? Loc.T("<1秒") : ms >= 3600000 ? (Loc.English ? $"{ms / 3600000}h {ms / 60000 % 60}m" : $"{ms / 3600000}时{ms / 60000 % 60}分") : ms >= 60000 ? (Loc.English ? $"{ms / 60000}m" : $"{ms / 60000}分") : (Loc.English ? $"{ms / 1000}s" : $"{ms / 1000}秒");
    static string Size(long n) => n == long.MinValue ? "−" + Size(long.MaxValue) : n < 0 ? "−" + Size(-n) : n >= 1073741824 ? $"{n / 1073741824d:N2} GB" : n >= 1048576 ? $"{n / 1048576d:N1} MB" : n>=1024 ? $"{n / 1024d:N1} KB" : $"{n} B";
    static DateTime Local(object t) => DateTimeOffset.FromUnixTimeSeconds(L(t)).LocalDateTime;
    static StackPanel Col(double gap = 9) => new() { Spacing = gap };
    static StackPanel Row(params UIElement[] a) { var r = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center }; foreach (var x in a) r.Children.Add(x); return r; }
    Grid Split(params UIElement[] a)
    {
        if (a.Length <= 4) return Columns(a, a.Length);
        var g = new Grid { ColumnSpacing = 4 }; int i = 0;
        foreach (var x in a) { g.ColumnDefinitions.Add(new()); Grid.SetColumn((FrameworkElement)x, i++); g.Children.Add(x); }
        return g;
    }
    static Grid Pair(UIElement l, UIElement r)
    {
        var g = new Grid { ColumnSpacing = 12 }; g.ColumnDefinitions.Add(new()); g.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); Grid.SetColumn((FrameworkElement)r, 1); g.Children.Add(l); g.Children.Add(r); return g;
    }
    static TextBlock Text(string s, double size = 14, bool bold = false, string? c = null)
    {
        var t = new TextBlock { Text = s, FontSize = size, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        if (bold) t.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold; if (c != null) t.Foreground = Brush(c); return t;
    }
    static FontIcon Icon(string glyph, double s = 17, string? c = null)
    {
        var i = new FontIcon { Glyph = glyph, FontSize = s }; if (c != null) i.Foreground = Brush(c); return i;
    }
    Button Btn(object text, Action on, bool active = false)
    {
        var b = new Button { Content = text, Padding = new Thickness(11, 7, 11, 7) };
        if (active) b.Style = (Style)Resources["AccentButtonStyle"];
        b.Click += (_, _) => on(); return b;
    }
    UIElement Panel(string title, params UIElement[] items)
    {
        var p = Col(dense ? 8 : 12); if (title != "") p.Children.Add(Text(title, 16, true)); foreach (var x in items) p.Children.Add(x);
        return new Border { Background = Brush(Card), BorderBrush = Brush(Dark ? "344052" : "E2EAF6"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(dense ? 11 : shortWindow ? 13 : 17), Child = p };
    }
    UIElement Kv(string t, string v) => Pair(Text(t, 14, false, Sub), Text(v, 14, true));
    UIElement Tile(string title, string value) => Panel("", Text(title, 13, false, Sub), Text(value, 21, true));
    UIElement Tiles(params (string, string)[] a) => Columns(a.Select(i => Tile(i.Item1, i.Item2)).ToArray(), 4);
    void Add(params UIElement[] a) { foreach (var x in a) content.Children.Add(x); }
    void Go(int i)
    {
        var previous = page; page = Math.Clamp(i, 0, 11);
        selecting = true;
        try { rail.SelectedItem = destinations[page]; }
        finally { selecting = false; }
        switching=page!=previous;
        if(switching)
        {
            renewing=false;
            if(page is not (8 or 11)) CheckDataVersion();
        }
        Draw();
    }
    void Draw()
    {
        if (moving || closed || building || db?.State != System.Data.ConnectionState.Open) return;
        building = true;
        try { RenderPage(); }
        finally { building = false; }
    }
}
