using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Xi;

public partial class App
{
    // Explicit --feature-test only. No process enumeration or personal usage data.
    async Task CheckInputDialog()
    {
        var points = new List<UsagePoint>();
        var dayStart = new DateTimeOffset(DateTime.Today.AddHours(14)).ToUnixTimeSeconds();
        var system = Environment.SystemDirectory;
        void AddSample(string title, string exe, string? path, int keys, int clicks, bool split = false)
        {
            var product = new Software(exe, title, "其他", path, 1);
            var app = new SoftwareUse(product);
            var process = new ProcessUse(new ProcessImage(exe,1000+points.Count,0,product));
            points.Add(new(dayStart+180,app,process,9000,keys,clicks,1));
            if (!split) return;
            // A repeated flush and another PID count once each, adjacent hours do not.
            points.Add(new(dayStart+188,app,process,4000,11,1,0));
            var helper = new ProcessUse(new ProcessImage(exe,2001,0,product));
            points.Add(new(dayStart+249,app,helper,3000,112,3,1));
            points.Add(new(dayStart+3600,app,helper,6000,150,900,1));
        }
        AddSample("记事本","notepad.exe",System.IO.Path.Combine(system,"notepad.exe"),725,18,true);
        AddSample("Visual Studio Code","Code.exe",null,475,95);
        AddSample("命令提示符","cmd.exe",System.IO.Path.Combine(system,"cmd.exe"),208,7);
        AddSample("文件资源管理器","explorer.exe",System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),113,137);
        AddSample("汐","Xi.exe",System.IO.Path.Combine(InstallDir,"Xi.exe"),53,38);
        AddSample("计算器","calc.exe",System.IO.Path.Combine(system,"calc.exe"),27,15);
        var keys = HourApps(points,14,HourMetric.Keyboard);
        var clicks = HourApps(points,14,HourMetric.Clicks);
        if (keys.Count != 6 || keys.Sum(a => a.Keys) != 1724 || keys[0].Keys != 848 ||
            keys[0].Members.Count != 2 || keys[0].Members[0].Keys != 736 ||
            clicks.Sum(a => a.Clicks) != 314 || clicks[0].Clicks != 137 ||
            HourApps(points,14,HourMetric.Duration).Sum(a => a.Ms) != 61000 ||
            HourApps(points,13,HourMetric.Duration).Count != 0)
            throw new Exception("Hour totals, repeated flushes or PID breakdown");
        var body = HourDistribution(points,14,HourMetric.Keyboard);
        var operation = ShowInfo("14:00 – 15:00 · 键盘", body, "\uE765");
        try
        {
            await Task.Delay(600);
            if (openDialog?.Content is not Grid layout) throw new Exception("Hourly detail missing");
            var viewer = layout.Children.OfType<ScrollViewer>().Single();
            var entries = Elements<ToggleButton>(body).Where(b =>
                AutomationProperties.GetName(b).Contains("进程明细")).ToArray();
            if (entries.Length != 6 || viewer.ScrollableWidth > 1 ||
                entries.Any(b => b.ActualHeight < 48) || !Elements<TextBlock>(body).Any(t => t.Text == $"{1724:N0} 次"))
                throw new Exception("Hourly detail layout or totals");
            await Capture("input-hour",layout);
            entries[0].IsChecked = true;
            await Task.Delay(180);
            if (!Elements<TextBlock>(body).Any(t => t.Text.Contains("PID 2001")))
                throw new Exception("Hourly process disclosure");
            entries[0].IsChecked = false;
        }
        finally { openDialog?.Hide(); await operation; }
        await ShowInfo("14:00 – 15:00 · 鼠标", HourDistribution(points,14,HourMetric.Clicks), "\uE962","clicks-hour");
    }
}
