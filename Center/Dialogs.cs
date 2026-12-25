using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Xi;

public partial class App
{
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
        var close = Flat(Icon("\uE711", 14), dialog.Hide, "关闭");
        close.Height = close.Width = 32;
        close.CornerRadius = new CornerRadius(8);
        close.FocusVisualPrimaryThickness = new Thickness(1);
        close.FocusVisualSecondaryThickness = new Thickness(0);
        close.FocusVisualPrimaryBrush = Brush(Accent);
        close.FocusVisualMargin = new Thickness(-1);
        close.VerticalAlignment = VerticalAlignment.Top;
        return (dialog, layout, close);
    }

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
        header.Padding = new Thickness(20, 18, 16, 14);
        header.BorderBrush = Brush(DetailLine);
        header.BorderThickness = new Thickness(0, 0, 0, 1);
        layout.Children.Add(header);
        bool notice = body is TextBlock;
        if (body is TextBlock paragraph)
        {
            paragraph.TextWrapping = TextWrapping.Wrap;
            paragraph.TextTrimming = TextTrimming.None;
        }
        var inset = new Border { Child = body, Margin = new Thickness(21, 0, 23, 0) };
        var scroll = new ScrollViewer
        {
            HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = inset,
            Margin = new Thickness(0, 15, 0, 20), IsTabStop = false
        };
        Grid.SetRow(scroll, 1);
        layout.Children.Add(scroll);
        void Fit()
        {
            layout.Width = Math.Clamp(root.ActualWidth - 46, 220, notice ? 414 : 548);
            layout.MaxHeight = Math.Clamp(root.ActualHeight - 52, 170, 590);
        }
        void ResizeDialog(object sender, SizeChangedEventArgs e) => Fit();
        Fit();
        root.SizeChanged += ResizeDialog;
        openDialog = dialog;
        try
        {
            var pending = dialog.ShowAsync();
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
        finally
        {
            openDialog = null;
            root.SizeChanged -= ResizeDialog;
            if (!closed)
            {
                dialog.Content = null;
                layout.Children.Clear();
                inset.Child = null;
            }
        }
    }
}
