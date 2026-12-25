using Microsoft.Data.Sqlite;
using System.Globalization;

namespace Xi;

// The source tables are append-only. Each checkpoint and its derived buckets
// commit together. Reads can always fall back to the source, even mid-backfill.
internal static class HistoryIndex
{
    const int Batch = 16384;
    static readonly string[] Fields = ("uses,ms,k,clicks,entries,n,rx,tx,rd,wr,space,plugged,drain,elapsed,"+
        "cpu,cn,cmin,ckey,ram,rn,rmin,rkey,battery,levels,bmin,bkey,cmax,rmax,net_n,free_n").Split(',');
    static readonly string Usage = "count(*),sum(ms),sum(k),sum(l+r+mid),sum(entries),"+
        string.Join(",",Fields.Skip(5).Select(f=>f.EndsWith("min",StringComparison.Ordinal)?"101":"0"));

    // MAX keeps the first instant on ties. Low 34 bits store inverted
    // Unix seconds. Key 0 means missing data, distinct from a real 0%.
    internal const long Unit=1L<<34;
    internal static bool Detailed(SqliteConnection db)
    {
        using var cmd=db.CreateCommand();
        cmd.CommandText="SELECT EXISTS(SELECT 1 FROM pragma_table_info('metrics') WHERE name='battery_at')";
        return Convert.ToInt64(cmd.ExecuteScalar())!=0;
    }
    internal static string Stats(string field,bool indexed,bool detailed)
    {
        var (prefix,count)=field switch { "cpu"=>("c","cn"), "ram"=>("r","rn"), "battery"=>("b","levels"),
            _=>throw new ArgumentOutOfRangeException(nameof(field)) };
        if(indexed) return $"sum({field}),sum({count}),min({prefix}min),max({prefix}key)";
        string Read(string col,string legacy)=>detailed?$"coalesce({field}_{col},{legacy})":legacy;
        string Valid(string expression,int fallback=0)=>$"case when {field} between 0 and 100 then {expression} else {fallback} end";
        string sum=Read("sum",Valid(field)), n=Read("n",Valid("1")), low=Read("min",Valid(field,101));
        string peak=Read("max",field), time=Read("at","t");
        return $"sum({sum}),sum({n}),min({low}),max(case when {n}>0 then ({peak}+1)*{Unit}-{time} else 0 end)";
    }
    static string Metrics(bool detailed)
    {
        string Max(string name)=>detailed?$"max(coalesce({name}_max,{name}))":$"max({name})";
        return "0,0,0,0,0,count(*),sum(rx),sum(tx),sum(rd),sum(wr),sum(free),"+
            "sum(case when ac=1 then elapsed else 0 end),sum(case when ac=0 then elapsed else 0 end),sum(case when rx is not null then elapsed else 0 end),"+
            string.Join(",",new[]{"cpu","ram","battery"}.Select(name=>Stats(name,false,detailed)))+
            ","+Max("cpu")+","+Max("ram")+",count(rx),count(free)";
    }
    static readonly string Spec = "(t INTEGER PRIMARY KEY," + string.Join(",",Fields.Select(s=>s+" INTEGER NOT NULL")) + ")";
    static readonly string Merge = " VALUES ($t," + string.Join(",",Fields.Select(f=>"$"+f))+
        ") ON CONFLICT(t) DO UPDATE SET " + string.Join(",",Fields.Select(f=>
            f.EndsWith("min",StringComparison.Ordinal) ? $"{f}=min({f},excluded.{f})" :
            f is "cmax" or "rmax" or "ckey" or "rkey" or "bkey" ? $"{f}=max({f},excluded.{f})" : $"{f}={f}+excluded.{f}"));
    static string Zone => "samples3/" + TimeZoneInfo.Local.Id + "/" + TimeZoneInfo.Local.BaseUtcOffset.Ticks.ToString(CultureInfo.InvariantCulture);
    const string StateSql = """
        SELECT u,m,zone,(SELECT ifnull(max(rowid),0) FROM usage),(SELECT ifnull(max(rowid),0) FROM metrics)
        FROM xi_checkpoint WHERE id=1
        """;
    static (long U,long M,string Zone,long UMax,long MMax) State(SqliteConnection db)
    {
        using var q=db.CreateCommand();
        q.CommandText=StateSql;
        using var row=q.ExecuteReader();
        if (!row.Read()) throw new InvalidDataException("统计索引不可用");
        return (row.GetInt64(0),row.GetInt64(1),row.GetString(2),row.GetInt64(3),row.GetInt64(4));
    }
    public static bool Ready(SqliteConnection db)
    {
        try
        {
            var s=State(db);
            return s.U==s.UMax && s.M==s.MMax && s.Zone==Zone;
        }
        catch(SqliteException) { return false; }
    }
    public static void Update(string directory, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource=Path.Combine(directory,"activity.db"),Mode=SqliteOpenMode.ReadWrite,Pooling=false,DefaultTimeout=1
        }.ToString());
        db.Open();
        if(!Ready(db)) Build(db,token);
    }

    public static void Build(SqliteConnection db,CancellationToken token)
    {
        using var command=db.CreateCommand();
        string metricFields=Metrics(Detailed(db));
        command.CommandText="SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE name='xi_checkpoint') AND "+
            "(NOT EXISTS(SELECT 1 FROM pragma_table_info('xi_hour') WHERE name='net_n') OR "+
            "NOT EXISTS(SELECT 1 FROM pragma_table_info('xi_day') WHERE name='net_n'))";
        if(Convert.ToInt64(command.ExecuteScalar())!=0)
        {
            token.ThrowIfCancellationRequested();
            using var upgrade=db.BeginTransaction();
            using var drop=db.CreateCommand();
            drop.Transaction=upgrade;
            drop.CommandText="DROP TABLE IF EXISTS xi_hour; DROP TABLE IF EXISTS xi_day; DROP TABLE IF EXISTS xi_checkpoint";
            drop.ExecuteNonQuery();
            upgrade.Commit();
        }
        command.CommandText=$"""
            PRAGMA synchronous=NORMAL;
            CREATE TABLE IF NOT EXISTS xi_hour{Spec};
            CREATE TABLE IF NOT EXISTS xi_day{Spec};
            CREATE TABLE IF NOT EXISTS xi_checkpoint(id INTEGER PRIMARY KEY,u INTEGER,m INTEGER,zone TEXT);
            INSERT OR IGNORE INTO xi_checkpoint VALUES(1,0,0,'');
            """;
        command.ExecuteNonQuery();
        var initial=State(db);
        if (initial.Zone!=Zone || initial.U>initial.UMax || initial.M>initial.MMax)
        {
            using var reset=db.BeginTransaction();
            using var clear=db.CreateCommand();
            clear.Transaction=reset;
            clear.CommandText="DELETE FROM xi_hour; DELETE FROM xi_day; UPDATE xi_checkpoint SET u=0,m=0,zone=$z WHERE id=1";
            clear.Parameters.AddWithValue("$z",Zone);
            clear.ExecuteNonQuery();
            reset.Commit();
        }
        var state=State(db);
        var stopU=state.UMax;
        var stopM=state.MMax;
        long u=state.U, m=state.M;
        // Civil clock boundaries can be offset by 30/45 minutes. The common
        // UTC+integer case stores one row per elapsed hour.
        var zone=TimeZoneInfo.Local;
        int shift=(int)zone.BaseUtcOffset.TotalSeconds % 3600;
        int step=zone.GetAdjustmentRules().Any(r=>r.DaylightDelta.Ticks%TimeSpan.TicksPerHour!=0 ||
            r.BaseUtcOffsetDelta.Ticks%TimeSpan.TicksPerHour!=0) ? 900 : 3600;
        using var hour=Writer(db,"xi_hour");
        using var day=Writer(db,"xi_day");
        using var advance=db.CreateCommand();
        advance.CommandText="UPDATE xi_checkpoint SET u=$a,m=$b WHERE id=1 AND u=$u AND m=$m AND zone=$z";
        foreach (string p in new[]{"$a","$b","$u","$m"}) advance.Parameters.Add(p,SqliteType.Integer);
        advance.Parameters.AddWithValue("$z",Zone);
        bool changed=false;
        while (u<stopU || m<stopM)
        {
            token.ThrowIfCancellationRequested();
            long nextU=Math.Min(u+Batch,stopU), nextM=Math.Min(m+Batch,stopM);
            var sums=new Dictionary<long,long[]>();
            // Group on a read connection before taking any write lock.
            if (u<nextU) Gather("usage",Usage,u,nextU);
            if (m<nextM) Gather("metrics",metricFields,m,nextM);
            void Gather(string table,string columns,long after,long until)
            {
                using var q=db.CreateCommand();
                q.CommandText=$"SELECT ((t+({shift}))/{step})*{step}-({shift}),{columns} FROM {table} WHERE rowid>$a AND rowid<=$b GROUP BY 1";
                q.Parameters.AddWithValue("$a",after);
                q.Parameters.AddWithValue("$b",until);
                using var r=q.ExecuteReader();
                while(r.Read())
                {
                    long t=r.GetInt64(0);
                    if (!sums.TryGetValue(t,out var values)) sums[t]=values=new long[Fields.Length];
                    // The two SELECTs have disjoint fields. The three minima
                    // use 101 as their identity in usage-only buckets.
                    if(table=="metrics") Array.Clear(values,5,values.Length-5);
                    for(int i=0;i<values.Length;i++) if(!r.IsDBNull(i+1)) values[i]+=r.GetInt64(i+1);
                }
            }
            token.ThrowIfCancellationRequested();
            using var tx=db.BeginTransaction();
            advance.Transaction=tx;
            advance.Parameters[0].Value=nextU;
            advance.Parameters[1].Value=nextM;
            advance.Parameters[2].Value=u;
            advance.Parameters[3].Value=m;
            if (advance.ExecuteNonQuery()!=1) throw new InvalidDataException("统计进度已变化");
            foreach (var (stamp,values) in sums)
            {
                token.ThrowIfCancellationRequested();
                var date=DateTimeOffset.FromUnixTimeSeconds(stamp).LocalDateTime.Date;
                Write(hour,stamp);
                Write(day,new DateTimeOffset(date).ToUnixTimeSeconds());
                void Write(SqliteCommand q,long time)
                {
                    q.Transaction=tx;
                    q.Parameters[0].Value=time;
                    for(int i=0;i<values.Length;i++) q.Parameters[i+1].Value=values[i];
                    q.ExecuteNonQuery();
                }
            }
            tx.Commit();
            u=nextU;
            m=nextM;
            changed=true;
        }
        if(changed && (stopU+stopM)>Batch && (initial.U+initial.M==0 || (stopU+stopM)/100000!=(initial.U+initial.M)/100000))
        {
            command.CommandText="PRAGMA analysis_limit=200; PRAGMA optimize";
            command.ExecuteNonQuery();
        }
    }
    static SqliteCommand Writer(SqliteConnection db,string table)
    {
        var q=db.CreateCommand();
        q.CommandText="INSERT INTO "+table+Merge;
        q.Parameters.Add("$t",SqliteType.Integer);
        foreach(string field in Fields) q.Parameters.Add("$"+field,SqliteType.Integer);
        q.Prepare();
        return q;
    }
}
