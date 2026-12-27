using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using System.Net.NetworkInformation;
using Windows.Networking.Connectivity;

namespace Xi;

public partial class App
{
    int networkTab, trafficOrder;
    (long From, int Period, int Index)? selectedNetworkSlot;

    void Network(TrafficReport? appsFixture = null, NetworkStatus? deviceFixture = null)
    {
        var tabs = new Border();
        var body = new Border();
        void Open(int i, bool first)
        {
            networkTab = i;
            string[] names = tiny
                ? (Loc.English ? ["Trends", "Apps", "Tools"] : ["趋势", "应用", "诊断"])
                : (Loc.English ? ["Traffic trends", "App usage", "Diagnostics"] : ["流量趋势", "应用流量", "即时诊断"]);
            tabs.Child = Segments(names, i, next => Open(next, false));
            body.Child = i switch
            {
                1 => NetworkApps(!first || renewing,appsFixture),
                2 => NetworkDiagnostics(deviceFixture),
                _ => NetworkOverview()
            };
            if (!first)
            {
                Reveal(body, true);
                ScrollTo(0);
            }
        }
        Add(tabs, body);
        Open(networkTab, true);
    }

    UIElement NetworkOverview()
    {
        var stack = Col(14);
        stack.Children.Add(NetworkTrend());
        if (perf.Link != null || perf.Disconnects > 0 || Total(10)>0) stack.Children.Add(NetworkHistory());
        stack.Children.Add(MonthlyBudget());
        stack.Children.Add(Calendar(true));
        return stack;
    }

    UIElement NetworkHistory()
    {
        var summary = Col(10);
        var disconnects = NetworkInterruptions(perf.Disconnects);
        var label = Text(Loc.English ? "Connection history" : "连接记录", 16, true);
        summary.Children.Add(Pair(label, disconnects));
        string average = Total(10)>0 ? BytesLabel((Total(3)+(decimal)Total(4))*1000/Total(10))+"/s" : "—";
        if (perf.Link is { } link)
        {
            UIElement Value(string caption, string amount)
            {
                var block = Col(4);
                block.Children.Add(Text(caption, 12, false, Sub));
                block.Children.Add(Text(amount, 15, true));
                return block;
            }
            summary.Children.Add(Columns([
                Value(Loc.English ? "Connected" : "连接时长", Time(link[0])),
                Value("Wi-Fi", BytesLabel(link[1])),
                Value(Loc.English ? "Other adapters" : "其他物理接口", BytesLabel(link[2])),
                Value(Loc.T("采样平均"), average),
                Value(Loc.English ? "Peak download" : "下载峰速", BytesLabel(link[3])+"/s"),
                Value(Loc.English ? "Peak upload" : "上传峰速", BytesLabel(link[4])+"/s")
            ],3));
        }
        else if (Total(10)>0) summary.Children.Add(Kv(Loc.T("采样平均"),average));
        return Panel("",summary);
    }

    static (bool HasData, decimal Used) MonthTraffic(Dictionary<DateTime,DailyBucket> days, DateTime now)
    {
        DateTime first = new(now.Year,now.Month,1);
        bool found = false;
        decimal total = 0;
        foreach (var (date, sample) in days)
        {
            if (date < first || date > now.Date) continue;
            total += sample.Value;
            found = true;
        }
        return (found,total);
    }

    UIElement MonthlyBudget()
    {
        const string key = "TrafficBudgetGB";
        const int max = 1000000;
        var (recorded, used) = MonthTraffic(calendarDays,DateTime.Today);
        int Limit() => Math.Clamp(Opt(key), 0, max);
        var edit = new Button();
        var fly = new Flyout();
        edit.Flyout = fly;
        var usedLabel = Text("",14,true);
        var progress = new ProgressBar { Minimum=0, Maximum=100, Height=5 };
        var state = HeatmapNote("",Sub);
        var heading = Text(Loc.English ? "This month" : "本月流量",16,true);
        void Update()
        {
            int limit = Limit();
            decimal budget = limit * 1073741824m;
            bool active = limit > 0 && recorded;
            bool reached = active && used >= budget;
            edit.Content = limit > 0 ? (Loc.English ? "Edit budget" : "修改额度") : (Loc.English ? "Set budget" : "设置月额度");
            usedLabel.Text = !recorded ? "—" : limit > 0 ? $"{BytesLabel(used)}  /  {limit:N0} GB" : BytesLabel(used);
            progress.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            state.Visibility = active || !recorded ? Visibility.Visible : Visibility.Collapsed;
            progress.Value = active ? (double)Math.Min(100m,used * 100m / budget) : 0;
            string color = reached ? (Dark ? "FFC37A" : "AC4F00") : Accent;
            progress.Foreground = Brush(color);
            state.Foreground = Brush(reached ? color : Sub);
            state.Text = !recorded ? (Loc.English ? "No samples this month." : "本月暂无采样。")
                : reached ? (Loc.English ? "Monthly budget reached" : "已达到本月额度")
                : (Loc.English ? $"{BytesLabel(budget-used)} remaining" : $"本月还剩 {BytesLabel(budget-used)}");
        }
        fly.Opening += (_,_) =>
        {
            var number = new NumberBox
            {
                Minimum = 0, Maximum = max, Value = Limit(), SmallChange = 1, LargeChange = 10,
                Header = Loc.English ? "Monthly traffic budget (GB)" : "每月流量额度（GB）",
                SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline
            };
            var box = Col(11);
            box.Width = Math.Clamp(root.ActualWidth-110,200,278);
            box.Children.Add(number);
            box.Children.Add(HeatmapNote(Loc.English
                ? "Shown here for this month’s downloads and uploads. Set to 0 to turn off."
                : "按本月网卡收发总量计算，达到额度时在此提示。设为 0 关闭。", Sub));
            box.Children.Add(Btn(Loc.English ? "Save" : "保存", () =>
            {
                if (moving || closed || !double.IsFinite(number.Value)) return;
                int requested = (int)Math.Clamp(Math.Round(number.Value,MidpointRounding.AwayFromZero),0,max);
                Save(key,requested);
                Update();
                fly.Hide();
            },true));
            fly.Content = box;
        };
        Update();
        var info = Col(5);
        info.Children.Add(heading);
        info.Children.Add(usedLabel);
        return Panel("",Pair(info,edit),progress,state);
    }

    sealed record NetworkDevice(string Name,long Speed,long Dropped,long Received,long Sent);
    sealed record NetworkStatus(string Type, byte? Signal, NetworkDevice[] Interfaces);
    static NetworkStatus CurrentNetwork()
    {
        string kind = "";
        byte? bars = null;
        try
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();
            if (profile != null)
            {
                kind = profile.IsWlanConnectionProfile ? "Wi-Fi" : profile.IsWwanConnectionProfile ? "WWAN" :
                    profile.NetworkAdapter?.IanaInterfaceType == 6 ? "Ethernet" : "";
                bars = profile.GetSignalBars();
            }
        }
        catch (Exception) { }
        var devices = new List<NetworkDevice>();
        try
        {
            foreach (var a in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (a.OperationalStatus != OperationalStatus.Up || a.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                try
                {
                    var v = a.GetIPStatistics();
                    devices.Add(new(a.Name, a.Speed, v.IncomingPacketsDiscarded, v.BytesReceived, v.BytesSent));
                    if (devices.Count == 8) break;
                }
                catch (NetworkInformationException) { }
            }
        }
        catch (Exception) { }
        return new(kind,bars,devices.ToArray());
    }
    UIElement NetworkDiagnostics(NetworkStatus? fixture = null)
    {
        var section = Col(14);
        var summary = new Border();
        var adapters = new Border();
        section.Children.Add(summary);
        section.Children.Add(Panel(Loc.English ? "Network tests" : "即时测速",NetworkTools()));
        section.Children.Add(adapters);
        void Present(NetworkStatus status)
        {
            var caption = Loc.English ? "Current connection" : "当前连接";
            string details = status.Type;
            if (status.Signal.HasValue) details += (details.Length > 0 ? "   ·   " : "") + $"{Loc.T("当前信号")} {status.Signal.Value}/5";
            if (details == "") details = status.Interfaces.Length == 0 ? "—" :
                (Loc.English ? $"{status.Interfaces.Length} adapters" : $"{status.Interfaces.Length} 个活动接口");
            summary.Child = Panel("", Pair(Text(caption,16,true), Text(details,14,true,Accent)));
            var group = Col(10);
            foreach (var adapter in status.Interfaces)
            {
                var body = Col();
                body.Children.Add(Kv(Loc.T("接口累计接收"),BytesLabel(adapter.Received)));
                body.Children.Add(Kv(Loc.English ? "Cumulative sent" : "接口累计发送",BytesLabel(adapter.Sent)));
                body.Children.Add(Kv(Loc.T("接口丢弃包"),adapter.Dropped.ToString("N0")));
                var name = Text(adapter.Name,14,true);
                ToolTipService.SetToolTip(name,adapter.Name);
                string speed = adapter.Speed > 0 ? $"{adapter.Speed/1000000:N0} Mbps" : "—";
                var expand = new Expander { Header = Pair(name,Text(speed,13,false,Sub)),Content = body,
                    HorizontalAlignment=HorizontalAlignment.Stretch, HorizontalContentAlignment=HorizontalAlignment.Stretch };
                ToolTipService.SetToolTip(expand,Loc.T("连接速率"));
                group.Children.Add(expand);
            }
            if (status.Interfaces.Length != 0) adapters.Child = Panel(Loc.English ? "Active adapters" : "活动网络接口",group);
        }
        if (fixture != null) Present(fixture);
        else if (!test)
        {
            int token = version;
            summary.Child = Panel("",Text(Loc.English ? "Current connection" : "当前连接",16,true));
            async void Load(object sender, RoutedEventArgs args)
            {
                section.Loaded -= Load;
                var status = await Task.Run(CurrentNetwork);
                if (closed || moving || token != version || !section.IsLoaded) return;
                Present(status);
            }
            section.Loaded += Load;
        }
        else Present(new("", null, []));
        return section;
    }
}
