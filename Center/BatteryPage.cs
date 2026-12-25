using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Devices.Power;
using Windows.System.Power;

namespace Xi;

public partial class App
{
    static string RemainingHours(int? amount, int? rate, BatteryStatus status)
    {
        if (status != BatteryStatus.Discharging || amount is not > 0 || rate is not < 0) return "—";
        double minutes = amount.Value * 60.0 / -(double)rate.Value;
        if (minutes > 7 * 24 * 60) return "—";
        return minutes < 1 ? "不足 1 分钟" : Time((long)minutes * 60000);
    }
    void Power()
    {
        static string Capacity(int? n) => n is >= 0 ? $"{n:N0} mWh" : "—";
        try
        {
            var report = Battery.AggregateBattery.GetReport();
            var state = report.Status;
            if (state == BatteryStatus.NotPresent)
                Add(Panel("供电状态", HeatmapNote("Windows 未报告可用电池。仍可查看已保存的供电记录。",Sub)));
            else
            {
                var full = report.FullChargeCapacityInMilliwattHours;
                var design = report.DesignCapacityInMilliwattHours;
                var left = report.RemainingCapacityInMilliwattHours;
                var rate = report.ChargeRateInMilliwatts;
                double? health = design > 0 && full > 0 ? full.Value / (double)design.Value : null;
                string duration = RemainingHours(left,rate,state);
                string status = state switch
                {
                    BatteryStatus.Charging => "正在充电",
                    BatteryStatus.Discharging => "电池供电",
                    BatteryStatus.Idle => "未在充放电",
                    _ => "状态未知"
                };
                var level = full > 0 && left >= 0 ? Math.Clamp(left.Value/(double)full.Value,0,1) : (double?)null;
                var summary = Col(10);
                summary.Children.Add(Pair(Text(status,16,true),Text(level?.ToString("P0") ?? "—",21,true,Accent)));
                if (level is double value) summary.Children.Add(new ProgressBar { Value = value*100 });
                summary.Children.Add(Kv("剩余容量",Capacity(left)));
                summary.Children.Add(Kv("充放电功率",rate is int mw ? $"{mw / 1000d:+0.00;-0.00;0} W" : "—"));
                summary.Children.Add(Kv("预估剩余续航",duration));
                summary.Children.Add(HeatmapNote(duration == "—" ? "电池放电且系统提供有效功率时显示续航估算。" : "按当前放电功率估算，实际续航会随负载变化。",Sub));
                var loss = health is double ratio ? Math.Max(0,1-ratio).ToString("P1") : "—";
                Add(Panel("",summary), Tiles(("设计容量", Capacity(design)),("满充容量",Capacity(full)),
                    ("健康度估算",health?.ToString("P1") ?? "—"),("电池损耗",loss)));
            }
        }
        catch (Exception) { Add(Panel("供电状态",HeatmapNote("暂时无法读取系统电池信息。",Sub))); }
        Add(Panel("供电记录", Kv("接通电源", perf.Plugged+perf.Battery>0 ? Time(perf.Plugged) : "—"), Kv("电池供电", perf.Plugged+perf.Battery>0 ? Time(perf.Battery) : "—")), LevelChart(2));
    }
}
