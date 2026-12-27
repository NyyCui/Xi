using Xi;
using Microsoft.Data.Sqlite;
static void Check(bool pass, string name)
{
    if (!pass) throw new Exception(name);
    Console.WriteLine("pass " + name);
}
var switchOn = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1,1,1,0,0,0), 3, 1);
var switchOff = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1,1,1,1,0,0), 11, 1);
var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2024,1,1), new DateTime(2024,12,31),
    TimeSpan.FromHours(1), switchOn, switchOff);
var zone = TimeZoneInfo.CreateCustomTimeZone("Synthetic", TimeSpan.FromMinutes(345), "Synthetic", "Winter", "Summer", [rule]);
long Stamp(DateTime d) => HistoryIndex.Boundary(d, zone);
DateTime spring = new(2024,3,1), autumn = new(2024,11,1);
Check(Stamp(spring)==Stamp(spring.AddHours(1)) && Stamp(spring.AddDays(1))-Stamp(spring)==23*3600,
    "skipped local midnight and 23-hour day");
Check(Stamp(autumn.AddHours(1))-Stamp(autumn)==7200 && Stamp(autumn.AddDays(1))-Stamp(autumn)==25*3600 &&
    Stamp(autumn)==new DateTimeOffset(autumn,TimeSpan.FromMinutes(405)).ToUnixTimeSeconds(),
    "repeated midnight uses the earlier offset and a 25-hour day");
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
long D(int days) => HistoryIndex.Boundary(date.AddDays(days));
cmd.CommandText=$"""
ALTER TABLE metrics ADD COLUMN cpu;
ALTER TABLE metrics ADD COLUMN ram;
ALTER TABLE metrics ADD COLUMN rd;
ALTER TABLE metrics ADD COLUMN free;
ALTER TABLE metrics ADD COLUMN battery;
ALTER TABLE metrics ADD COLUMN ac;
ALTER TABLE metrics ADD COLUMN elapsed;
UPDATE metrics SET rd=0,cpu=20,ram=50,free=33,battery=-1,ac=1,elapsed=500;
INSERT INTO usage VALUES ({D(1)},'Weixin.exe',321,1,1,2,3,0,0,1,1);
INSERT INTO metrics VALUES ({D(2)},NULL,NULL,11,20,50,2,NULL,-1,1,500);
INSERT INTO metrics VALUES ({D(3)},0,0,0,20,50,0,NULL,-1,1,500);
""";
cmd.ExecuteNonQuery();
var raw = DailyExport.Rows(db,0,D(4));
Check(raw.SequenceEqual(new[]{"2026-01-01,130000,13,5,3,12,14,0,14","2026-01-02,321,1,6,1,,,,",
    "2026-01-03,,,,,,,2,11","2026-01-04,,,,,0,0,0,0"}),"CSV preserves missing versus zero, ordered by local date");
HistoryIndex.Build(db,default);
Check(HistoryIndex.Ready(db) && DailyExport.Rows(db,0,D(4)).SequenceEqual(raw) &&
    DailyExport.Rows(db,D(1),D(3)).SequenceEqual(raw.Skip(1).Take(2)), "indexed export and exact exclusive end");
Check(DailyExport.Rows(db,offset+1,offset+60).Single()=="2026-01-01,5000,4,2,1,,,,","partial days skip full-day rollup");
cmd.CommandText=$"""
INSERT INTO usage VALUES ({D(3)+20},'Weixin.exe',48,8,0,0,0,0,0,1,1);
INSERT INTO metrics VALUES ({D(1)+1},1,2,3,20,50,4,NULL,-1,1,500);
""";
cmd.ExecuteNonQuery();
var mixed=DailyExport.Rows(db,0,D(4));
Check(!HistoryIndex.Ready(db) && HistoryIndex.CompleteUntil(db)==D(1) &&
    mixed[1]=="2026-01-02,321,1,6,1,1,2,4,3" && mixed[3]=="2026-01-04,48,8,0,1,0,0,0,0",
    "late inserts invalidate earliest affected local day for both tables");
HistoryIndex.Build(db,default);
Check(mixed.SequenceEqual(DailyExport.Rows(db,0,D(4))),"export matches after indexing tail");
var span = new ComparisonRange(date,date.AddDays(1).AddSeconds(2));
var indexed = PeriodTotals.Read(db,span,true);
var source = PeriodTotals.Read(db,span,false);
Check(indexed.Ms==source.Ms && indexed.Keys==source.Keys && indexed.Clicks==source.Clicks &&
    indexed.Traffic==source.Traffic && indexed.Traffic==29,"comparison with full day plus partial day");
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
// Activity and focus share the period ledger. Keep the ordinary usage
// counts independent of how a minute is interpreted for focus.
void Execute(string text)
{
    cmd.CommandText = text;
    cmd.ExecuteNonQuery();
}
void Series(long t, int count, string app, int ms = 60000)
{
    Execute($"""
        WITH RECURSIVE x(i) AS (VALUES(0) UNION ALL SELECT i+1 FROM x WHERE i+1<{count})
        INSERT INTO usage SELECT {t}+60*i, '{app}', {ms},0,0,0,0,0,0,1,NULL FROM x
        """);
}
SoftwareLedger ReadDay(int index=0, int minutes=30, string? ini=null) =>
    SoftwareLedger.Read(db,new SoftwareCatalog(),D(index),D(index+1),default,0,ini,minutes);
Execute("DELETE FROM usage;DELETE FROM metrics;CREATE INDEX usage_stamp ON usage(t)");
Series(offset, 18, "A");
Series(offset + 18*60, 2, "Weixin.exe");
Series(offset + 20*60, 12, "B");
Series(offset + 32*60, 35, "Game");
var work = ReadDay();
Check(work.Focus == 1800000 && work.FocusCount==1 && work.LongestFocus==work.Work &&
    work.Entertainment==2100000 && work.SingleAppFocus==2100000 && work.Longest==2100000,
    "cross-app work, 2-minute interruption excluded, old single-app estimates retained");
var segment = work.FocusSessions.Single();
Check(segment.Start==offset && segment.End==offset+32*60 && segment.Ms==work.Focus && segment.Excluded==120000 &&
    segment.Apps.Count==2 && segment.Apps.Values.Sum()==work.Focus && work.Apps.Sum(x=>x.Focus)==work.Focus,
    "actual elapsed contributions and minute-aligned half-open bounds");
Check(work.ActivityDays.Count==1 && work.ActivityDays[date].Hours.Sum()==work.Ms &&
    work.ActivityDays[date].Focus==work.Focus && work.First==offset && work.Last==offset+66*60 &&
    work.Timeline.Count==67 && work.Timeline.Sum(p=>p.Focus)==work.Focus &&
    work.Timeline[18].Focus==0 && work.Timeline.Sum(p=>p.Entertainment)==work.Entertainment &&
    work.FocusByBin.Sum()==work.Focus && work.WorkByBin.Sum()==work.Work &&
    work.EntertainmentByBin.Sum()==work.Entertainment && work.EntriesByBin.Sum()==work.Entries,
    "day details, 24 hours, focus bins and entries reconcile");
var aWork = work.Apps.Single(a=>a.Product.Title=="A");
Check(aWork.First==offset && aWork.Last==offset+17*60 && aWork.SessionCount==1 &&
    aWork.EntriesByBin.Sum()==18 && work.ShortSessions==1, "per-app interval, count, switches and short visits");
Check(ReadDay(0,100).FocusMinutes==90 && ReadDay(0,0).FocusMinutes==10 &&
    ReadDay(0,31).Focus==0, "threshold range, changes and exact qualification");
try
{
    Check(AnalyticsPreferences.SetCategory(path,work.Apps.Single(a=>a.Product.Title=="微信"),new AppCategory("Study",1))
        && ReadDay(0,31,path).Focus==32*60000, "custom categories applied before aggregation");
}
finally { File.Delete(path); }
Series(D(-1),4,"A");
Series(D(-1)+4*60,3,"Game");
work.ReadSummaries(db,offset,D(1),new ComparisonRange(date.AddDays(-1), date.AddDays(-1).AddMinutes(6)),default);
Check(aWork.PriorMs==240000 && work.PriorWork==240000 && work.PriorEntertainment==120000,
    "app and category comparison use the same partial time range");
work.ReadSummaries(db,offset,D(1),new ComparisonRange(date.AddDays(-2),date.AddDays(-1)),default);
Check(!work.Prior.HasUsage && aWork.PriorMs==0 && work.PriorWork==0 && work.PriorEntertainment==0,
    "a missing previous period clears comparison values");

Execute("DELETE FROM usage;CREATE TABLE events(t INTEGER,kind TEXT)");
for (int i=0; i<4; i++)
{
    long s0=offset+i*3600;
    Series(s0,15,"A");
    if (i==0) Series(s0+900,3,"Weixin.exe");
    if (i==1) Series(s0+900,1,"Game");
    if (i==2) Series(s0+900,1,"");
    Series(s0+900+(i==0?180:60),15,"A");
}
Check(ReadDay().Focus==0, "long neutral gap, entertainment, unknown and no sample each stop focus");
Execute("DELETE FROM usage");
Series(offset,30,"A");
Execute($"INSERT INTO events VALUES({offset}+900,'锁屏')");
Check(ReadDay().Focus==0,"lock stops an otherwise continuous segment");
Execute("DELETE FROM events;DELETE FROM usage");
Series(offset,30,"A",30000);
Series(offset+14,30,"B",30000);
var mixedWork = ReadDay();
Check(mixedWork.FocusCount==1 && mixedWork.Focus==1800000 && mixedWork.FocusSessions[0].Apps.Count==2,
    "repeated flushes grouped within minutes");
Execute("DELETE FROM usage");
long midnight=D(1);
Series(midnight-20*60,20,"A");
Series(midnight,20,"B");
var weekLedger=SoftwareLedger.Read(db,new SoftwareCatalog(),offset,D(7),default,1);
var monthLedger=SoftwareLedger.Read(db,new SoftwareCatalog(),offset,D(31),default,2);
var yearLedger=SoftwareLedger.Read(db,new SoftwareCatalog(),offset,D(365),default,3);
Check(ReadDay().Focus==1200000 && ReadDay(1).Focus==1200000 && weekLedger.Focus==2400000 &&
    weekLedger.Focus==monthLedger.Focus && weekLedger.Focus==yearLedger.Focus && weekLedger.FocusCount==1 &&
    weekLedger.FocusByBin[0]==1200000 && weekLedger.FocusByBin[1]==1200000 &&
    weekLedger.ActivityDays.Values.Sum(d=>d.Focus)==weekLedger.Focus && yearLedger.Timeline.Count==0,
    "cross-midnight segment contributes only in-range work to each day and period");
Execute($"INSERT INTO events VALUES({midnight},'睡眠')");
Check(ReadDay().Focus==0 && ReadDay(1).Focus==0 &&
    SoftwareLedger.Read(db,new SoftwareCatalog(),offset,D(7),default,1).Focus==0,"midnight sleep stops both boundary probes");
Execute("DELETE FROM usage;DELETE FROM events");
Series(midnight-16*60,15,"A");
Series(midnight-60,2,"Weixin.exe");
Series(midnight+60,15,"B");
Check(ReadDay().Focus==900000 && ReadDay(1).Focus==900000,
    "neutral interruption can span midnight but contributes no time");
Execute("DELETE FROM usage");
for (int i=0; i<70; i++) Series(offset+i*1200,10,"A");
var many = SoftwareLedger.Read(db,new SoftwareCatalog(),offset,D(7),default,1,focusMinutes:10);
Check(many.FocusCount==70 && many.Focus==700*60000 && many.FocusSessions.Count==64 &&
    many.Timeline.Count==0 && ReadDay(0,10).FocusSessions.Count==70, "bounded overview details, complete day drill-down");
Execute("DELETE FROM usage;DROP TABLE events;DROP TABLE process_image");
Series(offset,1,"A",0);
Check(ReadDay().ActivityDays.Count==0, "entry without duration is not an active day");
Series(offset+60,1,"A");
var entryOnly = ReadDay();
Check(entryOnly.First==offset+60 && entryOnly.ActivityDays[date].First==entryOnly.First &&
    entryOnly.ActivityDays[date].Entries==2 && entryOnly.Timeline.Count==1,"zero-duration entries do not invent activity");
Execute("DROP TABLE usage;CREATE TABLE usage(t INTEGER,app,ms,k,l,r,mid,wheel,px,entries)");
Execute($"INSERT INTO usage VALUES({offset},'A',60000,0,0,0,0,0,0,1),({offset}+86400,'B',60000,0,0,0,0,0,0,1)");
var legacy = ReadDay(1);
legacy.ReadSummaries(db, D(1), D(2), new ComparisonRange(date,date.AddDays(1)),default);
Check(legacy.PriorWork==60000 && legacy.Work==60000 && legacy.Focus==0, "legacy data without images or events");

if (Environment.GetEnvironmentVariable("XI_ANALYTICS_YEAR_TEST")=="1")
{
    int length = checked((int)((D(365)-D(0))/60));
    Execute($"""
        DELETE FROM usage;
        WITH RECURSIVE x(i) AS (VALUES(0) UNION ALL SELECT i+1 FROM x WHERE i+1<{length})
        INSERT INTO usage SELECT {offset}+60*i, 'A', 60000,0,0,0,0,0,0,1 FROM x;
        CREATE INDEX t_usage ON usage(t);
        """);
    var elapsed = System.Diagnostics.Stopwatch.StartNew();
    long allocated = GC.GetAllocatedBytesForCurrentThread();
    var year = SoftwareLedger.Read(db, new SoftwareCatalog(),D(0),D(365),default,3);
    long bytes = GC.GetAllocatedBytesForCurrentThread()-allocated;
    Console.WriteLine($"Year with {length:N0} work rows, {elapsed.ElapsedMilliseconds:N0} ms, {bytes:N0} managed bytes");
    Check(year.FocusCount==1 && year.Focus==length*60000L && year.Timeline.Count==0 &&
        year.ActivityDays.Count==365 && year.WorkByBin.Sum()==year.Focus &&
        year.FocusSessions.Single().Apps.Single().Value==year.Focus, "annual ledger keeps only rows needed for summaries");
    elapsed.Restart();
    year.ReadSummaries(db,D(0),D(365),new ComparisonRange(date,date.AddDays(365)),default);
    Console.WriteLine($"Full-year comparison with raw summaries, {elapsed.ElapsedMilliseconds:N0} ms");
    Check(year.PriorWork==year.Work && year.Apps.Single().PriorMs==year.Ms, "weekly comparison chunks preserve totals");
}
Console.WriteLine("PASS");

// The application-specific resolver can consult local running processes for
// legacy rows. This fixture deliberately supplies a fixed, synthetic identity.
namespace Xi
{
    internal sealed record Software(string Key, string Title, string Category, string? Path, int Priority);
    internal sealed class SoftwareCatalog
    {
        public static readonly Software Unknown = new("?", "?", "其他", null, 0);
        public Software Identify(string exe, string? path, bool historical) => exe switch
        {
            "" => Unknown,
            "A" or "B" => new("work:" + exe, exe, "开发", path, 1),
            "Game" => new("game", exe, "娱乐", path, 1),
            _ => new("app:Weixin", "微信", "沟通", path, 1)
        };
    }
}
