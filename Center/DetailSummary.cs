using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace Xi;

public partial class App
{
    // End at the last minute in which the software was active. A minute without
    // a foreground sample stays at zero, including gaps between two sessions.
    sealed record ActivityWindow(DateTime Last, long[] Values);
    ActivityWindow? LastActivity(SoftwareUse app)
    {
        if (app.RecentMinutes.Count == 0) return null;
        var last = app.RecentMinutes.Last().Stamp;
        const int count = 12;
        var values = new long[count];
        foreach (var point in app.RecentMinutes)
        {
            long index = count - 1 - (last - point.Stamp) / 60;
            if (index >= 0) values[index] = point.Ms;
        }
        return new(Local(last), values);
    }

    static LinearGradientBrush DetailGradient(string first, string last, bool vertical = false)
    {
        var brush = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = vertical ? new(0, 1) : new(1, 0) };
        brush.GradientStops.Add(new() { Offset = 0, Color = Brush(first).Color });
        var color = Brush(last).Color;
        if (vertical) color.A = 0;
        brush.GradientStops.Add(new() { Offset = 1, Color = color });
        return brush;
    }
    UIElement ActivityPlot(ActivityWindow series)
    {
        var area = new Grid { Height = 58, Margin = new Thickness(0, 3, 0, 3) };
        string ink = Dark ? "74C5FF" : "2779EB";
        var line = new Microsoft.UI.Xaml.Shapes.Path
        {
            Stroke = Brush(ink), StrokeThickness = 2.25,
            StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
        };
        var under = new Microsoft.UI.Xaml.Shapes.Path { Fill = DetailGradient(ink, ink, true), Opacity = .26 };
        var canvas = new Canvas();
        area.Children.Add(canvas);
        var dot = new Ellipse { Width = 9, Height = 9, Fill = Brush(ink), StrokeThickness = 1.7, Stroke = Brush(Dark ? "243D5A" : "F6FAFF") };
        canvas.Children.Add(under);
        canvas.Children.Add(line);
        canvas.Children.Add(dot);
        long peak = Math.Max(1, series.Values.Max());
        int n = series.Values.Length;
        area.SizeChanged += (_, e) =>
        {
            double width = e.NewSize.Width, height = e.NewSize.Height;
            if (width < 12 || height < 12) return;
            double dx = (width - 12) / (n - 1);
            Point PointAt(int i) => new(6 + dx * i, height - 6 - (height - 12) * series.Values[i] / peak);
            PathGeometry Curve(bool fill)
            {
                var figure = new PathFigure { StartPoint = PointAt(0), IsClosed = fill };
                for (int i = 1; i < n; ++i)
                {
                    var prev = PointAt(i - 1);
                    var p = PointAt(i);
                    // Horizontal tangents keep the curve between adjacent observations.
                    figure.Segments.Add(new BezierSegment
                    {
                        Point1 = new(prev.X + dx * .42, prev.Y), Point2 = new(p.X - dx * .42, p.Y), Point3 = p
                    });
                }
                if (fill)
                {
                    figure.Segments.Add(new LineSegment { Point = new(width - 6, height) });
                    figure.Segments.Add(new LineSegment { Point = new(6, height) });
                }
                var geometry = new PathGeometry();
                geometry.Figures.Add(figure);
                return geometry;
            }
            line.Data = Curve(false);
            under.Data = Curve(true);
            var end = PointAt(n - 1);
            Canvas.SetLeft(dot, end.X - 4.5);
            Canvas.SetTop(dot, end.Y - 4.5);
        };
        var chart = Col(0);
        chart.Children.Add(area);
        var first = series.Last.AddMinutes(1 - n);
        chart.Children.Add(Pair(Text(first.ToString("HH:mm"), 11, false, Sub), Text(series.Last.ToString("HH:mm"), 11, false, Sub)));
        var hit = Columns(series.Values.Select((ms, i) =>
        {
            var cell = new Border { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
            string time = first.AddMinutes(i).ToString("MM-dd HH:mm");
            ToolTipService.SetToolTip(cell, $"{time}  ·  {PreciseTime(ms)}");
            return (UIElement)cell;
        }).ToArray(), n, true);
        hit.ColumnSpacing = 0;
        area.Children.Add(hit);
        AutomationProperties.SetName(chart, (Loc.English ? $"Last {n} active minutes · Peak {PreciseTime(peak)} per minute" : $"最近活跃的 {n} 分钟，单分钟峰值 {PreciseTime(peak)}"));
        return chart;
    }
    string DetailPeriod() => period switch
    {
        0 => start.ToString(Loc.T("yyyy 年 M 月 d 日"),Loc.Culture),
        1 => $"{start:yyyy/M/d} – {end.AddDays(-1):yyyy/M/d}",
        2 => start.ToString(Loc.T("yyyy 年 M 月"),Loc.Culture),
        _ => start.ToString(Loc.T("yyyy 年"),Loc.Culture)
    };

    StackPanel DurationDisplay(long ms, bool slim)
    {
        var row = Row();
        row.Spacing = 0;
        row.HorizontalAlignment = HorizontalAlignment.Left;
        void AddPart(long value, string suffix)
        {
            var number = Text(value.ToString(), slim ? 26 : 32, true);
            var unit = Text(suffix, 14, false, Sub);
            unit.Margin = new Thickness(4, slim ? 8 : 12, 8, 0);
            row.Children.Add(number);
            row.Children.Add(unit);
        }
        if (ms >= 3600000) AddPart(ms / 3600000, Loc.T("时"));
        if (ms >= 60000) AddPart(ms / 60000 % 60, Loc.T("分"));
        if (ms < 3600000) AddPart(ms / 1000 % 60, Loc.T("秒"));
        if (ms is > 0 and < 1000) ((TextBlock)row.Children[0]).Text = "< 1";
        ToolTipService.SetToolTip(row, PreciseTime(ms));
        return row;
    }
    Border UsageHero(SoftwareUse a, ActivityWindow? series, bool slim)
    {
        var duration = Col(2);
        duration.VerticalAlignment = VerticalAlignment.Center;
        duration.Children.Add(Text(Loc.T("前台使用时长"), 13, false, Sub));
        duration.Children.Add(DurationDisplay(a.Ms, slim));
        double share = a.Ms * 100d / Math.Max(1, active);
        string pct = share is > 0 and < .05 ? "< 0.1%" : share.ToString("0.#") + "%";
        var percent = Row(Text(Loc.T("占总时长"), 12, false, Sub), Text(pct, 13, true, Accent));
        percent.Spacing = 5;
        duration.Children.Add(percent);
        var panel = new Grid { ColumnSpacing = 15 };
        panel.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        panel.ColumnDefinitions.Add(new());
        panel.Children.Add(duration);
        if (series != null && (!slim || root.ActualWidth >= 410))
        {
            panel.ColumnDefinitions[0].MinWidth = slim ? 136 : 185;
            var trend = Col(1);
            string caption = period == 0 ? Loc.T("每分钟前台时长") : series.Last.ToString(Loc.T("M 月 d 日"),Loc.Culture) + Loc.T(" · 每分钟");
            trend.Children.Add(slim ? Text(caption, 12, false, Sub)
                : Pair(Text(caption, 12, false, Sub), Text(Loc.T("峰值 ") + PreciseTime(series.Values.Max()), 12, false, Sub)));
            trend.Children.Add(ActivityPlot(series));
            Grid.SetColumn(trend, 1);
            panel.Children.Add(trend);
        }
        return new Border
        {
            Child = panel, CornerRadius = new CornerRadius(12),
            Padding = slim ? new Thickness(14, 9, 14, 9) : new Thickness(20, 14, 20, 15),
            Background = Dark ? DetailGradient("233651", "213049") : DetailGradient("EAF3FF", "F3F8FF")
        };
    }
    Grid DetailMetrics(SoftwareUse a, bool slim)
    {
        bool stack = slim && root.ActualWidth < 410;
        UIElement Metric(string glyph, string label, string value, int index)
        {
            var block = Col(5);
            var caption = slim && !stack ? Row(Text(label, 12, false, Sub)) : Row(Icon(glyph, 14, Sub), Text(label, 12, false, Sub));
            caption.Spacing = 6;
            block.Children.Add(caption);
            var amount = Text(value, slim ? 14 : 18, true);
            ToolTipService.SetToolTip(amount, value);
            block.Children.Add(amount);
            bool first = index % (stack ? 2 : 4) == 0;
            return new Border
            {
                Child = block, Padding = new Thickness(first ? 4 : (slim ? 8 : 17), 0, 0, 0),
                BorderThickness = new Thickness(first ? 0 : 1, 0, 0, 0), BorderBrush = Brush(DetailLine)
            };
        }
        var metrics = Columns([
            Metric("\uE8A7", Loc.T("切入前台"), (Loc.English ? $"{a.Entries:N0}" : $"{a.Entries:N0} 次"), 0),
            Metric("\uE765", Loc.T("键盘"), $"{a.Keys:N0}", 1),
            Metric("\uE962", Loc.T("鼠标点击"), $"{a.Clicks:N0}", 2),
            Metric("\uE916", Loc.T("最长连续"), a.Longest < 3600000 ? PreciseTime(a.Longest) : Time(a.Longest), 3)
        ], stack ? 2 : 4, true);
        metrics.ColumnSpacing = 2;
        metrics.Margin = new Thickness(0, 20, 0, 14);
        ToolTipService.SetToolTip(metrics.Children[3], (Loc.English ? $"Longest session (est.)  {PreciseTime(a.Longest)}" : $"最长连续使用时长（估算）  {PreciseTime(a.Longest)}"));
        return metrics;
    }
    string DetailLine => Dark ? "384353" : "E4EAF2";
}
