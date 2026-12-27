using System.Diagnostics;
using Microsoft.Data.Sqlite;

namespace Xi;

public partial class App
{
    // Explicit developer test only. No reads or writes to a user's database.
    void YearCheck()
    {
        var output = System.IO.Path.Combine(locatorDir, "year-check.txt");
        try
        {
            using var memory = new SqliteConnection("Data Source=:memory:");
            memory.Open();
            db = memory;
            period = 3;
            start = new DateTime(2025, 1, 1);
            end = start.AddYears(1);
            long minutes = (To - From) / 60;
            using var cmd = memory.CreateCommand();
            cmd.CommandText = $"""
                CREATE TABLE metrics(t INTEGER,cpu,ram,rx,tx,rd,wr,free,battery,ac,elapsed);
                WITH RECURSIVE x(i) AS (VALUES(0) UNION ALL SELECT i+1 FROM x WHERE i+1<{minutes})
                INSERT INTO metrics SELECT {From}+60*i,20,65,1000,50,80,120,10000000-i,88,i%2,60000 FROM x;
                CREATE INDEX mt ON metrics(t);
                CREATE TABLE process_image(id INTEGER PRIMARY KEY,path,pid,born);
                INSERT INTO process_image VALUES(1,'C:\Sample\Xi.exe',110,1),(2,'C:\Sample\XiCenter.exe',120,2);
                CREATE TABLE usage(t INTEGER,app,ms,k,l,r,mid,wheel,px,entries,image_id);
                INSERT INTO usage SELECT t, CASE ac WHEN 0 THEN 'Xi.exe' ELSE 'XiCenter.exe' END,
                    60000,2,1,0,0,120,15,1,ac+1 FROM metrics;
                CREATE INDEX ut ON usage(t);
                """;
            cmd.ExecuteNonQuery();
            var log = new List<string>();
            static void Require(bool ok, string what)
            {
                if (!ok) throw new InvalidOperationException(what);
            }
            HistoryIndex.Build(memory,default);
            Require(HistoryIndex.Ready(memory),"Incomplete history");
            foreach (var i in new[] { 1, 5, 6, 7 })
            {
                page = i;
                var timer = Stopwatch.StartNew();
                long before = GC.GetAllocatedBytesForCurrentThread();
                Read();
                long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                log.Add($"Page {i}  {timer.ElapsedMilliseconds} ms  {bytes} allocated bytes");
                Require(perf.Count == minutes, "Lost samples");
                var indexed=ReadMetrics(memory,i,period,start,From,To,BinCount,true,default);
                Require(indexed.Count==perf.Count && indexed.Totals.SequenceEqual(perf.Totals) &&
                    indexed.Peak.SequenceEqual(perf.Peak) && indexed.Samples.SequenceEqual(perf.Samples) &&
                    indexed.Levels.Cast<Level>().SequenceEqual(perf.Levels.Cast<Level>()) &&
                    indexed.Chart.Cast<double>().SequenceEqual(perf.Chart.Cast<double>()) &&
                    indexed.FirstFree==perf.FirstFree && indexed.LastFree==perf.LastFree &&
                    indexed.Battery==perf.Battery && indexed.Plugged==perf.Plugged, "Daily rollup mismatch");
                log.Add($"Page {i} rollup matches raw data");
                for (int m = 0; m < 12; m++)
                {
                    long from = new DateTimeOffset(start.AddMonths(m)).ToUnixTimeSeconds();
                    long until = new DateTimeOffset(start.AddMonths(m + 1)).ToUnixTimeSeconds();
                    long n = (until - from) / 60;
                    Require(i switch {
                        1 => perf.Chart[m, 3] == 20 && perf.Chart[m, 4] == 65,
                        5 => perf.Chart[m, 5] == n * 1000 && perf.Chart[m, 6] == n * 50,
                        6 => perf.Chart[m, 7] == n * 80 && perf.Chart[m, 8] == n * 120,
                        _ => perf.Chart[m, 9] == 88
                    }, "Month bucket");
                }
                if (i == 6) Require(perf.LastFree - perf.FirstFree == 1 - minutes, "Disk delta");
                if (i == 7) Require(perf.Battery + perf.Plugged == 60000 * minutes, "Power time");
            }
            var watch = Stopwatch.StartNew();
            long baseline = GC.GetAllocatedBytesForCurrentThread();
            var year = SoftwareLedger.Read(memory, catalog, From, To, CancellationToken.None, period);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - baseline;
            log.Add($"Usage {minutes} rows  {watch.ElapsedMilliseconds} ms  {allocated} allocated bytes");
            Require(year.Points.Count == 0 && year.Apps.Count == 1 && year.Apps[0].Members.Count == 2, "Retention/grouping");
            Require(year.Apps[0].RecentMinutes.Count == 30 && year.Ms == minutes * 60000 &&
                year.SingleAppFocus == year.Ms && year.Focus == 0 && year.PeakKeys == 2 && year.Keys == minutes * 2 && year.Clicks == minutes, "Usage");
            Require(Enumerable.Range(0, 12).Sum(i => year.Bins[i, 3]) == year.Ms, "Stack series");
            // A second, tiny mixed-history fixture has one old reading, a short
            // spike, a partial minute and a missing hour. Never edit live data.
            cmd.CommandText="DELETE FROM metrics;DELETE FROM usage;DROP TABLE xi_hour;DROP TABLE xi_day;DROP TABLE xi_checkpoint;"+
                "CREATE TABLE xi_hour(t INTEGER PRIMARY KEY); CREATE TABLE xi_day(t INTEGER PRIMARY KEY);"+
                "CREATE TABLE xi_checkpoint(id INTEGER PRIMARY KEY,u,m,zone)";
            cmd.ExecuteNonQuery();
            period=0;
            end=start.AddDays(1);
            long t=From;
            cmd.CommandText=$"INSERT INTO metrics VALUES({t+4},0,40,0,0,0,0,0,-1,1,1000)";
            cmd.ExecuteNonQuery();
            foreach(string name in new[]{"cpu","ram","battery"})
            foreach(string suffix in new[]{"sum","n","min","max","at"})
            {
                cmd.CommandText=$"ALTER TABLE metrics ADD COLUMN {name}_{suffix} INTEGER";
                cmd.ExecuteNonQuery();
            }
            cmd.CommandText=$"""
                INSERT INTO metrics VALUES({t+56},53,70,0,0,0,0,0,41,0,3000,160,3,10,100,{t+21},210,3,50,98,{t+44},82,2,40,42,{t+55});
                INSERT INTO metrics VALUES({t+7201},0,0,0,0,0,0,0,-1,1,1000,0,1,0,0,{t+7201},0,0,101,0,0,0,0,101,0,0);
                """;
            cmd.ExecuteNonQuery();
            HistoryIndex.Build(memory,default);
            cmd.CommandText=$"INSERT INTO metrics VALUES({t+60},100,59,0,0,0,0,0,-1,1,1000,100,1,100,100,{t+60},59,1,59,59,{t+60},0,0,101,0,0)";
            cmd.ExecuteNonQuery();
            HistoryIndex.Build(memory,default);
            foreach(bool indexed in new[]{false,true})
            {
                var a=ReadMetrics(memory,1,0,start,From,To,24,indexed,default);
                Require(a.Levels[0,0].Mean==52 && a.Overall[0].Count==6 && a.Overall[0].Sum==260 &&
                    a.Overall[0].Peak==100 && a.Overall[0].Low==0 && a.Overall[0].At==t+21,"weighted peak and tie time");
                Require(a.Levels[0,1].Count==0 && a.Levels[0,2].Count==1 && a.Levels[0,2].Peak==0 &&
                    a.Levels[0,2].At==t+7201 && a.Levels[1,2].Count==0,"zero, missing, invalid");
                Require(a.Overall[1].At==t+44 && a.Overall[1].Peak==98 && a.Overall[1].Count==5 &&
                    Math.Abs(a.Overall[1].Mean-61.8)<.001,"independent memory");
                var b=ReadMetrics(memory,7,0,start,From,To,24,indexed,default);
                Require(b.Overall[2].Count==2 && b.Overall[2].Mean==41 && b.Overall[2].Peak==42 &&
                    b.Overall[2].At==t+55 && b.Quarters[0]==b.Overall[2] && b.Plugged+b.Battery==6000,"missing battery samples");
                var month=ReadMetrics(memory,1,2,start,From,t+31*86400,31,indexed,default);
                Require(month.Overall.SequenceEqual(a.Overall),"day summaries keep exact extrema");
            }
            log.Add("PASS legacy upgrade, weighted samples, peak time, ties, gaps, zero, battery, hourly and daily indexes");
            // Observe one workload through every summary reader. Missing
            // network/free-space measurements must never dilute real values.
            cmd.CommandText=$"""
                CREATE TABLE link(t,duration,connected,wireless,ethernet,peakRx,peakTx);
                CREATE TABLE events(t,kind);
                INSERT INTO events VALUES({t+10801},'网卡断开'),({To},'网卡断开');
                INSERT INTO link VALUES({t+10801},2000,2000,10,20,13,7);
                INSERT INTO metrics(t,cpu,ram,rx,tx,rd,wr,free,battery,ac,elapsed) VALUES
                    ({t+10801},30,20,23,7,41,51,500,61,0,2000),
                    ({t+10821},30,20,NULL,NULL,5,7,NULL,62,1,3000),
                    ({t+14401},30,20,NULL,NULL,4,3,NULL,62,1,5000),
                    ({To},100,100,99,99,99,99,99,99,1,1000);
                INSERT INTO usage VALUES
                    ({t+10801},'Xi.exe',4000,3,4,1,0,120,50,1,1),
                    ({t+10821},'XiCenter.exe',16000,4,0,0,1,120,20,1,2),
                    ({t+10854},'Browser.exe',0,1,1,0,0,0,10,1,NULL),
                    ({To},'Excluded.exe',32000,100,1,1,1,0,10,1,NULL);
                """;
            cmd.ExecuteNonQuery();
            HistoryIndex.Build(memory,default);
            var dates=new ComparisonRange(start,end);
            foreach(bool indexed in new[]{false,true})
            {
                var usage=SoftwareLedger.Read(memory,catalog,From,To,default,0);
                usage.ReadSummaries(memory,From,To,dates,default,indexed);
                var prior=usage.Prior;
                var net=ReadMetrics(memory,5,0,start,From,To,24,indexed,default);
                var disk=ReadMetrics(memory,6,0,start,From,To,24,indexed,default);
                var power=ReadMetrics(memory,7,0,start,From,To,24,indexed,default);
                var daily=DailyTotals(memory,false,From,indexed,default)[start];
                var traffic=DailyTotals(memory,true,From,indexed,default)[start];
                Require(usage.ActiveCount==1 && usage.Ms==20000 && usage.Hours[3]==usage.Ms &&
                    usage.PeakKeys==8 && usage.TypingMinutes==1 && usage.Clicks==7 && usage.Entries==3 &&
                    usage.Ms==prior.Ms && usage.Keys==prior.Keys && usage.Clicks==prior.Clicks &&
                    daily.Value==usage.Ms && daily.Keys==usage.Keys && daily.Clicks==usage.Clicks,"overview, activity, input, report and records");
                Require(net.Chart[3,5]==23 && net.Chart[3,6]==7 && net.Totals[10]==8000 &&
                    net.Samples[3]==1 && net.Samples[4]==0 && net.Samples[0]>0 && net.Disconnects==1 &&
                    net.Link is [2000,10,20,13,7] && usage.Received+usage.Sent==30 && prior.Traffic==30 && traffic.Value==30,
                    "network interfaces, samples, calendar and comparison");
                Require(disk.Chart[3,10]==500 && disk.LastFree==500 && disk.FreeSamples[4]==0 &&
                    disk.Totals[5]==50 && disk.Totals[6]==61 && usage.Written==61,"disk free and totals");
                Require(power.Power[3]==(3000,2000) && power.QuarterPower[12]==power.Power[3],"mixed supply");
                var missing=ReadMetrics(memory,5,0,start.AddHours(4),t+14400,t+18000,1,indexed,default);
                Require(missing.Count==0,"disabled network versus zero traffic");
            }
            log.Add("PASS cross-page totals, partial samples, mixed power, missing vs zero and exclusive end");
            log.Add("PASS");
            File.WriteAllLines(output, log);
        }
        catch (Exception e) { File.WriteAllText(output, e.ToString()); }
        finally { Exit(); }
    }
}
