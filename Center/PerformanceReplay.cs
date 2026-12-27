using Microsoft.Data.Sqlite;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Xi;

public partial class App
{
    // A dialog may close or be folded while the icon catalog is resolving names.
    // Serialize only the SQLite reads; migration waits for the last queued reader.
    Task detailReadTail = Task.CompletedTask;
    Task<T> DetailQuery<T>(Func<SqliteConnection,T> read, CancellationToken cancel = default)
    {
        static async Task Finish(Task job)
        {
            try { await job.ConfigureAwait(false); }
            catch (Exception) { /* The requesting view handles its own read error. */ }
        }
        string folder = dir;
        var previous = detailReadTail;
        var job = Task.Run(async () =>
        {
            // Even a canceled request must stay behind the preceding reader
            // so that a storage migration cannot race that open connection.
            await previous.ConfigureAwait(false);
            cancel.ThrowIfCancellationRequested();
            using var reader = OpenReader(folder);
            return read(reader);
        });
        // Keep the completion signal, not the last result and all its app data.
        detailReadTail = Finish(job);
        return job;
    }

    static string ReplayHelp => Loc.T("每 5 分钟采样，高负载时更频繁。最多保留 30 天、50 万条进程记录。");
    UIElement ReplayPanel()
    {
        bool appsOn = Opt("Apps",1) != 0;
        var toggle = new ToggleSwitch {
            IsOn = Opt("Replay") != 0, IsEnabled = appsOn || Opt("Replay") != 0,
            OnContent = Loc.T("开"), OffContent = Loc.T("关"), MinWidth = 85
        };
        AutomationProperties.SetName(toggle,Loc.T("记录性能回溯"));
        var note = HeatmapNote("", Sub);
        void Explain()
        {
            note.Text = !appsOn ? Loc.T("先在设置中开启「前台应用与进程」。") :
                toggle.IsOn ? Loc.T("点选日曲线，查看当时的应用排行。") :
                Loc.T("本机保存进程名称、路径及资源占用。");
        }
        Explain();
        toggle.Toggled += (_,_) =>
        {
            if ((Opt("Replay") != 0) != toggle.IsOn) Save("Replay", toggle.IsOn ? 1 : 0);
            toggle.IsOn = Opt("Replay") != 0;
            toggle.IsEnabled = appsOn || toggle.IsOn;
            Explain();
        };
        var link = Flat(Text(Loc.T("最近快照  ›"),13,true,Accent), RecentReplay,Loc.T("查看所选时段最近的应用排行"));
        var label = Col(2);
        label.Children.Add(Text(Loc.T("性能回溯"),15,true));
        label.Children.Add(note);
        ToolTipService.SetToolTip(label,ReplayHelp);
        AutomationProperties.SetHelpText(toggle,ReplayHelp);
        var title = Leading(Icon("\uE81C",19,Accent),label);
        return tiny ? Panel("",title,Pair(link,toggle)) : Panel("",Pair(title,Row(link,toggle)));
    }

    bool replayPending;
    async void RecentReplay()
    {
        if (closed || moving || openDialog != null || replayPending) return;
        int revision = version;
        long from = From, until = To;
        replayPending = true;
        try
        {
            var points = await DetailQuery(reader => ReplayStore.Points(reader,from,until,24));
            if (closed || moving || revision != version || openDialog != null) return;
            if (points.Count == 0)
            {
                Info(Loc.T("性能回溯"), HeatmapNote(Loc.T("所选时段暂无快照。"), Sub));
                return;
            }
            Info(Loc.T("性能回溯"), ReplayView(points, false, true), "\uE81C");
        }
        catch (Exception) { if (!closed && !moving && revision == version) Info(Loc.T("性能回溯"),Text(Loc.T("快照读取失败，请稍后重试。"))); }
        finally { replayPending = false; }
    }

    static string Trigger(ReplayPoint p) => p.Reason switch
    {
        1 => Loc.T("CPU 高负载"), 2 => Loc.T("高内存"), 3 => Loc.T("CPU 与内存高负载"), _ => Loc.T("定时")
    };

    UIElement ReplayView(IReadOnlyList<ReplayPoint> points, bool memory, bool dates = false)
    {
        var host = Col(9);
        if (dates) host.MinHeight = Math.Min(345,Math.Max(0,root.ActualHeight-205));
        var stamp = new ComboBox { MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var p in points)
        {
            var when = Local(p.Stamp);
            string format = dates ? "MM-dd HH:mm:ss" : "HH:mm:ss";
            if (TimeZoneInfo.Local.IsAmbiguousTime(when)) format += " zzz";
            stamp.Items.Add(when.ToString(format) + "   ·   " + Trigger(p));
        }
        stamp.SelectedIndex = 0;
        AutomationProperties.SetName(stamp,Loc.T("选择快照时间"));
        var ranks = Col(4);
        var caption = HeatmapNote("",Sub);
        var cpu = new Button { Content = "CPU" };
        var ram = new Button { Content = tiny && Loc.English ? "RAM" : Loc.T("内存") };
        var read = new Button { Content = Loc.T("读取") };
        var write = new Button { Content = Loc.T("写入") };
        Button[] buttons = [cpu,ram,read,write];
        var sort = Row(cpu,ram,read,write);
        sort.Spacing = 4;
        List<ReplayGroup>? rows = null;
        ReplayPoint selected = points[0];
        int preference = memory ? 1 : 0;
        for (int i=0;i<buttons.Length;i++)
        {
            var slot = i;
            buttons[i].MinWidth = 0;
            if (slot >= 2) ToolTipService.SetToolTip(buttons[i],Loc.T("进程 I/O 包含文件、网络和设备读写。"));
            buttons[i].Padding = tiny ? new Thickness(5,4,5,5) : new Thickness(9,4,9,5);
            buttons[i].Click += (_,_) => { preference = slot; Render(); };
        }
        host.Children.Add(stamp);
        host.Children.Add(sort);
        host.Children.Add(caption);
        host.Children.Add(ranks);
        int request = 0;
        CancellationTokenSource? pending = null;
        void Render()
        {
            bool io = rows is {Count: > 0} && rows.All(g => g.ReadBytes.HasValue && g.WrittenBytes.HasValue);
            int metric = preference > 1 && !io ? 0 : preference;
            read.IsEnabled = write.IsEnabled = io;
            for(int i=0;i<buttons.Length;i++)
                buttons[i].Style = (Style)Resources[metric == i ? "AccentButtonStyle" : "DefaultButtonStyle"];
            string span = (Loc.English ? $"{selected.SpanMs / 1000d:0.#} s" : $"{selected.SpanMs / 1000d:0.#} 秒");
            caption.Text = metric > 1 ? (Loc.English ? $"Process I/O over the preceding {span}" : $"采样前 {span}的进程读写量") :
                (Loc.English ? $"CPU average over {span}  ·  Memory at sample time" : $"CPU 取前 {span}均值  ·  内存取采样时工作集") +
                (rows is {Count: > 0} && !io ? Loc.T("  ·  无读写数据") : "");
            if (rows == null) return;
            ranks.Children.Clear();
            if (rows.Count == 0) { ranks.Children.Add(Empty(Loc.T("快照已过期或已清理。"))); return; }
            double Score(ReplayGroup g) => metric switch { 1=>g.Ram,2=>g.ReadBytes??0,3=>g.WrittenBytes??0,_=>g.Cpu };
            var sorted = rows.OrderByDescending(Score).ToList();
            double max = metric == 0 ? 100 : Score(sorted[0]);
            if (!tiny)
            {
                var titles = Pair(Text(Loc.T("应用"),12,false,Sub), metric > 1 ?
                    ReplayValues(Loc.T("读取"),Loc.T("写入"),metric == 3,true,true) : ReplayValues("CPU",Loc.T("内存"),metric == 1,true));
                titles.Margin = new Thickness(6,3,30,0);
                ranks.Children.Add(titles);
            }
            ranks.Children.Add(Batch(sorted, 5, (g,_) => ReplayRow(g,metric,max > 0 ? Score(g)/max : 0)));
        }
        async void Read()
        {
            if (stamp.SelectedIndex < 0 || !host.IsLoaded || moving || closed) return;
            int token = ++request;
            pending?.Cancel();
            using var lifetime = new CancellationTokenSource();
            pending = lifetime;
            var point = selected = points[stamp.SelectedIndex];
            rows = null;
            Render();
            // A short read should replace rows in one frame without flashing a loading label.
            ranks.MinHeight = ranks.ActualHeight;
            ranks.IsHitTestVisible = false;
            try
            {
                bool order = preference == 1;
                var query = DetailQuery(reader => ReplayStore.Read(reader,point,catalog,order), lifetime.Token);
                if (await Task.WhenAny(query,Task.Delay(180)) != query &&
                    !closed && !moving && !dismissingDialog && token == request && host.IsLoaded)
                {
                    ranks.Children.Clear();
                    ranks.Children.Add(Text(Loc.T("正在读取应用排行…"),12,false,Sub));
                }
                var result = await query;
                if (closed || moving || dismissingDialog || token != request || !host.IsLoaded) return;
                ranks.MinHeight = 0;
                ranks.IsHitTestVisible = true;
                rows = result;
                Render();
            }
            catch (Exception)
            {
                if (closed || moving || dismissingDialog || token != request || !host.IsLoaded) return;
                ranks.MinHeight = 0;
                ranks.IsHitTestVisible = true;
                ranks.Children.Clear();
                ranks.Children.Add(HeatmapNote(Loc.T("快照暂时不可用，请重新打开。"),Sub));
            }
            finally { if (pending == lifetime) pending = null; }
        }
        stamp.SelectionChanged += (_,_) => Read();
        host.Loaded += (_,_) => Read();
        host.Unloaded += (_,_) => { ++request; pending?.Cancel(); };
        return host;
    }

    UIElement ReplayValues(string cpu,string ram,bool memory,bool heading = false,bool io = false)
    {
        var numbers = Row();
        numbers.Spacing = 8;
        void Field(string text,double width,bool selected)
        {
            var value = Text(text,12,selected && !heading,selected ? LevelInk(memory ? 1 : 0) : Sub);
            value.Width = width;
            value.TextAlignment = TextAlignment.Right;
            numbers.Children.Add(value);
        }
        Field(cpu,io ? 79 : 54,!memory);
        Field(ram,79,memory);
        return numbers;
    }

    UIElement ReplayRow(ReplayGroup g, int metric, double fraction)
    {
        bool memory = metric == 1, io = metric > 1;
        static string Percent(double value) => value is > 0 and < .1 ? "<0.1%" : $"{value:F1}%";
        string Values(double cpu,long ram) =>
            memory ? $"{Size(ram)}  ·  {Percent(cpu)}" : $"{Percent(cpu)}  ·  {Size(ram)}";
        string state = g.Foreground ? Loc.T("前台") : Loc.T("后台");
        string ink = LevelInk(metric is 1 or 3 ? 1 : 0);
        var title = Col(4);
        var name = Text(g.Product.Title,13,true);
        ToolTipService.SetToolTip(name, g.Product.Title);
        var label = Text(state,11,g.Foreground,g.Foreground ? Accent : Sub);
        title.Children.Add(Pair(name,label));
        title.Children.Add(Meter(fraction,ink,4));
        var summary = io ? (Loc.English ? $"Read {Size(g.ReadBytes??0)}  ·  Write {Size(g.WrittenBytes??0)}" : $"读 {Size(g.ReadBytes??0)}  ·  写 {Size(g.WrittenBytes??0)}") : Values(g.Cpu,g.Ram);
        var value = tiny ? Text(summary,12,true,ink) : io ?
            ReplayValues(Size(g.ReadBytes??0),Size(g.WrittenBytes??0),metric == 3,false,true) :
            ReplayValues(Percent(g.Cpu),Size(g.Ram),memory);
        FrameworkElement line = tiny ? title : Pair(title,value);
        if (tiny) title.Children.Add(value);
        var head = Leading(SoftwareIcon(g.Product.Path,g.Product.Title,26,true),line);
        return Disclosure(head, g.Product.Title + " · " + summary, () =>
        {
            var members = g.Members.OrderByDescending(p => metric switch {
                1 => (double)p.Ram,2 => p.ReadBytes??0,3 => p.WrittenBytes??0,_ => p.Cpu }).ToList();
            return Batch(members,8,(p,_) =>
            {
                var item = Col(2);
                var exe = Text(p.Exe,12,true);
                ToolTipService.SetToolTip(exe,p.Exe);
                string id = p.Pid > 0 ? $"PID {p.Pid}" : Loc.T("其余进程合计");
                item.Children.Add(Pair(exe,Text(id + (p.Foreground ? Loc.T(" · 前台") : ""),11,false,Sub)));
                item.Children.Add(Text((Loc.English ? $"CPU {Percent(p.Cpu)}    Memory {Size(p.Ram)}" : $"CPU {Percent(p.Cpu)}    内存 {Size(p.Ram)}"),12,false,Sub));
                if (p.ReadBytes is long rd && p.WrittenBytes is long wr)
                {
                    item.Children.Add(HeatmapNote((Loc.English ? $"Read {Size(rd)}   ·   Write {Size(wr)}" : $"本次读取 {Size(rd)}   ·   写入 {Size(wr)}"),Sub));
                    item.Children.Add(HeatmapNote((Loc.English ? $"Total CPU {Time(p.CpuMs??0)}   ·   Read {Size(p.TotalRead??0)}   ·   Write {Size(p.TotalWritten??0)}" : $"进程累计 CPU {Time(p.CpuMs??0)}   ·   读 {Size(p.TotalRead??0)}   ·   写 {Size(p.TotalWritten??0)}"),Sub));
                }
                return item;
            });
        });
    }

    async void ReplayMinutes(string slot,string title,string exact,bool memory,List<object[]> values,long from,long until)
    {
        if (replayPending) return;
        replayPending = true;
        int revision = version;
        try
        {
            var points = await DetailQuery(reader => ReplayStore.Points(reader,from,until));
            if (closed || moving || revision != version || openDialog != null) return;
            Info(slot, ReplayMinutesBody(title,exact,memory,values,points),"\uE9D9");
        }
        catch (Exception)
        {
            if (!closed && !moving && revision == version)
                Info(slot,Text(Loc.T("读取性能回溯失败，请刷新后重试。")));
        }
        finally { replayPending = false; }
    }

    StackPanel ReplayMinutesBody(string title,string exact,bool memory,List<object[]> values,List<ReplayPoint> points)
    {
        var byMinute = points.ToLookup(p => p.Stamp / 60);
        var minutes = values.Select(x =>
        {
            long t = L(x[0]);
            var sample = new Level(L(x[1]),L(x[2]),L(x[3]),L(x[4]));
            var samples = byMinute[t/60].OrderBy(p => Math.Abs(p.Stamp - sample.At)).ToArray();
            return (Time:t, Value:sample, Points:samples);
        }).ToList();
        var ink = LevelInk(memory ? 1 : 0);
        var body = Col(10);
        if (points.Count != 0) body.Tag = "Xi.Replay";
        body.Children.Add(Pair(Text(title,14,true,ink),Text(exact,13,true)));
        var list = new Border();
        int recorded = minutes.Count(m => m.Points.Length > 0);
        var filter = new ComboBox { MinWidth = 112 };
        filter.Items.Add(Loc.T("时间倒序"));
        filter.Items.Add(Loc.T("峰值优先"));
        if (recorded > 0) filter.Items.Add(Loc.T("仅有快照"));
        filter.SelectedIndex = 0;
        AutomationProperties.SetName(filter,Loc.T("分钟明细排序和筛选"));
        var hint = recorded > 0 ? (Loc.English ? $"{minutes.Count} min sampled  ·  {recorded} min with snapshots" : $"已采样 {minutes.Count} 分钟  ·  {recorded} 分钟有快照") :
            Opt("Replay") == 0 || Opt("Apps",1) == 0 ? Loc.T("暂无快照。可在「资源监控」开启性能回溯。") :
            Loc.T("此时段暂无快照");
        if (tiny && Loc.English)
        {
            body.Children.Add(HeatmapNote(hint,Sub));
            body.Children.Add(filter);
        }
        else body.Children.Add(Pair(HeatmapNote(hint,Sub),filter));
        body.Children.Add(list);
        void Populate()
        {
            var sorted = filter.SelectedIndex switch
            {
                1 => minutes.OrderByDescending(x => x.Value.Peak).ThenByDescending(x => x.Value.Mean).ToList(),
                2 => minutes.Where(x => x.Points.Length > 0).ToList(),
                _ => minutes
            };
            list.Child = Batch(sorted,12,(entry,_) =>
            {
                var (time,sample,shots) = entry;
                DateTime date = Local(time);
                string label = date.ToString(TimeZoneInfo.Local.IsAmbiguousTime(date) ? "HH:mm zzz" : "HH:mm");
                var row = Col(4);
                var name = Text(label,14,true);
                bool has = shots.Length > 0;
                var left = has ? Row(name,Text((Loc.English ? $"{shots.Length} {(shots.Length == 1 ? "snapshot" : "snapshots")}" : $"{shots.Length} 份快照"),11,true,Accent)) : Row(name);
                row.Children.Add(Pair(left,Text((Loc.English ? $"Avg {sample.Mean:F1}%" : $"平均 {sample.Mean:F1}%"),13,true,ink)));
                row.Children.Add(Meter(sample.Mean / 100,ink,3));
                row.Children.Add(HeatmapNote((Loc.English ? $"Peak {sample.Peak}% at {Local(sample.At):HH:mm:ss}  ·  Low {sample.Low}%  ·  Samples {sample.Count}" : $"峰值 {sample.Peak}%（{Local(sample.At):HH:mm:ss}）  最低 {sample.Low}%  ·  {sample.Count} 次采样"),Sub));
                if (has) return Disclosure(row,label+Loc.T(" 应用排行"),() => ReplayView(shots,memory));
                row.Margin = new Thickness(6,7,30,7);
                return row;
            });
        }
        filter.SelectionChanged += (_,_) => Populate();
        Populate();
        return body;
    }
}
