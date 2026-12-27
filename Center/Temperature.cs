using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Xi;

public partial class App
{
    void OpenTemperatureSettings()
    {
        settingsSection = 2;
        settingsQuery = "检测温度";
        Go(11);
    }

    readonly record struct CpuReading(int Degrees, int Source, int Status, DateTime Time);

    UIElement TemperaturePanel(bool expand = false) => TemperaturePanel(async trial =>
    {
        var h = await ProbeHardware(true, false, trial);
        return new CpuReading(h.CpuTemp, h.CpuSource, h.SensorStatus, h.Time);
    }, () => File.Exists(System.IO.Path.Combine(Environment.SystemDirectory, "atiadlxx.dll")), expand);

    static string CpuReadingHint(int status, int source) => status switch
    {
        4 => "驱动响应超时，请稍后重试。",
        _ when source == 1 => "请在 HWiNFO 中开启传感器共享内存。",
        _ when source == 0 => "可在「高级」中选择其他温度来源。",
        2 => "当前设备不支持所选温度来源。",
        5 => "缺少 AMD 显卡驱动组件。",
        _ => "驱动未返回有效温度。"
    };

    // User-initiated checks are separate from history and live monitoring.
    // The panel never schedules polling, including when hidden by settings search.
    UIElement TemperaturePanel(Func<bool, Task<CpuReading>> probe, Func<bool> hasAdl, bool expand = false)
    {
        int token = version;
        var title = SettingTitle("\uE9CA", "CPU 温度");
        var check = new Button { Content = "检测温度", MinWidth = 94 };
        AutomationProperties.SetName(check, "检测 CPU 温度");
        var choice = new ComboBox
        {
            ItemsSource = new[] { "自动选择", "仅 HWiNFO", "仅 AMD ADL" },
            MinWidth = tiny ? 128 : 166
        };
        var enhanced = new ToggleSwitch { OnContent = "开", OffContent = "关", MinWidth = 82 };
        AutomationProperties.SetName(choice, "CPU 温度来源");
        AutomationProperties.SetName(enhanced, "增强读取");
        var help = SensorNote("");
        var origin = SensorNote("");
        var controls = Col(5);
        controls.Children.Add(Text("增强读取", 14, true));
        controls.Children.Add(help);
        var trial = new Button { Content = "试读 AMD ADL", VerticalAlignment = VerticalAlignment.Center };
        ToolTipService.SetToolTip(trial, "仅检测一次，不更改温度来源");
        var use = new Button { Content = "开启增强读取", Style = (Style)Resources["AccentButtonStyle"] };
        var reading = Text("", 24, true, Accent);
        var caption = Text("", 13, true);
        var detail = SensorNote("");
        var details = Col(4);
        details.VerticalAlignment = VerticalAlignment.Center;
        details.Children.Add(caption);
        details.Children.Add(detail);
        var area = Col(9);
        if (tiny)
        {
            area.Children.Add(reading);
            area.Children.Add(details);
            area.Children.Add(use);
        }
        else area.Children.Add(Pair(Leading(reading, details), use));
        var result = new Border
        {
            CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 12, 14, 12),
            Background = Brush(Dark ? "1F2D40" : "F2F7FF"), Child = area, Visibility = Visibility.Collapsed
        };
        AutomationProperties.SetLiveSetting(result, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        bool changing = false, busy = false;
        bool Current() => !moving && !closed && version == token;

        void UpdateControls()
        {
            bool auto = choice.SelectedIndex == 0;
            check.IsEnabled = choice.IsEnabled = trial.IsEnabled = !busy;
            enhanced.IsEnabled = !busy && choice.SelectedIndex != 1;
            trial.Visibility = auto && !enhanced.IsOn ? Visibility.Visible : Visibility.Collapsed;
            check.Content = busy ? "检测中…" : "检测温度";
            help.Text = choice.SelectedIndex switch
            {
                1 => "切回自动选择后可开启。",
                2 => "关闭后会切回自动选择。",
                _ => ""
            };
            help.Visibility = help.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            ToolTipService.SetToolTip(controls,"自动检测未读到温度时，尝试从硬件驱动读取。");
        }

        void Sync()
        {
            changing = true;
            int source = Math.Clamp(Opt("TempSource"), 0, 2);
            bool enabled = Opt("EnhancedTemp") != 0;
            choice.SelectedIndex = source == 2 && !enabled ? 0 : source;
            enhanced.IsOn = source != 1 && enabled;
            UpdateControls();
            changing = false;
        }

        void Apply(int source, bool enable)
        {
            if (!Current() || changing || busy) return;
            // Persist a usable combination even if one of the writes fails.
            if (enable && Opt("EnhancedTemp") == 0) Save("EnhancedTemp", 1);
            if (source != 2 || Opt("EnhancedTemp") != 0)
            {
                if (source != Opt("TempSource")) Save("TempSource", source);
                if (!enable && Opt("TempSource") != 2 && Opt("EnhancedTemp") != 0) Save("EnhancedTemp", 0);
            }
            Sync();
            result.Visibility = Visibility.Collapsed;
            origin.Visibility = Visibility.Collapsed;
        }

        async Task Read(bool tryAmd)
        {
            if (busy || !Current()) return;
            busy = true;
            UpdateControls();
            use.Visibility = Visibility.Collapsed;
            try
            {
                var sample = await probe(tryAmd);
                if (!Current()) return;
                if (!tryAmd && sample.Degrees < 0 && choice.SelectedIndex == 0 && !enhanced.IsOn && hasAdl())
                {
                    tryAmd = true;
                    sample = await probe(true);
                    if (!Current()) return;
                }
                bool valid = sample.Degrees >= 0 && sample.Source is 1 or 2;
                reading.Text = valid ? Temp(sample.Degrees) : "—";
                string source = sample.Source == 2 ? "AMD ADL" : "HWiNFO";
                caption.Text = valid ? (tryAmd ? "增强读取可用" : $"检测于 {sample.Time:HH:mm:ss}") : "暂未读到温度";
                origin.Text = valid ? $"本次来源  ·  {source}" : "";
                origin.Visibility = valid ? Visibility.Visible : Visibility.Collapsed;
                detail.Visibility = valid ? Visibility.Collapsed : Visibility.Visible;
                detail.Text = valid ? "" : CpuReadingHint(sample.Status, choice.SelectedIndex);
                if (tryAmd && valid && sample.Source == 2) use.Visibility = Visibility.Visible;
            }
            catch (Exception e)
            {
                if (!Current()) return;
                reading.Text = "—";
                caption.Text = "温度检测未完成";
                origin.Visibility = Visibility.Collapsed;
                detail.Visibility = Visibility.Visible;
                detail.Text = e is OperationCanceledException or TimeoutException
                    ? "本次检测超时，请稍后重试。" : "请检查汐的程序文件是否完整，再试一次。";
            }
            finally
            {
                busy = false;
                if (Current())
                {
                    result.Visibility = Visibility.Visible;
                    UpdateControls();
                }
            }
        }

        Sync();
        choice.SelectionChanged += (_, _) =>
        {
            int selected = choice.SelectedIndex;
            if (selected >= 0) Apply(selected, selected == 2 || (selected == 0 && enhanced.IsOn));
        };
        enhanced.Toggled += (_, _) => Apply(enhanced.IsOn ? choice.SelectedIndex : 0, enhanced.IsOn);
        check.Click += async (_, _) => await Read(false);
        trial.Click += async (_, _) => await Read(true);
        use.Click += (_, _) =>
        {
            Apply(0, true);
            if (!enhanced.IsOn) return;
            use.Visibility = Visibility.Collapsed;
            caption.Text = "已开启增强读取";
            origin.Visibility = Visibility.Visible;
            result.Visibility = Visibility.Visible;
        };
        var stack = Col(12);
        if (tiny) { stack.Children.Add(title); stack.Children.Add(check); }
        else stack.Children.Add(Pair(title, check));
        stack.Children.Add(Pair(controls, enhanced));
        stack.Children.Add(result);
        var options = Col(8);
        origin.Visibility = Visibility.Collapsed;
        options.Children.Add(Pair(Text("温度来源"), choice));
        options.Children.Add(SensorNote("自动选择优先读取 HWiNFO 共享内存，增强读取使用 AMD ADL。"));
        options.Children.Add(origin);
        options.Children.Add(trial);
        var advanced = SettingsFold("高级", options);
        advanced.IsExpanded = expand;
        stack.Children.Add(advanced);
        return Panel("", stack);
    }
}
