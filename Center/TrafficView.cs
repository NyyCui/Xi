using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Runtime.InteropServices;

namespace Xi;

public partial class App
{
    string TrafficBlue => Dark ? "7DBEFF" : "2779E5";
    string TrafficTeal => Dark ? "49D4BD" : "009980";
    static string BytesLabel(decimal bytes) => bytes switch
    {
        >= 1099511627776m => $"{bytes / 1099511627776m:0.##} TB",
        >= 1073741824m => $"{bytes / 1073741824m:0.##} GB",
        >= 1048576m => $"{bytes / 1048576m:0.#} MB",
        >= 1024m => $"{bytes / 1024m:0.#} KB",
        _ => $"{bytes:0} B"
    };

    static string TrafficWindow(DateTime from, DateTime until)
    {
        if (until <= from) return from.ToString("yyyy/M/d");
        bool midnight = until.TimeOfDay == TimeSpan.Zero;
        var last = midnight ? until.AddDays(-1) : until;
        if (from.Date == last.Date)
            return $"{from:yyyy/M/d}  {from:HH:mm} – " + (midnight ? "24:00" : $"{until:HH:mm}");
        return $"{from:yyyy/M/d} – {last:yyyy/M/d}" + (midnight ? "" : $" {until:HH:mm}");
    }

    // A pair of proportional columns keeps the ratio correct on resize and at
    // fractional DPI. All-zero samples have already been removed by Group.
    Grid TrafficBar(decimal value, decimal total, string rest, int height)
    {
        double portion = (double)(value / total);
        var track = new Grid { Height = height, CornerRadius = new CornerRadius(height / 2d) };
        track.ColumnDefinitions.Add(new() { Width = new GridLength(portion, GridUnitType.Star) });
        track.ColumnDefinitions.Add(new() { Width = new GridLength(1 - portion, GridUnitType.Star) });
        var filled = new Border { Background = Brush(TrafficBlue) };
        var remainder = new Border { Background = Brush(rest) };
        Grid.SetColumn(remainder, 1);
        track.Children.Add(filled);
        track.Children.Add(remainder);
        return track;
    }

    UIElement TrafficSummary(TrafficReport data, bool slim)
    {
        var stack = Col(13);
        var metrics = new Grid { ColumnSpacing = slim ? 8 : 20 };
        void Metric(string caption, decimal value, string? tint = null)
        {
            int column = metrics.Children.Count;
            metrics.ColumnDefinitions.Add(new() { Width = new GridLength(column == 0 ? 1.1 : 1, GridUnitType.Star) });
            var box = Col(3);
            var label = Text(caption, 12, false, Sub);
            if (tint != null)
            {
                var legend = Row(new Border { Width = 8, Height = 8, Background = Brush(tint), CornerRadius = new CornerRadius(4) }, label);
                legend.Spacing = 6;
                box.Children.Add(legend);
            }
            else box.Children.Add(label);
            box.Children.Add(Text(BytesLabel(value), slim ? 15 : 21, true));
            Grid.SetColumn(box, column);
            metrics.Children.Add(box);
        }
        Metric(Loc.T("总流量"), data.Total);
        Metric(Loc.T("下载"), data.Down, TrafficBlue);
        Metric(Loc.T("上传"), data.Up, TrafficTeal);
        stack.Children.Add(metrics);
        stack.Children.Add(TrafficBar(data.Down, data.Total, TrafficTeal, 6));
        return new Border
        {
            Child = stack, Padding = new Thickness(slim ? 12 : 18, 13, slim ? 12 : 18, 15),
            CornerRadius = new CornerRadius(12),
            Background = Dark ? DetailGradient("203B5B", "1D3B40") : DetailGradient("EBF3FF", "E8F8F5")
        };
    }

    FrameworkElement TrafficIcon(TrafficIdentity app)
    {
        if (app.Key is "system" or "unresolved")
            return new Border
            {
                Child = Icon(app.Key == "system" ? "\uE713" : "\uE8A9", 17, Sub),
                Width = 32, Height = 32, CornerRadius = new CornerRadius(9),
                Background = Brush(Dark ? "344056" : "EBEFF6")
            };
        var tile = (Border)SoftwareIcon(app.Path, app.Title, 32, immediate: true);
        if (app.Logo == null || app.Path != null) return tile;
        async void Load(object sender, RoutedEventArgs args)
        {
            tile.Loaded -= Load;
            try
            {
                using var stream = await app.Logo.OpenReadAsync();
                if (closed || !tile.IsLoaded || stream == null) return;
                var bitmap = new BitmapImage { DecodePixelWidth = 64 };
                await bitmap.SetSourceAsync(stream);
                if (closed || !tile.IsLoaded) return;
                tile.Child = new Image { Source = bitmap, Width = 32, Height = 32 };
                tile.Background = null;
            }
            catch (Exception) { /* A missing package logo leaves the initials in place. */ }
        }
        tile.Loaded += Load;
        return tile;
    }

    UIElement TrafficLine(TrafficRow? item, decimal total, bool slim, bool tiny)
    {
        var grid = new Grid { ColumnSpacing = slim ? 8 : 14 };
        grid.ColumnDefinitions.Add(new());
        var app = item?.App;
        string down = item == null ? Loc.T("下载") : BytesLabel(item.Down);
        string up = item == null ? Loc.T("上传") : BytesLabel(item.Up);
        string sum = item == null ? Loc.T("总流量") : BytesLabel(item.Total);
        string percent = item == null ? "" : item.Total / total < .001m ? "<0.1%" : $"{item.Total * 100 / total:0.#}%";
        void Amount(string value, bool strong)
        {
            int column = grid.ColumnDefinitions.Count;
            grid.ColumnDefinitions.Add(new() { Width = new GridLength(tiny ? 74 : 91) });
            var label = Text(value, item == null || tiny ? 12 : 13, strong && app != null, strong && app != null ? null : Sub);
            label.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(label, column);
            grid.Children.Add(label);
        }
        if (item == null) grid.Children.Add(Text(Loc.T("应用及占比"), 12, false, Sub));
        else
        {
            var detail = Col(2);
            detail.Children.Add(Text(item.App.Title, 14, true));
            var bar = TrafficBar(item.Total, total, Dark ? "39475D" : "E8EEF7", 4);
            bar.VerticalAlignment = VerticalAlignment.Center;
            var share = Text(percent, 11, false, Sub);
            share.MinWidth = 39;
            var ratio = Pair(bar, share);
            ratio.ColumnSpacing = 7;
            detail.Children.Add(ratio);
            var identity = Leading(TrafficIcon(item.App), detail);
            if (slim)
            {
                var line = Col(4);
                line.Children.Add(identity);
                var extra = Text((Loc.English ? $"Down {down}    Up {up}" : $"下载 {down}    上传 {up}"), 12, false, Sub);
                extra.TextWrapping = TextWrapping.Wrap;
                extra.Margin = new Thickness(tiny ? 0 : 43, 0, 0, 0);
                line.Children.Add(extra);
                grid.Children.Add(line);
            }
            else grid.Children.Add(identity);
            string description = (Loc.English ? $"{item.App.Title}, downloaded {down}, uploaded {up}, total {sum}, share {percent}" : $"{item.App.Title}，下载 {down}，上传 {up}，合计 {sum}，占比 {percent}");
            ToolTipService.SetToolTip(grid, description);
            AutomationProperties.SetName(grid, description);
        }
        if (!slim) { Amount(down, false); Amount(up, false); }
        Amount(sum, true);
        return new Border
        {
            Child = grid, Padding = new Thickness(0, item == null ? 14 : 9, 0, 9),
            BorderBrush = Brush(DetailLine), BorderThickness = new Thickness(0, 0, 0, 1)
        };
    }

    static IReadOnlyList<TrafficRow> TrafficRanking(TrafficReport report,int order)
        => order == 0 ? report.Rows : report.Rows
            .OrderByDescending(x=>order==1 ? x.Down : x.Up).ThenByDescending(x=>x.Total)
            .ThenBy(x=>x.App.Title).ToArray();

    UIElement TrafficBody(TrafficReport data, double width, bool inline = false)
    {
        bool slim = width < 546, tiny = width < 392;
        int gap = inline ? 0 : slim ? 16 : 23;
        var body = Col(0);
        body.Margin = new Thickness(gap, 0, gap, inline ? 0 : 12);
        if (data.Notice is { } notice)
        {
            var message = Text(notice, 14, false, Sub);
            message.TextWrapping = TextWrapping.Wrap;
            body.Children.Add(Panel("", Leading(Icon("\uE946", 18, Accent), message)));
            return body;
        }
        if (!tiny) body.Children.Add(TrafficSummary(data, slim));
        else
        {
            body.Children.Add(Panel("", Kv(Loc.T("总流量"), BytesLabel(data.Total)), Kv(Loc.T("下载"), BytesLabel(data.Down)),
                Kv(Loc.T("上传"), BytesLabel(data.Up)), TrafficBar(data.Down, data.Total, TrafficTeal, 5)));
        }
        var ordering = new ComboBox
        {
            ItemsSource = Loc.English ? new[] { "By total", "By download", "By upload" } :
                new[] { "按总量", "按下载", "按上传" },
            SelectedIndex = trafficOrder, MinWidth = tiny ? 100 : 125
        };
        AutomationProperties.SetName(ordering, Loc.English ? "Sort app usage" : "应用流量排序");
        var order = Pair(Text(Loc.English ? "Top apps" : "应用排行",15,true),ordering);
        order.Margin = new Thickness(0,14,0,0);
        body.Children.Add(order);
        body.Children.Add(TrafficLine(null, data.Total, slim, tiny));
        var results = new Border();
        void Sort()
        {
            var rows = TrafficRanking(data, trafficOrder);
            results.Child = Batch(rows,20,(row,_)=>TrafficLine(row,data.Total,slim,tiny));
        }
        ordering.SelectionChanged += (_,_) =>
        {
            if (ordering.SelectedIndex < 0 || ordering.SelectedIndex == trafficOrder) return;
            trafficOrder = ordering.SelectedIndex;
            Sort();
        };
        Sort();
        body.Children.Add(results);
        return body;
    }
}
