using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Xi;

public partial class App
{
    // Only retain the displayed result for relayout. An explicit tab selection
    // or refresh starts a new query. Never write Windows attribution to SQLite.
    sealed record TrafficSnapshot(DateTime From,DateTime End,DateTime Until,bool English,string Directory,TrafficReport Data);
    TrafficSnapshot? trafficView;

    UIElement NetworkApps(bool refresh, TrafficReport? fixture = null)
    {
        var from = start;
        var through = end;
        bool english = Loc.English;
        int stamp = version;
        string folder = dir;
        var section = Col(12);
        var title = Text(english ? "Current network" : "当前网络",16,true);
        var periodLabel = HeatmapNote("",Sub);
        var labels = Col(3);
        labels.Children.Add(title);
        labels.Children.Add(periodLabel);
        var reload = new Button { Content = english ? "Query" : "查询" };
        var bar = new ProgressBar { Height = 2, Visibility=Visibility.Collapsed };
        var notice = HeatmapNote("",Sub);
        var target = new Border();
        section.Children.Add(Pair(labels,reload));
        section.Children.Add(bar);
        section.Children.Add(notice);
        section.Children.Add(target);

        DateTime Until() => through < DateTime.Now ? through : DateTime.Now;
        void Caption(DateTime until) => periodLabel.Text = "Windows  ·  " + TrafficWindow(from,until);
        Caption(Until());
        bool valid = false;
        void Apply(TrafficReport report, DateTime at)
        {
            Caption(at);
            valid = report.Notice == null;
            reload.Content = valid ? (english ? "Refresh" : "刷新") : (english ? "Retry" : "重试");
            notice.Text = report.Notice ?? Loc.T("来自 Windows 网络历史，统计范围可能与汐的采样不同。");
            target.Child = valid ? TrafficBody(report,tiny ? 340 : narrow ? 510 : 720,inline:true) : null;
        }

        CancellationTokenSource? running = null;
        section.Unloaded += (_,_) =>
        {
            running?.Cancel();
            if (page!=5 || networkTab!=1 || moving || closed) trafficView=null;
        };
        async Task Read()
        {
            if (running != null || !section.IsLoaded || closed || moving || stamp != version || networkTab != 1) return;
            var until = Until();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            running = timeout;
            reload.IsEnabled = false;
            if (!valid) notice.Text = Loc.T("正在读取流量记录…");
            bar.Visibility = Visibility.Visible;
            bar.IsIndeterminate = motion;
            if (!motion) bar.Value=50;
            try
            {
                var report = await Task.Run(()=>TrafficReport.Read(from,until,catalog,timeout.Token));
                if (!section.IsLoaded || closed || moving || stamp!=version || networkTab!=1 ||
                    from!=start || through!=end || folder!=dir || english!=Loc.English) return;
                if (report.Notice != null && valid)
                {
                    notice.Text = report.Notice + (english ? " Showing previous results." : " 已保留上次结果。");
                    return;
                }
                if (report.Notice == null) trafficView = new(from,through,until,english,folder,report);
                Apply(report,until);
            }
            catch (Exception)
            {
                if (!closed && !moving && stamp==version && section.IsLoaded)
                    notice.Text = Loc.T("暂时无法显示流量记录，请稍后重试。");
            }
            finally
            {
                running = null;
                bar.IsIndeterminate = false;
                bar.Visibility = Visibility.Collapsed;
                reload.IsEnabled = true;
            }
        }

        reload.Click += async (_,_) => await Read();
        if (fixture != null) Apply(fixture,Until());
        else
        {
            bool changed = trafficView is { } previous && (previous.From != from || previous.End != through);
            if (trafficView is { } cached && !changed && cached.English == english && cached.Directory == folder)
                Apply(cached.Data,cached.Until);
            else notice.Text = english ? "Query Windows for app traffic on this network." : "从 Windows 查询本网络在所选时段的应用流量。";

            if (!test && (refresh || changed))
            {
                async void Loaded(object sender, RoutedEventArgs args)
                {
                    section.Loaded -= Loaded;
                    await Read();
                }
                section.Loaded += Loaded;
            }
        }
        return Panel("",section);
    }
}
