using Microsoft.UI.Xaml.Controls;
using Microsoft.Data.Sqlite;

namespace Xi;

public partial class App
{
    // Only load a selected local hour, group repeated flushes into one row
    // per actual minute. DST fall-back can give the same local hour twice.
    void MetricHour(string title, int metricId, int h, string slot, string exact, bool missing,long? quarter=null)
    {
        if (closed || moving || openDialog != null) return;
        if (missing) { Info(slot, Text(Loc.T("此时段没有可用采样。"))); return; }
        bool level=metricId is 3 or 4 or 9;
        string expression = metricId switch
        {
            5 => "sum(rx)", 6 => "sum(tx)",
            7 => "sum(rd)", 8 => "sum(wr)",
            _ => "avg(free)"
        };
        long Stamp(DateTime local)
        {
            var zone = TimeZoneInfo.Local;
            return zone.IsAmbiguousTime(local)
                ? new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), zone.GetAmbiguousTimeOffsets(local).Max()).ToUnixTimeSeconds()
                : new DateTimeOffset(local).ToUnixTimeSeconds();
        }
        try
        {
            if(level)
            {
                string field=metricId==3?"cpu":metricId==4?"ram":"battery";
                expression=HistoryIndex.Stats(field,false,HistoryIndex.Detailed(db));
                if(metricId==9) expression+=",max(ac=1),max(ac=0)";
            }
            var values = Query($"SELECT min(t),{expression} FROM metrics WHERE t>=$p0 AND t<$p1 AND rowid<=$p2 GROUP BY t/60 ORDER BY min(t) DESC",
                quarter??Stamp(start.AddHours(h)), quarter+900??Stamp(start.AddHours(h + 1)),perf.LastRow).Where(x => x[1] is not DBNull && (!level || L(x[2])>0)).ToList();
            if (metricId is 3 or 4)
            {
                ReplayMinutes(slot,title,exact,metricId == 4,values,Stamp(start.AddHours(h)),Stamp(start.AddHours(h + 1)));
                return;
            }
            var items = Col(10);
            items.Tag = "Xi.Distribution";
            items.Children.Add(DialogSummary(title,exact,(Loc.English ? $"Minute samples  ·  {values.Count}" : $"分钟采样  ·  {values.Count} 项")));
            items.Children.Add(Batch(values, 12, (x, index) =>
            {
                DateTime date = Local(x[0]);
                var label = date.ToString(TimeZoneInfo.Local.IsAmbiguousTime(date) ? "HH:mm zzz" : "HH:mm");
                if(!level)
                {
                    long amount=metricId==10 ? (long)Convert.ToDouble(x[1]) : L(x[1]);
                    var quantity = Col(2);
                    var bytes = Text(Size(amount),14,true);
                    var detail = Text((Loc.English ? $"{amount:N0} bytes" : $"{amount:N0} 字节"),12,false,Sub);
                    bytes.TextAlignment = detail.TextAlignment = Microsoft.UI.Xaml.TextAlignment.Right;
                    quantity.Children.Add(bytes);
                    quantity.Children.Add(detail);
                    return DialogListRow(Pair(Text(label,14,true),quantity),index,6);
                }
                var sample=new Level(L(x[1]),L(x[2]),L(x[3]),L(x[4]));
                var row=Col(3);
                row.Children.Add(Pair(Text(label,14,true),Text((Loc.English ? $"Avg {sample.Mean:F1}%" : $"平均 {sample.Mean:F1}%"),14,true)));
                string source=metricId!=9?"":L(x[5])==1 ? L(x[6])==1?Loc.T("  ·  混合供电"):Loc.T("  ·  外接电源") : L(x[6])==1?Loc.T("  ·  电池供电"):Loc.T("  ·  供电未知");
                row.Children.Add(HeatmapNote((Loc.English ? $"Peak {sample.Peak}% at {Local(sample.At):HH:mm:ss} · Low {sample.Low}% · Samples {sample.Count}{source}" : $"最高 {sample.Peak}%（{Local(sample.At):HH:mm:ss}） ·  最低 {sample.Low}%  ·  {sample.Count} 次{source}"),Sub));
                return DialogListRow(row,index);
            }));
            Info(slot, items, "\uE9D9");
        }
        catch (SqliteException) { Info(slot, Text(Loc.T("暂时无法读取此时段的分钟采样，请稍后刷新。"))); }
    }
}
