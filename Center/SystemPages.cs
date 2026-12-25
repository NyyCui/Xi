using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Diagnostics;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Devices.Power;
using Microsoft.Win32;
using System.Net.NetworkInformation;
using System.Diagnostics.Eventing.Reader;
using System.Runtime.InteropServices;
namespace Xi;

public partial class App
{
    [StructLayout(LayoutKind.Sequential)] struct IO { public ulong rr, rw, other, read, write, rest; }
    [DllImport("kernel32")] static extern bool GetProcessIoCounters(nint process, out IO io);
    void ResourcesPage()
    {
        Add(Columns([LevelTile(0,false),LevelTile(0,true),LevelTile(1,false),LevelTile(1,true)],4),
            ReplayPanel(), LevelChart(0),LevelChart(1));
        Add(SensorPanel());
        Add(Btn("采样 GPU、各核心及磁盘响应", Gpu));
        var host = AsyncSection();
        if(host.Children.Count==0) host.Children.Add(Skeleton());
        ShowMachine(host, version);
        var peaks = Query($"SELECT t,kind FROM events WHERE {filter} AND kind LIKE '内存%' ORDER BY t DESC LIMIT 12");
        Add(Panel("内存提醒记录", peaks.Count == 0 ? [Empty("此时段无提醒记录")] : peaks.Select(x => Kv(Local(x[0]).ToString("g"), Name(x[1]))).ToArray()));
    }
    void Network()
    {
        Links(); var interfaces = NetworkInterface.GetAllNetworkInterfaces().Where(a => a.OperationalStatus == OperationalStatus.Up && a.NetworkInterfaceType != NetworkInterfaceType.Loopback).Take(8);
        var t = Total(10);
        string Amount(long n) => perf.Count>0 ? Size(n) : "—";
        Add(Tiles(("下载", Amount(Total(3))), ("上传", Amount(Total(4))), ("总流量", Amount(Total(3) + Total(4))), ("采样平均", t > 0 ? Size((Total(3) + Total(4)) * 1000 / t) + "/s" : "—")),
        Graph("下载", 5), Graph("上传", 6), Calendar(true));
        foreach (var a in interfaces)
        {
            try { var v = a.GetIPStatistics(); Add(Panel(a.Name, Kv("连接速率", a.Speed / 1000000 + " Mbps"), Kv("接口丢弃包", v.IncomingPacketsDiscarded.ToString("N0")), Kv("接口累计接收", Size(v.BytesReceived)))); } catch (NetworkInformationException) { }
        }
    }
    void Disk()
    {
        long delta = perf.LastFree - perf.FirstFree;
        Add(Tiles(("读取", perf.Count>0 ? Size(Total(5)) : "—"), ("写入", perf.Count>0 ? Size(Total(6)) : "—"), ("C 盘可用空间变化", perf.FreeSamples.Sum() < 2 ? "—" : Size(delta))));
        Add(DiskSensorPanel());
        foreach (var d in DriveInfo.GetDrives().Where(x => x.DriveType == DriveType.Fixed && x.IsReady))
            Add(Panel(d.Name, Kv("可用 / 总容量", Size(d.AvailableFreeSpace) + " / " + Size(d.TotalSize)), new ProgressBar { Value = 100d * (d.TotalSize - d.AvailableFreeSpace) / Math.Max(1, d.TotalSize) }));
        Add(Graph("全盘读取", 7), Graph("全盘写入", 8), Graph("C 盘平均可用空间", 10));
        Add(Btn("选择目录并分析占用", Folder));
    }
    int? scanning;
    async void Folder()
    {
        if (scanning == version || closed || moving) return;
        var v = version;
        scanning = v;
        TextBlock? status = null;
        try
        {
            var picker = new Windows.Storage.Pickers.FolderPicker();
            picker.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(win));
            var folder = await picker.PickSingleFolderAsync();
            if (folder == null || closed || version != v || moving) return;
            status = Text("正在统计，切换页面可停止…");
            Add(status);
            string source = folder.Path;
            var rows = await Task.Run(() =>
            {
                var result = new Dictionary<string, long>();
                var options = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
                var root = new DirectoryInfo(source);
                int offset = root.FullName.Length + (System.IO.Path.EndsInDirectorySeparator(root.FullName) ? 0 : 1);
                foreach (var f in root.EnumerateFiles("*", options))
                {
                    if (closed || version != v) break;
                    int slash = f.FullName.IndexOf('\\', offset);
                    var k = slash < 0 ? "根目录文件" : f.FullName[offset..slash];
                    try { result[k] = result.GetValueOrDefault(k) + f.Length; } catch (IOException) { }
                }
                return result;
            });
            if (v != version || closed) return; status.Text = "文件逻辑大小 · 跳过链接及无权读取的文件";
            FolderReport(source, rows);
        }
        catch (Exception)
        {
            if (closed || version != v) return;
            if (status != null) status.Text = "无法读取或保存此目录的统计结果。";
            else Info("无法打开目录", Text("请检查文件夹权限后重试。"));
        }
        finally { if (scanning == v) scanning = null; }
    }
    async void Health()
    {
        int v = version; long lo = From, hi = To;
        var load = Query($"SELECT t,kind FROM events WHERE {filter} AND kind LIKE '持续高负载%' ORDER BY t DESC LIMIT 24");
        Add(Panel("持续高负载", load.Count == 0 ? [HeatmapNote($"此时段没有持续高负载记录。CPU 连续 3 分钟达到设置阈值（当前 {Opt("HighCpu",90)}%）时记录。",Sub)] :
            load.Select(r => Kv(Local(r[0]).ToString("MM-dd  HH:mm"),Name(r[1]))).ToArray()));
        var host=AsyncSection();
        if(host.Children.Count==0) host.Children.Add(Skeleton());
        var items = await Task.Run(() =>
        {
            var data = new List<(DateTime time, string name, string source)>();
            foreach (string channel in new[] { "Application", "System" })
            {
                try
                {
                    var ids = channel == "System" ? "EventID=41 or EventID=6008 or EventID=6005 or EventID=6006 or EventID=19 or EventID=1001 or Level=2" : "EventID=1000 or EventID=1002";
                    var rule = $"*[System[({ids}) and TimeCreated[@SystemTime>='{DateTimeOffset.FromUnixTimeSeconds(lo).UtcDateTime:O}' and @SystemTime<'{DateTimeOffset.FromUnixTimeSeconds(hi).UtcDateTime:O}']]]";
                    using var reader = new EventLogReader(new EventLogQuery(channel, PathType.LogName, rule) { ReverseDirection = true });
                    for (int i = 0; i < 250; i++)
                    {
                        using var e = reader.ReadEvent(); if (e == null) break; var s = e.ProviderName ?? "";
                        string tag = e.Id switch
                        {
                            41 when s.Contains("Kernel-Power") => "异常重启",
                            6008 => "异常关机",
                            6005 => "事件日志服务启动",
                            6006 => "事件日志服务停止",
                            19 when s.Contains("WindowsUpdate") => "系统更新",
                            1000 when s == "Application Error" => "应用崩溃",
                            1002 when s == "Application Hang" => "应用无响应",
                            1001 when s.Contains("WER-SystemError") => "系统错误检查",
                            _ => e.Level == 2 ? "错误" : ""
                        };
                        if (tag != "") data.Add((e.TimeCreated ?? DateTime.MinValue, tag, s + " · " + e.Id));
                    }
                }
                catch (Exception) { data.Add((DateTime.Now, channel, "日志不可用")); }
            }
            return data.OrderByDescending(x => x.time).ToList();
        });
        if (closed || version != v) return;
        host.Children.Clear();
        host.Children.Add(Text("每个日志最多读取最近 250 条匹配记录 · 只读"));
        host.Children.Add(Tiles(("异常关机或重启事件", items.Count(x => x.name is "异常重启" or "异常关机").ToString()),("应用崩溃",items.Count(x => x.name == "应用崩溃").ToString()),("应用无响应",items.Count(x => x.name == "应用无响应").ToString())));
        host.Children.Add(Panel("系统与应用事件", items.Count == 0 ? [Empty("该时段没有匹配的记录")] : items.Take(90).Select(x => Kv(x.time.ToString("MM-dd HH:mm") + "　" + x.name, x.source)).ToArray()));
    }
    UIElement Switch(string name, string key, int d = 0)
    {
        var s = new ToggleSwitch { IsOn = Opt(key, d) == 1, OnContent = "开", OffContent = "关", MinWidth = 90 };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(s,name);
        s.Toggled += (sender, _) => Save(key, ((ToggleSwitch)sender).IsOn ? 1 : 0); return Pair(HeatmapNote(name,Dark ? "F6F7FB" : "202026"), s);
    }
    UIElement Select(string name, string key, int d, string[] names, int[] values)
    {
        var c = new ComboBox { MinWidth = tiny ? 112 : 160, ItemsSource = names, SelectedIndex = Array.IndexOf(values, Opt(key, d)) };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(c,name);
        c.SelectionChanged += (sender, _) => { int i = ((ComboBox)sender).SelectedIndex; if (i >= 0 && i < values.Length) Save(key, values[i]); };
        return Pair(Text(name), c);
    }
    Action? updateDisplayModes;
    UIElement DisplayModes()
    {
        string[] modes = ["横向悬浮", "竖向贴边", "完全贴边", "仅托盘"];
        var buttons = new Button[4];
        var note = Text("", 12, false, Sub);
        note.TextWrapping = TextWrapping.Wrap;
        void Sync()
        {
            int value = Math.Clamp(Opt("Mode"), 0, 3);
            for (int i = 0; i < 4; ++i)
            {
                buttons[i].Content = (value == i ? "✓  " : "") + modes[i];
                buttons[i].Style = (Style)Resources[value == i ? "AccentButtonStyle" : "DefaultButtonStyle"];
            }
            note.Text = value == 3 ? "桌面组件已隐藏。可在这里或托盘菜单恢复显示，统计状态不变。" : "再次点击已选中的贴边模式，即可隐藏桌面组件。";
        }
        for (int i = 0; i < 4; i++)
        {
            int choice = i;
            buttons[i] = Btn(modes[i], () =>
            {
                int current = Opt("Mode");
                int next = (choice is 1 or 2 && choice == current) ? 3 : choice;
                if (choice == 3 && current == 3) next = Math.Clamp(Opt("LastMode"), 0, 2);
                // The native window can receive both messages after a rapid double click.
                if (moving) return;
                if (next == 3 && current is >= 0 and <= 2)
                    WritePrivateProfileString("Xi", "LastMode", current.ToString(), ini);
                Save("Mode", next);
                Sync();
            });
            buttons[i].HorizontalAlignment = HorizontalAlignment.Stretch;
            buttons[i].Padding = new Thickness(4, 7, 4, 7);
        }
        updateDisplayModes = Sync;
        Sync();
        var box = Col(8);
        box.Children.Add(Columns(buttons, 4));
        box.Children.Add(note);
        return box;
    }
    Expander SettingsFold(string title, UIElement body)
    {
        return new Expander
        {
            Header = title, Content = body, HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
    }
    string settingsQuery = "";
    int settingsSection;
    Grid SettingTitle(string glyph,string name)
    {
        var mark=new Border { Background=Brush(Dark?"263D55":"EAF3FF"),CornerRadius=new CornerRadius(7),
            Width=30, Height=30, Child=Icon(glyph,15,Accent) };
        return Leading(mark,Text(name,16,true));
    }
    void Settings()
    {
        var search = new TextBox { PlaceholderText = "搜索设置，如「温度」「热力图」「导出」", Text = settingsQuery,
            HorizontalAlignment = HorizontalAlignment.Stretch, MaxLength = 50, MinHeight = 37 };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(search,"搜索设置");
        var tabs=Row();
        tabs.Spacing=2;
        string[] sections=["全部","显示","系统","数据","关于"];
        int section=1;
        var groups = new List<(int Section,string Terms, UIElement Card)>();
        void Group(string terms, UIElement card)
        {
            groups.Add((section,terms,card));
            if(card is Border {Child:StackPanel panel} && panel.Children.FirstOrDefault() is TextBlock title)
            {
                string glyph=title.Text switch {
                    "桌面组件"=>"\uE7F4","采样与性能"=>"\uE9D9","硬件温度"=>"\uE9CA",
                    "统计中心外观"=>"\uE790","提醒与负载记录"=>"\uEA8F","本机统计"=>"\uE72E",
                    "数据与存储"=>"\uE8B7","数据导出"=>"\uE896",_=>"\uE713"
                };
                panel.Children[0]=SettingTitle(glyph,title.Text);
            }
            Add(card);
        }
        var ribbon=new Border { Child=tabs,Padding=new Thickness(3),CornerRadius=new CornerRadius(8),
            Background=Brush(Dark?"303B4E":"E3EBF8"),HorizontalAlignment=HorizontalAlignment.Left };
        var find=Leading(Icon("\uE721",16,Sub),search);
        if(narrow || tiny)
        {
            var toolbar=Col(8);
            toolbar.Children.Add(find);
            toolbar.Children.Add(ribbon);
            Add(toolbar);
        }
        else Add(Pair(find,ribbon));
        Group("任务栏监控 背景 原生透明 轻柔半透明 独立胶囊 不透明度 分隔线 网速 CPU GPU 内存 温度 键鼠 速度 资源 指标 隐藏 全屏 样式 极简数字 双行紧凑 微型仪表 排列顺序 显示 开关", TaskbarCard());
        var extra = Col();
        extra.Children.Add(Switch("窗口置顶", "Top", 1));
        extra.Children.Add(Switch("自动吸附", "Snap", 1));
        extra.Children.Add(Switch("全屏时隐藏", "Hide", 1));
        extra.Children.Add(Select("透明度", "Opacity", 96, ["60%", "75%", "85%", "96%", "100%"], [60,75,85,96,100]));
        extra.Children.Add(Select("圆角", "Corners", 12, ["直角", "小", "标准", "大"], [0,8,12,18]));
        var floating = SettingsFold("悬浮窗外观与行为",extra);
        Group("悬浮窗 桌面 小组件 横向 竖向 完全贴边 仅托盘 窗口置顶 自动吸附 透明度 圆角 全屏 隐藏", Panel("桌面组件", DisplayModes(), floating));
        section=2;
        Group("刷新间隔 频率 采样 省电模式 动画",Panel("采样与性能",
            Select("刷新间隔", "Interval", 2, Enumerable.Range(1,10).Select(i => $"{i} 秒").ToArray(), Enumerable.Range(1,10).ToArray()),
            Switch("省电模式", "Low"), HeatmapNote("省电时降低刷新频率并减少动画。统计结果按分钟汇总，打开统计中心时同步最新数据。", Sub)));
        Group("温度 硬件 GPU CPU 显卡 传感器 历史 提醒 高温 过热 阈值", SensorSettings());
        section=1;
        Group("外观 主题 深色 浅色 黑暗模式 跟随系统 强调色 透明效果 云母 显示密度 紧凑",
            Panel("统计中心外观",Select("应用主题", "Theme", 0, ["跟随系统", "浅色", "深色"], [0,1,2]),
                Switch("跟随系统强调色", "SystemAccent",1), Switch("云母背景", "Glass",1),
                Select("显示密度", "Density",0,["舒适","紧凑"],[0,1])));
        section=2;
        var auto = new ToggleSwitch { OnContent = "开", OffContent = "关", MinWidth = 90 };
        const string path = @"Software\Microsoft\Windows\CurrentVersion\Run";
        try
        {
            using var readKey = test ? null : Registry.CurrentUser.OpenSubKey(path);
            auto.IsOn = readKey?.GetValue("XiMonitor") != null;
        }
        catch (Exception) { auto.IsEnabled = false; }
        bool restoring = false;
        auto.Toggled += (_, _) =>
        {
            if (test || restoring) return;
            try
            {
                using var key = Registry.CurrentUser.CreateSubKey(path);
                if (auto.IsOn) key.SetValue("XiMonitor", "\"" + System.IO.Path.Combine(InstallDir, "Xi.exe") + "\" --startup");
                else key.DeleteValue("XiMonitor", false);
            }
            catch (Exception)
            {
                restoring = true;
                auto.IsOn = !auto.IsOn;
                restoring = false;
                Info("无法更新开机启动",Text("请检查当前用户的启动项权限。"));
            }
        };
        Group("常规 开机启动 启动提示 后台 通知 自启 空闲判定 本地播放器保持计时",Panel("常规",Pair(Text("开机启动"),auto),
            Switch("手动启动到托盘时提示","StartupHint",1),
            Select("空闲判定", "Idle", 5, ["3 分钟", "5 分钟", "10 分钟", "15 分钟"], [3,5,10,15]),Switch("本地播放器保持计时","Video",1)));
        Group("提醒 通知 休息间隔 连续使用 月流量 阈值 高内存 持续高负载 CPU 高占用",Panel("提醒与负载记录",
            Switch("连续使用提醒","Remind"),Select("休息间隔","Rest",60,["30 分钟","60 分钟","90 分钟"],[30,60,90]),
            Select("月流量提醒","Limit",0,["关闭","100 GB","300 GB","1 TB"],[0,100,300,1024]),
            Switch("高内存提醒","Alert"), Select("内存阈值","Threshold",90,["80%","90%","95%"],[80,90,95]),
            Switch("CPU 持续高负载提醒","HighCpuNotice"), Select("CPU 记录阈值","HighCpu",90,["70%","80%","90%","95%"],[70,80,90,95]),
            HeatmapNote("CPU 连续 3 分钟达到阈值，记录到「系统健康」。同一段高负载只记一次。",Sub)));
        section=3;
        Group("数据 存储 路径 文件夹 目录 位置 迁移 备份",StoragePanel());
        Group("数据库 管理 维护 容量 占用 大小 记录数量 查看用量 重建汇总 日志 统计 历史",DatabasePanel());
        Group("数据 导出 记录 文件 统计 CSV 每日汇总",ExportPanel());
        Group("本机统计 采集 隐私 键盘次数 鼠标活动 按键热力图 应用热力图 分应用记录 前台应用与进程 性能回溯 读写 资源快照 进程快照 网卡流量",
            Panel("本机统计",Switch("键盘次数","Keys",1), Switch("鼠标活动","Mouse",1), Switch("按键热力图","Heat"),
            Switch("记录前台应用与进程","Apps",1), Switch("按应用记录键位","AppHeat"),
            HeatmapNote("按应用记录需同时开启键盘次数、按键热力图和前台应用记录。按天累计各键次数，不保存输入文字或按键顺序。",Sub),
            Switch("性能回溯","Replay"),
            HeatmapNote("需开启前台应用记录。" + ReplayHelp, Sub),
            Switch("网卡流量","Network",1),
            HeatmapNote("开启应用统计后，在本机记录程序路径、进程 ID 和启动时间。关闭后停止记录应用和快照。查看实时资源或识别历史应用时，会临时读取进程信息。不保存键入内容、窗口标题和鼠标轨迹。",Sub)));
        section=4;
        Group("关于汐 版本 检查更新 GitHub 反馈 开源许可 贡献 第三方",AboutPanel());
        var empty = Panel("没有匹配的设置", Text("试试更短的名称，或清空搜索框。",13,false,Sub));
        Add(empty);
        void SelectSection(int i)
        {
            settingsSection=i;
            for(int n=0;n<tabs.Children.Count;++n)
                ((Button)tabs.Children[n]).Style=(Style)Resources[n==i?"AccentButtonStyle":"SubtleButtonStyle"];
            if(search.Text.Length>0) search.Text="";
            Filter();
        }
        for(int i=0;i<sections.Length;i++)
        {
            int n=i;
            var tab=Btn(sections[i],()=>SelectSection(n),i==settingsSection);
            tab.MinWidth = 0;
            tab.Padding=new Thickness(tiny ? 6 : 13,5,tiny ? 6 : 13,5);
            tabs.Children.Add(tab);
        }
        void Filter()
        {
            settingsQuery = search.Text.Trim();
            int visible = 0;
            foreach (var group in groups)
            {
                bool show = settingsQuery.Length>0 ? group.Terms.Contains(settingsQuery,StringComparison.OrdinalIgnoreCase)
                    : settingsSection==0 || group.Section==settingsSection;
                group.Card.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                if (show) visible++;
            }
            empty.Visibility = visible == 0 ? Visibility.Visible : Visibility.Collapsed;
            if(settingsQuery.Length>0) floating.IsExpanded = floating.Visibility==Visibility.Visible &&
                groups.Any(g=>g.Terms.StartsWith("悬浮窗") && g.Card.Visibility==Visibility.Visible);
        }
        search.TextChanged += (_,_) => Filter();
        Filter();
    }
}
