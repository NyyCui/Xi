using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Xi;

public partial class App
{
    // A closed pane can still reserve its full width while drawing no icons.
    // Check the actual root bitmap, not a detached render of the icon itself.
    void VerifyIconRail(byte[] pixels, int width, int height)
    {
        void Check(Control control, FrameworkElement glyph, string name)
        {
            var point = glyph.TransformToVisual(root).TransformPoint(new Point(glyph.ActualWidth / 2, glyph.ActualHeight / 2));
            if (!glyph.IsLoaded || glyph.ActualWidth < 1 || point.X <= 0 || point.X > IconRailWidth ||
                point.Y <= 0 || point.Y >= root.ActualHeight ||
                !VisualTreeHelper.FindElementsInHostCoordinates(point,root).Contains(control))
                throw new Exception($"Sidebar {name} is not reachable at {point}");
            double scale = width / root.ActualWidth;
            int x = (int)Math.Round(point.X * scale), y = (int)Math.Round(point.Y * height / root.ActualHeight);
            int radius = (int)Math.Ceiling(11 * scale);
            int min = 765, max = 0;
            for (int row = Math.Max(0, y-radius); row < Math.Min(height,y+radius); row++)
                for (int col = Math.Max(0, x-radius); col < Math.Min(width,x+radius); col++)
                {
                    int i = (row * width + col) * 4;
                    int sum = pixels[i] + pixels[i+1] + pixels[i+2];
                    min = Math.Min(min,sum);
                    max = Math.Max(max,sum);
                }
            if (max-min < 120) throw new Exception("Sidebar glyph not rendered: " + name);
        }
        var button = narrow ? minimalButton : sidebarButton;
        Check(button, (FrameworkElement)button.Content, "menu");
        if (narrow) return;
        Check(destinations[0],destinations[0].Icon,"overview");
        Check(destinations[1],destinations[1].Icon,"resources");
        Check(destinations[^1],destinations[^1].Icon,"settings");
    }

    async Task PressSidebar(Button button)
    {
        if (!button.IsLoaded || button.ActualWidth < 32 || button.Visibility != Visibility.Visible)
            throw new InvalidOperationException("Sidebar toggle is not reachable");
        var peer = new ButtonAutomationPeer(button);
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
        await Task.Delay(450);
        root.UpdateLayout();
    }

    async Task CheckSidebarUi()
    {
        if (!test || core != 0 || System.IO.Path.GetFileName(dir) != "testdata")
            throw new InvalidOperationException("Sidebar checks require isolated settings");

        static void Verify(bool condition, string step)
        {
            if (!condition) throw new InvalidOperationException("Sidebar: " + step);
        }
        var size = win.AppWindow.Size;
        async Task Width(int width)
        {
            win.AppWindow.Resize(new Windows.Graphics.SizeInt32((int)Math.Round(width * Scale), size.Height));
            await Task.Delay(420);
            await AwaitPage();
        }

        bool original = sidebarCollapsed;
        int selected = page;
        string suffix = Loc.English ? "-en" : "-zh";
        try
        {
            await Width(1150);
            if (!rail.IsPaneOpen) await PressSidebar(sidebarButton);
            Verify(!compact && rail.IsPaneOpen && brand.Visibility == Visibility.Visible, "wide mode");
            Verify(destinations.Select((item, index) => item.Content as string == pages[index] &&
                AutomationProperties.GetName(item) == pages[index]).All(v => v), "localized destinations");
            await Capture("rail-open" + suffix);
            int revision = version;
            var panel = content;
            double width = workspace.ActualWidth;
            await PressSidebar(sidebarButton);
            Verify(!rail.IsPaneOpen && Opt("SidebarCollapsed") == 1, "close and remember");
            Verify(workspace.ActualWidth > width + 60 && Math.Abs(root.ActualWidth - workspace.ActualWidth - IconRailWidth) < 6,
                $"icon rail width: {root.ActualWidth - workspace.ActualWidth:N1}");
            Verify(destinations.All(item => ToolTipService.GetToolTip(item) != null), "icon tooltips");
            Verify(version == revision && content == panel && page == selected, "page replaced on collapse");
            await Capture("rail-icons" + suffix, inspect: VerifyIconRail);

            await Width(845);
            Verify(rail.PaneDisplayMode == NavigationViewPaneDisplayMode.LeftCompact && !rail.IsPaneOpen, "compact mode");
            await PressSidebar(sidebarButton);
            Verify(rail.IsPaneOpen && Opt("SidebarCollapsed") == 1, "temporary overlay changed preference");
            await Width(620);
            Verify(narrow && !rail.IsPaneOpen && minimalButton.Visibility == Visibility.Visible, "narrow mode");
            await PressSidebar(minimalButton);
            Verify(rail.IsPaneOpen && drag.Margin.Left >= rail.OpenPaneLength, "caption overlaps toggle");
            await Capture("rail-overlay" + suffix);
            await PressSidebar(sidebarButton);
            Verify(!rail.IsPaneOpen && minimalButton.Visibility == Visibility.Visible, "close overlay");

            await Width(1150);
            Verify(!rail.IsPaneOpen && sidebarCollapsed && Opt("SidebarCollapsed") == 1, "restore icon rail");
            revision = version;
            panel = content;
            await PressSidebar(sidebarButton);
            Verify(rail.IsPaneOpen && Opt("SidebarCollapsed") == 0 && Math.Abs(workspace.ActualWidth - width) < 3, "expand and remember");
            Verify(version == revision && content == panel && page == selected, "page replaced on expansion");
            await Width(845);
            await Width(1150);
            Verify(rail.IsPaneOpen && !sidebarCollapsed && page == selected, "restore wide menu");
        }
        finally
        {
            if (sidebarCollapsed != original)
            {
                Save("SidebarCollapsed", original ? 1 : 0);
                sidebarCollapsed = original;
                if (!compact) ApplySidebarLayout();
            }
            win.AppWindow.Resize(size);
            await Task.Delay(380);
            await AwaitPage();
        }
    }
}
