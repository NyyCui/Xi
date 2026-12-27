using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Xi;

public partial class App
{
    int LanguageOption => Loc.Option(Opt("Language", test ? 1 : 0));

    void LoadLanguage()
    {
        Loc.Set(LanguageOption);
        pages = Loc.English ? Array.ConvertAll(PageNames, Loc.T) : PageNames;
    }

    void ApplyLanguage()
    {
        var wasEnglish = Loc.English;
        LoadLanguage();
        if (wasEnglish == Loc.English || closed) return;
        if (!test) win.Title = Loc.T("汐 · 统计中心");
        root.Language = Loc.Culture.Name;
        settingsQuery = "";
        settingsSection = 0;
        ClearViews();
        UpdateShellLanguage();
        Draw();
        ScrollTo(0);
    }

    UIElement LanguageCard()
    {
        var label = Loc.T("语言");
        var choice = new ComboBox
        {
            ItemsSource = new[] { Loc.T("跟随系统"), "简体中文", "English" },
            SelectedIndex = LanguageOption, MinWidth = tiny ? 140 : 180,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        AutomationProperties.SetName(choice, label);
        choice.SelectionChanged += (_, _) =>
        {
            int next = choice.SelectedIndex;
            if (next < 0 || next == LanguageOption || !choice.IsLoaded || closed) return;
            Save("Language", next);
            if (choice.IsLoaded && next != LanguageOption) choice.SelectedIndex = LanguageOption;
        };
        return Panel("", Pair(SettingTitle("\uE774", label), choice));
    }
}
