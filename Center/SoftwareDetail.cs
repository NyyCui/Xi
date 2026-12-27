using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System.Runtime.InteropServices;

namespace Xi;

public partial class App
{
    async void AppInfo(SoftwareUse a)
    {
        if (openDialog != null || closed || moving) return;
        try { await ShowDetails(a); }
        catch (COMException) { if (!closed) Info(Loc.T("应用详情"), Empty(Loc.T("请关闭当前对话框后重试。"))); }
    }

    // Keep native modal focus, Escape, backdrop and transitions. Only this
    // dialog uses the larger surface, with the dismissal action in the header.
    async Task ShowDetails(SoftwareUse app, string? captureId = null)
    {
        var (dialog, layout, close) = DialogFrame(app.Product.Title + " · " + Loc.T("使用详情"));
        dialog.Resources["ContentDialogMaxWidth"] = 800d;
        var labels = Col(2);
        var name = Text(app.Product.Title, 21, true);
        ToolTipService.SetToolTip(name, app.Product.Title);
        labels.Children.Add(name);
        string subtitle = app.Product == SoftwareCatalog.Unknown ? DetailPeriod() : app.Category.Name + "  ·  " + DetailPeriod();
        labels.Children.Add(Text(subtitle, 12, false, Sub));
        var icon = SoftwareIcon(app.Product.Path, app.Product.Title, 42, immediate: true);
        var top = Pair(Leading(icon, labels), close);
        layout.Children.Add(top);
        var summary = new Border();
        layout.RowDefinitions.Insert(1, new() { Height = GridLength.Auto });
        Grid.SetRow(summary, 1);
        layout.Children.Add(summary);
        var viewer = new ScrollViewer
        {
            HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, IsTabStop = false
        };
        Grid.SetRow(viewer, 2);
        layout.Children.Add(viewer);

        DateTime first = start, until = end;
        var series = LastActivity(app);
        var live = Col(2);
        int current = 0;
        (bool Slim, bool Short, bool Tiny)? previous = null;
        Action<int, bool>? showTab = null;
        string[] tabs = app.Product == SoftwareCatalog.Unknown
            ? [Loc.T("进程明细"), Loc.T("活跃记录")] : [Loc.T("进程明细"), Loc.T("活跃记录"), Loc.T("正在运行"), Loc.T("按键热力图")];
        var buttons = new Button[tabs.Length];
        void Fit()
        {
            layout.Width = Math.Clamp(root.ActualWidth - 46, 220, 720);
            layout.MaxHeight = Math.Clamp(root.ActualHeight - 52, 176, 656);
            bool slim = layout.Width < 525;
            bool shortView = layout.MaxHeight < (root.ActualWidth < 410 ? 580 : 477);
            // Constrain the whole surface. A fixed ScrollViewer height inside
            // a shorter star row leaves the last rows unreachable.
            double targetHeight = slim ? 523 : app.Members.Count > 2 ? 616 : 565;
            layout.Height = shortView ? double.NaN : Math.Min(targetHeight, layout.MaxHeight);
            if (previous == (slim, shortView, root.ActualWidth < 410)) return;
            previous = (slim, shortView, root.ActualWidth < 410);
            int gap = slim ? 17 : 24;
            top.Margin = new Thickness(gap, 19, gap - 6, 17);
            var body = Col(0);
            body.Margin = new Thickness(gap, 0, gap, 0);
            var hero = UsageHero(app, series, slim);
            var metrics = DetailMetrics(app, slim);
            body.Children.Add(hero);
            body.Children.Add(metrics);

            var bar = Row();
            bar.Spacing = slim ? 0 : 10;
            var underline = new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = Brush(DetailLine),
                Child = bar, Margin = new Thickness(0, 0, 0, 10)
            };
            body.Children.Add(underline);
            // On a desktop, tab labels and the close button stay in place while
            // only the rows scroll. Very short windows scroll the summary as well.
            var host = new Border { VerticalAlignment = VerticalAlignment.Top };
            if (summary.Child is StackPanel oldSummary) oldSummary.Children.Clear();
            if (viewer.Content is StackPanel oldBody) oldBody.Children.Clear();
            summary.Child = null;
            viewer.Content = null;
            viewer.Margin = new Thickness(0, 0, 0, 14);
            if (shortView)
            {
                body.Margin = new Thickness(gap, 0, gap, 0);
                body.Children.Add(host);
                viewer.Content = body;
            }
            else
            {
                summary.Child = body;
                host.Margin = new Thickness(gap, 0, gap, 0);
                viewer.Content = host;
            }
            var titles = new TextBlock[tabs.Length];
            var marks = new Border[tabs.Length];
            void Select(int index, bool animate)
            {
                current = index;
                for (int i = 0; i < tabs.Length; i++)
                {
                    bool selected = i == index;
                    titles[i].Foreground = Brush(selected ? Accent : Sub);
                    titles[i].FontWeight = selected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
                    marks[i].Opacity = selected ? 1 : 0;
                    AutomationProperties.SetItemStatus(buttons[i], selected ? Loc.T("已选择") : "");
                }
                hero.Visibility = metrics.Visibility = index == 3 ? Visibility.Collapsed : Visibility.Visible;
                if (index == 3) host.Child = AppKeysView(app,first,until,true);
                else if (index == 0) host.Child = DetailMembers(app, slim);
                else if (index == 1) host.Child = DetailHistory(app);
                else
                {
                    host.Child = live;
                    if (live.Children.Count == 0) _ = CurrentProcesses(app.Product, live, slim);
                }
                if (!shortView) viewer.ChangeView(null, 0, null, true);
                if (animate) Reveal(host, true);
            }
            for (int i = 0; i < tabs.Length; i++)
            {
                int slot = i;
                var panel = Col(0);
                string caption = root.ActualWidth < 410 ? new[] { Loc.T("进程"), Loc.T("活跃"), Loc.T("运行"), Loc.T("键位") }[i] : tabs[i];
                var label = Row(titles[i] = Text(caption, slim ? 13 : 14, true));
                label.Spacing = 5;
                if (i == 0 && !slim)
                {
                    label.Children.Add(new Border
                    {
                        Padding = new Thickness(6, 1, 6, 1), Background = Brush(Dark ? "354359" : "EAF0F9"),
                        CornerRadius = new CornerRadius(6), Child = Text(app.Members.Count.ToString(), 11, true, Sub)
                    });
                }
                var button = buttons[i] = Flat(label, () => { if (current != slot) Select(slot, true); }, tabs[i]);
                button.Padding = new Thickness(slim ? 5 : 8, 5, slim ? 5 : 8, 5);
                button.MinWidth = 0;
                button.Height = 36;
                panel.Children.Add(button);
                var mark = marks[i] = new Border
                {
                    Height = 3, Margin = new Thickness(8, 2, 8, 0), CornerRadius = new CornerRadius(2),
                    Background = Brush(Accent)
                };
                panel.Children.Add(mark);
                bar.Children.Add(panel);
            }
            live = Col(2);
            showTab = Select;
            Select(current, false);
        }
        var opened = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (captureId != null) dialog.Opened += (_, _) => opened.TrySetResult(true);
        var pending = PresentDialog(dialog, layout, Fit, () =>
        {
            showTab = null;
            Array.Clear(buttons);
            live.Children.Clear();
            summary.Child = null;
            viewer.Content = null;
        });
        if (captureId != null)
        {
            try
            {
                await opened.Task.WaitAsync(TimeSpan.FromSeconds(4));
                await Task.Delay(475);
                if (viewer.ScrollableWidth > 1 || layout.ActualWidth > root.ActualWidth || layout.ActualHeight > root.ActualHeight)
                    throw new Exception("Application details overflow");
                if (captureId == "app-heat")
                {
                    showTab!(3,false);
                    for (int i=0; i<35 && !Elements<TextBlock>(layout).Any(t=>t.Text.StartsWith(Loc.T("最高频"))); i++)
                        await Task.Delay(80);
                    if (!Elements<TextBlock>(layout).Any(t=>t.Text.StartsWith(Loc.T("最高频"))) || viewer.ScrollableWidth > 1)
                        throw new Exception("App key tab failed");
                    await Task.Delay(160);
                }
                await Capture(captureId, layout);
                if (captureId == "detail-compact")
                {
                    win.AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(482 * Scale), (int)(570 * Scale)));
                    await Task.Delay(340);
                    if (previous?.Slim != true || viewer.ScrollableWidth > 1) throw new Exception("Narrow details layout failed");
                    await Capture("detail-slim", layout);
                }
                if (captureId == "detail-1")
                {
                    double height = layout.ActualHeight;
                    showTab!(1, true);
                    await Task.Delay(230);
                    await Capture("detail-history", layout);
                    if (tabs.Length > 2)
                    {
                        showTab(2, true);
                        if (liveSample is { } running) await running;
                        await Task.Delay(230);
                        if (live.Children.Count < 2) throw new Exception("Current processes did not load");
                        await Capture("detail-running", layout);
                    }
                    if (previous?.Short == false && Math.Abs(layout.ActualHeight - height) > 1)
                        throw new Exception("Details changed height");
                    showTab(0, false);
                }
            }
            finally { dialog.Hide(); }
        }
        await pending;
    }
}
