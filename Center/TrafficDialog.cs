using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Runtime.InteropServices;

namespace Xi;

public partial class App
{
    async void Attributed(DateTime from,DateTime until)
    {
        if (closed || moving || openDialog != null) return;
        try { await ShowTraffic(from, until < DateTime.Now ? until : DateTime.Now); }
        catch (Exception e) when (e is COMException or InvalidOperationException)
        {
            if (!closed && !exitPending) Info(Loc.T("应用流量"), Text(Loc.T("暂时无法显示流量记录，请稍后重试。")));
        }
    }

    async Task ShowTraffic(DateTime from, DateTime until, TrafficReport? fixture = null, string? captureId = null)
    {
        var (dialog, layout, close) = DialogFrame(Loc.T("应用流量"));
        var badge = new Border
        {
            Child = Icon("\uE839", 19, Accent), Width = 39, Height = 39,
            CornerRadius = new CornerRadius(11), Background = Brush(Dark ? "2B435F" : "EBF3FF")
        };
        var labels = Col(2);
        labels.Children.Add(Text(Loc.T("应用流量"), 20, true));
        var range = Text(Loc.T("当前网络  ·  ") + TrafficWindow(from, until), 12, false, Sub);
        range.TextWrapping = TextWrapping.Wrap;
        labels.Children.Add(range);
        var header = Pair(Leading(badge, labels), close);
        layout.Children.Add(header);

        var busy = new ProgressRing { IsActive = true, Width = 22, Height = 22 };
        var wait = Row(busy, Text(Loc.T("正在读取流量记录…"), 14, false, Sub));
        wait.Margin = new Thickness(24, 18, 0, 30);
        var viewer = new ScrollViewer
        {
            HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, IsTabStop = false, Content = wait
        };
        Grid.SetRow(viewer, 1);
        layout.Children.Add(viewer);

        var origin = Text(Loc.T("来自 Windows 网络历史，统计范围可能与汐的采样不同。"), 12, false, Sub);
        origin.TextWrapping = TextWrapping.Wrap;
        var footer = Leading(Icon("\uE946", 14, Sub), origin);
        footer.BorderThickness = new Thickness(0, 1, 0, 0);
        footer.BorderBrush = Brush(DetailLine);
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        Grid.SetRow(footer, 2);
        layout.Children.Add(footer);
        int lastMode = -1;
        TrafficReport? result = null;

        void Fit()
        {
            layout.MaxHeight = Math.Clamp(root.ActualHeight - 58, 160, 670);
            layout.Width = Math.Clamp(root.ActualWidth - 46, 220, result?.Notice == null ? 620 : 456);
            bool tiny = layout.Width < 392, slim = layout.Width < 546;
            int mode = tiny ? 2 : slim ? 1 : 0;
            int gap = slim ? 16 : 23;
            bool shortView = layout.MaxHeight < 340;
            badge.Visibility = tiny ? Visibility.Collapsed : Visibility.Visible;
            header.Margin = new Thickness(gap, shortView ? 8 : 18, gap - 6, shortView ? 8 : 16);
            footer.Padding = new Thickness(gap, 12, gap, 13);
            footer.Visibility = shortView ? Visibility.Collapsed : Visibility.Visible;
            if (result != null && mode != lastMode)
            {
                lastMode = mode;
                viewer.Content = TrafficBody(result, layout.Width);
            }
        }
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = timeout.Token;
        try
        {
            var pending = PresentDialog(dialog, layout, Fit, () =>
            {
                busy.IsActive = false;
                viewer.Content = null;
            });
            var read = fixture == null
                ? Task.Run(() => TrafficReport.Read(from, until, catalog, token))
                : Task.FromResult(fixture);
            if (await Task.WhenAny(pending, read) == read && !pending.IsCompleted && !closed && !dismissingDialog)
            {
                result = await read;
                busy.IsActive = false;
                Fit();
                Reveal(viewer, true);
                if (captureId != null)
                {
                    await Task.Delay(550);
                    for(int i=0;i<40 && (!layout.IsLoaded || viewer.ViewportHeight<50);i++)
                        await Task.Delay(50);
                    layout.UpdateLayout();
                    if (!layout.IsLoaded || layout.ActualWidth > root.ActualWidth || layout.ActualHeight > root.ActualHeight
                        || viewer.ScrollableWidth > 1 || viewer.ViewportHeight < 50)
                        throw new Exception($"Traffic layout {captureId} loaded={layout.IsLoaded}, dialog={layout.ActualWidth}x{layout.ActualHeight}, root={root.ActualWidth}x{root.ActualHeight}, overflow={viewer.ScrollableWidth}, viewport={viewer.ViewportHeight}");
                    await Capture(captureId, layout);
                    dialog.Hide();
                }
            }
            await pending;
        }
        finally
        {
            timeout.Cancel();
            if (openDialog == dialog && !dismissingDialog && !closed) dialog.Hide();
        }
    }
}
