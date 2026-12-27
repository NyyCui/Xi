using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Xi;

public partial class App
{
    CancellationTokenSource? readingHealth;
    readonly SemaphoreSlim healthReader = new(1, 1);
    bool healthOpening;

    async void Health()
    {
        var host = AsyncSection();
        if (host.Children.Count == 0) host.Children.Add(Skeleton());
        int revision = version;
        long from = From, until = To;
        readingHealth?.Cancel();
        using var lifetime = new CancellationTokenSource();
        readingHealth = lifetime;
        var token = lifetime.Token;
        bool Current() => !closed && !moving && page == 8 && revision == version && !token.IsCancellationRequested;
        void Leave(object sender, RoutedEventArgs args)
        {
            // A manual refresh detaches and reattaches this same host.
            if (!Current() || !ReferenceEquals(asyncSection,host)) lifetime.Cancel();
        }
        host.Unloaded += Leave;
        StartLoading();
        try
        {
            var log = new HealthLog();
            await healthReader.WaitAsync(token);
            try { await Task.Run(() => log.Windows(from,until,token),token); }
            finally { healthReader.Release(); }
            if (!Current()) return;
            try
            {
                await DetailQuery(reader => { log.LocalEvents(reader,from,until,token); return true; }, token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.Warnings.Add(Loc.T("汐的负载记录未能完整读取"));
            }
            if (!Current()) return;
            var result = await Task.Run(() => (log.Timeline(),log.Ranking()),token);
            if (!Current()) return;
            var panel = HealthPanel(result.Item1,result.Item2,log.Warnings);
            host.Children.Clear();
            host.Children.Add(panel);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!Current()) return;
            host.Children.Clear();
            host.Children.Add(Panel(Loc.T("系统诊断暂时不可用"),Btn(Loc.T("重试"),Refresh)));
        }
        finally
        {
            host.Unloaded -= Leave;
            if (readingHealth == lifetime) readingHealth = null;
            if (Current()) StopLoading();
        }
    }

    string HealthAmber => Dark ? "FFBF77" : "A0520A";
    string HealthRed => Dark ? "FF9895" : "BE3D46";
    string HealthViolet => Dark ? "C2B1FF" : "7247C0";
    string HealthColor(HealthItem item) => item.Failure || item.Kind == HealthKind.Crash ? HealthRed :
        item.Load ? HealthViolet : item.Alert ? HealthAmber : Accent;

    static string HealthGlyph(HealthKind kind) => kind switch
    {
        HealthKind.Boot or HealthKind.Stop or HealthKind.ShutdownRequest => "\uE7E8",
        HealthKind.Resume => "\uE706", HealthKind.Sleep => "\uE708",
        HealthKind.Cpu or HealthKind.Ram => "\uE9D9",
        HealthKind.Crash or HealthKind.Hang => "\uECAA",
        HealthKind.Update or HealthKind.UpdateFailed => "\uE895",
        _ => "\uE7BA"
    };

    static void StretchHealthRow(Button button)
    {
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Padding = new Thickness(7, 7, 7, 7);
    }

    StackPanel HealthPanel(HealthIncident[] rows, HealthRank[] ranks, List<string> warnings)
    {
        var panel = Col(12);
        if (warnings.Count > 0)
            panel.Children.Add(Panel("",Leading(Icon("\uE7BA",17,HealthAmber),
                HeatmapNote(Loc.T("统计不完整。") + string.Join(Loc.English ? ". " : "，",warnings) + (Loc.English ? "." : "。"),Sub))));

        UIElement Summary(string title, int value, HealthKind kind)
        {
            string color = value == 0 ? Sub : kind switch
            {
                HealthKind.Hang => HealthAmber, HealthKind.Cpu => HealthViolet, _ => HealthRed
            };
            var label = Text(title,13,false,Sub);
            label.TextWrapping = TextWrapping.Wrap;
            return Panel("", Leading(Icon(HealthGlyph(kind),15,color),label),
                Text(value.ToString("N0"),22,true));
        }
        panel.Children.Add(Columns([
            Summary(Loc.T("应用崩溃"),ranks.Sum(x => x.Crashes),HealthKind.Crash),
            Summary(Loc.T("应用无响应"),ranks.Sum(x => x.Hangs),HealthKind.Hang),
            Summary(Loc.T("异常重启"),rows.Count(x => x.Main.Failure),HealthKind.Restart),
            Summary(Loc.T("负载提醒"),rows.Count(x => x.Main.Load),HealthKind.Cpu)
        ],4));

        var list = Col(1);
        var filters = new ComboBox { MinWidth = 0, Width = Loc.English ? 150 : tiny ? 106 : 132 };
        string[] labels = [Loc.T("全部事件"),Loc.T("仅看异常"),Loc.T("应用异常"),Loc.T("负载提醒"),Loc.T("开关机"),Loc.T("睡眠与唤醒"),Loc.T("系统更新"),Loc.T("系统错误")];
        foreach (string label in labels) filters.Items.Add(label);
        filters.SelectedIndex = 0;
        AutomationProperties.SetName(filters,Loc.T("筛选系统事件"));
        var heading = Text(Loc.T("事件时间线"),16,true);
        var selected = Text("",13,true,Accent);
        var clear = Flat(Icon("\uE711",12),() => { filters.SelectedIndex = 0; },Loc.T("清除应用筛选"));
        var tag = Pair(selected,clear);
        tag.Visibility = Visibility.Collapsed;
        var counter = Text("",12,false,Sub);
        int offset = 0;
        const int step = 8;
        HealthIncident[] visible = rows;
        Button earlier = null!, later = null!;
        StackPanel nav = null!;
        earlier = Flat(Icon("\uE76C",12),() => { offset += step; Draw(); },Loc.T("查看更早的事件"));
        later = Flat(Icon("\uE76B",12),() => { offset -= step; Draw(); },Loc.T("查看更新的事件"));
        nav = Row(later,earlier);
        var line = new Border { Height = 1, Background = Brush(DetailLine) };
        var timeline = (FrameworkElement)(tiny && Loc.English
            ? Panel("",heading,filters,tag,line,list,Pair(counter,nav))
            : Panel("",Pair(heading,filters),tag,line,list,Pair(counter,nav)));

        void Draw()
        {
            int total = visible.Length;
            offset = Math.Clamp(offset,0,Math.Max(0,total - 1));
            list.Children.Clear();
            if (total == 0) list.Children.Add(HeatmapNote(Loc.T("没有匹配的事件"),Sub));
            long day = -1;
            foreach (var row in visible.Skip(offset).Take(step))
            {
                var item = row.Main;
                var local = Local(item.Time);
                if (local.Date.Ticks != day)
                {
                    day = local.Date.Ticks;
                    var date = Text(local.ToString(Loc.T("MM 月 dd 日"),Loc.Culture),12,true,Sub);
                    date.Margin = new Thickness(6,5,0,2);
                    list.Children.Add(date);
                }
                string name = item.Product is { } product ? product.Title + " · " + item.Label : item.Label;
                var title = Col(2);
                title.Children.Add(Text(name,14,true));
                string caption = item.Load ? (Loc.English ? Loc.Event(item.Detail) : item.Detail.Replace("持续高负载 · ","")) : item.Origin;
                if (row.Reports.Count > 1) caption += (Loc.English ? $"  ·  {row.Reports.Count} reports" : $"  ·  已合并 {row.Reports.Count} 条");
                var source = Text(caption,12,false,Sub);
                source.TextWrapping = TextWrapping.Wrap;
                title.Children.Add(source);
                var stamp = Text(local.ToString("HH:mm:ss"),12,false,Sub);
                var body = Leading(stamp,Leading(Icon(HealthGlyph(item.Kind),16,HealthColor(item)),title));
                var button = Flat(Pair(body,Icon("\uE76C",11,Sub)),() => HealthDetail(row),
                    (Loc.English ? $"{local:MM-dd HH:mm:ss}  {name}, view details and nearby performance snapshots" : $"{local:MM-dd HH:mm:ss}  {name}，查看事件详情和附近的性能快照"));
                StretchHealthRow(button);
                list.Children.Add(button);
            }
            counter.Text = total > step ? $"{offset+1:N0} – {Math.Min(total,offset+step):N0} / {total:N0}" : (Loc.English ? $"Events  ·  {total:N0}" : $"共 {total:N0} 项");
            earlier.IsEnabled = offset + step < total;
            later.IsEnabled = offset > 0;
            nav.Visibility = total > step ? Visibility.Visible : Visibility.Collapsed;
        }

        void Filter(Software? app)
        {
            bool Match(HealthItem i) => app != null ? string.Equals(i.Product?.Key,app.Key,StringComparison.OrdinalIgnoreCase) :
                filters.SelectedIndex switch
                {
                    1 => i.Alert, 2 => i.Product != null, 3 => i.Load,
                    4 => i.Failure || i.Kind is HealthKind.Boot or HealthKind.Stop or HealthKind.ShutdownRequest,
                    5 => i.Kind is HealthKind.Sleep or HealthKind.Resume,
                    6 => i.Kind is HealthKind.Update or HealthKind.UpdateFailed,
                    7 => i.Kind == HealthKind.SystemError, _ => true
                };
            selected.Text = app?.Title ?? "";
            tag.Visibility = app != null ? Visibility.Visible : Visibility.Collapsed;
            visible = rows.Where(r => Match(r.Main)).ToArray();
            offset = 0;
            Draw();
        }
        filters.SelectionChanged += (_,_) => { if (filters.SelectedIndex >= 0) Filter(null); };
        Draw();

        if (ranks.Length == 0)
        {
            panel.Children.Add(timeline);
        }
        else
        {
            var rank = HealthRanking(ranks, app =>
            {
                filters.SelectedIndex = -1;
                filters.PlaceholderText = Loc.T("应用筛选");
                Filter(app);
                if (narrow) heading.StartBringIntoView();
            });
            if (narrow)
            {
                panel.Children.Add(rank);
                panel.Children.Add(timeline);
            }
            else
            {
                var grid = new Grid {ColumnSpacing = 12};
                grid.ColumnDefinitions.Add(new() {Width = new GridLength(2,GridUnitType.Star)});
                grid.ColumnDefinitions.Add(new() {Width = new GridLength(3,GridUnitType.Star)});
                Grid.SetColumn(timeline,1);
                grid.Children.Add(rank);
                grid.Children.Add(timeline);
                panel.Children.Add(grid);
            }
        }
        ToolTipService.SetToolTip(heading,Loc.T("来自 Windows 事件日志和汐的负载提醒。选择事件可查看前后 5 分钟的性能快照。"));
        return panel;
    }

    FrameworkElement HealthRanking(HealthRank[] ranks, Action<Software> select)
    {
        int pos = 0, pageSize = narrow ? 3 : 6;
        var entries = Col(3);
        var count = Text("",12,false,Sub);
        Button prev = null!, next = null!;
        prev = Flat(Icon("\uE76B",12),() => { pos -= pageSize; Draw(); },Loc.T("上一页应用"));
        next = Flat(Icon("\uE76C",12),() => { pos += pageSize; Draw(); },Loc.T("下一页应用"));
        var navi = Row(prev,next);
        navi.Visibility = ranks.Length > pageSize ? Visibility.Visible : Visibility.Collapsed;
        void Draw()
        {
            entries.Children.Clear();
            foreach (var item in ranks.Skip(pos).Take(pageSize))
            {
                var row = Col(6);
                row.Children.Add(Pair(Text(item.Product.Title,14,true),Text((Loc.English ? $"{item.Total:N0}" : $"{item.Total:N0} 次"),13,true)));
                var bar = new Grid { Height = 5, CornerRadius = new CornerRadius(2.5), Background = Brush(DetailLine) };
                foreach (var value in new[] { item.Crashes, item.Hangs, ranks[0].Total - item.Total })
                    bar.ColumnDefinitions.Add(new() { Width = new GridLength(value,GridUnitType.Star) });
                bar.Children.Add(new Border {Background=Brush(HealthRed)});
                var hang = new Border {Background=Brush(HealthAmber)};
                Grid.SetColumn(hang,1);
                bar.Children.Add(hang);
                row.Children.Add(bar);
                row.Children.Add(Text((Loc.English ? $"Crashes {item.Crashes:N0}  ·  Hangs {item.Hangs:N0}" : $"崩溃 {item.Crashes:N0}  ·  无响应 {item.Hangs:N0}"),12,false,Sub));
                var button = Flat(row,() => select(item.Product),(Loc.English ? "Show " + Loc.Count(item.Total, "issue", "issues") + " for " + item.Product.Title : $"筛选 {item.Product.Title} 的 {item.Total} 条异常"));
                StretchHealthRow(button);
                entries.Children.Add(button);
            }
            count.Text = ranks.Length > pageSize ? (Loc.English ? $"{pos+1} – {Math.Min(pos+pageSize,ranks.Length)} / {ranks.Length}" : $"{pos+1} – {Math.Min(pos+pageSize,ranks.Length)} / {ranks.Length} 款") : (Loc.English ? $"Apps  ·  {ranks.Length}" : $"共 {ranks.Length} 款应用");
            prev.IsEnabled = pos > 0;
            next.IsEnabled = pos + pageSize < ranks.Length;
        }
        Draw();
        var card = (FrameworkElement)Panel(Loc.T("应用异常排行"),entries,Pair(count,navi));
        card.VerticalAlignment = VerticalAlignment.Top;
        return card;
    }
}
