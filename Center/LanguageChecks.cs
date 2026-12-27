using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Xi;

public partial class App
{
    // Exercise the real settings notification against a PID-bound test monitor.
    async Task CheckLanguageSync(bool restart)
    {
        if (!test || !lifetimeTest || core == 0) throw new InvalidOperationException();
        await AwaitPage();
        if (restart && (!Loc.English || pages[11] != "Settings" || !sidebarCollapsed || rail.IsPaneOpen))
            throw new Exception("Language or icon rail not restored");
        if (restart)
        {
            await Capture("rail-restart", inspect: VerifyIconRail);
            if (!compact)
            {
                await PressSidebar(sidebarButton);
                await AwaitPage();
                if (!rail.IsPaneOpen || sidebarCollapsed || rail.PaneDisplayMode != NavigationViewPaneDisplayMode.Left)
                    throw new Exception("Restored icon rail could not expand");
            }
        }
        Go(11);
        await AwaitPage();
        int target = restart ? 1 : 2;
        var picker = Elements<ComboBox>(content).Single(x => AutomationProperties.GetName(x) == Loc.T("语言"));
        picker.SelectedIndex = target;
        if (!compact && rail.IsPaneOpen != restart) ToggleSidebar();
        else Save("SidebarCollapsed", restart ? 0 : 1);
        string title = restart ? "汐" : "Xi";
        for (int i=0; i<60; i++)
        {
            await Task.Delay(50);
            if (core != 0 && FindWindow("XiTest.v1",title) == core && LanguageOption == target &&
                heading.Text == (restart ? "设置" : "Settings")) return;
        }
        throw new Exception("Monitor language did not update");
    }

    async Task CheckLanguages()
    {
        if (!test || core != 0 || System.IO.Path.GetFileName(dir) != "testdata") throw new InvalidOperationException();
        var log = System.IO.Path.Combine(dir, "language.txt");
        void Log(string message) => File.AppendAllText(log, message + "\n");
        File.WriteAllText(log, "");
        int language = LanguageOption, theme = Opt("Theme"), taskbar = Opt("Taskbar");
        try
        {
            if (Loc.IsEnglish(0,0x0804) || Loc.IsEnglish(0,0x0404) || !Loc.IsEnglish(0,0x0409) ||
                !Loc.IsEnglish(0,0x040c) || !Loc.IsEnglish(2,0x0804) || Loc.IsEnglish(1,0x0409))
                throw new Exception("Language fallback");
            if (Opt("Language",-1) == 2 && (!Loc.English || pages[11] != "Settings")) throw new Exception("Startup language");
            Go(11);
            await AwaitPage();
            async Task Change(int index)
            {
                var picker = Elements<ComboBox>(content).Single(x => AutomationProperties.GetName(x) == Loc.T("语言"));
                picker.SelectedIndex = index;
                await Task.Delay(240);
                await AwaitPage();
                if (LanguageOption != index || (index > 0 && Loc.English != (index == 2))) throw new Exception("Language choice");
                Log("Language " + index + " " + heading.Text);
            }
            async Task Section(int index)
            {
                settingsSection = index;
                Draw();
                await AwaitPage();
                await Task.Delay(120);
            }
            void Verify(string note)
            {
                if (heading.Text != pages[page] || heading.IsTextTrimmed || scroll.ScrollableWidth > 1)
                    throw new Exception("Layout: " + note);
                var labels = Elements<TextBlock>(content).Where(t => t.ActualWidth > 0 && t.Visibility == Visibility.Visible).ToList();
                int trimmed = labels.Count(t => t.IsTextTrimmed && t.Text.Length > 0);
                Log(note + " · trimmed labels " + trimmed);
                if (labels.Any(t => t.IsTextTrimmed && pages.Contains(t.Text)))
                    throw new Exception("Truncated navigation label in " + note);
                // App, folder and adapter names may legitimately contain Han characters.
                if (Loc.English && labels.Any(t => t.Text != Loc.T(t.Text)))
                    throw new Exception("Untranslated built-in label in " + note);
            }

            await Change(1);
            await Change(2);
            if (heading.Text != "Settings" || Loc.T("微信") != "WeChat" || Loc.Event("锁屏") != "Locked" ||
                AppCategory.Default("办公").Kind != 1 || Loc.Count(1,"day","days") != "1 day")
                throw new Exception("English strings or category mapping");
            var search = Elements<TextBox>(content).First();
            search.Text = "Temperature Source";
            await Task.Delay(380);
            if (!Elements<ComboBox>(content).Any(x => AutomationProperties.GetName(x) == "CPU temperature source" && x.ActualWidth > 0))
                throw new Exception("English settings search");
            search.Text = "";
            await Task.Delay(200);
            await CheckSidebarUi();
            Log("Sidebar OK");
            var size = win.AppWindow.Size;
            foreach (var (width, mode) in new[] { (1150,1), (620,2), (485,2), (1150,2), (620,1), (485,1) })
            {
                Save("Theme", mode);
                string prefix = mode == (width == 1150 ? 1 : 2) ? "" : "alt-";
                win.AppWindow.Resize(new Windows.Graphics.SizeInt32((int)Math.Round(width * Scale), size.Height));
                await Task.Delay(500);
                if (root.ActualTheme != (ElementTheme)mode) throw new Exception("Wrong window theme");
                if (width == 485 && mode == 2) await Welcome(true);
                foreach (int i in Enumerable.Range(0, pages.Length))
                {
                    Go(i);
                    await AwaitPage();
                    await Task.Delay(i == 8 ? 320 : 115);
                    string note = prefix + width + "-" + i;
                    Verify(note);
                    if (prefix == "" || i is 0 or 1 or 2 or 8 or 9 or 11) await Capture("en-" + note);
                    if (i == 3 && apps.Count > 0 && width != 620)
                        await ShowDetails(apps[0], "en-detail-" + prefix + width);
                }
                for (int i=1; i<=3; i++)
                {
                    await Section(i);
                    if (i==1)
                    {
                        var toggle = Elements<ToggleSwitch>(content).Single(t => AutomationProperties.GetName(t)=="Show taskbar monitor");
                        toggle.IsOn = true;
                        await Task.Delay(250);
                    }
                    if (i == 3 && width == 485 && mode == 2) await CheckAbout();
                    if (i == 2 && width == 485 && mode == 2) await CheckIntelPreview();
                    string note = "settings-" + prefix + width + "-" + i;
                    Verify(note);
                    await Capture("en-" + note);
                }
                await Section(0);
            }
            win.AppWindow.Resize(size);
            await Task.Delay(450);
            await Change(1);
            if (heading.Text != "设置" || !pages.SequenceEqual(PageNames)) throw new Exception("Chinese not restored");
            await CheckSidebarUi();
            await Change(0);
            Log("PASS");
        }
        finally
        {
            Save("Taskbar",taskbar);
            Save("Theme",theme);
            Save("Language",language);
            win.Close();
        }
    }
}
