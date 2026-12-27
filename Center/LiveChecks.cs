using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace Xi;
public partial class App
{
    // Exercise the real controls with a synthetic trace only. No application
    // names or screenshots from the developer's desktop enter the fixtures.
    async Task CheckLiveUi()
    {
        if (!test || core != 0 || System.IO.Path.GetFileName(dir) != "testdata")
            throw new InvalidOperationException("Live tests require isolation");
        var clock = new LiveSampler.SampleClock();
        if (clock.Advance(1000, true) != (0d, false) || clock.Advance(3000, true) != (2d, true) ||
            clock.Advance(5000, false) != (2d, false) || clock.Advance(7000, true) != (2d, false) ||
            clock.Advance(9000, true) != (2d, true) || clock.Advance(40000, true) != (0d, false) ||
            clock.Advance(44000, true) != (4d, true))
            throw new Exception("Live sampling gaps and recovery");
        var busiest = LiveSampler.Busiest(new (string key, double value)[] {
            ("pid_1_luid_A_eng_0_engtype_3D", 23), ("pid_2_luid_A_eng_0_engtype_3D", 41),
            ("pid_3_luid_A_eng_1_engtype_3D", 51), ("pid_4_luid_B_eng_0_engtype_Copy", 60)
        });
        if (busiest != ("3D", 64d) || !double.IsNaN(LiveSampler.Busiest(Array.Empty<(string, double)>()).Item2) ||
            LiveSampler.ImageName("Code#1", false) != "Code.exe" ||
            LiveSampler.ImageName("Code:42", true) != "Code.exe")
            throw new Exception("Live counter grouping");
        liveResources = true;
        Go(1);
        await AwaitPage();
        var view = liveView ?? throw new Exception("Missing live view");
        var layout = view.Root;
        // RenderTargetBitmap ignores the surrounding shell's background.
        layout.Background = Brush(Dark ? "1E2635" : "F3F7FE");
        async Task Press(string label)
        {
            var button = Elements<Button>(layout).First(b => b.Content is TextBlock t ? t.Text == label : b.Content as string == label);
            ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
            await Task.Delay(100);
        }
        try
        {
            const long MB = 1024 * 1024;
            LiveApp[] apps = [
                new("Visual Studio Code", 8, 16.2, 1094 * MB, MB, 5 * MB),
                new("Microsoft Edge", 12, 10.7, 2068 * MB, 6 * MB, MB),
                new("文件资源管理器", 2, 6.3, 198 * MB, 10 * MB, 72000),
                new("Windows 终端", 1, 2.8, 150 * MB, 18723, 7000),
                new("微信", 5, 1.4, 492 * MB, 12500, 4096)
            ];
            for (int i = 0; i <= 32; i++)
            {
                double pulse = Math.Pow(Math.Sin(i * .36), 4);
                var point = new LivePoint(i * 2000, 34 + 37 * pulse + 12 * Math.Sin(i * 2.4),
                    56 + i / 5d + Math.Sin(i * .63), 14 + 19 * pulse + 9 * Math.Sin(i * 1.5),
                    (9 + 6 * Math.Cos(i * 1.7) + 15 * pulse) * MB, (6 + 4 * Math.Sin(i * .75)) * MB,
                    (5 + 3 * Math.Sin(i * .91) + 10 * pulse) * MB, (1 + Math.Cos(i * .57)) * MB);
                view.Present(new(point, 16384 * MB, (long)(16384 * MB * point.Ram / 100), "3D",
                    [(0, 41), (1, 57), (2, 31), (3, 80), (4, 42), (5, 25), (6, 14), (7, 75)], apps, false));
            }
            await Task.Delay(280);
            if (Elements<Microsoft.UI.Xaml.Shapes.Path>(layout).Count(p => p.Data is Microsoft.UI.Xaml.Media.PathGeometry) < 7 ||
                !Elements<TextBlock>(layout).Any(t => t.Text == "Visual Studio Code"))
                throw new Exception("Live chart or app ranking missing");
            await Capture("live", layout);
            var sensor = Elements<Button>(content).Single(b => b.Content as string == "连续采样");
            view.SetVisible(false);
            if (sensor.IsEnabled) throw new Exception("Hidden hardware sampling");
            view.SetVisible(true);
            if (!sensor.IsEnabled) throw new Exception("Hardware sampling after restore");
            await Press("暂停");
            view.SetVisible(false);
            view.SetVisible(true);
            if (sensor.IsEnabled) throw new Exception("Paused hardware sampling");
            if (!Elements<Button>(layout).Any(b => b.Content as string == "继续")) throw new Exception("Pause");
            await Press("内存");
            if (!Elements<TextBlock>(layout).Any(t => t.Text == Size(2068 * MB))) throw new Exception("Live memory rank");
            await Press("读取");
            if (!Elements<TextBlock>(layout).Any(t => t.Text == Size(10 * MB) + "/s")) throw new Exception("Live I/O rank");
            var cores = Elements<Expander>(layout).Single();
            cores.IsExpanded = true;
            await Task.Delay(170);
            if (!Elements<TextBlock>(cores).Any(x => x.Text.StartsWith("CPU 7 "))) throw new Exception("Live cores");
            await Press("继续");
            if (!sensor.IsEnabled) throw new Exception("Resume hardware sampling");
        }
        finally
        {
            liveResources = false;
            Go(1);
        }
        await AwaitPage();
        if (liveView != null || liveGate.CurrentCount != 1 || layout.IsLoaded)
            throw new Exception("Live dashboard still active on history page");
    }
}
