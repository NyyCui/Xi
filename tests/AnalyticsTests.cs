using Xi;
using Microsoft.Data.Sqlite;
static void Check(bool pass, string name)
{
    if (!pass) throw new Exception(name);
    Console.WriteLine("pass " + name);
}
DateTime day = new(2024,2,29);
var yesterday = ComparisonRange.Prior(day,day.AddDays(1),0,day.AddHours(7.5),false);
Check(yesterday.Start == day.AddDays(-1) && yesterday.End == day.AddDays(-1).AddHours(7.5),"same clock time yesterday");
var lastyear = ComparisonRange.Prior(day,day.AddDays(1),0,day.AddHours(7.5),true);
Check(lastyear.Start == new DateTime(2023,2,28) && lastyear.End == new DateTime(2023,2,28,7,30,0),"Feb29 yearly comparison");
var feb = day.AddDays(-28);
var jan = ComparisonRange.Prior(feb, feb.AddMonths(1), 2, feb.AddMonths(1), false);
Check(jan.Start == feb.AddMonths(-1) && jan.End == feb, "short month versus complete long month");
var march = new DateTime(2024,3,1);
var cutoff = ComparisonRange.Prior(march,march.AddMonths(1),2,march.AddDays(30),false);
Check(cutoff.Start == feb && cutoff.End == march, "long month clamped at end of short month");
Check(PeriodTotals.Streaks([day.AddDays(-2),day.AddDays(-1),day,day.AddDays(-4)],day) == (3,3),"current streak");
Check(PeriodTotals.Streaks([day.AddDays(-2),day.AddDays(-1)],day) == (2,2),"through yesterday");
Check(PeriodTotals.Streaks([day.AddDays(-3),day.AddDays(-2)],day) == (0,2),"expired streak");
Check(PeriodTotals.Streaks([],day) == (0,0),"empty streak");
var map = new HeatmapData();
for(int i=0;i<255;i++) map.Add(i,1);
var caps = HeatmapData.Layout.Concat(HeatmapData.Auxiliary).SelectMany(k=>k).ToList();
Check(caps.Count == caps.Select(k=>k.Code).Distinct().Count() && caps.Sum(k=>map[k.Code])==255,"every virtual key counted exactly once");
Check(map[17]==3 && map[91]==2 && map[96]==1 && map[48]==1 && map[191]==1,"modifier, numpad and punctuation");
Check(HeatmapData.Rows.SelectMany(x=>x).Sum(label=>map[label])==255,"legacy aliases");
SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
using var db = new SqliteConnection("Data Source=:memory:");
db.Open();
var date=new DateTime(2026,1,1);
long offset=new DateTimeOffset(date).ToUnixTimeSeconds();
using var cmd=db.CreateCommand();
cmd.CommandText=$"""
CREATE TABLE metrics (t,rx,tx,wr);
INSERT INTO metrics VALUES ({offset}+60,10,11,14),({offset}+120,2,3,0);
CREATE TABLE process_image(id INTEGER PRIMARY KEY,path,pid,born);
INSERT INTO process_image VALUES(1,'C:\Sample\Weixin.exe',110,1),(2,'C:\Sample\WeChatAppEx.exe',120,2);
CREATE TABLE usage(t INTEGER,app,ms,k,l,r,mid,wheel,px,entries,image_id);
INSERT INTO usage VALUES
({offset},'Weixin.exe',15000,3,1,0,0,0,0,1,1),
({offset}+20,'WeChatAppEx.exe',5000,4,0,2,0,0,0,1,2),
({offset}+60,'Weixin.exe',50000,0,0,0,1,0,0,0,1),
({offset}+3600,'Weixin.exe',60000,6,1,0,0,0,0,1,1);
""";
cmd.ExecuteNonQuery();
var sample = SoftwareLedger.Read(db,new SoftwareCatalog(),offset,offset+86400,CancellationToken.None);
Check(sample.Apps.Count == 1 && sample.Apps[0].Members.Count == 2,"grouping by shared synthetic software id");
Check(sample.TypingMinutes == 2 && sample.PeakKeys == 7 && sample.Keys == 13,"typing speed minutes deduplicated");
Check(sample.Hours.Sum()==130000 && sample.Hours[0]==70000 && sample.Apps[0].Hours[1]==60000,"24-hour buckets");
Check(sample.Clicks==5 && sample.Mouse.Take(3).Sum()==sample.Clicks,"mouse button ratios");
var prior = PeriodTotals.Read(db,new ComparisonRange(date,date.AddHours(1)));
Check(prior.HasUsage && prior.HasTraffic && prior.Ms == 70000 && prior.Keys == 7 && prior.Clicks==4 && prior.Entries==2 && prior.Traffic==26,"comparison aggregates and exclusive end");
var previous = PeriodTotals.Read(db,new ComparisonRange(date.AddDays(-1),date));
Check(!previous.HasUsage && !previous.HasTraffic && previous.Ms==0,"missing comparison");
sample.ReadSummaries(db, offset, offset + 86400, new ComparisonRange(date.AddDays(-1), date), CancellationToken.None);
Check(sample.HasTraffic && sample.Received == 12 && sample.Sent == 14 && sample.Written == 14 &&
    !sample.Prior.HasUsage && sample.PreviousDates.End == date, "worker summaries");
Check(PeriodTotals.Delta(100, 0, true) == "对照为零" && PeriodTotals.Delta(100, 100, false) == "暂无对照", "zero versus missing");
Check(PeriodTotals.Delta(200, 100, true).StartsWith("↑") && PeriodTotals.Delta(0, 100, true).StartsWith("↓"), "difference direction");
var path = Path.Combine(AppContext.BaseDirectory, $"synthetic-{Guid.NewGuid():N}.ini");
try
{
    var app=sample.Apps[0];
    Check(AnalyticsPreferences.Cards(path).SequenceEqual(new[]{0,1,2,3}),"default metrics");
    Check(!AnalyticsPreferences.SetCards(path,[0,1,1,3]),"duplicate metrics rejected");
    Check(AnalyticsPreferences.SetCards(path,[9,2,5,0]) && AnalyticsPreferences.Cards(path).SequenceEqual(new[]{9,2,5,0}),"ordered metrics persisted");
    Check(AnalyticsPreferences.SetCategory(path,app,new AppCategory("学习测试📑",1)),"set category");
    app.CustomCategory = null;
    AnalyticsPreferences.Apply(path,sample.Apps);
    Check(app.Category.Name=="学习测试📑" && app.Category.Kind==1,"custom category round-trip");
    Check(AnalyticsPreferences.SetCategory(path,app,null) && app.Category.Name=="沟通","restore automatic category");
    Check(AnalyticsPreferences.Cards(path).SequenceEqual([9, 2, 5, 0]), "independent INI sections");
}
finally { File.Delete(path); }
Console.WriteLine("PASS");

// The application-specific resolver can consult local running processes for
// legacy rows. This fixture deliberately supplies a fixed, synthetic identity.
namespace Xi
{
    internal sealed record Software(string Key, string Title, string Category, string? Path, int Priority);
    internal sealed class SoftwareCatalog
    {
        public static readonly Software Unknown = new("?", "?", "其他", null, 0);
        public Software Identify(string exe, string? path, bool historical) =>
            new("app:Weixin", "微信", "沟通", path, 1);
    }
}
