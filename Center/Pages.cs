using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using ToggleButton = Microsoft.UI.Xaml.Controls.Primitives.ToggleButton;
using Microsoft.UI.Xaml.Automation;
using System.Diagnostics;
using Windows.Devices.Power;
using Microsoft.Win32;
using System.Net.NetworkInformation;
using System.Diagnostics.Eventing.Reader;
namespace Xi;

public partial class App
{
    static string Name(object x) => string.IsNullOrEmpty(x.ToString()) ? "未分类" : x.ToString()!;
    const string sums = "coalesce(sum(ms),0),coalesce(sum(k),0),coalesce(sum(l+r+mid),0),coalesce(sum(entries),0)";
    int BinCount => period switch { 0 => 24, 1 => 7, 2 => (end - start).Days, _ => 12 };
    readonly record struct Level(long Sum,long Count,long Low,long Key)
    {
        public double Mean=>Count>0?(double)Sum/Count:0;
        public long Peak=>Key>0?(Key-1)/HistoryIndex.Unit:0;
        public long At=>Key>0?(Peak+1)*HistoryIndex.Unit-Key:0;
        public Level Plus(Level other)=>Count==0 ? other : other.Count==0 ? this :
            new(Sum+other.Sum,Count+other.Count,Math.Min(Low,other.Low),Math.Max(Key,other.Key));
    }
    sealed class MetricSummary
    {
        public int Count;
        public long LastRow, LastEvent;
        public long[]? Link;
        public long Disconnects;
        public readonly Level[,] Levels=new Level[3,31];
        public readonly Level[] Overall=new Level[3];
        public readonly (long Plugged,long Battery)[] Power=new (long,long)[31];
        public Level[] Quarters=[];
        public (long Plugged,long Battery)[] QuarterPower=[];
        public void Record(int series,int i,Level point)
        {
            Levels[series,i]=point;
            Overall[series]=Overall[series].Plus(point);
            Chart[i,series==2?9:series+3]=point.Mean;
        }
        public readonly long[] Totals = new long[11];
        public readonly int[] FreeSamples = new int[31];
        public readonly int[] Samples = new int[31];
        public readonly long[] Peak = new long[3];
        public readonly double[,] Chart = new double[31, 11];
        public long FirstFree, LastFree, Plugged, Battery;
    }
    MetricSummary perf = new();
    // Aggregate each disjoint range on the indexed timestamp. A whole year
    // returns twelve rows instead of a boxed eleven-column array per minute.
    void Read()
    {
        if (page is 0 or 9)
        {
            (downloaded, uploaded, written) = (ledger.Received, ledger.Sent, ledger.Written);
            return;
        }
        if (page is 1 or 5 or 6 or 7)
            perf = ReadMetrics(db,page,period,start,From,To,BinCount, false, default);
    }
    static MetricSummary ReadMetrics(Microsoft.Data.Sqlite.SqliteConnection db,int page,int period,DateTime start,
        long From,long To,int BinCount,bool indexed,CancellationToken cancel)
    {
        var perf=new MetricSummary();
        using var cmd = db.CreateCommand();
        cmd.CommandText="SELECT coalesce(max(rowid),0) FROM metrics";
        perf.LastRow=Convert.ToInt64(cmd.ExecuteScalar());
        if (page==5)
        {
            // The connection details and the bars share the same read snapshot.
            cmd.CommandText="SELECT count(*) FROM sqlite_master WHERE type='table' AND name IN ('link','events')";
            if (Convert.ToInt64(cmd.ExecuteScalar())==2)
            {
                cmd.CommandText="SELECT coalesce(max(rowid),0) FROM events";
                perf.LastEvent=Convert.ToInt64(cmd.ExecuteScalar());
                cmd.CommandText=$"SELECT count(*) FROM events WHERE t>={From} AND t<{To} AND kind='网卡断开'";
                perf.Disconnects=Convert.ToInt64(cmd.ExecuteScalar());
                cmd.CommandText=$"SELECT sum(connected),sum(wireless),sum(ethernet),max(peakRx),max(peakTx) FROM link WHERE t>={From} AND t<{To}";
                using var links=cmd.ExecuteReader();
                if(links.Read() && !links.IsDBNull(0))
                    perf.Link=Enumerable.Range(0,5).Select(i=>links.IsDBNull(i)?0L:links.GetInt64(i)).ToArray();
            }
        }
        bool detailed=!indexed && page is 1 or 7 && HistoryIndex.Detailed(db);
        string Stats(string key)=>HistoryIndex.Stats(key,indexed,detailed);
        string fields = page switch
        {
            1 => Stats("cpu")+","+Stats("ram"),
            5 => "sum(rx),sum(tx),sum(case when rx is not null then elapsed else 0 end)",
            6 => "sum(rd),sum(wr),avg(free),count(free)",
            _ => Stats("battery")+",sum(CASE WHEN ac=1 THEN elapsed END),sum(CASE WHEN ac=0 THEN elapsed END)"
        };
        string cached=page switch
        {
            1=>fields,
            5=>"sum(rx),sum(tx),sum(elapsed)",
            6=>"sum(rd),sum(wr),sum(space)*1.0/sum(free_n),sum(free_n)",
            _=>Stats("battery")+",sum(plugged),sum(drain)"
        };
        string table=period==0?"xi_hour":"xi_day";
        string rows = page==5 ? (indexed ? "sum(net_n)" : "count(rx)") : (indexed ? "sum(n)" : "count(*)");
        cmd.CommandText = indexed ? $"SELECT {rows},{cached} FROM {table} WHERE t >= $lo AND t < $hi" :
            $"SELECT {rows}, {fields} FROM metrics WHERE t >= $lo AND t < $hi";
        var low = cmd.Parameters.AddWithValue("$lo", From);
        var high = cmd.Parameters.AddWithValue("$hi", To);
        cmd.Prepare();
        long lo = From, finish = To;
        var zone = TimeZoneInfo.Local;
        int count = BinCount;
        for (int i = 0; i < count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            DateTime boundary = period switch
            {
                0 => start.AddHours(i + 1),
                3 => start.AddMonths(i + 1),
                _ => start.AddDays(i + 1)
            };
            // Start the repeated local hour at its first occurrence.
            long hi = i == count - 1 ? finish : zone.IsAmbiguousTime(boundary)
                ? new DateTimeOffset(DateTime.SpecifyKind(boundary, DateTimeKind.Unspecified), zone.GetAmbiguousTimeOffsets(boundary).Max()).ToUnixTimeSeconds()
                : new DateTimeOffset(boundary).ToUnixTimeSeconds();
            if (hi <= lo) continue;
            low.Value = lo;
            high.Value = hi;
            lo = hi;
            using var r = cmd.ExecuteReader();
            if (!r.Read() || r.IsDBNull(0) || r.GetInt64(0) == 0) continue;
            int n = checked((int)r.GetInt64(0));
            perf.Count += n;
            perf.Samples[i] = n;
            long N(int k) => r.IsDBNull(k) ? 0 : r.GetInt64(k);
            Level Sample(int j)=>new(N(j),N(j+1),N(j+2),N(j+3));
            switch (page)
            {
                case 1:
                    for (int k = 1; k <= 2; k++)
                    {
                        perf.Record(k-1,i,Sample(k==1?1:5));
                        perf.Totals[k]=perf.Overall[k-1].Sum;
                        perf.Peak[k]=perf.Overall[k-1].Peak;
                    }
                    break;
                case 5:
                    perf.Totals[3] += N(1); perf.Totals[4] += N(2); perf.Totals[10] += N(3);
                    perf.Chart[i, 5] = N(1); perf.Chart[i, 6] = N(2);
                    break;
                case 6:
                    perf.Totals[5] += N(1); perf.Totals[6] += N(2);
                    perf.Chart[i, 7] = N(1); perf.Chart[i, 8] = N(2);
                    perf.FreeSamples[i] = checked((int)N(4));
                    perf.Chart[i, 10] = r.IsDBNull(3) ? 0 : r.GetDouble(3);
                    break;
                case 7:
                    perf.Record(2,i,Sample(1));
                    if(perf.Levels[2,i].Count==0) perf.Samples[i]=0;
                    perf.Power[i]=(N(5),N(6));
                    perf.Plugged+=N(5); perf.Battery+=N(6);
                    break;
            }
        }
        // Retain the previous 15-minute day view for charge cycles. Query only
        // a single day, in the worker, and keep repeated DST slots separate.
        if(page==7 && period==0 && perf.Overall[2].Count>0)
        {
            int slots=checked((int)((To-From+899)/900));
            perf.Quarters=new Level[slots];
            perf.QuarterPower=new (long,long)[slots];
            using var minute=db.CreateCommand();
            minute.CommandText=$"SELECT (t-$a)/900,{HistoryIndex.Stats("battery",false,HistoryIndex.Detailed(db))},"+
                "sum(case when ac=1 then elapsed else 0 end),sum(case when ac=0 then elapsed else 0 end) "+
                "FROM metrics WHERE t>=$a AND t<$b GROUP BY 1";
            minute.Parameters.AddWithValue("$a",From);
            minute.Parameters.AddWithValue("$b",To);
            using var cursor=minute.ExecuteReader();
            while(cursor.Read())
            {
                cancel.ThrowIfCancellationRequested();
                int j=cursor.GetInt32(0);
                if(j<0 || j>=slots || cursor.GetInt64(2)==0)continue;
                perf.Quarters[j]=new Level(cursor.GetInt64(1),cursor.GetInt64(2),cursor.GetInt64(3),cursor.GetInt64(4));
                perf.QuarterPower[j]=(cursor.GetInt64(5),cursor.GetInt64(6));
            }
        }
        if (page == 6 && perf.FreeSamples.Sum() > 1)
        {
            using var limits=db.CreateCommand();
            limits.CommandText=$"SELECT free FROM metrics WHERE t>={From} AND t<{To} AND free IS NOT NULL ORDER BY t,rowid LIMIT 1";
            perf.FirstFree=Convert.ToInt64(limits.ExecuteScalar());
            limits.CommandText=$"SELECT free FROM metrics WHERE t>={From} AND t<{To} AND free IS NOT NULL ORDER BY t DESC,rowid DESC LIMIT 1";
            perf.LastFree=Convert.ToInt64(limits.ExecuteScalar());
        }
        return perf;
    }
    UIElement Empty(string s = "此时段还没有数据。汐在后台运行时，每分钟保存一次。") => Text(s, 13, false, Sub);
    Border Meter(double percent, string color, double height = 6)
    {
        var ink = new Border { CornerRadius = new CornerRadius(height / 2), Background = Brush(color) };
        var g = new Grid { Background = Brush(Dark ? "3A4557" : "E7EEF8"), CornerRadius = new CornerRadius(height / 2), Height = height };
        double x = Math.Clamp(percent, 0, 1);
        g.ColumnDefinitions.Add(new() { Width = new GridLength(x, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new() { Width = new GridLength(1 - x, GridUnitType.Star) });
        g.Children.Add(ink);
        return new Border { Child = g };
    }
    Grid Donut()
    {
        var g = new Grid { Width = 206, Height = 206, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var canvas = new Canvas { Width = 206, Height = 206 }; g.Children.Add(canvas);
        double at = 0;
        if (active == 0) canvas.Children.Add(new Ellipse { Width = 206, Height = 206, Stroke = Brush(Dark ? "36425A" : "DEE8FA"), StrokeThickness = 34 });
        for (int i = 0; i < Math.Min(6, apps.Count); i++)
        {
            var a = apps[i]; bool rest = i == 5 && apps.Count > 6; long ms = rest ? apps.Skip(i).Sum(x => x.Ms) : a.Ms;
            double part = ms * 1d / Math.Max(1, active);
            if (part <= 0) continue;
            var pie = new Polygon { Fill = Brush(colors[i]) }; var pts = new PointCollection();
            for (int j = 0; j <= 80; j++) { double t = (at + part * j / 80) * Math.Tau; pts.Add(new(103 + 102 * Math.Sin(t), 103 - 102 * Math.Cos(t))); }
            for (int j = 80; j >= 0; j--) { double t = (at + part * j / 80) * Math.Tau; pts.Add(new(103 + 67 * Math.Sin(t), 103 - 67 * Math.Cos(t))); }
            pie.Points = pts; ToolTipService.SetToolTip(pie, (rest ? "其他" : a.Product.Title) + "  ·  " + PreciseTime(ms) + "  ·  " + part.ToString("P1")); pie.Tag="Xi.Action"; pie.Tapped += (_, _) => { if (rest) Go(3); else AppInfo(a); }; canvas.Children.Add(pie);
            if (part > .09 && part < .999) { double angle = (at + part / 2) * Math.Tau; var label = Text(part.ToString("P0"), 11, true, "FFFFFF"); label.IsHitTestVisible = false; Canvas.SetLeft(label, 89 + 84 * Math.Sin(angle)); Canvas.SetTop(label, 95 - 84 * Math.Cos(angle)); canvas.Children.Add(label); }
            at += part;
        }
        var mid = Col(4); mid.HorizontalAlignment = HorizontalAlignment.Center; mid.VerticalAlignment = VerticalAlignment.Center;
        mid.Children.Add(Text("活跃应用", 13, false, Sub)); mid.Children.Add(Text(ledger.ActiveCount + " 款", 21, true)); g.Children.Add(mid); return g;
    }
    Border overviewPlot = null!;
    void ChangePlot(int index, bool animate)
    {
        metric = index;
        var graph = Graph(new[] { "时间分布", "键盘次数", "鼠标次数" }[metric], metric);
        overviewPlot.Child = graph; if (animate) Reveal(graph, true);
    }
    UIElement Graph(string title, int m)
    {
        if(m is 3 or 4 or 9) return LevelChart(m==9?2:m-3);
        if ((m < 3 ? apps.Count : m==10 ? perf.FreeSamples.Sum() : perf.Count) == 0) return Panel(title, Empty());
        int count = BinCount;
        var values = new double[count]; var bins = new double[count, 3];
        for (int i = 0; i < count; i++)
        {
            values[i] = m < 3 ? ledger.Bins[i, m] : perf.Chart[i, m];
            if (m == 0)
                for (int group = 0; group < 3; group++) bins[i, group] = ledger.Bins[i, group + 3];
        }
        string Format(double d) => m switch { 0 => Time((long)d), 1 or 2 => d.ToString("N0") + " 次", 3 or 4 or 9 => d.ToString("F1") + "%", _ => Size((long)d) };
        double peak = Math.Max(1, values.Max());
        if(m is 1 or 2)peak=Math.Ceiling(peak/4)*4;
        if(m==0)peak=Math.Max(4000,peak);
        string Tick(double value)
        {
            if(value==0)return "0";
            if(m==0)return value>=3600000 ? $"{value/3600000:0.#}时" : value>=60000?$"{value/60000:0.#}分":$"{value/1000:0.#}秒";
            if(m is 1 or 2)return value>=10000?$"{value/10000:0.#}万":$"{value:0}";
            return value>=1099511627776?$"{value/1099511627776:0.#}T":value>=1073741824?$"{value/1073741824:0.#}G":
                value>=1048576?$"{value/1048576:0.#}M":value>=1024?$"{value/1024:0.#}K":$"{value:0}B";
        }
        double height = shortWindow ? 118 : 157;
        var chart = new Grid { ColumnSpacing = 4, Height = height + 26 }; var wrap = Col(12);
        string granularity=period switch{0=>"小时",3=>"月",_=>"日"};
        var scale = Text((m==10?$"最高{granularity}均值 ":$"单{granularity}最高 ") + Format(values.Max()), 12, false, Sub);
        if (page == 0)
        {
            var titleRow = Row(Text(title, 16, true)); if (!narrow) titleRow.Children.Add(scale);
            wrap.Children.Add(Pair(titleRow, Segments(["时长", "键盘", "鼠标"], m, i => ChangePlot(i, true))));
        }
        else wrap.Children.Add(Pair(Text(title, 16, true), scale));
        var field = new Grid {Margin=new Thickness(0,8,0,0)};
        var lines = new Grid { Height = height, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 0, 0) };
        for (int k = 0; k <= 4; k++)
        {
            var line = new Border { Background = Brush(Dark ? "394459" : "E5EDF8"), Height = 1, Margin = new Thickness(0, height * k / 4, 0, 0), VerticalAlignment = VerticalAlignment.Top }; lines.Children.Add(line);
        }
        var ticks=new Canvas {Width=54,IsHitTestVisible=false};
        for(int k=0;k<=4;k++)
        {
            if(k<4 && values.Max()==0)continue;
            var label=Text(Tick(peak*(4-k)/4),11,false,Sub);
            label.Width=47;
            label.TextAlignment=TextAlignment.Right;
            Place(ticks,label,0,3+height*k/4-8);
        }
        field.Children.Add(lines); field.Children.Add(chart);
        // Give labels their own grid, so even a 31-day month has enough room
        // for two-digit dates at the smallest window width.
        var labels = new Grid { Height = 20, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false, ColumnSpacing = 4 };
        int step = count > 24 ? tiny ? 5 : 3 : count == 24 ? tiny ? 4 : 3 : count == 12 && tiny ? 2 : 1;
        for (int i = 0; i < count; i++) labels.ColumnDefinitions.Add(new());
        field.Children.Add(labels);
        for (int i = 0; i < count; i++)
        {
            int j = i; chart.ColumnDefinitions.Add(new());
            string label = AxisLabel(period,start,i);
            var col = Col(3); col.VerticalAlignment = VerticalAlignment.Bottom;
            var bar = Col(0); bar.MaxWidth = count > 15 ? 27 : 43; bar.HorizontalAlignment = HorizontalAlignment.Stretch;
            for (int b = 2; b >= 0; b--)
            {
                double v = m == 0 ? bins[i, b] : b == 0 ? values[i] : 0; if (v <= 0) continue;
                var paint=Brush(colors[m==0?b:m%3]);
                var gradient=new LinearGradientBrush { StartPoint=new(0,0),EndPoint=new(0,1) };
                gradient.GradientStops.Add(new GradientStop {Offset=0,Color=paint.Color});
                gradient.GradientStops.Add(new GradientStop {Offset=1,Color=Windows.UI.Color.FromArgb(192,paint.Color.R,paint.Color.G,paint.Color.B)});
                bar.Children.Add(new Border {Height=height*v/peak,Background=gradient,CornerRadius=new CornerRadius(3)});
            }
            if (j % step == 0 && (step == 1 || count - j > 1))
            {
                var axis = Text(label, 11, false, Sub);
                // Center each label beneath its own bar even when labels skip
                // columns. Only the first label may need extra space on the right.
                bool wide = step > 1 && j > 0 && j + 1 < count;
                bool alignLeft = j == 0 && step > 1 && narrow && count >= 24;
                axis.HorizontalAlignment = alignLeft ? HorizontalAlignment.Left : HorizontalAlignment.Center;
                Grid.SetColumn(axis, wide ? j - 1 : j);
                Grid.SetColumnSpan(axis, wide ? 3 : alignLeft ? 2 : 1);
                labels.Children.Add(axis);
            }
            col.Children.Add(bar);
            col.Margin = new Thickness(0, 0, 0, 23);
            var hit = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), CornerRadius = new CornerRadius(5) }; hit.Children.Add(col);
            hit.PointerEntered += (sender, _) => ((Grid)sender).Background = new SolidColorBrush(Windows.UI.Color.FromArgb(28, 60, 142, 229));
            hit.PointerExited += (sender, _) => ((Grid)sender).Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            var barKey=(page,m,j);
            double next=values[j]/peak;
            if(next>0)
            {
                double previous=previousBars.GetValueOrDefault(barKey,renewing?next:next*.75);
                float initial=(float)Math.Clamp(previous/next,.04,5);
                if(Math.Abs(initial-1)>.01) AnimateBar(bar, j*2,initial);
            }
            previousBars[barKey]=next;
            string slot = SlotLabel(period,start,i);
            string exact = m switch
            {
                0 => PreciseTime((long)values[i]),
                3 or 4 or 9 => $"{values[i]:N2}%",
                1 or 2 => Format(values[i]),
                _ => Format(values[i]) + $"  ({values[i]:N0} 字节)"
            };
            bool empty = m==10 ? perf.FreeSamples[i]==0 : m >= 3 && perf.Samples[i] == 0;
            string detail = slot + "  ·  " + (empty ? "暂无记录" : exact);
            if (m == 0)
            {
                for (int k = 0; k < 3; k++)
                    if (bins[i, k] > 0) detail += "\n" + (k == 2 ? "其他" : apps[k].Product.Title) + "   " + PreciseTime((long)bins[i, k]);
            }
            ToolTipService.SetToolTip(hit, detail);
            AutomationProperties.SetName(hit, detail);
            hit.Tag="Xi.Action"; hit.Tapped += (_, _) =>
            {
                if (period == 0)
                {
                    if (m == 0) HourlySoftware(j);
                    else if (m < 3) InputHour(j, m == 1);
                    else MetricHour(title, m, j, slot, exact, empty);
                    return;
                }
                var d = period == 3 ? start.AddMonths(j) : start.AddDays(j); if (d > DateTime.Today) return;
                day = d; period = period == 3 ? 2 : 0; Draw();
            };
            Grid.SetColumn(hit, i); chart.Children.Add(hit);
        }
        var plot=Leading(ticks,field);
        plot.ColumnSpacing=0;
        ticks.Margin=new Thickness(0,8,0,0);
        wrap.Children.Add(plot);
        if (m == 0)
        {
            var legend = Row(); legend.Spacing = 18;
            for (int j = 0; j < Math.Min(3, apps.Count); j++)
            {
                var text = Text(j == 2 ? "其他" : apps[j].Product.Title, 12, false, Sub); text.MaxWidth = narrow ? 68 : 145;
                var item = Row(new Ellipse { Width = 9, Height = 9, Fill = Brush(colors[j]) }, text); item.Spacing = 6;
                if (j < 2)
                {
                    var app = apps[j];
                    ToolTipService.SetToolTip(item, app.Product.Title + "  ·  " + app.Subtitle);
                    item.Tag="Xi.Action"; item.Tapped += (_, _) => AppInfo(app);
                }
                legend.Children.Add(item);
            }
            wrap.Children.Add(legend);
        }
        return Panel("", wrap);
    }
    UIElement Summary()
    {
        var overview = Col(shortWindow ? 10 : 15); overview.VerticalAlignment = VerticalAlignment.Center;
        var time = Text("", 36, true);
        void Part(long amount, string unit)
        {
            time.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = amount.ToString(), FontSize = active >= 360000000 ? 31 : 40 });
            time.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = " " + unit + "  ", FontSize = 17, Foreground = Brush(Sub) });
        }
        if (active >= 3600000) Part(active / 3600000, "时");
        if (active >= 60000) Part(active / 60000 % 60, "分");
        else if (active is > 0 and < 1000)
        {
            time.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = "<", FontSize = 25 });
            Part(1, "秒");
        }
        else Part(active / 1000, "秒");
        var top = Col(2); top.Children.Add(Row(Icon("\uE823", 15, Accent), Text("前台使用时长", 14, false, Sub))); top.Children.Add(time); top.Children.Add(PreviousChange()); overview.Children.Add(top);
        FrameworkElement Counter(string icon, string title, long count, int metricIndex)
        {
            var body = Col(2);
            body.Children.Add(Row(Icon(icon, 15, Sub), Text(title, 13, false, Sub)));
            body.Children.Add(Text(count.ToString("N0"), count >= 1000000 ? 17 : 20, true));
            var b = Flat(body, () => ChangePlot(metricIndex, true), title + "趋势"); b.Padding = new Thickness(0, 4, 0, 4); b.HorizontalAlignment = HorizontalAlignment.Stretch; b.HorizontalContentAlignment = HorizontalAlignment.Left; return b;
        }
        overview.Children.Add(Columns([Counter("\uE765", "键盘", keys, 1), Counter("\uE962", "鼠标", clicks, 2)], 2, true));
        var f = Col(7); f.Children.Add(Pair(Row(Icon("\uE707", 15, Sub), Text("专注估算", 13, false, Sub)), Text(Time(focus), 14, true)));
        f.Children.Add(Meter(focus * 1d / Math.Max(1, active), colors[0]));
        ToolTipService.SetToolTip(f, "连续使用同一应用满 30 分钟的时段累计"); overview.Children.Add(f);
        return overview;
    }
    void Overview()
    {
        var rank = Col(7); rank.VerticalAlignment = VerticalAlignment.Center;
        rank.Children.Add(Pair(Text("应用使用时长", 16, true), Flat(Text("全部  ›", 13, false, Accent), () => Go(3), "查看全部应用")));
        rank.Children.Add(Ranking());
        var row = new Grid { ColumnSpacing = 18, RowSpacing = 14, Padding = new Thickness(4, 4, 4, 4) };
        var summary = Summary(); var chart = Donut();
        bool stack = tiny;
        row.ColumnDefinitions.Add(new()); if (!stack) row.ColumnDefinitions.Add(new() { Width = new GridLength(212) });
        row.RowDefinitions.Add(new() { Height = GridLength.Auto });
        if (stack)
        {
            row.RowDefinitions.Add(new() { Height = GridLength.Auto }); Grid.SetRow(chart, 1);
        }
        else Grid.SetColumn(chart, 1);
        if (narrow || stack)
        {
            row.RowDefinitions.Add(new() { Height = GridLength.Auto }); Grid.SetRow(rank, stack ? 2 : 1); Grid.SetColumnSpan(rank, stack ? 1 : 2);
        }
        else
        {
            row.ColumnDefinitions.Add(new() { Width = new GridLength(1.12, GridUnitType.Star) }); Grid.SetColumn(rank, 2);
        }
        row.Children.Add(summary); row.Children.Add(chart); row.Children.Add(rank);
        Add(row);
        overviewPlot = new Border(); Add(overviewPlot); ChangePlot(metric, false);
        Add(OverviewCards());
    }
    long downloaded, uploaded, written;
    long Total(int n) => perf.Totals[n];
    void Keys()
    {
        var stats = Tiles(("键盘", $"{keys:N0}"), ("点击", $"{clicks:N0}"),
            ("平均键速", TypingSpeed), ("每分钟峰值", ledger.HasSamples ? ledger.PeakKeys.ToString("N0") : "—"));
        ToolTipService.SetToolTip(stats, "平均键速 = 键盘总次数 ÷ 有按键记录的分钟数");
        Add(stats, Graph("键盘活动", 1), Columns([HeatmapPanel()], 1, true), MousePanel(), Graph("点击分布", 2));
    }
    UIElement Categories()
    {
        var groups = apps.GroupBy(a => a.Category.Name)
            .Select(g => (g.Key, Ms: g.Sum(x => x.Ms)))
            .Where(g => g.Ms > 0).OrderByDescending(g => g.Ms).ToList();
        if (groups.Count == 0) return Panel("软件分类", Empty());
        return Panel("软件分类", Batch(groups, 12, (g,i) =>
        {
            var b = Col(7);
            b.Children.Add(Kv(g.Key, Time(g.Ms)));
            b.Children.Add(Meter(g.Ms * 1d / Math.Max(active, 1), colors[i % colors.Length], 5));
            return SoftwareButton(b, $"{g.Key}  ·  {PreciseTime(g.Ms)}  ·  {g.Ms * 1d / Math.Max(active, 1):P1}",
                () => Breakdown(g.Key, apps.Where(a => a.Category.Name == g.Key), a => a.Ms));
        }));
    }
    void Apps()
    {
        Add(Tiles(("活跃应用", ledger.ActiveCount.ToString()),
            ("切入前台", ledger.Entries.ToString("N0")), ("最长连续", Time(longest))));
        var ranking = SearchableRanking();
        var categories = (FrameworkElement)Categories();
        categories.VerticalAlignment = VerticalAlignment.Top;
        if (narrow) Add(categories, ranking);
        else
        {
            var grid = Split(ranking, categories);
            grid.ColumnDefinitions[0].Width = new GridLength(1.82, GridUnitType.Star);
            Add(grid);
        }
    }
    void Timeline()
    {
        Add(Tiles(("活跃估算", Time(active)), ("专注估算", Time(focus)), ("最长连续", Time(longest)), ("深夜使用", Time(ledger.Night))), ActivityHours(), PurposePanel(), Graph("使用时长趋势", 0));
        var events = Query($"SELECT t,kind FROM events WHERE {filter} ORDER BY t DESC,rowid DESC LIMIT 30");
        var counts = Query($"SELECT kind,count(*) FROM events WHERE {filter} AND kind IN ('锁屏','解锁','睡眠') GROUP BY kind")
            .ToDictionary(x => Name(x[0]), x => L(x[1]));
        Add(Panel("会话事件", Kv("锁屏 / 解锁 / 睡眠", string.Join(" / ", new[] { "锁屏", "解锁", "睡眠" }.Select(k => counts.GetValueOrDefault(k)))),
            Empty("按分钟前台记录估算连续使用，满 30 分钟计入专注。")));
        Add(Split(RecentSoftware(),
            Panel("最近事件", events.Select(x => Kv(Local(x[0]).ToString("MM-dd HH:mm"), Name(x[1]))).ToArray())));
    }
    sealed class DailyBucket
    {
        public long Value, Keys, Clicks;
    }
    // Seek to the next populated day via the timestamp index. Aggregate in
    // SQLite so only daily totals cross the native boundary, even for all-time
    // records. Day boundaries are local and may be 23 or 25 hours apart.
    static Dictionary<DateTime, DailyBucket> DailyTotals(Microsoft.Data.Sqlite.SqliteConnection db,bool net,long from,bool indexed,CancellationToken cancel)
    {
        var days = new Dictionary<DateTime, DailyBucket>();
        if(indexed)
        {
            using var query=db.CreateCommand();
            query.CommandText=net ? "SELECT t,rx+tx,0,0 FROM xi_day WHERE net_n>0 AND t >= $lo ORDER BY t" :
                "SELECT t,ms,k,clicks FROM xi_day WHERE uses>0 AND t >= $lo ORDER BY t";
            query.Parameters.AddWithValue("$lo",from);
            using var r=query.ExecuteReader();
            while(r.Read())
            {
                cancel.ThrowIfCancellationRequested();
                days[Local(r.GetInt64(0)).Date]=new() { Value=r.GetInt64(1), Keys=r.GetInt64(2), Clicks=r.GetInt64(3) };
            }
            return days;
        }
        string table = net ? "metrics" : "usage";
        using var seek = db.CreateCommand();
        seek.CommandText = $"SELECT t FROM {table} WHERE t >= $from ORDER BY t LIMIT 1";
        var next = seek.Parameters.AddWithValue("$from", from);
        seek.Prepare();
        using var summary = db.CreateCommand();
        string fields = net ? "sum(rx+tx)" : "sum(ms),sum(k),sum(l+r+mid)";
        summary.CommandText = $"SELECT {fields} FROM {table} WHERE t >= $lo AND t < $hi";
        var lo = summary.Parameters.AddWithValue("$lo", from);
        var hi = summary.Parameters.AddWithValue("$hi", from);
        summary.Prepare();
        while (seek.ExecuteScalar() is long stamp)
        {
            cancel.ThrowIfCancellationRequested();
            var date = DateTimeOffset.FromUnixTimeSeconds(stamp).LocalDateTime.Date;
            long until = new DateTimeOffset(date.AddDays(1)).ToUnixTimeSeconds();
            if (until <= stamp) break;
            lo.Value = stamp;
            hi.Value = until;
            next.Value = until;
            using var row = summary.ExecuteReader();
            if (!row.Read() || (net && row.IsDBNull(0))) continue;
            long N(int i) => row.IsDBNull(i) ? 0 : row.GetInt64(i);
            days[date] = new() { Value = N(0), Keys = net ? 0 : N(1), Clicks = net ? 0 : N(2) };
        }
        return days;
    }
    UIElement Calendar(bool net, Dictionary<DateTime, DailyBucket>? history = null)
    {
        var first = DateTime.Today.AddDays(-363);
        var values = history ?? calendarDays;
        long max = Math.Max(1, values.Where(x => x.Key >= first).Select(x => x.Value.Value).DefaultIfEmpty().Max());
        var grid = new Grid { ColumnSpacing = 3, RowSpacing = 3 };
        for (int i = 0; i < 52; i++) grid.ColumnDefinitions.Add(new()); for (int i = 0; i < 7; i++) grid.RowDefinitions.Add(new());
        for (int i = 0; i < 364; i++)
        {
            var d = first.AddDays(i); long v = values.GetValueOrDefault(d)?.Value ?? 0;
            var cell = new Border { Background = Brush(Accent), Opacity = .11 + .89 * v / max, Height = 11, CornerRadius = new CornerRadius(2) };
            ToolTipService.SetToolTip(cell, $"{d:yyyy-MM-dd} · " + (!values.ContainsKey(d) ? "暂无记录" : net ? $"{Size(v)} ({v:N0} 字节)" : PreciseTime(v)));
            cell.Tag="Xi.Action"; cell.Tapped += (_, _) => { day = d; period = 0; Go(net ? 5 : 4); }; Grid.SetRow(cell, i % 7); Grid.SetColumn(cell, i / 7); grid.Children.Add(cell);
        }
        return Panel(net ? "近 52 周流量日历" : "近 52 周活跃日历", grid);
    }
    void Records()
    {
        var rows = calendarDays;
        Add(Tiles(("累计使用", Time(rows.Values.Sum(x => x.Value))), ("累计键盘", $"{rows.Values.Sum(x => x.Keys):N0}"), ("累计点击", $"{rows.Values.Sum(x => x.Clicks):N0}")));
        var list = Col();
        var populated = rows.Where(r => r.Value.Value > 0 || r.Value.Keys > 0 || r.Value.Clicks > 0).Select(r => r.Key).ToArray();
        var streaks = PeriodTotals.Streaks(populated, DateTime.Today);
        var days = Columns([Kv("当前连续", $"{streaks.Current:N0} 天"), Kv("最长连续", $"{streaks.Longest:N0} 天"),
            Kv("活跃天数", $"{populated.Length:N0} 天")], 3);
        ToolTipService.SetToolTip(days,"有前台使用或键鼠活动即为活跃日。今天暂无记录时，连续天数算到昨天。");
        Add(Panel("使用足迹", days));
        list.Children.Add(Kv("记录天数", rows.Count.ToString()));
        void Record(string title, Func<DailyBucket, long> metric, bool time = false)
        {
            if (rows.Count == 0) { list.Children.Add(Kv(title, "—")); return; }
            var best = rows.MaxBy(x => metric(x.Value));
            var v = metric(best.Value);
            if (v <= 0) { list.Children.Add(Kv(title, "—")); return; }
            list.Children.Add(SoftwareButton(Kv(title, best.Key.ToString("yyyy-MM-dd") + "　" + (time ? Time(v) : v.ToString("N0"))),
                title + " · 查看当天", () => { day = best.Key; period = 0; Go(time ? 4 : 2); }));
        }
        Record("单日使用最长", x => x.Value, true);
        Record("单日敲击最多", x => x.Keys);
        Record("单日点击最多", x => x.Clicks);
        Add(Panel("历史纪录", list), Calendar(false, rows));
    }
}
