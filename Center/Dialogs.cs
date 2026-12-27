using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Xi;

public partial class App
{
    bool dismissingDialog;
    Action? afterDialog;

    // Keep native modal focus, Escape, and the built-in backdrop animation.
    // A navigation request or settings save can arrive during that animation.
    void DismissDialogThen(Action next)
    {
        if (closed || moving || exitPending) return;
        if (openDialog == null) { next(); return; }
        afterDialog = next;
        if (!dismissingDialog) openDialog.Hide();
    }

    async Task PresentDialog(ContentDialog dialog, Grid layout, Action fit, Action release)
    {
        if (closed || moving || exitPending || openDialog != null) return;
        fit();
        var pageHost = content;
        // On return from a chart tap, WinUI can restore focus to a control
        // outside the viewport (e.g. a date selector above the chart).
        // Intercept its auto-scroll on the page only, never inside the modal.
        void KeepPosition(UIElement sender, BringIntoViewRequestedEventArgs e) => e.Handled = true;
        void Resize(object sender, SizeChangedEventArgs e) { if (!dismissingDialog) fit(); }
        void Closing(ContentDialog sender, ContentDialogClosingEventArgs e) => dismissingDialog = true;
        void Release(object sender, RoutedEventArgs? e)
        {
            layout.Unloaded -= Release;
            if (closed) return;
            dialog.Content = null;
            layout.Children.Clear();
            release();
        }
        pageHost.BringIntoViewRequested += KeepPosition;
        root.SizeChanged += Resize;
        dialog.Closing += Closing;
        openDialog = dialog;
        bool hitTest = rail.IsHitTestVisible;
        try
        {
            // The popup stops hit-testing at the start of its exit animation.
            // A second click must not land on a chart or button underneath.
            rail.IsHitTestVisible = false;
            await dialog.ShowAsync();
        }
        finally
        {
            root.SizeChanged -= Resize;
            dialog.Closing -= Closing;
            pageHost.BringIntoViewRequested -= KeepPosition;
            openDialog = null;
            dismissingDialog = false;
            var next = afterDialog;
            afterDialog = null;
            if (!closed)
            {
                rail.IsHitTestVisible = hitTest;
                // ShowAsync and visual-tree removal need not complete in the
                // same frame. Never empty a still-attached popup.
                if (layout.IsLoaded) layout.Unloaded += Release;
                else Release(layout, null);
                if (!moving && !exitPending) next?.Invoke();
            }
        }
    }

    (ContentDialog Dialog, Grid Layout, Button Close) DialogFrame(string title)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root.XamlRoot, RequestedTheme = root.ActualTheme,
            CornerRadius = new CornerRadius(10), Background = Brush(Card)
        };
        dialog.Resources["ContentDialogPadding"] = new Thickness(0);
        dialog.Resources["ContentDialogTitleMargin"] = new Thickness(0);
        dialog.Resources["ContentDialogSeparatorThickness"] = new Thickness(0);
        dialog.Resources["ContentDialogMaxWidth"] = 660d;
        dialog.Resources["ContentDialogMinWidth"] = 200d;
        dialog.Resources["ContentDialogTopOverlay"] = Brush(Card);
        dialog.Resources["OverlayCornerRadius"] = new CornerRadius(10);
        AutomationProperties.SetName(dialog, title);
        var layout = new PointerSurface { Background = Brush(Card), CornerRadius = new CornerRadius(9) };
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new());
        dialog.Content = layout;
        var close = Flat(Icon("\uE711", 14), () =>
        {
            if (openDialog == dialog && !dismissingDialog) dialog.Hide();
        }, Loc.T("关闭"));
        close.Height = close.Width = 32;
        close.CornerRadius = new CornerRadius(8);
        close.FocusVisualPrimaryThickness = new Thickness(1);
        close.FocusVisualSecondaryThickness = new Thickness(0);
        close.FocusVisualPrimaryBrush = Brush(Accent);
        close.FocusVisualMargin = new Thickness(-1);
        close.VerticalAlignment = VerticalAlignment.Top;
        return (dialog, layout, close);
    }

    // Shared rhythm for summaries and paged rows in detail popups.
    Border DialogSummary(string caption, string value, string context)
    {
        var main = Col(4);
        main.Children.Add(Text(caption, 12, false, Sub));
        var total = Text(value, 19, true);
        total.TextWrapping = TextWrapping.Wrap;
        total.TextTrimming = TextTrimming.None;
        main.Children.Add(total);
        var note = HeatmapNote(context, Sub);
        note.MaxWidth = 140;
        note.TextAlignment = TextAlignment.Right;
        var content = Pair(main, note);
        content.RowDefinitions.Add(new() { Height = GridLength.Auto });
        content.RowDefinitions.Add(new() { Height = GridLength.Auto });
        content.SizeChanged += (_,e) =>
        {
            bool stacked = e.NewSize.Width < 310;
            Grid.SetRow(note,stacked ? 1 : 0);
            Grid.SetColumn(note,stacked ? 0 : 1);
            Grid.SetColumnSpan(note,stacked ? 2 : 1);
            Grid.SetColumnSpan(main,stacked ? 2 : 1);
            note.MaxWidth = stacked ? double.PositiveInfinity : Math.Clamp(e.NewSize.Width * .42, 138, 230);
            note.TextAlignment = stacked ? TextAlignment.Left : TextAlignment.Right;
            note.HorizontalAlignment = stacked ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            note.Margin = new Thickness(0,stacked ? 4 : 0,0,0);
        };
        return new Border
        {
            Child = content, Padding = new Thickness(16, 11, 16, 11),
            Background = Dark ? DetailGradient("233651", "213049") : DetailGradient("EAF3FF", "F3F8FF"),
            CornerRadius = new CornerRadius(10)
        };
    }

    Border DialogListRow(UIElement child, int index, double inset = 8) => new()
    {
        Child = child, Padding = new Thickness(0,inset,0,inset),
        BorderBrush = Brush(DetailLine), BorderThickness = new Thickness(0,index == 0 ? 0 : 1,0,0)
    };

    async void Info(string title, UIElement body, string glyph = "\uE946")
    {
        if (closed || moving || openDialog != null) return;
        try { await ShowInfo(title, body, glyph); }
        catch (COMException) { /* The host window is dismissing its presenter. */ }
    }

    async Task ShowInfo(string title, UIElement body, string glyph, string? captureId = null)
    {
        var (dialog, layout, close) = DialogFrame(title);
        var mark = new Border
        {
            Child = Icon(glyph, 17, Accent), Width = 36, Height = 36,
            Background = Brush(Dark ? "243D59" : "E9F3FF"), CornerRadius = new CornerRadius(10)
        };
        var heading = Text(title, 18, true);
        heading.TextWrapping = TextWrapping.Wrap;
        var header = Pair(Leading(mark, heading), close);
        header.BorderBrush = Brush(DetailLine);
        header.BorderThickness = new Thickness(0, 0, 0, 1);
        layout.Children.Add(header);
        bool notice = body is TextBlock;
        if (body is TextBlock paragraph)
        {
            paragraph.TextWrapping = TextWrapping.Wrap;
            paragraph.TextTrimming = TextTrimming.None;
        }
        var inset = new Border { Child = body };
        var scroll = new ScrollViewer
        {
            HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = inset,
            IsTabStop = false
        };
        Grid.SetRow(scroll, 1);
        layout.Children.Add(scroll);
        void Fit()
        {
            bool compact = root.ActualWidth < 500;
            bool shortView = root.ActualHeight < 460;
            bool list = body is FrameworkElement { Tag: "Xi.Distribution" };
            int gutter = compact ? 14 : 24;
            mark.Visibility = root.ActualWidth < 365 || shortView ? Visibility.Collapsed : Visibility.Visible;
            heading.FontSize = compact ? 16 : 18;
            header.Padding = new Thickness(gutter,shortView ? 8 : 18,gutter-5,shortView ? 8 : 16);
            inset.Margin = new Thickness(gutter,0,gutter+3,0);
            scroll.Margin = new Thickness(0,shortView ? 10 : 18,0,shortView ? 12 : 21);
            layout.Width = Math.Clamp(root.ActualWidth - (compact ? 30 : 50), 220, notice ? 430 : list ? 600 : 574);
            layout.MaxHeight = Math.Clamp(root.ActualHeight - (shortView ? 32 : 54), 170, list ? 644 : 614);
            if (body is FrameworkElement { Tag: "Xi.Replay" }) layout.Height = layout.MaxHeight;
        }
        var pending = PresentDialog(dialog, layout, Fit, () => inset.Child = null);
        if (captureId != null)
        {
            try
            {
                await Task.Delay(420);
                if (!layout.IsLoaded || layout.ActualWidth < 200 || layout.ActualHeight > root.ActualHeight || scroll.ScrollableWidth > 1)
                    throw new Exception("Information dialog sizing failed");
                await Capture(captureId, layout);
            }
            finally { dialog.Hide(); }
        }
        await pending;
    }
}
