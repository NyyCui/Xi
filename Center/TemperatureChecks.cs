using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace Xi;

public partial class App
{
    async Task CheckTemperatureUi()
    {
        if (!test || core != 0 || System.IO.Path.GetFileName(dir) != "testdata")
            throw new InvalidOperationException("Temperature UI needs an isolated fixture");

        int taskbarState = Opt("Taskbar");
        int source = CpuPreference, setting = Opt("TaskTemperature");
        var originalSync = syncTask;
        var original = content;
        double offset = scroll.VerticalOffset;
        static void Require(bool value, string label)
        {
            if (!value) throw new InvalidOperationException("Temperature UI: " + label);
        }

        try
        {
            Save("CpuTempSource", 0);
            Save("TaskTemperature", 0);
            NewPanel();
            var time = DateTime.Today.AddHours(14).AddMinutes(32);
            int probes = 0;
            var panel = TemperaturePanel(mode =>
            {
                ++probes;
                return Task.FromResult(mode switch
                {
                    1 => new CpuReading(64, 2, 1, time, 48, 1, 0x1002),
                    0 => new CpuReading(55, 1, 1, time),
                    7 => new CpuReading(-1, 0, 2, time, 48, 1, 0x1002),
                    _ => new CpuReading(-1, 0, 4, time)
                });
            }, "AMD");
            Save("Taskbar",1);
            var taskbar = TaskbarCard();
            Add(panel, taskbar);
            ScrollTo(0);
            await Task.Delay(180);
            bool Has(string value) => Elements<TextBlock>(panel).Any(t => t.Text.Contains(value));
            async Task Press(string label)
            {
                var button = Elements<Button>(panel).Single(b => b.Content as string == label);
                Require(button.IsEnabled && button.Visibility == Visibility.Visible, label);
                ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
                await Task.Delay(150);
            }

            var advanced = Elements<Expander>(panel).Single();
            Require(probes == 0 && !advanced.IsExpanded && CpuProbeMode == 1, "idle defaults");
            await Press("检测温度");
            Require(probes == 1 && Has("64°C") && Has("48°C") && CpuPreference == 0, "single automatic probe");
            Require(Elements<TextBlock>(panel).Any(t => t.Text == "AMD ADL" && t.ActualWidth > 0),
                "source visible with advanced options collapsed");
            await Capture("temperature-auto", panel);
            advanced.IsExpanded = true;
            await Task.Delay(330);
            var picker = Elements<ComboBox>(panel).Single();
            picker.SelectedIndex = 2;
            Require(CpuPreference == 2, "pinned ADL");
            await Press("检测温度");
            Require(probes == 2 && Has("响应超时") && !Has("64°C"), "failed probe clears old value");
            await Capture("temperature-timeout", panel);
            picker.SelectedIndex = 1;
            Require(CpuPreference == 1 && CpuProbeMode == 0, "HWiNFO only");
            await Press("检测温度");
            Require(probes == 3 && Has("55°C") && Has("HWiNFO"), "source label");
            for (int id=3; id<=7; id++)
            {
                picker.SelectedIndex = id;
                Require(CpuPreference == id && CpuProbeMode == id, "Independent source " + id);
            }
            await Press("检测温度");
            Require(probes == 4 && Has("未找到共享读数") && !Has("55°C") && Has("48°C"), "GPU only");
            picker.SelectedIndex = 0;
            Require(CpuProbeMode == 1, "Automatic restored");
            var selector = Elements<ComboBox>(taskbar).Single(b => AutomationProperties.GetName(b) == "任务栏温度显示");
            foreach (int i in new[] { 1, 2, 0 })
            {
                selector.SelectedIndex = i;
                Require(Opt("TaskTemperature") == i, "taskbar temperature selection");
            }
            await CheckIntelPreview();
        }
        finally
        {
            Save("CpuTempSource", source);
            Save("TaskTemperature", setting);
            Save("Taskbar",taskbarState);
            syncTask = originalSync;
            content = original;
            scroll.Content = content;
            ScrollTo(offset);
        }
    }
    async Task CheckIntelPreview()
    {
        if (!test || core != 0) throw new InvalidOperationException();
        int prev = CpuPreference;
        int calls = 0;
        var original = content;
        try
        {
            Save("CpuTempSource",2);
            NewPanel();
            var panel = TemperaturePanel(mode =>
            {
                if (mode != 4) throw new Exception("Expected pinned LibreHardwareMonitor");
                ++calls;
                return Task.FromResult(new CpuReading(58,4,1,DateTime.Today.AddHours(9),47,1,0x8086));
            }, "Intel", true);
            Add(panel);
            ScrollTo(0);
            await Task.Delay(360);
            var picker = Elements<ComboBox>(panel).Single();
            if (picker.SelectedIndex != 0 || Elements<ToggleSwitch>(panel).Any() || picker.Items.Any(x => x.ToString()=="AMD ADL"))
                throw new Exception("AMD-only controls on Intel");
            picker.SelectedIndex = 3;
            if (CpuProbeMode != 4) throw new Exception("Source id shifted by hidden AMD entry");
            var button = Elements<Button>(panel).Single(b => b.Content as string == Loc.T("检测温度"));
            ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
            await Task.Delay(240);
            var readings = Elements<TextBlock>(panel).Where(t => t.ActualWidth>0 && !t.IsTextTrimmed).Select(t=>t.Text).ToList();
            if (calls != 1 || !readings.Contains("58°C") || !readings.Contains("47°C") ||
                !readings.Contains("Intel · Windows") || !readings.Contains("LibreHardwareMonitor"))
                throw new Exception("Intel detection layout");
            await Capture(Loc.English ? "intel-preview-en" : "intel-preview-zh",panel);
        }
        finally
        {
            Save("CpuTempSource",prev);
            content = original;
            scroll.Content = content;
        }
    }
}
