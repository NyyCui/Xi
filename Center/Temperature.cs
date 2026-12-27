using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Xi;

public partial class App
{
    void OpenTemperatureSettings()
    {
        settingsSection = 2;
        settingsQuery = Loc.T("检测温度");
        Go(11);
    }

    readonly record struct CpuReading(int Degrees, int Source, int Status, DateTime Time,
        int Gpu = -1, int GpuSource = 0, int GpuVendor = 0);

    static string CpuOrigin(int source) => source switch
    {
        1 => "HWiNFO", 2 => "AMD ADL", 3 => "Core Temp", 4 => "LibreHardwareMonitor",
        5 => "Open Hardware Monitor", 6 => "AIDA64", 7 => "HP BIOS", 8 => "Dell Command | Monitor",
        _ => Loc.T("暂无读数")
    };
    static string GpuBrand(int vendor) => vendor switch
    {
        0x10DE => "NVIDIA", 0x1002 => "AMD", 0x8086 => "Intel", _ => ""
    };
    static string GpuOrigin(int source, int vendor)
    {
        string brand = GpuBrand(vendor);
        string windows = brand == "" ? "Windows" : brand + " · Windows";
        return source switch
        {
            1 => windows, 2 => windows + " · " + Loc.T("其他显卡"),
            3 => Loc.English ? "HWiNFO · Highest" : "HWiNFO · 最高温", 4 => "NVIDIA NVML", _ => Loc.T("暂无读数")
        };
    }

    static string ProcessorVendor()
    {
        if (!System.Runtime.Intrinsics.X86.X86Base.IsSupported) return "";
        var (_, b, c, d) = System.Runtime.Intrinsics.X86.X86Base.CpuId(0,0);
        return (b,d,c) switch
        {
            (0x68747541,0x69746E65,0x444D4163) => "AMD",   // AuthenticAMD
            (0x756E6547,0x49656E69,0x6C65746E) => "Intel", // GenuineIntel
            _ => ""
        };
    }

    UIElement TemperaturePanel(bool expand = false) => TemperaturePanel(async mode =>
    {
        var h = await Task.Run(() => ReadOnce(false, mode, temperaturesOnly: true));
        return new CpuReading(h.CpuTemp, h.CpuSource, h.SensorStatus, h.Time, h.GpuTemp, h.GpuSource, h.GpuVendor);
    }, ProcessorVendor(), expand);

    static string CpuReadingHint(int status, int source) => status switch
    {
        4 => Loc.T("驱动响应超时，请稍后重试。"),
        _ when source == 1 => Loc.T("请在 HWiNFO 中开启传感器共享内存。"),
        _ when source == 0 => Loc.T("没有读到 CPU 温度。可打开 Core Temp，或在 HWiNFO 中开启共享内存。"),
        _ when source == 7 => Loc.T("未找到共享读数。切回「自动选择」可同时检测设备传感器。"),
        _ when source == 6 => Loc.T("请在 AIDA64 的「外部程序」中开启共享内存，勾选 CPU 封装或核心温度。"),
        _ when source is 3 or 4 or 5 => Loc.English ? $"Check that {CpuOrigin(source)} is running and showing CPU temperatures."
            : $"请确认 {CpuOrigin(source)} 正在运行，且能显示 CPU 温度。",
        2 => Loc.T("当前设备不支持所选温度来源。"),
        5 => Loc.T("缺少 AMD 显卡驱动组件。"),
        _ => Loc.T("驱动未返回有效温度。")
    };

    // User-initiated checks are separate from history and live monitoring.
    // The panel never schedules polling, including when hidden by settings search.
    UIElement TemperaturePanel(Func<int, Task<CpuReading>> probe, string vendor, bool expand = false)
    {
        int token = version;
        bool amd = vendor == "AMD";
        int[] sources = amd ? [0,1,2,3,4,5,6,7] : [0,1,3,4,5,6,7];
        var title = SettingTitle("\uE9CA", Loc.T("硬件温度"));
        var check = new Button { Content = Loc.T("检测温度"), MinWidth = 94 };
        AutomationProperties.SetName(check, Loc.T("检测 CPU 和 GPU 温度"));
        var choice = new ComboBox
        {
            ItemsSource = sources.Select(id => id switch
            {
                0 => Loc.T("自动选择"), 7 => Loc.T("仅共享读数"), _ => CpuOrigin(id)
            }).ToArray(),
            MinWidth = 200, HorizontalAlignment = HorizontalAlignment.Right
        };
        int Selected() => choice.SelectedIndex >= 0 ? sources[choice.SelectedIndex] : 0;
        AutomationProperties.SetName(choice, Loc.T("CPU 温度来源"));
        var origin = SensorNote("");
        var reading = Text("—", 23, true, Accent);
        AutomationProperties.SetAutomationId(reading, "CpuTemperature");
        var gpuReading = Text("—", 23, true, Dark ? "69DEC3" : "007B65");
        var gpuOrigin = SensorNote("");
        var caption = SensorNote("");
        var detail = SensorNote("");
        Border Tile(string label, TextBlock number, TextBlock origin)
        {
            var lines = Col(3);
            lines.Children.Add(Text(label,12,true,Sub));
            lines.Children.Add(number);
            lines.Children.Add(origin);
            return new Border
            {
                Child=lines, CornerRadius = new CornerRadius(9), Padding = new Thickness(14,11,14,12),
                Background = Brush(Dark ? "202F42" : "F2F7FF")
            };
        }
        var area = Col(8);
        area.Children.Add(Columns([Tile(vendor == "" ? "CPU" : vendor + " CPU",reading,origin),
            Tile("GPU",gpuReading,gpuOrigin)],2,true));
        area.Children.Add(caption);
        area.Children.Add(detail);
        var result = new Border { Child=area, Visibility=Visibility.Collapsed };
        AutomationProperties.SetLiveSetting(result, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        bool changing = false, busy = false;
        bool Current() => !moving && !closed && version == token;

        void UpdateControls()
        {
            check.IsEnabled = choice.IsEnabled = !busy;
            check.Content = busy ? Loc.T("检测中…") : Loc.T("检测温度");
        }

        void Sync()
        {
            changing = true;
            choice.SelectedIndex = Math.Max(0, Array.IndexOf(sources, CpuPreference));
            changing = false;
        }

        async Task Read()
        {
            if (busy || !Current()) return;
            busy = true;
            UpdateControls();
            try
            {
                var sample = await probe(ProbeMode(Selected(), amd));
                if (!Current()) return;
                bool valid = sample.Degrees is > 0 and <= 135 && sample.Source is >= 1 and <= 8 && sample.Status == 1;
                reading.Text = valid ? Temp(sample.Degrees) : "—";
                gpuReading.Text = Temp(sample.Gpu);
                gpuOrigin.Text = GpuOrigin(sample.GpuSource,sample.GpuVendor);
                caption.Text = Loc.English ? $"Checked at {sample.Time:HH:mm:ss}" : $"检测于 {sample.Time:HH:mm:ss}";
                origin.Text = CpuOrigin(valid ? sample.Source : 0);
                origin.Visibility = Visibility.Visible;
                detail.Visibility = valid ? Visibility.Collapsed : Visibility.Visible;
                detail.Text = valid ? "" : CpuReadingHint(sample.Status, Selected());
            }
            catch (Exception e)
            {
                if (!Current()) return;
                reading.Text = gpuReading.Text = "—";
                gpuOrigin.Text = "";
                caption.Text = Loc.T("温度检测未完成");
                origin.Visibility = Visibility.Collapsed;
                detail.Visibility = Visibility.Visible;
                detail.Text = e is OperationCanceledException or TimeoutException
                    ? Loc.T("本次检测超时，请稍后重试。") : Loc.T("请检查汐的程序文件是否完整，再试一次。");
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
            if (!Current() || changing || busy || choice.SelectedIndex < 0) return;
            if (Selected() != CpuPreference) Save("CpuTempSource", Selected());
            Sync();
            result.Visibility = Visibility.Collapsed;
        };
        check.Click += async (_, _) => await Read();
        var stack = Col(12);
        if (tiny && Loc.English) { stack.Children.Add(title); stack.Children.Add(check); }
        else stack.Children.Add(Pair(title, check));
        stack.Children.Add(result);
        var options = Col(8);
        origin.Visibility = Visibility.Collapsed;
        var sourceLabel = Text(Loc.T("CPU 温度来源"));
        if (tiny)
        {
            choice.HorizontalAlignment = HorizontalAlignment.Stretch;
            options.Children.Add(sourceLabel);
            options.Children.Add(choice);
        }
        else options.Children.Add(Pair(sourceLabel, choice));
        options.Children.Add(SensorNote(Loc.T("任务栏、实时监控和温度历史使用同一来源。")));
        var advanced = SettingsFold(Loc.T("高级"), options);
        advanced.IsExpanded = expand;
        stack.Children.Add(advanced);
        return Panel("", stack);
    }
}
