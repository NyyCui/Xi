using Microsoft.Data.Sqlite;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
namespace Xi;

public partial class App
{
    readonly SoftwareCatalog catalog = new();
    SoftwareLedger ledger = new();
    List<SoftwareUse> apps => ledger.Apps;
    List<UsagePoint> usage => ledger.Points;
    long active => ledger.Ms;
    long keys => ledger.Keys;
    long clicks => ledger.Clicks;
    long longest => ledger.Longest;
    long focus => ledger.Focus;
    (long From, long To, string Directory) lastPeriod;
    CancellationTokenSource? pendingRead;
    Task? reading;
    Task workerTail=Task.CompletedTask;
    readonly SemaphoreSlim workQueue=new(1);
    readonly Dictionary<int,MetricSummary> metricsCache=new();
    Dictionary<DateTime,DailyBucket> calendarDays=new();
    Dictionary<DateTime,DailyBucket>? days,netDays;
    bool NeedSoftware => page is 0 or 2 or 3 or 4 or 9;
    (long From,long To,int Period,string Directory) rangeKey;
    (long From,long To,int Period,string Directory,int Page) requestKey;
    bool flushPending;
    long? dataVersion;
    // Compare versions only on navigation, on the same open SQLite connection.
    // No background polling. An external commit invalidates coupled page caches.
    void CheckDataVersion()
    {
        if (db?.State != System.Data.ConnectionState.Open || moving || closed) return;
        try
        {
            using var check=db.CreateCommand();
            check.CommandText="PRAGMA data_version";
            long value=Convert.ToInt64(check.ExecuteScalar());
            if (dataVersion!=value) ResetLedger();
            dataVersion=value;
        }
        catch(SqliteException) { ResetLedger(); }
    }
    void CancelRead()
    {
        pendingRead?.Cancel();
        pendingRead?.Dispose();
        pendingRead=null;
        reading=null;
    }
    void ResetLedger()
    {
        CancelRead();
        lastPeriod=default;
        rangeKey=default;
        days=netDays=null;
        metricsCache.Clear();
        ClearViews();
    }
    bool EnsureData()
    {
        var range=(From,To,period,dir);
        if(range!=rangeKey)
        {
            CancelRead();
            lastPeriod=default;
            metricsCache.Clear();
            ClearViews();
            rangeKey=range;
        }
        bool needApps=NeedSoftware && lastPeriod!=(From,To,dir);
        bool needMetrics=page is 1 or 5 or 6 or 7 && !metricsCache.ContainsKey(page);
        bool needDays=(page is 9 or 10 && days==null) || (page==5 && netDays==null);
        if(!needApps && !needMetrics && !needDays && !flushPending)
        {
            CancelRead();
            if(metricsCache.TryGetValue(page,out var existing)) perf=existing;
            calendarDays=(page==5?netDays:days) ?? new();
            return true;
        }
        var id=(From,To,period,dir,page);
        if(reading!=null && requestKey==id) return false;
        CancelRead();
        requestKey=id;
        pendingRead=new();
        var token=pendingRead.Token;
        var startDate=start;
        int count=BinCount;
        var config=ini;
        var prior=ComparisonRange.Prior(start,end,period,DateTime.Now,false);
        var monitor=flushPending?core:0;
        bool wide=period!=0 || needDays;
        async Task Fetch()
        {
            try
            {
                await Task.Delay(test?1:65,token);
                await workQueue.WaitAsync(token);
                SoftwareLedger? next=null;
                MetricSummary? metrics=null;
                Dictionary<DateTime,DailyBucket>? calendar=null;
                try
                {
                    await Task.Run(()=>
                    {
                        token.ThrowIfCancellationRequested();
                        if(monitor!=0) SendMessageTimeout(monitor,0x8004,0,0,2,1200,out _);
                        if (wide)
                        {
                            try { HistoryIndex.Update(id.dir,token); }
                            catch(Exception ex) when(ex is SqliteException or IOException or UnauthorizedAccessException or InvalidDataException) { }
                        }
                        token.ThrowIfCancellationRequested();
                        using var reader=OpenReader(id.dir);
                        // Pin one read snapshot across software, charts and calendar.
                        // This non-pooled connection closes immediately after the batch.
                        using var snapshot=reader.CreateCommand();
                        snapshot.CommandText="BEGIN";
                        snapshot.ExecuteNonQuery();
                        bool indexed=HistoryIndex.Ready(reader);
                        if(needApps)
                        {
                            next=SoftwareLedger.Read(reader,catalog,id.From,id.To,token,id.period);
                            token.ThrowIfCancellationRequested();
                            AnalyticsPreferences.Apply(config,next.Apps);
                            next.ReadSummaries(reader,id.From,id.To,prior,token,indexed);
                        }
                        if(needMetrics) metrics=ReadMetrics(reader,id.page,id.period,startDate,id.From,id.To,count,indexed,token);
                        if(needDays) calendar=DailyTotals(reader,id.page==5,id.page==5?new DateTimeOffset(DateTime.Today.AddDays(-363)).ToUnixTimeSeconds():0,indexed,token);
                        snapshot.CommandText="COMMIT";
                        snapshot.ExecuteNonQuery();
                    },token);
                }
                finally {workQueue.Release();}
                if(token.IsCancellationRequested || closed || moving) return;
                flushPending=false;
                if(next!=null){ ledger=next;lastPeriod=(id.From,id.To,id.dir); }
                if(metrics!=null) metricsCache[id.page]=metrics;
                if(calendar!=null)
                {
                    if(id.page==5) netDays=calendar;
                    else days=calendar;
                }
                reading=null;
                Draw();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) {}
            catch (Exception ex)
            {
                if (token.IsCancellationRequested || closed || moving) return;
                reading=null;
                StopLoading();
                if(test) File.WriteAllText(Path.Combine(dir,"error.txt"),ex.ToString());
                ShowReadError();
            }
        }
        reading=Fetch();
        workerTail=workerTail.IsCompleted?reading:Task.WhenAll(workerTail,reading);
        return false;
    }
}
