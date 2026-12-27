using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using PlotPath = Microsoft.UI.Xaml.Shapes.Path;

namespace Xi;
public partial class App
{
    // Only points change during a refresh. Keep axes, labels, and the WinUI
    // shapes attached to avoid restarting controls or losing pointer focus.
    sealed class LiveChart
    {
        readonly Canvas plot = new() { Height = 62, IsHitTestVisible = false };
        readonly LiveLine[] series;
        readonly TextBlock value, caption;
        readonly TextBlock? extra;
        readonly int metric;
        readonly List<LivePoint> points;
        public UIElement Card { get; }

        sealed class LiveLine
        {
            readonly PlotPath stroke = new() { StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
            readonly PlotPath? fill;
            readonly Ellipse tip = new() { Width = 6, Height = 6, Visibility = Visibility.Collapsed };
            readonly Func<LivePoint, double> select;
            public LiveLine(Canvas plot, Func<LivePoint, double> pick, string color, bool shade)
            {
                select = pick;
                tip.Fill = stroke.Stroke = Brush(color);
                if (shade)
                {
                    fill = new() { Fill = Brush(color), Opacity = .11 };
                    plot.Children.Add(fill);
                }
                plot.Children.Add(stroke);
                plot.Children.Add(tip);
            }

            public void Draw(List<LivePoint> points, double width, double height, double max)
            {
                var graph = new PathGeometry();
                var area = fill == null ? null : new PathGeometry();
                PathFigure? run = null;
                PolyLineSegment? line = null, shaded = null;
                long now = points[^1].Tick;
                tip.Visibility = Visibility.Collapsed;
                for (int i = 0; i < points.Count; i++)
                {
                    double level = select(points[i]);
                    if (!double.IsFinite(level)) continue;
                    var p = new Point(3 + (width - 6) * (1 - (now - points[i].Tick) / 60000d),
                        3 + (height - 6) * (1 - Math.Clamp(level / max, 0, 1)));
                    if (run == null)
                    {
                        run = new PathFigure { StartPoint = p };
                        line = new PolyLineSegment { Points = new PointCollection() };
                        if (area != null) shaded = new PolyLineSegment { Points = new PointCollection() };
                        run.Segments.Add(line);
                        graph.Figures.Add(run);
                    }
                    else
                    {
                        line!.Points.Add(p);
                        shaded?.Points.Add(p);
                    }
                    bool latest = i == points.Count - 1;
                    if (latest)
                    {
                        Canvas.SetLeft(tip, p.X - 3);
                        Canvas.SetTop(tip, p.Y - 3);
                        tip.Visibility = Visibility.Visible;
                    }
                    if (!latest && double.IsFinite(select(points[i + 1]))) continue;
                    if (area != null && line!.Points.Count > 0)
                    {
                        var region = new PathFigure { StartPoint = run.StartPoint, IsClosed = true };
                        region.Segments.Add(shaded!);
                        region.Segments.Add(new LineSegment { Point = new(p.X, height - 3) });
                        region.Segments.Add(new LineSegment { Point = new(run.StartPoint.X, height - 3) });
                        area.Figures.Add(region);
                    }
                    run = null;
                }
                stroke.Data = graph;
                if (fill != null) fill.Data = area;
            }
        }

        public LiveChart(App app, List<LivePoint> history, int index)
        {
            points = history;
            metric = index;
            string[] labels = ["CPU", Loc.T("内存"), "GPU", Loc.T("磁盘"), Loc.T("网络")];
            string[] palette = app.Dark ? ["65ADFF","B796FF","36CEB9","FFB478"] :
                ["206ADC","8146D9","008477","BC5B10"];
            int first = index < 3 ? index : index == 3 ? 0 : 2;
            var body = Col(6);
            value = Text("—", index < 3 ? (app.narrow ? 18 : 21) : 14, true, palette[first]);
            caption = Text(Loc.T("等待采样"), 12, false, app.Sub);
            if (index < 3) caption.TextWrapping = TextWrapping.Wrap;
            var title = Text(index == 1 && app.narrow && Loc.English ? "RAM" : labels[index], 15, true);
            if (index < 3)
            {
                Func<LivePoint, double> pick = index switch { 0 => p => p.Cpu, 1 => p => p.Ram, _ => p => p.Gpu };
                series = [new(plot, pick, palette[first], true)];
                body.Children.Add(Pair(title, value));
            }
            else
            {
                bool disk = index == 3;
                extra = Text("—", 14, true, palette[first + 1]);
                series = [new(plot, disk ? p => p.Read : p => p.Down, palette[first], false),
                    new(plot, disk ? p => p.Write : p => p.Up, palette[first + 1], false)];
                body.Children.Add(Pair(title, caption));
                body.Children.Add(Pair(value, extra));
            }
            var background = new Grid();
            foreach (var anchor in new[] { VerticalAlignment.Top, VerticalAlignment.Center, VerticalAlignment.Bottom })
                background.Children.Add(new Border { Height = 1, VerticalAlignment = anchor,
                    Background = Brush(app.Dark ? "39445B" : "EAF0F8"), Margin = new Thickness(3) });
            background.Children.Add(plot);
            body.Children.Add(background);
            if (index < 3) body.Children.Add(caption);
            Card = app.Panel("", body);
            plot.SizeChanged += (_, _) => Draw();
        }
        public static string Rate(double speed) => double.IsFinite(speed) ? Size((long)speed) + "/s" : "—";
        static string Percent(double load) => double.IsFinite(load) ? $"{load:F1}%" : "—";
        double scale = 100;
        public void Update(LiveSample sample, bool network)
        {
            var p = sample.Point;
            string missing = sample.Warming ? Loc.T("正在采样…") : Loc.T("计数器不可用");
            switch (metric)
            {
                case 0:
                    value.Text = Percent(p.Cpu);
                    caption.Text = sample.Cores.Length > 0 ? (Loc.English ? Loc.Count(sample.Cores.Length, "logical processor", "logical processors") : $"{sample.Cores.Length} 个逻辑处理器") : missing;
                    break;
                case 1:
                    value.Text = Percent(p.Ram);
                    caption.Text = sample.Total > 0 ? $"{Size(sample.Used)} / {Size(sample.Total)}" : Loc.T("内存信息不可用");
                    break;
                case 2:
                    value.Text = Percent(p.Gpu);
                    caption.Text = sample.Engine.Length > 0 ? (Loc.English ? $"Busiest engine  ·  {sample.Engine}" : $"最忙引擎  ·  {sample.Engine}") : missing;
                    break;
                default:
                    bool disk = metric == 3;
                    value.Text = (disk ? Loc.T("读取  ") : Loc.T("下载  ")) + Rate(disk ? p.Read : p.Down);
                    extra!.Text = (disk ? Loc.T("写入  ") : Loc.T("上传  ")) + Rate(disk ? p.Write : p.Up);
                    scale = 0;
                    foreach (var item in points)
                    {
                        double high = disk ? double.MaxNumber(item.Read, item.Write) : double.MaxNumber(item.Down, item.Up);
                        if (high > scale) scale = high;
                    }
                    bool ok = disk ? double.IsFinite(p.Read) || double.IsFinite(p.Write) : double.IsFinite(p.Down) || double.IsFinite(p.Up);
                    caption.Text = ok ? Loc.T("峰值 ") + Rate(scale) : !disk && !network ? Loc.T("网卡流量已关闭") :
                        disk || sample.Warming ? missing : Loc.T("没有可用的物理网卡");
                    scale = Math.Max(1, scale);
                    break;
            }
            Draw();
        }

        void Draw()
        {
            if (points.Count == 0 || plot.ActualWidth < 8) return;
            foreach (var line in series) line.Draw(points, plot.ActualWidth, plot.Height, scale);
        }
    }
}
