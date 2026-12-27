using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace Xi;

public partial class App
{
    async Task CheckApplicationPlan()
    {
        static void Require(bool condition, string name)
        {
            if (!condition) throw new Exception("Application dashboard: " + name);
        }
        T Find<T>(string id) where T : FrameworkElement =>
            Elements<T>(content).First(c => AutomationProperties.GetAutomationId(c) == id);
        if (page != 3) Go(3);
        await AwaitPage();
        Require(apps.Count >= 2 && sampleToggle != null, "fixture and disclosure");
        await Capture("application-dashboard");
        var sort = Find<ComboBox>("UsageSort");
        for (var mode = 1; mode <= 5; ++mode)
        {
            sort.SelectedIndex = mode % 5;
            Require(usageSort == mode % 5 && apps.Max(a => RankValue(a, usageSort)) ==
                RankValue(apps.First(a => a.Product.Key == usageSelection), usageSort), "ranking " + mode);
        }
        await Task.Delay(125);
        var next = UsageMatches()[1];
        var second = Find<Button>("UsageRow1");
        ((IInvokeProvider)new ButtonAutomationPeer(second).GetPattern(PatternInterface.Invoke)).Invoke();
        await Task.Delay(180);
        Require(usageSelection == next.Product.Key && Elements<TextBlock>(Find<Border>("UsageInspector"))
            .Any(t => t.Text == next.Product.Title), "linked inspector");
        var filter = Find<TextBox>("UsageFilter");
        filter.Text = "__xi_no_match_7ad941__";
        await Task.Delay(160);
        Require(UsageMatches().Count == 0 && sampleToggle == null, "empty search");
        filter.Text = "";
        await Task.Delay(160);
        var category = Find<ComboBox>("UsageCategory");
        category.SelectedIndex = 1;
        Require(usageCategory != "" && UsageMatches().All(a => a.Category.Name == usageCategory), "category");
        category.SelectedIndex = 0;
        Require(UsageMatches().Count == apps.Count && sampleToggle != null, "reset filter");
        var first = apps.First(a => a.Ms > 0);
        ShowUsageTime(first);
        await AwaitPage();
        Require(page == 4 && timeApp == first.Product.Key, "timeline target");
        SelectUsageApp(next);
        await AwaitPage();
        Require(page == 3 && usageSelection == next.Product.Key, "timeline return");
        timeApp = null;
        recentViews.RemoveAll(x => x.Id == 4);
    }
}
