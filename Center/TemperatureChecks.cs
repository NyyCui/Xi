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
        int source = Opt("TempSource"), enhanced = Opt("EnhancedTemp"), setting = Opt("TaskTemperature");
        var originalSync = syncTask;
        var original = content;
        double offset = scroll.VerticalOffset;
        static void Require(bool value, string label)
        {
            if (!value) throw new InvalidOperationException("Temperature UI: " + label);
        }

        try
        {
            Save("TempSource", 0);
            Save("EnhancedTemp", 0);
            Save("TaskTemperature", 0);
            NewPanel();
            var time = DateTime.Today.AddHours(14).AddMinutes(32);
            int probes = 0;
            var panel = TemperaturePanel(trial =>
            {
                ++probes;
                if (trial) return Task.FromResult(new CpuReading(64, 2, 1, time));
                return Task.FromResult(Opt("TempSource") == 1
                    ? new CpuReading(55, 1, 1, time) : new CpuReading(-1, 0, Opt("EnhancedTemp") == 0 ? 0 : 4, time));
            }, () => true);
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
            var enable = Elements<ToggleSwitch>(panel).Single();
            Require(probes == 0 && !enable.IsOn && !advanced.IsExpanded, "idle defaults");
            await Press("检测温度");
            Require(probes == 2 && Has("64°C") && !enable.IsOn && Opt("EnhancedTemp") == 0, "automatic trial is temporary");
            await Capture("temperature-trial", panel);
            advanced.IsExpanded = true;
            await Task.Delay(330);
            var picker = Elements<ComboBox>(panel).Single();
            await Press("试读 AMD ADL");
            Require(probes == 3 && Has("64°C") && picker.SelectedIndex == 0, "force one trial in advanced");
            await Press("开启增强读取");
            Require(enable.IsOn && Opt("EnhancedTemp") == 1 && picker.SelectedIndex == 0, "enable after trial");
            picker.SelectedIndex = 2;
            await Press("检测温度");
            Require(probes == 4 && Has("响应超时") && !Has("64°C"), "failed probe clears old value");
            await Capture("temperature-timeout", panel);
            enable.IsOn = false;
            Require(picker.SelectedIndex == 0 && Opt("TempSource") == 0 && !enable.IsOn, "return to auto");
            picker.SelectedIndex = 1;
            Require(!enable.IsEnabled && Opt("TempSource") == 1, "HWiNFO only");
            await Press("检测温度");
            Require(probes == 5 && Has("55°C") && Has("本次来源  ·  HWiNFO"), "source label");
            picker.SelectedIndex = 2;
            Require(enable.IsOn && Opt("EnhancedTemp") == 1 && Opt("TempSource") == 2, "AMD requires enhanced");
            var selector = Elements<ComboBox>(taskbar).Single(b => AutomationProperties.GetName(b) == "任务栏温度显示");
            foreach (int i in new[] { 1, 2, 0 })
            {
                selector.SelectedIndex = i;
                Require(Opt("TaskTemperature") == i, "taskbar temperature selection");
            }
        }
        finally
        {
            Save("TempSource", source);
            Save("EnhancedTemp", enhanced);
            Save("TaskTemperature", setting);
            Save("Taskbar",taskbarState);
            syncTask = originalSync;
            content = original;
            scroll.Content = content;
            ScrollTo(offset);
        }
    }
}
