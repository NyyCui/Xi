using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Xi;

public partial class App
{
    const double IconRailWidth = 56;
    static double SidebarWidth => Loc.English ? 218 : 176;

    bool sidebarCollapsed;
    Grid sidebarHeader = null!;
    TextBlock brandName = null!;
    Button sidebarButton = null!;
    Button minimalButton = null!;

    Button SidebarButton()
    {
        var button = Flat(Icon("\uE700", 17), ToggleSidebar, Loc.T("展开侧栏"));
        button.Width = 40;
        button.Height = 36;
        button.CornerRadius = new CornerRadius(7);
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.VerticalAlignment = VerticalAlignment.Center;
        button.Margin = new Thickness((IconRailWidth - button.Width) / 2, 0, 0, 0);
        return button;
    }

    static void ButtonHint(Button button, string text)
    {
        AutomationProperties.SetName(button, text);
        ToolTipService.SetToolTip(button, text);
    }

    void UpdateShellLanguage()
    {
        brandName.Text = Loc.T("汐");
        AutomationProperties.SetName(brand, brandName.Text);
        ButtonHint((Button)actions.Children[0], Loc.T("刷新统计"));
        ButtonHint(appearance, Loc.T("切换深浅色"));
        ButtonHint(minimalButton, Loc.T("展开侧栏"));
        heading.Text = pages[Math.Clamp(page, 0, pages.Length - 1)];
        rail.OpenPaneLength = SidebarWidth;
        for (int i = 0; i < destinations.Length; i++)
        {
            destinations[i].Content = pages[i];
            AutomationProperties.SetName(destinations[i], pages[i]);
        }
        Resize(root.ActualWidth, root.ActualHeight);
        SyncSidebar();
    }

    NavigationViewPaneDisplayMode SidebarMode => narrow ? NavigationViewPaneDisplayMode.LeftMinimal :
        compact || sidebarCollapsed ? NavigationViewPaneDisplayMode.LeftCompact : NavigationViewPaneDisplayMode.Left;

    void ApplySidebarLayout()
    {
        var mode = SidebarMode;
        bool switchingMode = rail.PaneDisplayMode != mode;
        if (switchingMode) rail.PaneDisplayMode = mode;
        // Leave a temporary overlay open during ordinary resizes on small screens.
        if (switchingMode || !compact)
        {
            bool open = !compact && !sidebarCollapsed;
            if (rail.IsPaneOpen != open) rail.IsPaneOpen = open;
        }
        if (switchingMode) SyncSidebar();
    }

    void ToggleSidebar()
    {
        if (closed || moving || openDialog != null) return;
        bool open = !rail.IsPaneOpen;
        // Compact and minimal modes open a temporary overlay. Only a deliberate
        // change to the wide, inline pane is a preference for future windows.
        if (!compact)
        {
            Save("SidebarCollapsed", open ? 0 : 1);
            sidebarCollapsed = Opt("SidebarCollapsed") != 0;
            if (sidebarCollapsed == open) return;
            ApplySidebarLayout();
        }
        else rail.IsPaneOpen = open;
        // NavigationView's native SplitView animates the rail and the content
        // together. Keep the existing page, scroll position and charts attached.
        if (open && motion) Reveal(brand, true);
    }

    void SyncSidebar()
    {
        if (closed) return;
        bool open = rail.IsPaneOpen;
        ButtonHint(sidebarButton, open ? Loc.T("收起侧栏") : Loc.T("展开侧栏"));
        brand.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        minimalButton.Visibility = narrow && !open ? Visibility.Visible : Visibility.Collapsed;
        for (int i = 0; i < destinations.Length; i++)
            ToolTipService.SetToolTip(destinations[i], open ? null : pages[i]);

        // An overlay covers part of the caption. Keep that part interactive
        // without moving the heading behind it.
        double left = compact && open ? rail.OpenPaneLength - (narrow ? 0 : IconRailWidth)
            : narrow ? IconRailWidth : 0;
        drag.Margin = new Thickness(left, 0, 0, 0);
    }
}
