using Xi;
using Microsoft.Data.Sqlite;
using System.Diagnostics;
SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
var path=Path.Combine(args.Single(),"synthetic-"+Guid.NewGuid().ToString("N")+".db");
using var db=new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=path,Pooling=false}.ToString());
db.Open();
long epoch=new DateTimeOffset(new DateTime(2020,1,1)).ToUnixTimeSeconds();
long Until(int years)=>new DateTimeOffset(new DateTime(2020+years,1,1)).ToUnixTimeSeconds();
long Scalar(string sql)
{
    using var c=db.CreateCommand();c.CommandText=sql;
    return Convert.ToInt64(c.ExecuteScalar());
}
void Exec(string sql){using var c=db.CreateCommand();c.CommandText=sql;c.ExecuteNonQuery();}
void Require(bool ok,string label){if(!ok)throw new Exception(label);}
Exec("""
 PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA cache_size=-4096;
 CREATE TABLE usage(t INTEGER,app,ms,k,l,r,mid,wheel,px,entries,image_id);
 CREATE TABLE metrics(t INTEGER,cpu,ram,rx,tx,rd,wr,free,battery,ac,elapsed);
 CREATE INDEX ut ON usage(t);CREATE INDEX mt ON metrics(t);
 CREATE TEMP TABLE series AS WITH RECURSIVE seq(n) AS (VALUES(0) UNION ALL SELECT n+1 FROM seq WHERE n<99999) SELECT n FROM seq;
 """);
// Exercise recovery with only a few synthetic rows before the volume test.
Exec($"INSERT INTO usage(rowid,t,app,ms,k,l,r,mid,entries) VALUES(4000000001,{epoch},'sample.exe',123,3,0,1,0,0)");
Exec($"INSERT INTO metrics VALUES({epoch},20,50,null,null,10,5,null,80,1,60000)");
HistoryIndex.Build(db,default);
Require(HistoryIndex.Ready(db) && Scalar("SELECT sum(ms) FROM xi_day")==123,"sparse row IDs");
foreach(string fault in new[]{"DELETE FROM xi_checkpoint", "UPDATE xi_checkpoint SET m=NULL",
    "UPDATE xi_checkpoint SET zone='changed'", "DELETE FROM xi_day", "DROP TABLE xi_hour",
    "DROP TABLE xi_day; CREATE TABLE xi_day(t INTEGER PRIMARY KEY,net_n INTEGER)"})
{
    Exec(fault);
    Require(!HistoryIndex.Ready(db),"invalid index accepted: "+fault);
    HistoryIndex.Build(db,default);
    Require(HistoryIndex.Ready(db) && Scalar("SELECT sum(ms) FROM xi_day")==123 &&
        Scalar("SELECT sum(clicks) FROM xi_hour")==1 && Scalar("SELECT sum(net_n) FROM xi_day")==0,
        "failed to rebuild: "+fault);
}
Exec("DELETE FROM usage; DELETE FROM metrics");
HistoryIndex.Build(db,default);
Require(HistoryIndex.Ready(db) && Scalar("SELECT count(*) FROM xi_day")==0,"empty source reset");
using (var cancelled = new CancellationTokenSource())
{
    cancelled.Cancel();
    try { HistoryIndex.Build(db,cancelled.Token); throw new Exception("cancelled rebuild ran"); }
    catch(OperationCanceledException) { }
}
Console.WriteLine("PASS sparse row IDs, missing or incompatible rollups, checkpoint recovery and cancellation");
long previous=0,prevMetrics=0;
foreach(var (years,target) in new[]{(3,6000000L),(5,10000000L)})
{
    long end=Until(years), origin=years==3?epoch:Until(3), minutes=(end-epoch)/60;
    var watch=Stopwatch.StartNew();
    for(long first=previous;first<target;first+=100000)
        Exec($"INSERT INTO usage SELECT {origin}+((n+{first-previous})*{end-origin}/{target-previous}), 'test.exe', 12000,1,1,2,0,0,0,1,1 FROM series");
    for(long first=prevMetrics;first<minutes;first+=100000)
        Exec($"INSERT INTO metrics SELECT {epoch}+(n+{first})*60,20,65,1000,50,80,120,10000000,88,1,60000 FROM series WHERE n<{minutes-first}");
    Console.WriteLine($"Generated {years} years {target} usage + {minutes} metrics rows in {watch.ElapsedMilliseconds} ms");
    Require(!HistoryIndex.Ready(db),"stale index");
    watch.Restart();
    HistoryIndex.Build(db,default);
    long elapsed=watch.ElapsedMilliseconds;
    Require(HistoryIndex.Ready(db),"watermark");
    watch.Restart();
    long sum=Scalar("SELECT sum(ms) FROM xi_day"), rows=Scalar("SELECT count(*) FROM xi_day");
    long read=watch.ElapsedTicks*1000000/Stopwatch.Frequency;
    Require(sum==target*12000 && Scalar("SELECT sum(clicks) FROM xi_hour")==target*3 &&
        Scalar("SELECT sum(rx) FROM xi_day")==minutes*1000 && Scalar("SELECT sum(battery) FROM xi_hour")==minutes*88 &&
        Scalar("SELECT max(cmax) FROM xi_day")==20 && Scalar("SELECT sum(n) FROM xi_hour")==minutes,"sum mismatch");
    Require(rows==(new DateTime(2020+years,1,1)-new DateTime(2020,1,1)).Days,"day boundaries");
    Console.WriteLine($"PASS years={years} incremental={elapsed} ms, days={rows}, daily SUM+COUNT={read} us");
    previous=target;prevMetrics=minutes;
}
Exec($"INSERT INTO usage VALUES({epoch},'test.exe',777,1,0,0,0,0,0,0,null)");
HistoryIndex.Build(db,default);HistoryIndex.Build(db,default);
Require(Scalar("SELECT sum(ms) FROM xi_day")==120000000777L,"late insert and idempotence");
Console.WriteLine("PASS late insert, repeated rebuild and checkpoint");
db.Close();
File.Delete(path);
