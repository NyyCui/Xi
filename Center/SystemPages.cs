using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Diagnostics;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Devices.Power;
using Microsoft.Win32;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
namespace Xi;

public partial class App
{
    [StructLayout(LayoutKind.Sequential)] struct IO { public ulong rr, rw, other, read, write, rest; }
    [DllImport("kernel32")] static extern bool GetProcessIoCounters(nint process, out IO io);
    bool liveResources;
    void ResourceModes()
    {
        var modes = Segments([Loc.T("历史趋势"), Loc.T("实时监控")], liveResources ? 1 : 0, i =>
        {
            liveResources = i == 1;
            renewing = false;
            switching = true;
            Draw();
            ScrollTo(0);
        });
        Add(Pair(modes, Flat(Row(Icon("\uE9CA", 14, Accent), Text(Loc.T("温度来源"), 13, false, Accent)),
            OpenTemperatureSettings, Loc.T("检测 CPU 温度，选择传感器来源"))));
    }
    void ResourcesPage()
    {
        if (liveResources)
        {
            var details = Col(12);
            var expand = new Expander { Header = Loc.T("系统与进程明细"), Content = details,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            expand.Expanding += (_, _) =>
            {
                if (details.Children.Count != 0) return;
                details.Children.Add(SensorNote(Loc.T("正在读取当前进程…")));
                ShowMachine(details, version);
            };
            Add(LiveDashboard(), SensorPanel(), expand, Btn(Loc.T("采样 GPU、各核心及磁盘响应"), Gpu));
            return;
        }
        Add(Columns([LevelTile(0,false),LevelTile(0,true),LevelTile(1,false),LevelTile(1,true)],4),
            ReplayPanel(), LevelChart(0),LevelChart(1));
        var history = Col(10);
        Add(Panel("", history));
        LoadThermalHistory(history, version);
        var peaks = Query($"SELECT t,kind FROM events WHERE {filter} AND kind LIKE '内存%' ORDER BY t DESC LIMIT 12");
        Add(Panel(Loc.T("内存提醒记录"), peaks.Count == 0 ? [Empty(Loc.T("此时段无提醒记录"))] : peaks.Select(x => Kv(Local(x[0]).ToString("g",Loc.Culture), Loc.Event(Name(x[1])))).ToArray()));
    }
    void Disk()
    {
        long delta = perf.LastFree - perf.FirstFree;
        Add(Tiles((Loc.T("读取"), perf.Count>0 ? Size(Total(5)) : "—"), (Loc.T("写入"), perf.Count>0 ? Size(Total(6)) : "—"), (Loc.T("C 盘可用空间变化"), perf.FreeSamples.Sum() < 2 ? "—" : Size(delta))));
        Add(DiskSensorPanel());
        var volumes = Col(12);
        Add(volumes);
        ReadVolumes(volumes, version);
        Add(Graph(Loc.T("全盘读取"), 7), Graph(Loc.T("全盘写入"), 8), Graph(Loc.T("C 盘平均可用空间"), 10));
        var results = Col(8);
        Add(Btn(Loc.T("选择目录并分析占用"), () => Folder(results)), results);
    }
    UIElement Switch(string name, string key, int d = 0)
    {
        var s = new ToggleSwitch { IsOn = Opt(key, d) == 1, OnContent = Loc.T("开"), OffContent = Loc.T("关"), MinWidth = 90 };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(s,name);
        s.Toggled += (_, _) =>
        {
            if (Opt(key,d) != (s.IsOn ? 1 : 0)) Save(key, s.IsOn ? 1 : 0);
            s.IsOn = Opt(key,d) != 0;
        };
        var label = Text(name);
        label.TextWrapping = TextWrapping.Wrap;
        return Pair(label, s);
    }
    UIElement Select(string name, string key, int d, string[] names, int[] values)
    {
        var c = new ComboBox { MinWidth = tiny ? 112 : 160, ItemsSource = names, SelectedIndex = Array.IndexOf(values, Opt(key, d)) };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(c,name);
        c.SelectionChanged += (sender, _) => { int i = ((ComboBox)sender).SelectedIndex; if (i >= 0 && i < values.Length) Save(key, values[i]); };
        return Pair(Text(name), c);
    }
    Action? updateDisplayModes;
    UIElement DisplayModes(Expander floating)
    {
        string[] modes = [Loc.T("横向悬浮"), Loc.T("竖向贴边"), Loc.T("完全贴边"), Loc.T("仅托盘")];
        var buttons = new Button[4];
        void Sync()
        {
            int value = Math.Clamp(Opt("Mode"), 0, 3);
            for (int i = 0; i < 4; ++i)
            {
                buttons[i].Content = (value == i ? "✓  " : "") + modes[i];
                buttons[i].Style = (Style)Resources[value == i ? "AccentButtonStyle" : "DefaultButtonStyle"];
            }
            floating.Visibility = value == 3 ? Visibility.Collapsed : Visibility.Visible;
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
            if (choice is 1 or 2) ToolTipService.SetToolTip(buttons[i],Loc.T("再次点击可隐藏桌面组件"));
            buttons[i].HorizontalAlignment = HorizontalAlignment.Stretch;
            buttons[i].Padding = new Thickness(4, 7, 4, 7);
        }
        updateDisplayModes = Sync;
        Sync();
        var box = Col(8);
        box.Children.Add(Columns(buttons, 4));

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
    UIElement StartupCard()
    {
        var auto = new ToggleSwitch { OnContent = Loc.T("开"), OffContent = Loc.T("关"), MinWidth = 90 };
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
                Info(Loc.T("无法更新开机启动"),Text(Loc.T("请检查当前用户的启动项权限。")));
            }
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(auto,Loc.T("开机启动"));
        return Panel("",SettingTitle("\uE7E8",Loc.T("启动与运行")),Pair(Text(Loc.T("开机启动")),auto),
            Switch(Loc.T("启动到托盘时提示"),"StartupHint",1),Switch(Loc.T("省电模式"),"Low"));
    }

    // Follow the actual saved value. Hiding an option never resets it.
    UIElement WithOption(string label, string key, Func<UIElement> create)
    {
        var row = (Grid)Switch(label,key);
        var toggle = (ToggleSwitch)row.Children[1];
        var slot = new Border { Margin = new Thickness(16,0,0,0) };
        void Sync()
        {
            if (toggle.IsOn) slot.Child ??= create();
            slot.Visibility = toggle.IsOn ? Visibility.Visible : Visibility.Collapsed;
        }
        toggle.Toggled += (_,_) => Sync();
        Sync();
        var stack = Col(4);
        stack.Children.Add(row);
        stack.Children.Add(slot);
        return stack;
    }

    UIElement CollectionCard()
    {
        var keys = (Grid)Switch(Loc.T("键盘次数"),"Keys",1);
        var heat = (Grid)Switch(Loc.T("按键热力图"),"Heat");
        var apps = (Grid)Switch(Loc.T("前台应用与进程"),"Apps",1);
        var perApp = (Grid)Switch(Loc.T("按应用记录键位"),"AppHeat");
        var replay = (Grid)Switch(Loc.T("性能回溯"),"Replay");
        static ToggleSwitch Toggle(Grid control) => (ToggleSwitch)control.Children[1];
        var hint = SensorNote("");
        void Sync()
        {
            bool keyboard = Toggle(keys).IsOn, foreground = Toggle(apps).IsOn;
            bool heatmap = keyboard && Toggle(heat).IsOn;
            void Depends(Grid control, bool allowed, string reason)
            {
                var toggle = Toggle(control);
                toggle.IsEnabled = allowed || toggle.IsOn;
                control.Opacity = allowed ? 1 : 0.66;
                ToolTipService.SetToolTip(control, allowed ? null : reason);
            }
            Depends(heat,keyboard,Loc.T("先开启键盘次数"));
            Depends(perApp,heatmap && foreground,Loc.T("需要按键热力图和前台应用记录"));
            Depends(replay,foreground,Loc.T("先开启前台应用与进程"));
            hint.Text = !foreground && (Toggle(replay).IsOn || Toggle(perApp).IsOn) ? Loc.T("前台应用记录已关闭，依赖它的统计已暂停。")
                : !keyboard && Toggle(heat).IsOn ? Loc.T("开启键盘次数后恢复热力图。")
                : !heatmap && Toggle(perApp).IsOn ? Loc.T("开启热力图后恢复应用键位统计。") : "";
            hint.Visibility = hint.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        foreach (var control in new[]{keys,heat,apps,perApp,replay})
            Toggle(control).Toggled += (_,_) => Sync();
        Sync();
        var privacy = Flat(Row(Icon("\uE72E",13,Accent), Text(Loc.T("记录范围"),13,false,Accent)), () =>
        {
            var details = Col(12);
            details.Children.Add(SensorNote(Loc.T("键鼠统计保存次数、滚轮和移动距离。热力图按天累计键位次数，不保存输入文字、按键顺序或鼠标轨迹。")));
            details.Children.Add(SensorNote(Loc.T("应用统计包括程序路径、进程 ID、启动时间与前台时长，不含窗口标题。按应用记录键位需同时开启热力图和前台应用记录。")));
            details.Children.Add(SensorNote(Loc.T("性能回溯需要前台应用记录。每 5 分钟保存一次进程快照，负载高时提高采样频率，最多保留 30 天或 50 万条进程记录。")));
            Info(Loc.T("本机统计"), details, "\uE72E");
        }, Loc.T("查看记录范围"));
        return Panel("",Pair(SettingTitle("\uE9D9",Loc.T("本机统计")),privacy),apps,replay,
            new Border{Height=1,Background=Brush(DetailLine)},keys,heat,perApp,Switch(Loc.T("鼠标活动"),"Mouse",1),
            Switch(Loc.T("网卡流量"),"Network",1),hint);
    }

    void Settings()
    {
        var search = new TextBox { PlaceholderText = Loc.T("搜索所有设置"), Text = settingsQuery,
            HorizontalAlignment = HorizontalAlignment.Stretch, MaxLength = 50, MinHeight = 37 };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(search,Loc.T("搜索设置"));
        string[] sections=[Loc.T("常规"),Loc.T("显示"),Loc.T("监控与数据"),Loc.T("关于")];
        settingsSection = Math.Clamp(settingsSection,0,sections.Length-1);
        var tabs=Row();
        tabs.Spacing=2;
        var ribbon=new Border { Child=tabs,Padding=new Thickness(3),CornerRadius=new CornerRadius(8),
            Background=Brush(Dark?"303B4E":"E3EBF8"),HorizontalAlignment=HorizontalAlignment.Left };
        var find=Leading(Icon("\uE721",16,Sub),search);
        if(narrow || tiny)
        {
            var toolbar=Col(8);
            toolbar.Children.Add(ribbon);
            toolbar.Children.Add(find);
            Add(toolbar);
        }
        else Add(Pair(find,ribbon));

        // Build a card only when it first becomes visible, then keep its state
        // while the user searches or switches between tabs on this page.
        var groups = new List<(int Section,string Terms,Func<UIElement> Build,string Extra)>();
        var loaded = new Dictionary<int,UIElement>();
        var host = content;
        int revision = version;
        int section=0;
        void Group(string terms, Func<UIElement> build, string extra = "") => groups.Add((section,terms + " " + extra,build,extra));
        Expander Fold(string label, Func<UIElement> create)
        {
            var slot = new Border();
            var fold = SettingsFold(label,slot);
            fold.Expanding += (_,_) => slot.Child ??= create();
            return fold;
        }
        Group(Loc.T("语言 English 简体中文 语言设置"), LanguageCard);
        Group(Loc.T("常规 启动与运行 开机启动 启动到托盘时提示 通知 自启 省电模式 动画"),StartupCard);
        Group(Loc.T("外观 主题 深色 浅色 黑暗模式 跟随系统 强调色 透明效果 云母背景 显示密度 紧凑"), () =>
            Panel("", SettingTitle("\uE790",Loc.T("外观")), Select(Loc.T("应用主题"), "Theme", 0, [Loc.T("跟随系统"), Loc.T("浅色"), Loc.T("深色")], [0,1,2]),
                Switch(Loc.T("跟随系统强调色"), "SystemAccent",1), Switch(Loc.T("云母背景"), "Glass",1),
                Select(Loc.T("显示密度"), "Density",0,[Loc.T("舒适"),Loc.T("紧凑")],[0,1])));
        Group(Loc.T("提醒 通知 休息间隔 连续使用 月流量 阈值 高内存 持续高负载 CPU 高占用"), () => Fold(Loc.T("使用与负载提醒"), () =>
        {
            var rows = Col();
            rows.Children.Add(WithOption(Loc.T("连续使用提醒"),"Remind",()=> Select(Loc.T("休息间隔"),"Rest",60,[Loc.T("30 分钟"),Loc.T("60 分钟"),Loc.T("90 分钟")],[30,60,90])));
            rows.Children.Add(Select(Loc.T("月流量提醒"),"Limit",0,[Loc.T("关闭"),"100 GB","300 GB","1 TB"],[0,100,300,1024]));
            rows.Children.Add(WithOption(Loc.T("高内存提醒"),"Alert",()=> Select(Loc.T("内存阈值"),"Threshold",90,["80%","90%","95%"],[80,90,95])));
            var cpu=Switch(Loc.T("CPU 持续高负载提醒"),"HighCpuNotice");
            ToolTipService.SetToolTip(cpu,Loc.T("连续 3 分钟达到阈值时提醒，可在高级监控中调整阈值。"));
            rows.Children.Add(cpu);
            return rows;
        }));

        section=1;
        Group(Loc.T("任务栏监控 网速 CPU GPU 内存 温度 键鼠 速度 资源 指标 样式 极简数字 双行紧凑 微型仪表 显示 开关"),TaskbarCard,
            Loc.T("高级设置 背景 原生透明 轻柔半透明 独立胶囊 不透明度 分隔线 排列顺序 全屏时隐藏"));
        Group(Loc.T("悬浮窗 桌面组件 横向 竖向 完全贴边 仅托盘"), () =>
        {
            var floating = Fold(Loc.T("外观与行为"),() =>
            {
                var extra = Col();
                extra.Children.Add(Switch(Loc.T("窗口置顶"), "Top", 1));
                extra.Children.Add(Switch(Loc.T("自动吸附"), "Snap", 1));
                extra.Children.Add(Switch(Loc.T("全屏时隐藏"), "Hide", 1));
                extra.Children.Add(Select(Loc.T("透明度"), "Opacity", 96, ["60%", "75%", "85%", "96%", "100%"], [60,75,85,96,100]));
                extra.Children.Add(Select(Loc.T("圆角"), "Corners", 12, [Loc.T("直角"), Loc.T("小"), Loc.T("标准"), Loc.T("大")], [0,8,12,18]));
                return extra;
            });
            return Panel("",SettingTitle("\uE7F4",Loc.T("桌面组件")), DisplayModes(floating),floating);
        },Loc.T("外观与行为 窗口置顶 自动吸附 透明度 圆角 全屏时隐藏"));
        section=2;
        Group(Loc.T("本机统计 记录范围 隐私 键盘次数 鼠标活动 按键热力图 应用热力图 按应用记录键位 分应用记录 前台应用与进程 性能回溯 读写 资源快照 进程快照 网卡流量"),CollectionCard);
        Group(Loc.T("检测温度 共享读数 CPU 温度来源 传感器 硬件"), ()=>TemperaturePanel(),Loc.T("来源 Intel AMD ADL NVIDIA HP Dell HWiNFO Core Temp AIDA64 LibreHardwareMonitor Open Hardware Monitor 高级"));
        Group(Loc.T("温度 硬件 GPU CPU 显卡 历史 温度峰值 提醒 高温 过热 阈值"), SensorSettings);
        Group(Loc.T("数据与存储 数据 存储 路径 文件夹 目录 位置 迁移 备份"),StoragePanel);
        Group(Loc.T("数据导出 数据 导出 记录 文件 统计 CSV 每日汇总"),ExportPanel);
        Group(Loc.T("高级监控 刷新间隔 频率 采样 CPU 记录阈值 高负载 空闲判定 播放视频时保持计时 本地播放器 计时"),()=>Fold(Loc.T("高级监控"),()=>
        {
            var advanced=Col();
            advanced.Children.Add(Select(Loc.T("刷新间隔"), "Interval", 2, Enumerable.Range(1,10).Select(i => (Loc.English ? $"{i} s" : $"{i} 秒")).ToArray(), Enumerable.Range(1,10).ToArray()));
            advanced.Children.Add(Select(Loc.T("空闲判定"), "Idle", 5, [Loc.T("3 分钟"), Loc.T("5 分钟"), Loc.T("10 分钟"), Loc.T("15 分钟")], [3,5,10,15]));
            advanced.Children.Add(Switch(Loc.T("播放视频时保持计时"),"Video",1));
            var threshold=Select(Loc.T("CPU 记录阈值"),"HighCpu",90,["70%","80%","90%","95%"],[70,80,90,95]);
            ToolTipService.SetToolTip(threshold,Loc.T("持续 3 分钟达到该值会记入系统诊断。"));
            advanced.Children.Add(threshold);
            return advanced;
        }));
        Group(Loc.T("数据库 管理 维护 容量 占用 大小 记录数量 查看用量 重建汇总 日志 统计 历史"),()=>Fold(Loc.T("数据库管理"),DatabasePanel));
        section=3;
        Group(Loc.T("关于汐 版本 检查更新 GitHub 反馈 开源许可 贡献 第三方"), AboutPanel);

        var empty = Panel("",Text(Loc.T("没有匹配的设置"),14,true),Btn(Loc.T("清空搜索"),()=> search.Text=""));
        Add(empty);
        var opened = new HashSet<Expander>();
        void SelectSection(int i)
        {
            settingsSection=i;
            if(search.Text.Length>0) search.Text="";
            else Filter();
            ScrollTo(0);
        }
        for(int i=0;i<sections.Length;i++)
        {
            int n=i;
            var tab=Btn(sections[i],()=>SelectSection(n));
            tab.MinWidth = 0;
            tab.Padding=new Thickness(tiny ? 6 : 13,5,tiny ? 6 : 13,5);
            tabs.Children.Add(tab);
        }
        static Expander? FindFold(UIElement node)
        {
            if (node is Expander found) return found;
            if (node is Border {Child: { } child}) return FindFold(child);
            if (node is StackPanel stack)
                foreach (var item in stack.Children)
                    if (FindFold(item) is { } match) return match;
            return null;
        }
        void Filter()
        {
            if (revision != version || host != content) return;
            settingsQuery = search.Text.Trim();
            bool searching = settingsQuery.Length != 0;
            for(int n=0;n<tabs.Children.Count;++n)
                ((Button)tabs.Children[n]).Style=(Style)Resources[!searching && n==settingsSection?"AccentButtonStyle":"SubtleButtonStyle"];
            int visible = 0, position = 1;
            for(int i=0;i<groups.Count;i++)
            {
                var group = groups[i];
                bool show = searching ? group.Terms.Contains(settingsQuery,StringComparison.OrdinalIgnoreCase)
                    : group.Section==settingsSection;
                if (!loaded.TryGetValue(i,out var card))
                {
                    if (!show) continue;
                    card = group.Build();
                    loaded[i] = card;
                    host.Children.Insert(position,card);
                }
                ++position;
                card.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                if (!show) continue;
                ++visible;
                if (!searching) continue;
                bool matchSource = group.Section == 2 && settingsQuery.EndsWith(Loc.T("来源"),StringComparison.OrdinalIgnoreCase) && group.Extra.Contains(Loc.T("来源"));
                if ((card is Expander || matchSource || group.Extra.Contains(settingsQuery,StringComparison.OrdinalIgnoreCase))
                    && FindFold(card) is { IsExpanded:false } fold)
                {
                    fold.IsExpanded = true;
                    opened.Add(fold);
                }
            }
            if(!searching)
            {
                foreach(var fold in opened) fold.IsExpanded = false;
                opened.Clear();
            }
            empty.Visibility = visible == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        search.TextChanged += (_,_) => { Filter(); ScrollTo(0); };
        Filter();
    }
}
