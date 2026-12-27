using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Xi;

public partial class App
{
    static string TT(string zh, string en) => Loc.English ? en : zh;
    bool focusOnly;
    string? timeApp;
    string focusLabel => Loc.T("专注估算");
    string focusCount => TT($"{ledger.FocusCount:N0} 段", Loc.Count(ledger.FocusCount, "session", "sessions"));
    string focusRule => TT($"连续工作 {ledger.FocusMinutes} 分钟", $"{ledger.FocusMinutes} min of work");
    string focusMissing => active <= 0 ? TT("暂无前台记录", "No foreground activity") :
        TT($"暂无满 {ledger.FocusMinutes} 分钟的工作时段", $"No {ledger.FocusMinutes}-min work session yet");
    string TimeInk(int kind) => kind switch { 1 => colors[0], 2 => colors[1], _ => Dark ? "8B9BB0" : "8FA6C3" };
    static string TimeKind(int k) => Loc.T(k == 1 ? "工作" : k == 2 ? "娱乐" : "其他");
    string TimeValue(long n) => active > 0 ? Time(n) : "—";

    void ShowUsageTime(SoftwareUse app) => OpenTime(false, app.Product.Key);
    void ShowFocus() => OpenTime(true);
    void OpenTime(bool only, string? key = null)
    {
        timeApp = key;
        focusOnly = only;
        recentViews.RemoveAll(x => x.Id == 4);
        Go(4);
    }

    UIElement FocusSummary()
    {
        double share = focus / (double)Math.Max(1, active);
        var body = Col(6);
        var value = Text(TimeValue(focus), 14, true);
        var caption = Leading(Icon("\uE707", 14, Accent), Text(focusLabel, 13, false, Sub));
        body.Children.Add(Pair(caption, Row(value, Icon("\uE76C", 10, Sub))));
        body.Children.Add(Meter(share, colors[0], 5));
        var hint = focus > 0 ? TT($"{focusCount}  ·  最长 {Time(ledger.LongestFocus)}",
            $"{focusCount}  ·  Longest {Time(ledger.LongestFocus)}") : focusMissing;
        var note = HeatmapNote(hint, Sub);
        body.Children.Add(focus > 0 ? Pair(note, Text(share.ToString("0.#%"), 12, true, Accent)) : note);
        var button = SoftwareButton(body, focusLabel + "  ·  " + value.Text + "  ·  " + hint, ShowFocus);
        button.Padding = new Thickness(0, 5, 0, 5);
        ToolTipService.SetToolTip(button, focusRule + "  ·  " + TT("查看时段", "View sessions"));
        return button;
    }

    Button FocusOptions()
    {
        var options = new[] { 10, 15, 20, 25, 30, 45, 60, 90 };
        var flyout = new Flyout();
        var body = Col(12);
        body.Width = tiny ? 242 : 298;
        body.Children.Add(Text(TT("专注时段", "Focus sessions"), 16, true));
        var picker = new ComboBox
        {
            ItemsSource = options.Select(n => TT($"{n} 分钟", $"{n} min")).ToArray(),
            SelectedIndex = Array.IndexOf(options, ledger.FocusMinutes),
            MinWidth = 100
        };
        string title = TT("最短工作时长", "Minimum work");
        AutomationProperties.SetName(picker, title);
        body.Children.Add(Pair(Text(title), picker));
        body.Children.Add(HeatmapNote(TT(
            "在工作类应用间切换可以接着算。临时切到其他应用，2 分钟内回来可继续，中间的时间不计入。",
            "Switch freely between work apps. Return from other apps within 2 minutes to continue. Breaks don't count."), Sub));
        body.Children.Add(HeatmapNote(TT("娱乐、锁屏、休眠或记录中断会结束这一段。按分钟估算。",
            "Entertainment, locking, sleep or a gap ends a session. Estimated by minute."), Sub));
        var apply = Btn(TT("完成", "Done"), () =>
        {
            flyout.Hide();
            if (picker.SelectedIndex is int i && i >= 0 && options[i] != ledger.FocusMinutes)
                Save("FocusMinutes", options[i]);
        }, true);
        body.Children.Add(Pair(Flat(Text(TT("调整应用分类", "Edit categories"), 13, true, Accent),
            () => { flyout.Hide(); Go(3); }, pages[3]), apply));
        flyout.Content = body;
        var button = Flat(Row(Icon("\uE713", 14, Accent), Text(focusRule, 13, false, Accent)),
            () => { }, TT("专注规则", "Focus rules"));
        button.Flyout = flyout;
        return button;
    }

    void TimeDashboard()
    {
        var app = timeApp == null ? null : apps.Find(a => a.Product.Key == timeApp);
        if (timeApp != null)
        {
            string label = app?.Product.Title ?? TT("本期无此应用记录", "No activity in this range");
            Add(Pair(Leading(Icon("\uE71C", 14, Accent), Text(label, 15, true)),
                Flat(Text(TT("查看全部应用", "All apps"), 13, true, Accent), () => OpenTime(false), pages[3])));
            if (app != null)
            {
                Add(Tiles((Loc.T("前台使用时长"), Time(app.Ms)), (TT("计入专注", "In focus"), Time(app.Focus)),
                    (Loc.T("最长连续"), Time(app.Longest)), (Loc.T("切入前台"), app.Entries.ToString("N0"))));
                Add(period == 0 ? DayTrack(app) : WeekPattern(app));
            }
            return;
        }
        Add(Tiles((focusLabel, TimeValue(focus)), (TT("专注时段", "Sessions"), active > 0 ? focusCount : "—"),
            (TT("最长专注", "Longest focus"), focus > 0 ? Time(ledger.LongestFocus) : "—"),
            (Loc.T("前台使用时长"), TimeValue(active))));
        if (period == 0) Add(DayTrack(null));
        else
        {
            var pattern = WeekPattern(null);
            var focusCard = SessionCard(FocusedSpans(), true);
            if (focusOnly) Add(focusCard, pattern);
            else Add(pattern, focusCard);
        }
        Add(PurposePanel(), RhythmCard());
        if (period != 0) Add(Graph(Loc.T("使用时长趋势"), 0));
        Add(Disclosure(Text(TT("按小时查看", "Activity by hour"), 15, true), Loc.T("24 小时活动"), ActivityHours),
            Disclosure(Text(Loc.T("会话事件"), 15, true), Loc.T("会话事件"), TimeEvents));
    }

    UIElement TimeEvents()
    {
        var events = Query($"SELECT t,kind FROM events WHERE {filter} ORDER BY t DESC,rowid DESC LIMIT 30");
        var counts = Query($"SELECT kind,count(*) FROM events WHERE {filter} AND kind IN ('锁屏','解锁','睡眠') GROUP BY kind")
            .ToDictionary(x => Name(x[0]), x => L(x[1]));
        var list = Col();
        list.Children.Add(Kv(Loc.T("锁屏 / 解锁 / 睡眠"), string.Join(" / ",
            new[] { "锁屏", "解锁", "睡眠" }.Select(k => counts.GetValueOrDefault(k)))));
        foreach (var row in events) list.Children.Add(Kv(Local(row[0]).ToString("MM-dd HH:mm"), Loc.Event(Name(row[1]))));
        return Split(RecentSoftware(), list);
    }

    UIElement RhythmCard()
    {
        string Clock(long stamp) => stamp <= 0 ? "—" : Local(stamp).ToString("HH:mm");
        string Habit(bool first)
        {
            if (period == 0) return Clock(first ? ledger.First : ledger.Last);
            var times = ledger.ActivityDays.Values.Select(d => first ? d.First : d.Last)
                .Where(t => t > 0).Select(t => Local(t).TimeOfDay.TotalMinutes).Order().ToArray();
            return times.Length == 0 ? "—" : TimeSpan.FromMinutes(times[times.Length / 2]).ToString(@"hh\:mm");
        }
        var habit = Col(10);
        habit.Children.Add(Kv(period == 0 ? TT("首次活动", "First activity") : TT("首次活动中位数", "Typical first activity"), Habit(true)));
        habit.Children.Add(Kv(period == 0 ? TT("最后活动", "Last activity") : TT("最后活动中位数", "Typical last activity"), Habit(false)));
        habit.Children.Add(Kv(TT("深夜使用", "Late activity") + "  ·  22–06", TimeValue(ledger.Night)));
        habit.Children.Add(Kv(TT("单应用最长连续", "Longest app session"), TimeValue(longest)));
        var rhythm = Col(10);
        rhythm.Children.Add(Kv(Loc.T("切入前台"), active > 0 ? ledger.Entries.ToString("N0") : "—"));
        rhythm.Children.Add(Kv(TT("不足 5 分钟的使用段", "Sessions under 5 min"), active > 0 ? ledger.ShortSessions.ToString("N0") : "—"));
        string Change(long value, long before) => !ledger.Prior.HasUsage || active == 0 ? "—" :
            value == before ? TT("持平", "Unchanged") : (value > before ? "+ " : "− ") + Time(Math.Abs(value - before));
        rhythm.Children.Add(Kv(TT("工作 · 较上期", "Work vs previous"), Change(ledger.Work, ledger.PriorWork)));
        rhythm.Children.Add(Kv(TT("娱乐 · 较上期", "Play vs previous"), Change(ledger.Entertainment, ledger.PriorEntertainment)));
        return Split(Panel(TT("使用规律", "Daily rhythm"), habit), Panel(TT("切换与变化", "Switching & changes"), rhythm));
    }

    sealed class TimeSpanRow(long first, long until, int kind)
    {
        public readonly long Start = first;
        public long End = until;
        public readonly int Kind = kind;
        public long Total, Focus, Excluded;
        public Dictionary<SoftwareUse, long> Apps = new();
    }

    List<TimeSpanRow> FocusedSpans() => ledger.FocusSessions.Select(x =>
        new TimeSpanRow(x.Start, x.End, 1) { Total = x.Ms, Focus = x.Ms, Excluded = x.Excluded, Apps = new(x.Apps) }).ToList();

    List<TimeSpanRow> DailySpans(SoftwareUse? filterApp)
    {
        // A foreground minute can contain more than one app. Keep each app's
        // measured duration, using the leading app only to colour the strip.
        var rows = new List<TimeSpanRow>();
        int cursor = 0;
        foreach (var minute in ledger.Timeline)
        {
            while (cursor < usage.Count && usage[cursor].Stamp < minute.Stamp) ++cursor;
            var first = cursor;
            while (cursor < usage.Count && usage[cursor].Stamp < minute.Stamp + 60) ++cursor;
            TimeSpanRow? current = null;
            for (int j = first; j < cursor; j++)
            {
                var p = usage[j];
                if (p.Ms <= 0 || (filterApp != null && p.Group != filterApp)) continue;
                if (current == null)
                {
                    int kind = (filterApp ?? minute.App)?.Category.Kind ?? 0;
                    if (rows.Count == 0 || rows[^1].End != minute.Stamp || rows[^1].Kind != kind)
                        rows.Add(new(minute.Stamp, minute.Stamp + 60, kind));
                    current = rows[^1];
                    current.End = minute.Stamp + 60;
                }
                current.Total += p.Ms;
                current.Apps[p.Group] = current.Apps.GetValueOrDefault(p.Group) + p.Ms;
                if (minute.Focus > 0 && p.Group.Purpose == 1) current.Focus += p.Ms;
            }
        }
        return rows;
    }

    string SpanCaption(TimeSpanRow row)
    {
        var a = Local(row.Start);
        var b = Local(row.End);
        string finish = b.Date > a.Date && b.TimeOfDay == TimeSpan.Zero ? "24:00" :
            b.ToString(b.Date == a.Date ? "HH:mm" : "MM-dd HH:mm");
        return a.ToString(period == 0 ? "HH:mm" : "MM-dd HH:mm") + " – " + finish;
    }

    UIElement DayTrack(SoftwareUse? app)
    {
        var root = Col(12);
        var controls = new Border();
        var chart = new Border();
        var details = new Border();
        bool filtered = timeApp != null;
        var spans = DailySpans(app);
        var sessions = filtered ? [] : FocusedSpans();
        var marks = Query($"SELECT t,kind FROM events WHERE {filter} AND kind IN ('锁屏','解锁','睡眠','唤醒') ORDER BY t LIMIT 120");
        void SetMode(int mode)
        {
            focusOnly = !filtered && mode == 1;
            if (!filtered)
                controls.Child = Segments([Loc.T("全部"), TT("只看专注", "Focus")], mode, SetMode);
            var rows = focusOnly ? sessions : spans;
            Action<int>? select = null;
            details.Child = SessionCard(rows, false, action => select = action);
            chart.Child = ActivityTrack(rows, marks, index => select?.Invoke(index));
        }
        var label = Text(TT("活动时间轴", "Activity timeline"), 16, true);
        root.Children.Add(Pair(label, FocusOptions()));
        root.Children.Add(chart);
        root.Children.Add(Pair(Text(TT("时段明细", "Sessions"), 15, true), controls));
        root.Children.Add(details);
        SetMode(focusOnly ? 1 : 0);
        return Panel("", root);
    }

    UIElement ActivityTrack(List<TimeSpanRow> rows, List<object[]> marks, Action<int> select)
    {
        var body = Col(6);
        var canvas = new Canvas { Height = 36, Background = Brush(Dark ? "2E3A4B" : "EDF2F9"),
            Tag = "Xi.Action" };
        long lo = From, hi = To;
        long range = hi - lo;
        double X(long stamp, double width) => Math.Clamp((stamp - lo) * width / range, 0, width);
        int Find(double x)
        {
            if (canvas.ActualWidth < 1 || x < 0) return -1;
            long t = lo + (long)(x / canvas.ActualWidth * range);
            int left = 0, right = rows.Count;
            while (left < right)
            {
                int mid = (left + right) / 2;
                if (rows[mid].End <= t) left = mid + 1;
                else right = mid;
            }
            return left < rows.Count && rows[left].Start <= t ? left : -1;
        }
        string empty = TT("无前台记录", "No foreground activity");
        var tip = new ToolTip { Content = empty };
        ToolTipService.SetToolTip(canvas, tip);
        int lastHover = -2, lastMark = -2;
        canvas.PointerMoved += (_, e) =>
        {
            double x = e.GetCurrentPoint(canvas).Position.X;
            int i = Find(x);
            int marker = -1;
            for (int m = 0; m < marks.Count; m++)
                if (Math.Abs(x - X(L(marks[m][0]), canvas.ActualWidth)) < 3) { marker = m; break; }
            if (lastHover == i && lastMark == marker) return;
            lastHover = i;
            lastMark = marker;
            tip.Content = marker >= 0 ? Local(marks[marker][0]).ToString("HH:mm") + "  ·  " + Loc.Event(Name(marks[marker][1])) :
                i >= 0 ? SpanCaption(rows[i]) + "  ·  " + Time(rows[i].Total) :
                focusOnly ? TT("无专注记录", "No focus session") : empty;
        };
        canvas.Tapped += (_, e) => { int i = Find(e.GetPosition(canvas).X); if (i >= 0) select(i); };
        // A maximum of four shapes even on days with hundreds of switches.
        var paths = Enumerable.Range(0, 4).Select(i => new Microsoft.UI.Xaml.Shapes.Path
        {
            Fill = Brush(i == 3 ? (Dark ? "E7EEF6" : "4B5C74") : TimeInk(i)), IsHitTestVisible = false
        }).ToArray();
        foreach (var path in paths) canvas.Children.Add(path);
        canvas.SizeChanged += (_, e) =>
        {
            double width = e.NewSize.Width;
            if (width < 1) return;
            var blocks = paths.Select(_ => new GeometryGroup { FillRule = FillRule.Nonzero }).ToArray();
            foreach (var row in rows)
            {
                double x = X(row.Start, width), right = X(row.End, width);
                blocks[row.Kind].Children.Add(new RectangleGeometry { Rect = new Rect(x, 0, Math.Max(.65, right - x), 36) });
            }
            foreach (var mark in marks)
                blocks[3].Children.Add(new RectangleGeometry { Rect = new Rect(X(L(mark[0]), width), 0, 1.5, 9) });
            for (int i = 0; i < paths.Length; i++) paths[i].Data = blocks[i];
        };
        body.Children.Add(new Border { CornerRadius = new CornerRadius(6), Child = canvas });
        var axis = new Grid { Height = 18 };
        for (int i = 0; i <= 4; i++)
        {
            var label = Text(i == 4 ? "24:00" : Local(lo + range * i / 4).ToString("HH:mm"), 11, false, Sub);
            label.HorizontalAlignment = i == 0 ? HorizontalAlignment.Left : i == 4 ? HorizontalAlignment.Right : HorizontalAlignment.Center;
            axis.ColumnDefinitions.Add(new() { Width = new GridLength(i == 0 || i == 4 ? 1 : 2, GridUnitType.Star) });
            Grid.SetColumn(label, i); axis.Children.Add(label);
        }
        body.Children.Add(axis);
        var legend = Row();
        foreach (int kind in focusOnly ? new[] { 1 } : new[] { 1, 2, 0 })
        {
            var dot = new Border { Background = Brush(TimeInk(kind)), Height = 9, Width = 9, CornerRadius = new CornerRadius(3) };
            var item = Row(dot, Text(TimeKind(kind), 12, false, Sub));
            item.Spacing = 5;
            legend.Children.Add(item);
        }
        if (marks.Count > 0)
            legend.Children.Add(Flat(Text(TT("会话事件", "Events") + $"  {marks.Count}", 12, true, Accent),
                () => Info(Loc.T("会话事件"), Batch(marks, 12, (m, _) => Kv(Local(m[0]).ToString("HH:mm"), Loc.Event(Name(m[1]))))),
                Loc.T("会话事件")));
        body.Children.Add(legend);
        return body;
    }

    UIElement SessionCard(List<TimeSpanRow> rows, bool wideRange, Action<Action<int>>? register = null)
    {
        if (rows.Count == 0)
        {
            var message = HeatmapNote(wideRange || focusOnly ? focusMissing : TT("暂无前台记录", "No foreground activity"), Sub);
            return wideRange ? Panel("", Pair(Text(TT("专注时段", "Focus sessions"), 16, true), FocusOptions()), message) : message;
        }
        var list = new Border();
        var info = new Border { Padding = new Thickness(13), VerticalAlignment = VerticalAlignment.Top,
            Background = Brush(Dark ? "202C3D" : "F3F7FD"), CornerRadius = new CornerRadius(8) };
        const int pageSize = 5;
        void Select(int index)
        {
            if ((uint)index >= rows.Count) return;
            int first = index / pageSize * pageSize;
            var items = Col(3);
            int count = Math.Min(first + pageSize, rows.Count);
            for (int i = first; i < count; i++)
            {
                int at = i;
                var row = rows[i];
                var mark = new Border { Width = 4, Height = 23, Background = Brush(TimeInk(row.Kind)), CornerRadius = new CornerRadius(2) };
                string caption = SpanCaption(row);
                var app = row.Apps.MaxBy(a => a.Value).Key;
                var name = Text(app.Product.Title, 12, false, Sub);
                var title = Text(caption, 13, at == index);
                var labels = Col(2);
                labels.Children.Add(title);
                labels.Children.Add(name);
                var button = SoftwareButton(Leading(mark, Pair(labels, Text(Time(row.Total), 13, true))),
                    caption + "  ·  " + app.Product.Title + "  ·  " + PreciseTime(row.Total), () => Select(at));
                if (at == index) button.Background = Brush(Dark ? "2E4363" : "E5EFFF");
                items.Children.Add(button);
            }
            if (rows.Count > pageSize)
            {
                var prev = Flat(Icon("\uE76B", 12), () => Select(first - pageSize), TT("上一页", "Previous page"));
                var next = Flat(Icon("\uE76C", 12), () => Select(count), TT("下一页", "Next page"));
                prev.IsEnabled = first > 0; next.IsEnabled = count < rows.Count;
                items.Children.Add(Pair(Text($"{first + 1} – {count}  /  {rows.Count}", 12, false, Sub), Row(prev, next)));
            }
            list.Child = items;
            var selected = rows[index];
            var detail = Col(9);
            detail.Children.Add(Pair(Text(SpanCaption(selected), 14, true), Text(TimeKind(selected.Kind), 12, true, TimeInk(selected.Kind))));
            if (!wideRange && !focusOnly) detail.Children.Add(Kv(Loc.T("前台总时长"), PreciseTime(selected.Total)));
            if (selected.Focus > 0) detail.Children.Add(Kv(TT("计入专注", "In focus"), PreciseTime(selected.Focus)));
            if (selected.Excluded > 0)
                detail.Children.Add(Kv(TT("已扣除其他应用", "Other apps excluded"), PreciseTime(selected.Excluded)));
            detail.Children.Add(Batch(selected.Apps.OrderByDescending(p => p.Value).ToList(), 4, (pair, _) =>
            {
                var app = pair.Key;
                var line = SoftwareLine(app.Product, "", Time(pair.Value), 24);
                return app.Product == SoftwareCatalog.Unknown ? line :
                    SoftwareButton(line, app.Product.Title + "  ·  " + PreciseTime(pair.Value), () => SelectUsageApp(app));
            }));
            if (wideRange)
                detail.Children.Add(Flat(Text(TT("查看当天  ›", "View day  ›"), 13, true, Accent),
                    () => DrillTime(Local(selected.Start).Date, 0, true), Loc.T("日")));
            info.Child = detail;
        }
        register?.Invoke(Select);
        Select(0);
        var grid = Split(list, info);
        if (!wideRange) return grid;
        string heading = ledger.FocusCount > rows.Count ? TT($"最长的 {rows.Count} 段", $"Longest {rows.Count}") :
            TT("专注时段", "Focus sessions");
        return Panel("", Pair(Text(heading, 16, true), FocusOptions()), grid);
    }

    void DrillTime(DateTime date, int mode, bool only = false)
    {
        if (date.Date > DateTime.Today) return;
        day = date.Date;
        period = mode;
        focusOnly = only;
        Draw();
        scroll.ChangeView(null, 0, null, true);
    }

    UIElement WeekPattern(SoftwareUse? app)
    {
        if (timeApp != null)
        {
            if (app == null) return Panel("", HeatmapNote(TT("暂无使用时长", "No activity"), Sub));
            int next = period == 3 ? 2 : 0;
            var indices = Enumerable.Range(0, BinCount).Where(i => app.DurationByBin[i] > 0).ToList();
            return Panel(TT("活跃时段", "Active periods"), Batch(indices, 7, (i, _) =>
            {
                var date = next == 2 ? start.AddMonths(i) : start.AddDays(i);
                string title = date.ToString(next == 2 ? "yyyy-MM" : "MM-dd ddd", Loc.Culture);
                return SoftwareButton(Pair(Text(title), Row(Text(Time(app.DurationByBin[i]), 14, true), Icon("\uE76C", 11, Sub))),
                    title + "  ·  " + PreciseTime(app.DurationByBin[i]), () => DrillTime(date, next));
            }));
        }

        var pattern = Col(5);
        var week = period == 1;
        var cells = new long[7, 24];
        foreach (var pair in ledger.ActivityDays)
        {
            int row = week ? (pair.Key - start).Days : ((int)pair.Key.DayOfWeek + 6) % 7;
            if ((uint)row >= 7) continue;
            for (int h = 0; h < 24; h++) cells[row, h] += pair.Value.Hours[h];
        }
        long peak = 1;
        foreach (long ms in cells) peak = Math.Max(peak, ms);
        var days = ledger.ActivityDays.OrderByDescending(x => x.Value.Ms).ToList();
        void Show(int weekday, int hour)
        {
            if (week)
            {
                DrillTime(start.AddDays(weekday), 0);
                return;
            }
            var matches = days.Where(x => ((int)x.Key.DayOfWeek + 6) % 7 == weekday && x.Value.Hours[hour] > 0)
                .OrderByDescending(x => x.Value.Hours[hour]).ToList();
            if (matches.Count > 0)
                Info($"{hour:00}:00 – {hour + 1:00}:00", Batch(matches, 10, (p, _) =>
                    Kv(p.Key.ToString("MM-dd ddd", Loc.Culture), PreciseTime(p.Value.Hours[hour]))));
        }
        for (int i = 0; i < 7; i++)
        {
            int row = i;
            var date = week ? start.AddDays(i) : new DateTime(2024, 1, 1).AddDays(i);
            string label = date.ToString(week ? "MM-dd" : "ddd", Loc.Culture);
            var name = Text(label, 12, false, Sub);
            name.Width = 42;
            var grid = new Grid { ColumnSpacing = tiny ? 2 : 4 };
            for (int j = 0; j < 24; j++)
            {
                int hour = j;
                long ms = cells[row, hour];
                grid.ColumnDefinitions.Add(new());
                var square = new Border { Height = 19, Background = Brush(Accent), CornerRadius = new CornerRadius(3),
                    Opacity = ms == 0 ? .075 : .18 + .82 * ms / peak };
                if (ms > 0)
                {
                    square.Tag = "Xi.Action";
                    string tip = $"{label}   {hour:00}:00 – {hour+1:00}:00   ·   {PreciseTime(ms)}";
                    ToolTipService.SetToolTip(square, tip);
                    AutomationProperties.SetName(square, tip);
                    square.Tapped += (_, _) => Show(row, hour);
                }
                Grid.SetColumn(square, j);
                grid.Children.Add(square);
            }
            pattern.Children.Add(Leading(name, grid));
        }
        pattern.Children.Add(Leading(new Border { Width = 42 },
            Columns(Enumerable.Range(0, 6).Select(i => Text($"{4 * i:00}", 11, false, Sub)).ToArray(), 6, true)));
        if (days.Count > 0)
        {
            var best = days[0];
            string label = TT("最活跃", "Busiest") + "  ·  " + best.Key.ToString("MM-dd") + "  ·  " + Time(best.Value.Ms) + "  ›";
            pattern.Children.Add(Flat(Text(label, 13, true, Accent), () => DrillTime(best.Key, 0), label));
        }
        return Panel(week ? TT("本周活动", "Activity by hour") : TT("按星期和小时汇总", "Activity by weekday and hour"), pattern);
    }
}
