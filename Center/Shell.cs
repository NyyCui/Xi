using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Windowing;
using Windows.Graphics;
using UISettings = Windows.UI.ViewManagement.UISettings;
using System.Numerics;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace Xi;

public partial class App
{
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] static extern nint GetWindowDpiAwarenessContext(nint window);
    [DllImport("user32.dll")] static extern bool AreDpiAwarenessContextsEqual(nint first, nint second);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int x, y; }
    NavigationView rail = null!;
    NavigationViewItem[] destinations = null!;
    Button appearance = null!;
    Grid workspace = null!;
    Grid titleBar = null!;
    Grid drag = null!;
    TextBlock heading = null!;
    StackPanel brand = null!;
    StackPanel actions = null!;
    readonly UISettings systemUi = new();
    bool compact, narrow, shortWindow, building, tiny;
    bool reducedMotion;
    bool motion => !closed && !reducedMotion && systemUi.AnimationsEnabled;
    bool selecting;
    double Scale => Math.Max(1, GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(win)) / 96d);

    static UIElement Wave()
    {
        var canvas = new Canvas { Width = 31, Height = 26, VerticalAlignment = VerticalAlignment.Center };
        for (int i = 0; i < 2; i++)
        {
            var p = new PathFigure { StartPoint = new Point(2, 12 + i * 7) };
            p.Segments.Add(new BezierSegment { Point1 = new(12, -5 + i * 7), Point2 = new(17, 23 + i * 7), Point3 = new(29, 6 + i * 7) });
            var geo = new PathGeometry(); geo.Figures.Add(p);
            canvas.Children.Add(new Microsoft.UI.Xaml.Shapes.Path { Data = geo, Stroke = Brush(i == 0 ? "47AEFC" : "3469F5"), StrokeThickness = 4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
        }
        return canvas;
    }
    Button Flat(object label, Action click, string tooltip)
    {
        var b = Btn(label, click);
        b.Style = (Style)Resources["SubtleButtonStyle"];
        b.Padding = new Thickness(8, 6, 8, 6);
        AutomationProperties.SetName(b, tooltip); ToolTipService.SetToolTip(b, tooltip);
        return b;
    }
    void BuildShell()
    {
        win.ExtendsContentIntoTitleBar = true;
        root = new PointerSurface { UseLayoutRounding = true };
        // Navigation and the content surface each reach the top edge. Only the
        // current page heading and its free space are a draggable caption.
        sidebarCollapsed = Opt("SidebarCollapsed") != 0;
        brandName = Text(Loc.T("汐"), 21, true);
        brand = Row(Wave(), brandName);
        brand.Spacing = 10;
        brand.Margin = new Thickness(60, 0, 0, 0);
        sidebarButton = SidebarButton();
        sidebarHeader = new Grid { Height = 58, Children = { sidebarButton, brand } };
        workspace = new Grid();
        workspace.RowDefinitions.Add(new() { Height = GridLength.Auto });
        workspace.RowDefinitions.Add(new());
        titleBar = new Grid { Height = 58 };
        titleBar.ColumnDefinitions.Add(new());
        titleBar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        titleBar.ColumnDefinitions.Add(new());
        drag = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        heading = Text(pages[0], 24, true);
        heading.HorizontalAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetHeadingLevel(heading, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level1);
        heading.IsHitTestVisible = false;
        titleBar.Children.Add(drag);
        titleBar.Children.Add(heading);
        // The minimal pane is entirely hidden until opened. Its entry point
        // stays in the title row, outside the caption drag rectangle.
        minimalButton = SidebarButton();
        minimalButton.Visibility = Visibility.Collapsed;
        titleBar.Children.Add(minimalButton);
        appearance = Flat(Icon("\uE708"), () => Save("Theme", Dark ? 1 : 2), Loc.T("切换深浅色"));
        actions = Row(Flat(Icon("\uE72C", 15), Refresh, Loc.T("刷新统计")), appearance);
        actions.Spacing = 2;
        actions.Margin = new Thickness(0, 0, 9, 0);
        actions.VerticalAlignment = VerticalAlignment.Top;
        actions.Height = 48;
        Grid.SetColumn(actions, 1);
        titleBar.Children.Add(actions);
        workspace.Children.Add(titleBar);
        rail = new NavigationView
        {
            IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed,
            IsSettingsVisible = false,
            IsPaneToggleButtonVisible = false,
            IsTitleBarAutoPaddingEnabled = false,
            OpenPaneLength = SidebarWidth,
            PaneCustomContent = sidebarHeader,
            CompactPaneLength = IconRailWidth,
            // With an initially closed Left pane WinUI can reserve the gutter
            // without showing its contents. Choose the icon rail before layout.
            PaneDisplayMode = SidebarMode,
            IsPaneOpen = !sidebarCollapsed,
            AlwaysShowHeader = false,
            SelectionFollowsFocus = NavigationViewSelectionFollowsFocus.Disabled
        };
        rail.Resources["NavigationViewContentGridBorderThickness"] = new Thickness(0);
        rail.Resources["NavigationViewContentGridCornerRadius"] = new CornerRadius(0);
        rail.Resources["NavigationViewContentBackground"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        root.Children.Add(rail);
        destinations = pages.Select((title, i) => new NavigationViewItem { Content = title, Icon = Icon(icons[i], 17), Tag = i }).ToArray();
        for (int i = 0; i < pages.Length; i++)
        {
            if (i == 9) rail.MenuItems.Add(new NavigationViewItemSeparator());
            if (i == 11) rail.FooterMenuItems.Add(destinations[i]); else rail.MenuItems.Add(destinations[i]);
        }
        rail.SelectionChanged += (_, e) =>
        {
            if (!selecting && e.SelectedItem is NavigationViewItem n && n.Tag is int i && i != page) Go(i);
        };
        content = Col(16);
        scroll = new ScrollViewer { Content = content, HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetRow(scroll, 1);
        workspace.Children.Add(scroll);
        loadingLine=new ProgressBar { Height=3,VerticalAlignment=VerticalAlignment.Top,Visibility=Visibility.Collapsed };
        Grid.SetRow(loadingLine,1);
        workspace.Children.Add(loadingLine);
        rail.Content = workspace;
        rail.RegisterPropertyChangedCallback(NavigationView.IsPaneOpenProperty, (_, _) => SyncSidebar());
        UpdateShellLanguage();
        win.Content = root;
        win.SetTitleBar(drag);
        var title = win.AppWindow.TitleBar;
        title.PreferredHeightOption = TitleBarHeightOption.Tall;
        win.SizeChanged += (_, _) => UpdateInsets();
        UpdateInsets();
        var area = DisplayArea.Primary;
        if (GetCursorPos(out var pos)) area = DisplayArea.GetFromPoint(new PointInt32(pos.x, pos.y), DisplayAreaFallback.Primary);
        var screen = area.WorkArea;
        // AppWindow uses physical pixels, while WinUI layout uses DIPs.
        win.AppWindow.Move(new PointInt32(screen.X + 32, screen.Y + 32));
        var scale = Scale;
        int w = Math.Min((int)Math.Round(1150 * scale), Math.Max(400, screen.Width - (int)(40 * scale)));
        int h = Math.Min((int)Math.Round(854 * scale), Math.Max(360, screen.Height - (int)(32 * scale)));
        win.AppWindow.MoveAndResize(new RectInt32(screen.X + (screen.Width - w) / 2, screen.Y + (screen.Height - h) / 2, w, h));
        root.SizeChanged += (_, a) => Resize(a.NewSize.Width, a.NewSize.Height);
        root.Loaded += (_, _) => { UpdateInsets(); Resize(root.ActualWidth, root.ActualHeight); };
        Resize(w / scale, h / scale);
    }
    void UpdateInsets()
    {
        if (closed) return;
        var title = win.AppWindow.TitleBar;
        titleBar.ColumnDefinitions[2].Width = new GridLength(Math.Max(140, Math.Ceiling(title.RightInset / Scale)));
    }
    void Resize(double width, double height)
    {
        if (width < 10 || height < 10 || closed) return;
        bool nowCompact = width < SidebarWidth + 788, nowNarrow = width < 715, nowShort = height < 747;
        // Pane changes only reflow the existing controls. Rebuild the page
        // solely at breakpoints that actually change its layout.
        bool changed = tiny != (width < 530) || nowNarrow != narrow || nowShort != shortWindow;
        tiny = width < 530; compact = nowCompact; narrow = nowNarrow; shortWindow = nowShort;
        ApplySidebarLayout();
        double inset = narrow ? 14 : 24;
        heading.Margin = new Thickness(narrow ? IconRailWidth + 4 : inset, 0, 0, 0);
        heading.FontSize = shortWindow || narrow ? 21 : 24;
        actions.Visibility = width < (Loc.English ? 500 : 390) ? Visibility.Collapsed : Visibility.Visible;
        titleBar.Height = sidebarHeader.Height = shortWindow ? 50 : 58;
        content.Padding = new Thickness(inset, shortWindow ? 2 : 5, inset, 24);
        content.Spacing = dense ? 9 : shortWindow ? 12 : 17;
        if (changed && !building) Draw();
    }
    void ApplyChrome()
    {
        var title = win.AppWindow.TitleBar;
        title.ButtonBackgroundColor = title.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
        title.ButtonForegroundColor = Dark ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black;
        title.ButtonHoverBackgroundColor = Windows.UI.Color.FromArgb(32, 125, 140, 170);
        title.ButtonHoverForegroundColor = title.ButtonForegroundColor;
        title.ButtonInactiveForegroundColor = Brush(Sub).Color;
        appearance.Content = Icon(Dark ? "\uE706" : "\uE708", 16);
        workspace.Background = Brush(Dark ? "1E2635" : "F3F7FE");
        UpdateInsets();
    }
    void AnimateBar(FrameworkElement bar, int delay, float initial)
    {
        if (!motion) return;
        void OnLoaded(object sender, RoutedEventArgs args)
        {
            var target = (FrameworkElement)sender;
            target.Loaded -= OnLoaded;
            if (closed || target.ActualHeight <= 0) return;
            var visual = ElementCompositionPreview.GetElementVisual(target);
            var comp = visual.Compositor;
            visual.CenterPoint = new Vector3(0, (float)target.ActualHeight, 0);
            var a = comp.CreateVector3KeyFrameAnimation(); a.Duration = TimeSpan.FromMilliseconds(235 + delay);
            a.InsertKeyFrame(0, new Vector3(1, initial, 1));
            a.InsertKeyFrame(1, Vector3.One, comp.CreateCubicBezierEasingFunction(new Vector2(.19f, .72f), new Vector2(.27f, 1)));
            visual.StartAnimation("Scale", a);
        }
        bar.Loaded += OnLoaded;
    }
    void Reveal(UIElement element, bool graph = false)
    {
        if (!motion) return;
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var c = visual.Compositor;
        var ease = c.CreateCubicBezierEasingFunction(new Vector2(.16f, .84f), new Vector2(.25f, 1));
        var fade = c.CreateScalarKeyFrameAnimation(); fade.Duration = TimeSpan.FromMilliseconds(165);
        fade.InsertKeyFrame(0, graph ? .88f : .62f); fade.InsertKeyFrame(1, 1, ease); visual.StartAnimation("Opacity", fade);
        if (graph) return;
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var slide = c.CreateVector3KeyFrameAnimation(); slide.Duration = TimeSpan.FromMilliseconds(212);
        slide.InsertKeyFrame(0, new Vector3(0, 9, 0)); slide.InsertKeyFrame(1, Vector3.Zero, ease);
        visual.StartAnimation("Translation", slide);
    }
    // Reflow columns at the available content width, including when a user moves
    // the window between displays. No bitmap scaling of the chart or text.
    Grid Columns(UIElement[] items, int maxColumns, bool keep = false)
    {
        if (items.Length == 0) return new Grid();
        int count = items.Length, n = Math.Min(maxColumns, !keep && narrow && count > 1 ? count > 3 ? 2 : 1 : count);
        var g = new Grid { RowSpacing = dense ? 8 : 12, ColumnSpacing = dense ? 8 : 12 };
        for (int i = 0; i < n; i++) g.ColumnDefinitions.Add(new());
        for (int i = 0; i < count; i++)
        {
            if (i % n == 0) g.RowDefinitions.Add(new() { Height = GridLength.Auto });
            var child = (FrameworkElement)items[i]; Grid.SetRow(child, i / n); Grid.SetColumn(child, i % n); g.Children.Add(child);
        }
        return g;
    }
    UIElement Segments(string[] labels, int selected, Action<int> onSelect)
    {
        var row = Row(); row.Spacing = 2;
        for (int i = 0; i < labels.Length; i++)
        {
            int index = i; var label = Text(labels[i], 13, i == selected);
            var b = Btn(label, () => { if (index != selected) onSelect(index); }, i == selected);
            if (i != selected) b.Style = (Style)Resources["SubtleButtonStyle"];
            b.Padding = new Thickness(narrow && Loc.English ? 7 : 12, 4, narrow && Loc.English ? 7 : 12, 4); b.MinWidth = narrow ? 38 : 53; b.Height = 31; b.CornerRadius = new CornerRadius(5);
            row.Children.Add(b);
        }
        return new Border { Child = row, Padding = new Thickness(3), CornerRadius = new CornerRadius(8), Background = Brush(Dark ? "303B4E" : "E3EBF8"), HorizontalAlignment = HorizontalAlignment.Left };
    }
    void Dates(int? insertAt = null)
    {
        int at = insertAt ?? content.Children.Count;
        visiblePicker = (period,day);
        dateRows = tiny ? 2 : 1;
        var segments = Segments([Loc.T("日"), Loc.T("周"), Loc.T("月"), Loc.T("年")], period, i => { period = i; Draw(); });
        var pick = new CalendarDatePicker { Language = Loc.Culture.Name, Date = new DateTimeOffset(day), MaxDate = DateTimeOffset.Now, MinDate = new DateTimeOffset(new DateTime(2000, 1, 1)), MinWidth = 136, Width = narrow ? 136 : 154, DateFormat = "{year.full}-{month.integer(2)}-{day.integer(2)}" };
        pick.DateChanged += (_, a) => { if (a.NewDate is not null && a.NewDate.Value.Date != day) { day = a.NewDate.Value.Date; Draw(); } };
        var next = Flat(Icon("\uE76C", 12), () => { day = end; Draw(); }, Loc.T("下一期")); next.IsEnabled = end <= DateTime.Today;
        var prev = Flat(Icon("\uE76B", 12), () => { day = start.AddDays(-1); Draw(); }, Loc.T("上一期"));
        prev.IsEnabled = start > new DateTime(2000, 1, 1);
        var date = Row(Flat(Text(Loc.T("今天"), 13, false, Accent), () => { day = DateTime.Today; period = 0; Draw(); }, Loc.T("回到今天")), prev, pick, next); date.Spacing = 3;
        if (tiny)
        {
            content.Children.Insert(at, segments);
            content.Children.Insert(at + 1, date);
        }
        else content.Children.Insert(at, Pair(segments, date));
    }
}
