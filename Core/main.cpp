#define UNICODE
#define _UNICODE
#define NOMINMAX
#define WIN32_LEAN_AND_MEAN
#include <winsock2.h>
#include <ws2tcpip.h>
#include <windows.h>
#include <iphlpapi.h>
#include <shellapi.h>
#include <shlobj.h>
#include <wtsapi32.h>
#include <pdh.h>
#include <winsqlite/winsqlite3.h>
#include <string>
#include <map>
#include <compare>
#include <algorithm>
#include <cmath>
#include <vector>
#include <ctime>
#include <cstdio>
#include <psapi.h>
#include "resource.h"
#include "language.h"
#include "cpu_external.h"
using namespace std;
using U = unsigned long long;
using W = wstring;
constexpr UINT tray = WM_APP + 2, reload = WM_APP + 3, flushMsg = WM_APP + 4, openMsg = WM_APP + 5;
HWND wnd;
sqlite3 *db;
W root, ini, centerDir;
bool testing, taskBenchmark, paused, locked, asleep, screenOff, tracking, dirty, quitting;
int opt(const wchar_t *k, int d = 0)
{
    return (int)GetPrivateProfileIntW(L"Xi", k, d, ini.c_str());
}
void save(const wchar_t *k, int n)
{
    WritePrivateProfileStringW(L"Xi", k, to_wstring(n).c_str(), ini.c_str());
}
struct Config
{
    int interval, mode, theme, idle, rest, limit, threshold;
    int taskTemperature = 0, taskStyle = 1, taskItems = 15, taskOrder = 123456, corners = 12, opacity = 96;
    int taskBackground = 0, taskOpacity = 92;
    bool taskSeparators = false;
    bool taskbar = false, taskHide = true;
    bool keys, mouse, apps, heat, appHeat, net, snap, top, hide, glass, video, remind, alert, replayEnabled, low;
} cfg;
#include "process_image.h"
#include "app_heat.h"
struct Counts
{
    U ms = 0, k = 0, l = 0, r = 0, mid = 0, wheel = 0, pixels = 0, entries = 0;
    appheat::Hits *appHits = nullptr; // stable until the associated flush commits
};
ProcessImage current;
// The timer fires just after the minute boundary. Retain the original
// observation time even when a refresh or a failed commit delays persistence.
struct UsageMinute
{
    map<ProcessImage, Counts> apps;
    unsigned hits[256]{};
    U stamp{};
    int date{};
};
map<U, UsageMinute> pendingUsage;
UsageMinute *activeMinute = nullptr;
Counts *activeBucket = nullptr;
U wallMillis()
{
    FILETIME t;
    GetSystemTimeAsFileTime(&t);
    return (fileTicks(t) - 116444736000000000ULL) / 10000;
}
Counts &countsAt(U millis)
{
    U stamp = millis / 1000;
    if (!activeMinute || activeMinute->stamp / 60 != stamp / 60)
    {
        activeMinute = &pendingUsage[stamp / 60];
        activeBucket = nullptr;
        if (!activeMinute->date)
        {
            time_t when = time_t(stamp);
            tm date{};
            localtime_s(&date, &when);
            activeMinute->date = (date.tm_year+1900)*10000 + (date.tm_mon+1)*100 + date.tm_mday;
        }
    }
    activeMinute->stamp = stamp;
    if (!activeBucket)
        activeBucket = &activeMinute->apps[current];
    return *activeBucket;
}
Counts &counts() { return countsAt(wallMillis()); }
void addDuration(U endMs, U dt)
{
    // Split [begin,end) at the civil minute even if the timer is late.
    for (U begin = endMs - dt; begin < endMs;)
    {
        U until = min(endMs, begin - begin % 60000 + 60000);
        countsAt(until - 1).ms += until - begin;
        begin = until;
    }
}
void selectProcess(ProcessImage image)
{
    bool entering = !image.name.empty() && _wcsicmp(current.name.c_str(), image.name.c_str()) != 0;
    current = move(image);
    activeBucket = nullptr;
    if (entering)
        counts().entries++;
}
bool held[256]{};
POINT lastCursor{};
U lastMove, lastAccount, activeMs, reminded, alerted;
constexpr U maxSampleGap = 15000;
bool inactive()
{
    return paused || locked || asleep || screenOff;
}
bool idle()
{
    LASTINPUTINFO a{sizeof(a)};
    if (!GetLastInputInfo(&a) || DWORD(GetTickCount() - a.dwTime) < cfg.idle * 60000U)
        return false;
    if (cfg.video)
        for (auto s : {L"vlc.exe", L"PotPlayerMini64.exe", L"mpv.exe", L"wmplayer.exe"})
            if (!_wcsicmp(s, current.name.c_str()))
                return false;
    return true;
}
void selectForeground(HWND window)
{
    DWORD pid = 0;
    if (cfg.apps)
        GetWindowThreadProcessId(window, &pid);
    HANDLE process =
        pid && pid != GetCurrentProcessId() ? OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid) : nullptr;
    if (!process)
    {
        selectProcess({});
        return;
    }
    FILETIME start{}, end{}, kernel{}, user{};
    U born = GetProcessTimes(process, &start, &end, &kernel, &user) ? fileTicks(start) : 0;
    if (!born || current.pid != pid || current.born != born)
    {
        if (born && activeMinute)
        {
            auto &apps = activeMinute->apps;
            auto seen = apps.lower_bound(ProcessImage{{}, pid, born});
            if (seen != apps.end() && seen->first.pid == pid && seen->first.born == born)
            {
                selectProcess(seen->first);
                CloseHandle(process);
                return;
            }
        }
        selectProcess(identify(process, pid, born));
    }
    CloseHandle(process);
}
void account()
{
    U now = GetTickCount64(), dt = now - lastAccount;
    lastAccount = now;
    if (inactive() || idle() || dt > maxSampleGap)
    {
        activeMs = 0;
        reminded = 0;
        return;
    }
    activeMs += dt;
    if (dt)
        addDuration(wallMillis(), dt);
}
void foreground(HWND w)
{
    account();
    selectForeground(w);
}
void CALLBACK focusHook(HWINEVENTHOOK, DWORD, HWND w, LONG, LONG, DWORD, DWORD)
{
    if (!inactive())
        foreground(w);
    if (cfg.taskbar && cfg.taskHide)
        PostMessageW(wnd, WM_APP + 83, 0, 0);
}
void input(LPARAM lp)
{
    if (inactive())
        return;
    RAWINPUT r{};
    UINT size = sizeof(r);
    if (GetRawInputData((HRAWINPUT)lp, RID_INPUT, &r, &size, sizeof(RAWINPUTHEADER)) == (UINT)-1)
        return;
    if (r.header.dwType == RIM_TYPEKEYBOARD && cfg.keys)
    {
        auto &k = r.data.keyboard;
        unsigned v = k.VKey;
        if (v >= 255)
            return;
        if (k.Flags & RI_KEY_BREAK)
        {
            held[v] = false;
            return;
        }
        if (!held[v])
        {
            auto &bucket = counts();
            bucket.k++;
            if (cfg.heat)
            {
                activeMinute->hits[v]++;
                if (cfg.appHeat && cfg.apps && !current.name.empty())
                {
                    if (!bucket.appHits)
                        bucket.appHits = &appheat::pending[{activeMinute->date, current.name, current.path}];
                    ++(*bucket.appHits)[v];
                }
            }
            held[v] = true;
        }
    }
    else if (r.header.dwType == RIM_TYPEMOUSE && cfg.mouse)
    {
        auto &m = r.data.mouse;
        auto b = m.usButtonFlags;
        if (b)
        {
            auto &v = counts();
            v.l += !!(b & RI_MOUSE_LEFT_BUTTON_DOWN);
            v.r += !!(b & RI_MOUSE_RIGHT_BUTTON_DOWN);
            v.mid += !!(b & RI_MOUSE_MIDDLE_BUTTON_DOWN);
            if (b & (RI_MOUSE_WHEEL | RI_MOUSE_HWHEEL))
                v.wheel += abs((short)m.usButtonData);
        }
        // Sample cursor displacement without persisting coordinates or motion paths.
        U t = GetTickCount64();
        if (t - lastMove >= 32)
        {
            POINT p;
            if (GetCursorPos(&p))
            {
                if (lastMove)
                    counts().pixels += (U)hypot(double(p.x - lastCursor.x), double(p.y - lastCursor.y));
                lastCursor = p;
                lastMove = t;
            }
        }
    }
}
struct Perf
{
    int cpu = -1, ram = -1, battery = -1, ac = -1;
    double rx = 0, tx = 0;
} perf;
struct LinkSample
{
    U connected{}, wifiBytes{}, ethBytes{}, peakRx{}, peakTx{};
};
int wasUp = -1;
void event(const wchar_t *);
U baseIdle, baseK, baseU, prevTick;
struct AdapterTotals
{
    U rx, tx;
    bool seen;
};
map<U, AdapterTotals> adapters;
void sampleAdapters(const MIB_IF_ROW2 *rows, unsigned count, U elapsed, U &in, U &out, LinkSample &link)
{
    bool up = false;
    for (unsigned j = 0; j < count; j++)
    {
        const auto &a = rows[j];
        if (!a.InterfaceAndOperStatusFlags.HardwareInterface || a.Type == IF_TYPE_SOFTWARE_LOOPBACK)
            continue;
        auto [entry, first] = adapters.try_emplace(a.InterfaceLuid.Value);
        auto &last = entry->second;
        if (a.OperStatus == IfOperStatusUp)
        {
            up = true;
            // A zero counter is a valid baseline. A missing interface is not.
            if (elapsed && !first)
            {
                U rx = a.InOctets >= last.rx ? a.InOctets - last.rx : 0;
                U tx = a.OutOctets >= last.tx ? a.OutOctets - last.tx : 0;
                in += rx;
                out += tx;
                (a.Type == IF_TYPE_IEEE80211 ? link.wifiBytes : link.ethBytes) += rx + tx;
            }
        }
        last = {a.InOctets, a.OutOctets, true};
    }
    for (auto it = adapters.begin(); it != adapters.end();)
    {
        if (!it->second.seen)
            it = adapters.erase(it);
        else
        {
            it->second.seen = false;
            ++it;
        }
    }
    if (up)
        link.connected += elapsed;
    if (wasUp == 1 && !up && elapsed)
        event(L"网卡断开");
    wasUp = up;
}
PDH_HQUERY query;
PDH_HCOUNTER diskR, diskW;
void notify(const wchar_t *);
#include "sensors.h"
// Collect during the existing tick. Bucket by sample time, not by the
// later commit time. Keep pending minutes intact until SQLite commits.
struct RangeStats
{
    U total{}, count{}, low{101}, high{}, at{};
    void add(int value, U stamp)
    {
        if (value < 0 || value > 100)
            return;
        U v = U(value);
        if (!count || v > high || (v == high && stamp < at))
        {
            high = v;
            at = stamp;
        }
        low = min(low, v);
        total += v;
        ++count;
    }
};
struct MinuteStats : LinkSample
{
    RangeStats cpu, ram, level;
    U stamp{}, rx{}, tx{}, rd{}, wr{}, elapsed{};
};
// A change of power source or network availability within a minute
// must not reclassify the duration of previous samples.
struct SampleKey
{
    U minute;
    int ac;
    bool network;
    auto operator<=>(const SampleKey &) const = default;
};
map<SampleKey, MinuteStats> pendingMetrics;
namespace replay
{
void reset();
void sample(U now, int cpu, int ram);
}
namespace Activity { inline void interrupt(); }
U beginInterval(U now)
{
    U elapsed = prevTick ? now - prevTick : 0;
    prevTick = now;
    if (elapsed && elapsed <= maxSampleGap)
        return elapsed;
    // A resume can arrive without a suspend notification. Re-prime all
    // interval counters without charging the gap to activity or uptime.
    baseIdle = baseK = baseU = 0;
    adapters.clear();
    wasUp = -1;
    Activity::interrupt();
    replay::reset();
    sensors::resetSampling();
    return 0;
}
int sampleCpu(U idleTicks, U kernel, U user)
{
    int result = -1;
    if (baseK && kernel >= baseK && user >= baseU && idleTicks >= baseIdle)
    {
        U total = (kernel - baseK) + (user - baseU);
        U wait = idleTicks - baseIdle;
        if (total && wait <= total)
            result = clamp(int(100. * (total - wait) / total + .5), 0, 100);
    }
    baseIdle = idleTicks;
    baseK = kernel;
    baseU = user;
    return result;
}
void monitor()
{
    U now = GetTickCount64(), elapsed = beginInterval(now);
    FILETIME i, k, u;
    perf.cpu = GetSystemTimes(&i, &k, &u) ? sampleCpu(fileTicks(i), fileTicks(k), fileTicks(u))
                                          : sampleCpu(0, 0, 0);
    MEMORYSTATUSEX mem{sizeof(mem)};
    perf.ram = GlobalMemoryStatusEx(&mem) && mem.dwMemoryLoad <= 100 ? int(mem.dwMemoryLoad) : -1;
    perf.battery = perf.ac = -1;
    SYSTEM_POWER_STATUS ps{};
    if (GetSystemPowerStatus(&ps))
    {
        if (ps.BatteryLifePercent <= 100) perf.battery = ps.BatteryLifePercent;
        if (ps.ACLineStatus <= 1) perf.ac = ps.ACLineStatus;
    }
    U in = 0, out = 0;
    LinkSample link;
    bool network = false;
    PMIB_IF_TABLE2 tbl = nullptr;
    if (cfg.net && GetIfTable2(&tbl) == NO_ERROR)
    {
        network = wasUp >= 0;
        sampleAdapters(tbl->Table, tbl->NumEntries, elapsed, in, out, link);
        FreeMibTable(tbl);
    }
    else if (cfg.net)
    {
        adapters.clear();
        wasUp = -1;
    }
    U rd = 0, wr = 0;
    perf.rx = elapsed ? in * 1000. / elapsed : 0;
    perf.tx = elapsed ? out * 1000. / elapsed : 0;
    if (query && PdhCollectQueryData(query) == ERROR_SUCCESS)
    {
        auto read = [&](PDH_HCOUNTER c) {
            PDH_FMT_COUNTERVALUE d{};
            return c && PdhGetFormattedCounterValue(c, PDH_FMT_DOUBLE, nullptr, &d) == 0 &&
                           d.CStatus <= 1 && isfinite(d.doubleValue) && d.doubleValue > 0
                       ? U(d.doubleValue * elapsed / 1000.)
                       : 0;
        };
        rd = read(diskR);
        wr = read(diskW);
    }
    if (elapsed)
    {
        U stamp = time(nullptr);
        auto &s = pendingMetrics[{stamp / 60, perf.ac, network}];
        s.stamp = stamp;
        s.cpu.add(perf.cpu, stamp);
        s.ram.add(perf.ram, stamp);
        s.level.add(perf.battery, stamp);
        s.peakRx = max(s.peakRx, U(perf.rx));
        s.peakTx = max(s.peakTx, U(perf.tx));
        s.wifiBytes += link.wifiBytes;
        s.ethBytes += link.ethBytes;
        s.connected += link.connected;
        s.rx += in;
        s.tx += out;
        s.rd += rd;
        s.wr += wr;
        s.elapsed += elapsed;
    }
    sensors::tick();
    replay::sample(now, perf.cpu, perf.ram);
}
bool sql(const char *s)
{
    return sqlite3_exec(db, s, nullptr, nullptr, nullptr) == SQLITE_OK;
}
bool ensureMetricSchema()
{
    // NULL means a pre-upgrade single reading. Zero samples is distinct.
    sqlite3_stmt *probe = nullptr;
    int rc = sqlite3_prepare_v2(db, "SELECT cpu_n FROM metrics LIMIT 0", -1, &probe, nullptr);
    sqlite3_finalize(probe);
    if (rc == SQLITE_OK) return true;
    if (rc != SQLITE_ERROR || !sql("BEGIN IMMEDIATE")) return false;
    for (auto key : {"cpu", "ram", "battery"})
        for (auto field : {"_sum", "_n", "_min", "_max", "_at"})
            if (!sql((string("ALTER TABLE metrics ADD COLUMN ") + key + field + " INTEGER").c_str()))
            {
                sql("ROLLBACK");
                return false;
            }
    if (sql("COMMIT")) return true;
    sql("ROLLBACK");
    return false;
}
bool ensureReplaySchema()
{
    sqlite3_stmt *probe = nullptr;
    int rc = sqlite3_prepare_v2(db, "SELECT cpu_ms,rd,wr,rd_delta,wr_delta FROM replay LIMIT 0", -1, &probe, nullptr);
    sqlite3_finalize(probe);
    if (rc == SQLITE_OK) return true;
    if (rc != SQLITE_ERROR || !sql("BEGIN IMMEDIATE")) return false;
    // Existing captures retain NULLs. They have no historical I/O counters.
    if (sql("ALTER TABLE replay ADD COLUMN cpu_ms INTEGER;"
            "ALTER TABLE replay ADD COLUMN rd INTEGER;"
            "ALTER TABLE replay ADD COLUMN wr INTEGER;"
            "ALTER TABLE replay ADD COLUMN rd_delta INTEGER;"
            "ALTER TABLE replay ADD COLUMN wr_delta INTEGER;COMMIT")) return true;
    sql("ROLLBACK");
    return false;
}
bool initDb()
{
    if (sqlite3_open16((root + L"\\activity.db").c_str(), &db) != SQLITE_OK)
        return false;
    sqlite3_busy_timeout(db, 500);
    return sql("PRAGMA journal_mode=WAL;PRAGMA synchronous=NORMAL;"
               "CREATE TABLE IF NOT EXISTS usage(t INTEGER,app TEXT,ms INTEGER,k INTEGER,l INTEGER,r INTEGER,mid "
               "INTEGER,wheel INTEGER,px INTEGER,entries INTEGER,image_id INTEGER);"
               "CREATE INDEX IF NOT EXISTS ut ON usage(t);"
               "CREATE TABLE IF NOT EXISTS metrics(t INTEGER,cpu INTEGER,ram INTEGER,rx INTEGER,tx INTEGER,rd "
               "INTEGER,wr INTEGER,free INTEGER,battery INTEGER,ac INTEGER,elapsed INTEGER);"
               "CREATE INDEX IF NOT EXISTS mt ON metrics(t);"
               "CREATE TABLE IF NOT EXISTS keys(day TEXT,v INTEGER,n INTEGER,PRIMARY KEY(day,v));"
               "CREATE TABLE IF NOT EXISTS replay(t INTEGER,span_ms INTEGER,app TEXT,pid INTEGER,cpu INTEGER,"
               "ram INTEGER,fg INTEGER,path TEXT,reason INTEGER,cpu_ms INTEGER,rd INTEGER,wr INTEGER,"
               "rd_delta INTEGER,wr_delta INTEGER);"
               "CREATE INDEX IF NOT EXISTS replay_t ON replay(t);"
               "CREATE TABLE IF NOT EXISTS link(t INTEGER,duration INTEGER,connected INTEGER,wireless INTEGER,ethernet "
               "INTEGER,peakRx INTEGER,peakTx INTEGER);"
               "CREATE INDEX IF NOT EXISTS lt ON link(t);"
               "CREATE TABLE IF NOT EXISTS events(t INTEGER,kind TEXT);") &&
           ensureMetricSchema() && ensureReplaySchema() && ensureImageSchema() && appheat::schema() && sensors::schema(db);
}
void event(const wchar_t *kind)
{
    if (!db || paused)
        return;
    sqlite3_stmt *st = nullptr;
    if (!sqlite3_prepare_v2(db, "INSERT INTO events VALUES(strftime('%s','now'),?)", -1, &st, nullptr))
    {
        sqlite3_bind_text16(st, 1, kind, -1, SQLITE_STATIC);
        sqlite3_step(st);
    }
    sqlite3_finalize(st);
}
U todayK, todayM, todayMs;
int localDay()
{
    SYSTEMTIME t;
    GetLocalTime(&t);
    return t.wYear * 10000 + t.wMonth * 100 + t.wDay;
}
int day;
void readToday()
{
    const int newDay = localDay();
    sqlite3_stmt *s = nullptr;
    time_t now = time(nullptr);
    tm local{};
    localtime_s(&local, &now);
    local.tm_hour = local.tm_min = local.tm_sec = 0;
    local.tm_isdst = -1;
    const time_t from = mktime(&local);
    local.tm_mday++;
    local.tm_isdst = -1;
    if (!sqlite3_prepare_v2(db, "SELECT sum(k),sum(l+r+mid),sum(ms) FROM usage WHERE t>=? AND t<?", -1, &s, nullptr) &&
        sqlite3_bind_int64(s, 1, from) == SQLITE_OK && sqlite3_bind_int64(s, 2, mktime(&local)) == SQLITE_OK &&
        sqlite3_step(s) == SQLITE_ROW)
    {
        day = newDay;
        todayK = sqlite3_column_int64(s, 0);
        todayM = sqlite3_column_int64(s, 1);
        todayMs = sqlite3_column_int64(s, 2);
    }
    sqlite3_finalize(s);
}
void includePending(U &keys, U &clicks, U &ms)
{
    for (const auto &[stamp, batch] : pendingUsage)
        if (batch.date == day)
            for (const auto &[image, v] : batch.apps)
            {
                keys += v.k;
                clicks += v.l + v.r + v.mid;
                ms += v.ms;
            }
}
#include "activity_extras.h"
bool needsFlush()
{
    // Pausing collection must not discard a failed transaction. Retry only
    // existing data until storage becomes available again.
    return db && (!inactive() || !pendingUsage.empty() || !pendingMetrics.empty() ||
                  !appheat::pending.empty() || !sensors::pending.empty());
}
bool flush()
{
    account();
    if (!db || !sql("BEGIN IMMEDIATE"))
        return false;
    bool ok = true;
    U k = 0, m = 0, a = 0;
    ImageLookup images;
    // Prepare each statement once per flush. A failed write can end the
    // transaction itself, so never step another statement after an error.
    sqlite3_stmt *usage = nullptr, *keys = nullptr, *metrics = nullptr, *link = nullptr;
    auto put = [&](sqlite3_stmt *&s, const char *q, const W *str, initializer_list<U> values,
                   const ProcessImage *image = nullptr) {
        if (!ok) return;
        ok = s ? sqlite3_reset(s) == SQLITE_OK : sqlite3_prepare_v2(db, q, -1, &s, nullptr) == SQLITE_OK;
        int j = 1;
        if (str)
            ok = ok && sqlite3_bind_text16(s, j++, str->c_str(), -1, SQLITE_TRANSIENT) == SQLITE_OK;
        for (auto v : values)
            ok = ok && sqlite3_bind_int64(s, j++, (sqlite3_int64)v) == SQLITE_OK;
        ok = ok && (!image || images.bind(s, j, *image)) && sqlite3_step(s) == SQLITE_DONE;
    };
    for (const auto &[minute, batch] : pendingUsage)
    {
        if (!ok) break;
        for (const auto &[app, v] : batch.apps)
            put(usage, "INSERT INTO usage(app,t,ms,k,l,r,mid,wheel,px,entries,image_id) VALUES(?,?,?,?,?,?,?,?,?,?,?)", &app.name,
                {batch.stamp, v.ms, v.k, v.l, v.r, v.mid, v.wheel, v.pixels, v.entries}, &app);
        wchar_t localDate[32];
        swprintf_s(localDate, L"%04d-%02d-%02d", batch.date / 10000, batch.date / 100 % 100, batch.date % 100);
        W keyDay = localDate;
        for (int i = 0; i < 256; i++)
            if (batch.hits[i])
                put(keys, "INSERT INTO keys VALUES(?,?,?) ON CONFLICT(day,v) DO UPDATE SET n=n+excluded.n", &keyDay,
                    {U(i), batch.hits[i]});
    }
    ULARGE_INTEGER f{};
    if (ok && !pendingMetrics.empty() && !GetDiskFreeSpaceExW(L"C:\\", &f, nullptr, nullptr))
        f.QuadPart = U(-1);
    for (const auto &[key, s] : pendingMetrics)
    {
        if (!ok) break;
        const auto &c = s.cpu, &r = s.ram, &b = s.level;
        auto mean = [](const RangeStats &range) {
            return range.count ? (range.total + range.count / 2) / range.count : U(-1);
        };
        put(metrics, "INSERT INTO metrics(t,cpu,ram,rx,tx,rd,wr,free,battery,ac,elapsed,"
            "cpu_sum,cpu_n,cpu_min,cpu_max,cpu_at,ram_sum,ram_n,ram_min,ram_max,ram_at,"
            "battery_sum,battery_n,battery_min,battery_max,battery_at)"
            " VALUES(?,?,?,nullif(?,-1),nullif(?,-1),?,?,nullif(?,-1),?,?,?, ?,?,?,?,?, ?,?,?,?,?, ?,?,?,?,?)", nullptr,
            {s.stamp, mean(c), mean(r), key.network ? s.rx : U(-1), key.network ? s.tx : U(-1),
             s.rd, s.wr, f.QuadPart, mean(b), U(key.ac), s.elapsed,
             c.total,c.count,c.low,c.high,c.at, r.total,r.count,r.low,r.high,r.at,
             b.total,b.count,b.low,b.high,b.at});
        if (key.network)
            put(link, "INSERT INTO link VALUES(?,?,?,?,?,?,?)", nullptr,
                {s.stamp, s.elapsed, s.connected, s.wifiBytes, s.ethBytes, s.peakRx, s.peakTx});
    }
    for (auto *statement : {usage, keys, metrics, link})
        sqlite3_finalize(statement);
    ok = ok && appheat::write() && sensors::write(db);
    if (!ok || !sql("COMMIT"))
    {
        sql("ROLLBACK");
        return false;
    }
    sensors::committed();
    activeBucket = nullptr;
    activeMinute = nullptr;
    includePending(k, m, a);
    pendingUsage.clear();
    appheat::pending.clear();
    todayK += k;
    todayM += m;
    todayMs += a;
    pendingMetrics.clear();
    if (day != localDay())
        readToday();
    extrasFlush();
    return true;
}

int mode = 0, page = 0, axis = 1, yPos = 120, dpi = 96, freeX = 0;
bool dark, pinned, expanded, trayOnly, hiddenFull, dragging, moved, menuOpen;
POINT anchor;
RECT orig;
NOTIFYICONDATAW ni{sizeof(ni)};
int px(int n)
{
    return MulDiv(n, dpi, 96);
}
RECT work()
{
    POINT p{freeX, yPos};
    MONITORINFO info{sizeof(info)};
    GetMonitorInfoW(MonitorFromPoint(p, MONITOR_DEFAULTTONEAREST), &info);
    return info.rcWork;
}
int history[3][36]{}, idx;
W speed(double b);
#include "motion.h"
void layout(bool animate = false)
{
    if (Widget::drawing)
    {
        PostMessageW(wnd, WM_APP + 80, 0, 0);
        return;
    }
    if (trayOnly)
    {
        // Keep the same hidden HWND for notification messages and input counts.
        // Only the panel timers and drawing surfaces stop here.
        KillTimer(wnd, 3);
        KillTimer(wnd, 4);
        Widget::finish();
        if (GetCapture() == wnd)
            ReleaseCapture();
        dragging = tracking = pinned = expanded = false;
        Widget::hot = Widget::pressed = -1;
        ShowWindow(wnd, SW_HIDE);
        Widget::canvas.reset();
        Widget::actual = {};
        return;
    }
    SetWindowPos(wnd, cfg.top ? HWND_TOPMOST : HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOACTIVATE | SWP_NOMOVE | SWP_NOSIZE);
    if (hiddenFull || locked || asleep || screenOff)
    {
        Widget::finish();
        ShowWindow(wnd, SW_HIDE);
        return;
    }
    Widget::begin(animate);
    if (!IsWindowVisible(wnd))
        ShowWindow(wnd, SW_SHOWNOACTIVATE);
}
constexpr int trayMode = 3;
void applyDisplayMode(int choice)
{
    // The persisted preference has four values. The painter only ever sees 0..2.
    int saved = clamp(opt(L"LastMode", 0), 0, 2);
    int next = choice == trayMode ? saved : choice;
    if (next != mode || (choice == trayMode) != trayOnly)
    {
        expanded = pinned = false;
        Widget::hot = Widget::pressed = -1;
    }
    trayOnly = choice == trayMode;
    mode = next;
    cfg.mode = choice;
    if (trayOnly)
    {
        hiddenFull = false;
        return;
    }
    if (saved != mode)
        save(L"LastMode", mode);
    if (mode == 2 && !axis)
    {
        auto a = work();
        axis = freeX < (a.left + a.right) / 2 ? -1 : 1;
    }
}
void changeMode(int choice)
{
    applyDisplayMode(choice);
    save(L"Mode", choice);
    save(L"Side", axis);
    layout(true);
}
void chooseMenuMode(int choice)
{
    // Clicking a checked dock item removes the panel. Clicking it again from
    // the notification area restores that mode, as does unchecking tray-only.
    if (!trayOnly && (choice == 1 || choice == 2) && choice == mode)
        choice = trayMode;
    else if (trayOnly && choice == trayMode)
        choice = mode;
    changeMode(choice);
}
void refreshTheme()
{
    DWORD light = 1, size = 4;
    RegGetValueW(HKEY_CURRENT_USER, L"Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize",
                 L"AppsUseLightTheme", RRF_RT_REG_DWORD, nullptr, &light, &size);
    dark = cfg.theme == 2 || (!cfg.theme && !light);
}
// Keep the existing tray icon and callback. Replacing the icon can move it
// in Explorer or make it blink during a language change.
void refreshLanguage()
{
    const bool previous = XiText::english;
    XiText::selectLanguage(opt(L"Language", testing ? 1 : 0));
    if (previous == XiText::english || !wnd)
        return;
    SetWindowTextW(wnd, XiText::name());
    if (testing || !ni.hWnd)
        return;
    ni.uFlags = NIF_TIP;
    wcscpy_s(ni.szTip, XiText::trayTip());
    Shell_NotifyIconW(NIM_MODIFY, &ni);
}
namespace Taskbar { void configure(); }
void configure()
{
    const auto before = cfg;
    refreshLanguage();
    cfg.interval = clamp(opt(L"Interval", 2), 1, 10);
    cfg.mode = taskBenchmark ? trayMode : clamp(opt(L"Mode", 0), 0, trayMode);
    cfg.theme = opt(L"Theme");
    cfg.idle = clamp(opt(L"Idle", 5), 1, 60);
    cfg.rest = clamp(opt(L"Rest", 60), 1, 240);
    cfg.limit = opt(L"Limit");
    cfg.threshold = opt(L"Threshold", 90);
    cfg.keys = opt(L"Keys", 1);
    cfg.mouse = opt(L"Mouse", 1);
    cfg.apps = opt(L"Apps", 1);
    if (!cfg.apps)
        selectProcess({});
    cfg.heat = opt(L"Heat");
    cfg.appHeat = opt(L"AppHeat");
    cfg.net = opt(L"Network", 1);
    cfg.snap = opt(L"Snap", 1);
    cfg.top = opt(L"Top", 1);
    cfg.hide = opt(L"Hide", 1);
    cfg.glass = opt(L"Glass", 1);
    cfg.video = opt(L"Video", 1);
    cfg.remind = opt(L"Remind");
    cfg.alert = opt(L"Alert");
    cfg.replayEnabled = opt(L"Replay");
    cfg.low = opt(L"Low");
    if (!prevTick || !cfg.apps || !cfg.replayEnabled || inactive())
        replay::reset();
    extrasConfigure();
    cfg.taskbar = taskBenchmark || opt(L"Taskbar") != 0;
    cfg.taskBackground = clamp(opt(L"TaskBackground"), 0, 2);
    cfg.taskOpacity = clamp(opt(L"TaskOpacity", 92), 40, 100);
    cfg.taskSeparators = opt(L"TaskSeparators") != 0;
    cfg.taskTemperature = clamp(opt(L"TaskTemperature"), 0, 2);
    cfg.taskStyle = clamp(opt(L"TaskStyle", 1), 0, 2);
    cfg.taskItems = opt(L"TaskItems", 15) & 63;
    if (!cfg.taskItems)
        cfg.taskItems = 15;
    cfg.taskOrder = opt(L"TaskOrder", 123456);
    cfg.taskHide = !taskBenchmark && opt(L"TaskHideFullscreen", 1) != 0;
    cfg.opacity = clamp(opt(L"Opacity", 96), 60, 100);
    cfg.corners = opt(L"Corners", 12);
    if (cfg.corners != 0 && cfg.corners != 8 && cfg.corners != 12 && cfg.corners != 18)
        cfg.corners = 12;
    sensors::configure(cfg.taskbar ? cfg.taskItems & 12 : 0, cfg.taskTemperature);
    applyDisplayMode(cfg.mode);
    static int inputMask = -1;
    int mask = paused ? 0 : (cfg.mouse ? 1 : 0) | (cfg.keys ? 2 : 0);
    if (!testing && mask != inputMask)
    {
        RAWINPUTDEVICE devices[2]{};
        for (int i = 0; i < 2; i++)
        {
            bool on = (mask & (1 << i)) != 0;
            devices[i] = {1, USHORT(i ? 6 : 2), DWORD(on ? RIDEV_INPUTSINK : RIDEV_REMOVE), on ? wnd : nullptr};
        }
        if (RegisterRawInputDevices(devices, 2, sizeof(devices[0])))
            inputMask = mask;
        else
            event(L"输入计数不可用");
    }
    // A theme or display-mode change must not start a new sampling interval.
    if (!prevTick || cfg.keys != before.keys)
        fill(begin(held), end(held), false);
    if (!prevTick || cfg.mouse != before.mouse)
        lastMove = 0;
    if (!prevTick || cfg.net != before.net)
    {
        adapters.clear();
        wasUp = -1;
        perf.rx = perf.tx = 0;
    }
    if (!testing && !inactive())
        foreground(GetForegroundWindow());
    if (!before.interval || before.low != cfg.low || before.interval != cfg.interval)
        SetTimer(wnd, 1, 1000 * (cfg.low ? max(5, cfg.interval) : cfg.interval), nullptr);

    refreshTheme();
    layout(true);
    Taskbar::configure();
}
W speed(double b)
{
    wchar_t s[48];
    swprintf_s(s, L"%.1f %s", b >= 1048576 ? b / 1048576 : b / 1024, b >= 1048576 ? L"MB/s" : L"KB/s");
    return s;
}
HWND centerWindow;
bool liveCenter()
{
    // The marker belongs to this HWND. Windows removes it on destruction, so a
    // recycled handle or a window with the same title cannot receive commands.
    return centerWindow && GetPropW(centerWindow, L"Xi.Center.Owner") == wnd;
}
void activateCenter(int page)
{
    if (IsIconic(centerWindow))
        ShowWindowAsync(centerWindow, SW_RESTORE);
    SetForegroundWindow(centerWindow);
    PostMessageW(centerWindow, openMsg, page, 0);
}
void center(int p)
{
    if (!paused)
        flush();
    if (liveCenter())
    {
        activateCenter(p);
        return;
    }
    W args = to_wstring(p) + L" --monitor " + to_wstring(GetCurrentProcessId());
    W path = centerDir + L"XiCenter.exe";
    if ((INT_PTR)ShellExecuteW(nullptr, L"open", path.c_str(), args.c_str(), centerDir.c_str(), SW_SHOW) <= 32)
        MessageBoxW(wnd, XiText::openError(), XiText::name(), MB_OK);
}
void notify(const wchar_t *msg)
{
    ni.uFlags = NIF_INFO;
    wcscpy_s(ni.szInfoTitle, XiText::name());
    wcscpy_s(ni.szInfo, msg);
    Shell_NotifyIconW(NIM_MODIFY, &ni);
}
void menu();
bool storageBusy();
#include "taskbar.h"
#include <tlhelp32.h>
struct Snapshot
{
    ProcessImage image;
    U ram = 0, read = 0, write = 0, cpu = 0;
    int share = 0; // replay only, in 1/100 of a percent of total CPU capacity
    bool foreground = false;
    U rdDelta = 0, wrDelta = 0;
};
struct SnapshotGroup
{
    U ram = 0;
    int share = 0;
    U rdDelta = 0, wrDelta = 0;
    vector<Snapshot> instances;
    void append(Snapshot row)
    {
        ram += row.ram;
        share += row.share;
        rdDelta += row.rdDelta;
        wrDelta += row.wrDelta;
        instances.push_back(move(row));
    }
};
struct ProcessNameLess
{
    bool operator()(const W &a, const W &b) const
    {
        return _wcsicmp(a.c_str(), b.c_str()) < 0;
    }
};
using SnapshotMap = map<W, SnapshotGroup, ProcessNameLess>;

#include "replay.h"
void trafficWarning()
{
    if (cfg.limit <= 0 || !cfg.net)
        return;
    SYSTEMTIME d;
    GetLocalTime(&d);
    int month = d.wYear * 100 + d.wMonth;
    if (opt(L"LastAlertMonth") == month)
        return;
    tm tm0{};
    tm0.tm_year = d.wYear - 1900;
    tm0.tm_mon = d.wMonth - 1;
    tm0.tm_mday = 1;
    tm0.tm_isdst = -1;
    sqlite3_stmt *st = nullptr;
    const auto from = mktime(&tm0);
    ++tm0.tm_mon;
    tm0.tm_isdst = -1;
    const auto to = mktime(&tm0);
    if (from < 0 || to <= from ||
        sqlite3_prepare_v2(db, "SELECT sum(rx+tx) FROM metrics WHERE t>=? AND t<?", -1, &st, nullptr))
        return;
    if (sqlite3_bind_int64(st, 1, from) == SQLITE_OK && sqlite3_bind_int64(st, 2, to) == SQLITE_OK &&
        sqlite3_step(st) == SQLITE_ROW && sqlite3_column_int64(st, 0) >= cfg.limit * 1073741824LL)
    {
        notify(XiText::trafficLimit());
        save(L"LastAlertMonth", month);
    }
    sqlite3_finalize(st);
}

void addTray()
{
    if (testing)
        return;
    ni.hWnd = wnd;
    ni.uID = 1;
    ni.uFlags = NIF_ICON | NIF_MESSAGE | NIF_TIP;
    ni.uCallbackMessage = tray;
    // Use the physical tray size, independent of the floating panel monitor.
    HICON icon = static_cast<HICON>(LoadImageW(GetModuleHandleW(nullptr), MAKEINTRESOURCEW(IDI_XI), IMAGE_ICON,
                                               GetSystemMetrics(SM_CXSMICON), GetSystemMetrics(SM_CYSMICON), 0));
    ni.hIcon = icon ? icon : LoadIconW(GetModuleHandleW(nullptr), MAKEINTRESOURCEW(IDI_XI));
    wcscpy_s(ni.szTip, XiText::trayTip());
    if (!Shell_NotifyIconW(NIM_ADD, &ni))
        Shell_NotifyIconW(NIM_MODIFY, &ni);
    // Explorer copies the pixels. Release only our private, size-specific icon.
    if (icon)
        DestroyIcon(icon);
    ni.hIcon = nullptr;
}
// The menu runs a nested message loop. If it consumes the leave timer,
// there may be no further mouse messages once the pointer is outside.
void resumeAutoCollapse()
{
    if (!expanded || pinned || dragging || menuOpen || trayOnly || hiddenFull || locked)
        return;
    POINT p;
    RECT r;
    if (GetCursorPos(&p) && GetWindowRect(wnd, &r) && !PtInRect(&r, p))
    {
        tracking = false;
        Widget::hot = -1;
        SetTimer(wnd, 4, 420, nullptr);
    }
}
void toggleCollection()
{
    if (!paused)
        flush();
    paused = !paused;
    selectProcess({});
    prevTick = 0;
    activeMs = reminded = 0;
    // Resume from now, even after a pause shorter than account()'s gap cutoff.
    lastAccount = GetTickCount64();
    configure();
    if (!inactive())
        monitor();
}
void menu()
{
    menuOpen = true;
    HMENU m = CreatePopupMenu();
    AppendMenuW(m, 0, 10, XiText::statistics());
    AppendMenuW(m, 0, 11, XiText::settings());
    AppendMenuW(m, MF_SEPARATOR, 0, nullptr);
    for (int i = 0; i < 3; i++)
        AppendMenuW(m, mode == i && !trayOnly ? MF_CHECKED : 0, i + 1, XiText::modes[i]());
    AppendMenuW(m, trayOnly ? MF_CHECKED : 0, 4, XiText::trayOnly());
    Taskbar::appendMenu(m);
    AppendMenuW(m, 0, 5, paused ? XiText::resume() : XiText::pause());
    AppendMenuW(m, MF_SEPARATOR, 0, nullptr);
    if (storageBusy())
        for (UINT command : {1, 2, 3, 4, 5, 10, 11})
            EnableMenuItem(m, command, MF_BYCOMMAND | MF_GRAYED);
    AppendMenuW(m, 0, 6, storageBusy() ? XiText::exitAfterMove() : XiText::exit());
    POINT p;
    GetCursorPos(&p);
    SetForegroundWindow(wnd);
    int id = TrackPopupMenu(m, TPM_RETURNCMD | TPM_RIGHTBUTTON, p.x, p.y, 0, wnd, nullptr);
    DestroyMenu(m);
    PostMessageW(wnd, WM_NULL, 0, 0);
    menuOpen = false;
    resumeAutoCollapse();
    if (storageBusy() && id != 6)
        return;
    if (id >= 20)
        Taskbar::command(id);
    if (id == 10 || id == 11)
        center(id == 11 ? 11 : 0);
    if (id >= 1 && id <= 4)
        chooseMenuMode(id - 1);
    if (id == 5)
        toggleCollection();
    if (id == 6)
        PostMessageW(wnd, WM_CLOSE, 0, 0);
}
void tick()
{
    if (day != localDay() && db)
        readToday();
    if (inactive())
    {
        sensors::tick(); // release any idle temperature worker
        if (cfg.taskbar)
            Taskbar::update();
        return;
    }
    bool hide = !trayOnly && cfg.hide && Taskbar::fullscreenCandidate(wnd);
    if (hide != hiddenFull)
    {
        hiddenFull = hide;
        layout();
    }
    account();
    monitor();
    extrasTick();
    if (cfg.taskbar)
        Taskbar::update();
    history[0][idx] = max(0, perf.cpu);
    history[1][idx] = max(0, perf.ram);
    history[2][idx] = min(100, int(perf.rx / 100000));
    idx = (idx + 1) % 36;
    if (!trayOnly && !hiddenFull && !dragging)
        Widget::render();
    if (cfg.remind && activeMs - reminded >= cfg.rest * 60000ULL)
    {
        notify(XiText::takeBreak());
        reminded = activeMs;
    }
    if (cfg.alert && perf.ram >= cfg.threshold && (!alerted || GetTickCount64() - alerted > 1800000))
    {
        alerted = GetTickCount64();
        event(L"内存达到提醒阈值");
        notify(XiText::memoryAlert());
    }
}
void transition(bool &flag, bool value, const wchar_t *label)
{
    if (flag == value)
        return;
    if (!inactive())
        flush();
    flag = value;
    replay::reset();
    event(label);
    prevTick = 0;
    activeMs = reminded = 0;
    lastAccount = GetTickCount64();
    // Key-up messages and mouse movement while inactive were deliberately skipped.
    fill(begin(held), end(held), false);
    lastMove = 0;
    adapters.clear();
    if (!inactive())
    {
        foreground(GetForegroundWindow());
        monitor();
    }
    if (cfg.taskbar)
        Taskbar::update();
    layout();
}
UINT restart;
#include "storage.h"

void scheduleFlush()
{
    SYSTEMTIME clock{};
    GetSystemTime(&clock);
    SetTimer(wnd, 2, 60000 - clock.wSecond * 1000 - clock.wMilliseconds, nullptr);
}
LRESULT CALLBACK proc(HWND h, UINT msg, WPARAM wp, LPARAM lp)
{
    if (msg == restart && restart)
    {
        addTray();
        if (cfg.taskbar)
        {
            Taskbar::bindShell(nullptr);
            Taskbar::schedule();
        }
        return 0;
    }
    if (storageBusy() && ((msg == tray && lp != WM_RBUTTONUP) || msg == WM_RBUTTONUP || msg == WM_LBUTTONDOWN || msg == WM_LBUTTONUP ||
                          msg == reload || msg == openMsg))
        return 0;
    // Ignore queued pointer/hover messages from the disappearing panel, while
    // continuing to service WM_INPUT, tray commands and collection timers.
    if (trayOnly && ((msg >= WM_MOUSEFIRST && msg <= WM_MOUSELAST) || msg == WM_MOUSELEAVE ||
                     (msg == WM_TIMER && (wp == 3 || wp == 4 || wp == 6))))
        return 0;
    switch (msg)
    {
    case WM_SETCURSOR:
        if (LOWORD(lp) == HTCLIENT)
        {
            POINT p{};
            GetCursorPos(&p);
            ScreenToClient(h, &p);
            bool grip = dragging || !expanded || Widget::hit(MAKELPARAM(p.x,p.y)) == Widget::Body;
            SetCursor(LoadCursorW(nullptr, grip ? IDC_SIZEALL : IDC_HAND));
            return TRUE;
        }
        break;
    case WM_APP + 83:
    case Taskbar::ready:
        Taskbar::update();
        return 0;
    case WM_APP + 67:
    {
        HWND candidate = reinterpret_cast<HWND>(wp);
        if (quitting || GetPropW(candidate, L"Xi.Center.Owner") != h)
            return 0;
        if (liveCenter() && centerWindow != candidate)
        {
            activateCenter(int(lp));
            return 2;
        }
        centerWindow = candidate;
        return 1;
    }
    case WM_APP + 66:
    {
        auto result = storageControl(wp, lp);
        if (quitting && !storageBusy())
            PostMessageW(h, WM_CLOSE, 0, 0);
        return result;
    }
    case WM_PAINT:
        ValidateRect(h, nullptr);
        return 0;
    case WM_ERASEBKGND:
        return 1;
    case WM_INPUT:
        input(lp);
        break;
    case WM_APP + 80:
        layout();
        return 0;
    case WM_THEMECHANGED:
    case WM_SETTINGCHANGE:
        if (msg == WM_SETTINGCHANGE) refreshLanguage();
        refreshTheme();
        if (cfg.taskbar)
            Taskbar::configure();
        layout();
        return 0;
    case WM_DPICHANGED:
        dpi = HIWORD(wp);
        if (!dragging)
            layout();
        return 0;
    case WM_DISPLAYCHANGE:
        Taskbar::schedule();
        layout();
        return 0;
    case WM_TIMER:
        if (wp == Taskbar::confirmFull)
        {
            KillTimer(h, wp);
            Taskbar::update();
            return 0;
        }
        if (wp == Taskbar::rescan)
        {
            KillTimer(h, wp);
            Taskbar::invalidated = false;
            Taskbar::update(true);
            return 0;
        }
        if (wp == 99)
        {
            storageTimeout();
            if (quitting && !storageBusy())
                PostMessageW(h, WM_CLOSE, 0, 0);
            return 0;
        }
        if (wp == 6)
        {
            Widget::frame(GetTickCount64());
            return 0;
        }
        if (wp == 1)
            tick();
        if (wp == 2)
            scheduleFlush();
        if (wp == 2 && needsFlush())
        {
            if (!flush())
                notify(XiText::saveError());
            else if (!testing && !inactive())
                trafficWarning();
        }
        if (wp == 3)
        {
            KillTimer(h, 3);
            if (!dragging && !menuOpen)
            {
                expanded = true;
                layout(true);
            }
        }
        if (wp == 4)
        {
            KillTimer(h, 4);
            if (expanded && !pinned && !menuOpen && !dragging)
            {
                expanded = false;
                layout(true);
            }
        }
        return 0;
    case WM_MOUSEMOVE:
        if (dragging)
        {
            POINT p;
            GetCursorPos(&p);
            int dx = p.x - anchor.x, dy = p.y - anchor.y;
            if (moved || abs(dx) + abs(dy) > px(4))
            {
                moved = true;
                SetWindowPos(h, nullptr, orig.left + dx, orig.top + dy, 0, 0,
                             SWP_NOZORDER | SWP_NOSIZE | SWP_NOACTIVATE);
            }
            return 0;
        }
        if (expanded && !Widget::duration)
        {
            int n = Widget::hit(lp);
            if (n != Widget::hot)
            {
                Widget::hot = n;
                Widget::render();
            }
        }
        if (!tracking)
        {
            tracking = true;
            TRACKMOUSEEVENT e{sizeof(e), TME_LEAVE, h, 0};
            TrackMouseEvent(&e);
            KillTimer(h, 4);
            if (!expanded && Widget::duration)
            {
                expanded = true;
                layout(true);
            }
            else if (!expanded)
                SetTimer(h, 3, 220, nullptr);
        }
        return 0;
    case WM_MOUSELEAVE:
        tracking = false;
        if (Widget::hot != -1)
        {
            Widget::hot = -1;
            if (!dragging)
                Widget::render();
        }
        KillTimer(h, 3);
        SetTimer(h, 4, 420, nullptr);
        return 0;
    case WM_LBUTTONDOWN:
        KillTimer(h, 3);
        KillTimer(h, 4);
        Widget::pressed = Widget::duration ? Widget::Body : Widget::hit(lp);
        if (expanded && Widget::pressed != Widget::Body)
            Widget::render();
        Widget::finish();
        SetCapture(h);
        dragging = true;
        moved = false;
        GetCursorPos(&anchor);
        GetWindowRect(h, &orig);
        return 0;
    case WM_CAPTURECHANGED:
        if (dragging)
        {
            // An interrupted press can leave a partial animation frame on screen.
            dragging = false;
            Widget::pressed = Widget::hot = -1;
            if (!trayOnly && !hiddenFull && !locked)
            {
                layout();
                resumeAutoCollapse();
            }
        }
        return 0;
    case WM_LBUTTONUP: {
        if (!dragging)
            return 0;
        dragging = false;
        ReleaseCapture();
        if (!moved)
            resumeAutoCollapse();
        if (moved)
        {
            Widget::pressed = Widget::hot = -1;
            RECT r;
            GetWindowRect(h, &r);
            freeX = r.left + (r.right - r.left) / 2;
            yPos = r.top;
            auto a = work();
            axis = (cfg.snap || mode == 2) ? (abs(r.left - a.left) < px(18)     ? -1
                                              : abs(a.right - r.right) < px(18) ? 1
                                                                                : 0)
                                           : 0;
            if (mode == 2 && !axis)
                axis = freeX < (a.left + a.right) / 2 ? -1 : 1;
            if (!axis)
                freeX = r.left;
            save(L"X", freeX);
            save(L"Y", yPos);
            save(L"Side", axis);
            pinned = expanded = false;
            // SetWindowPos moved the surface during capture. Animate from its release position.
            Widget::actual.left = r.left;
            Widget::actual.top = r.top;
            layout(true);
            return 0;
        }
        int pressed = Widget::pressed;
        Widget::pressed = -1;
        if (!expanded)
        {
            expanded = pinned = true;
            layout(true);
            return 0;
        }
        if (pressed != Widget::Body && pressed != Widget::hit(lp))
        {
            layout();
            return 0;
        }
        switch (pressed)
        {
        case Widget::Mode:
            changeMode(mode == 2 ? 0 : 2);
            return 0;
        case Widget::Center:
            center(page == 0 ? 0 : page == 1 ? 2 : 4);
            break;
        case Widget::Preferences:
            center(11);
            break;
        case 0:
        case 1:
        case 2:
            page = pressed;
            break;
        default:
            pinned = !pinned;
            expanded = pinned;
            break;
        }
        layout(true);
        return 0;
    }
    case WM_MOUSEWHEEL: {
        if (dragging)
            return 0;
        static int delta = 0;
        delta += GET_WHEEL_DELTA_WPARAM(wp);
        int steps = (delta / WHEEL_DELTA) % 3;
        delta %= WHEEL_DELTA;
        if (steps)
        {
            page = (page + 3 - steps) % 3;
            // The six-DIP rail has no page-dependent content.
            if (expanded || mode != 2 || Widget::duration)
                layout(true);
        }
        return 0;
    }
    case WM_RBUTTONUP:
        menu();
        return 0;
    case tray:
        if (lp == WM_RBUTTONUP)
            menu();
        if (lp == WM_LBUTTONUP || lp == NIN_BALLOONUSERCLICK)
            center(0);
        return 0;
    case reload:
        // Language-only changes do not flush SQLite or reconfigure sensors.
        if (wp == 1)
        {
            refreshLanguage();
            layout(true);
            if (cfg.taskbar)
                Taskbar::configure();
            return 0;
        }
        if (needsFlush())
            flush();
        configure();
        return 0;
    case flushMsg:
        if (needsFlush())
            flush();
        return 0;
    case openMsg:
        center(int(wp));
        return 0;
    case WM_WTSSESSION_CHANGE:
        if (wp == WTS_SESSION_LOCK || wp == WTS_SESSION_UNLOCK)
            transition(locked, wp == WTS_SESSION_LOCK, wp == WTS_SESSION_LOCK ? L"锁屏" : L"解锁");
        return 0;
    case WM_POWERBROADCAST:
        if (wp == PBT_APMSUSPEND)
            transition(asleep, true, L"睡眠");
        if (wp == PBT_APMRESUMEAUTOMATIC)
            transition(asleep, false, L"唤醒");
        if (wp == PBT_POWERSETTINGCHANGE)
        {
            auto s = (POWERBROADCAST_SETTING *)lp;
            if (s->PowerSetting == GUID_CONSOLE_DISPLAY_STATE)
                transition(screenOff, !s->Data[0], s->Data[0] ? L"亮屏" : L"熄屏");
        }
        return TRUE;
    case WM_QUERYENDSESSION:
        if (needsFlush())
            flush();
        return TRUE;
    case WM_ENDSESSION:
        if (wp)
            event(L"会话结束");
        return 0;
    case WM_CLOSE:
        // A migration temporarily owns the database. Finish that handshake
        // before letting the monitor and its attached window shut down.
        if (storageBusy() && liveCenter())
        {
            quitting = true;
            return 0;
        }
        DestroyWindow(h);
        return 0;
    case WM_DESTROY:
        Taskbar::shutdown();
        PostQuitMessage(0);
        return 0;
    }
    return DefWindowProcW(h, msg, wp, lp);
}

#include "traffic_sample.h"
int WINAPI wWinMain(HINSTANCE inst, HINSTANCE, PWSTR args, int)
{
    if (!wcscmp(args, L"--sensor-stream"))
        return sensors::stream();
    if (!wcscmp(args, L"--sensor-query"))
        return sensors::query(true, xiTemp::Automatic, nullptr, true);
    if (!wcscmp(args, L"--sensor-live"))
        return sensors::query(false);
    if (!wcscmp(args, L"--network-sample") || !wcsncmp(args, L"--network-sample=", 17))
        return sampleTraffic(args);
    SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
    wchar_t path[32768];
    DWORD length = GetModuleFileNameW(nullptr, path, _countof(path));
    if (!length || length >= _countof(path)) return 2;
    centerDir.assign(path, length);
    centerDir.resize(centerDir.find_last_of(L"\\/") + 1);
    testing = wcsstr(args, L"--bench") != nullptr;
    taskBenchmark = !wcscmp(args, L"--bench task");
    sensors::benchmark = taskBenchmark;
    if (!testing)
    {
        auto lock = CreateMutexW(nullptr, FALSE, L"Local\\XiMonitor.v1");
        if (!lock)
            return 1;
        if (GetLastError() == ERROR_ALREADY_EXISTS)
        {
            PostMessageW(FindWindowW(L"XiMonitor.v1", nullptr), openMsg, 0, 0);
            return 0;
        }
    }
    if (SHGetFolderPathW(nullptr, CSIDL_LOCAL_APPDATA, nullptr, 0, path) != S_OK)
        return 2;
    root = testing ? centerDir + L"testdata" : W(path) + L"\\XiMonitor";
#ifdef XI_PORTABLE
    centerDir += L"runtime\\";
#endif
    if (!openStorage())
        return 3;
    WNDCLASSW wc{};
    wc.hInstance = inst;
    wc.lpszClassName = testing ? L"XiTest.v1" : L"XiMonitor.v1";
    wc.lpfnWndProc = proc;
    wc.hIcon = LoadIconW(inst, MAKEINTRESOURCEW(IDI_XI));
    wc.hCursor = LoadCursor(nullptr, IDC_ARROW);
    RegisterClassW(&wc);
    wnd = CreateWindowExW(WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_LAYERED, wc.lpszClassName, XiText::name(), WS_POPUP, 0, 0,
                          100, 40, nullptr, nullptr, inst, nullptr);
    if (!wnd)
        return 4;
    dpi = GetDpiForWindow(wnd);
    freeX = opt(L"X", GetSystemMetrics(SM_CXSCREEN) - 100);
    yPos = opt(L"Y", px(150));
    axis = clamp(opt(L"Side", 1), -1, 1);
    restart = RegisterWindowMessageW(L"TaskbarCreated");
    lastAccount = GetTickCount64();
    readToday();
    if (PdhOpenQueryW(nullptr, 0, &query) == ERROR_SUCCESS)
    {
        PdhAddEnglishCounterW(query, L"\\PhysicalDisk(_Total)\\Disk Read Bytes/sec", 0, &diskR);
        PdhAddEnglishCounterW(query, L"\\PhysicalDisk(_Total)\\Disk Write Bytes/sec", 0, &diskW);
    }
    configure();
    monitor();
    scheduleFlush();
    HWINEVENTHOOK hook = nullptr;
    HPOWERNOTIFY power = nullptr;
    if (!testing)
    {
        addTray();
        power = RegisterPowerSettingNotification(wnd, &GUID_CONSOLE_DISPLAY_STATE, DEVICE_NOTIFY_WINDOW_HANDLE);
        WTSRegisterSessionNotification(wnd, NOTIFY_FOR_THIS_SESSION);
        hook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, nullptr, focusHook, 0, 0,
                               WINEVENT_OUTOFCONTEXT);
        event(L"开始监控");
        const bool manual = !wcsstr(args, L"--startup") && !wcsstr(args, L"--from-center");
        if (manual && (wcsstr(args, L"--center") || !opt(L"WelcomeDone")))
            center(0);
        else if (manual && trayOnly && opt(L"StartupHint", 1))
            notify(XiText::startupHint());
    }
    else
    {
        current = {L"Test.exe"};
        activeBucket = nullptr;
        counts().k = 25;
        counts().l = 5;
        activeMinute->hits[65] = 3;
        trayOnly = taskBenchmark || wcsstr(args, L"tray") != nullptr;
        if (wcsstr(args, L"strip"))
            mode = 2;
        if (wcsstr(args, L"panel"))
            expanded = pinned = true;
        layout();
        if (wcsstr(args, L"check"))
        {
            Widget::skipMotion = true;
            auto width = []() {
                RECT r;
                GetWindowRect(wnd, &r);
                return r.right - r.left;
            };
            auto click = []() {
                SendMessageW(wnd, WM_LBUTTONDOWN, 0, MAKELPARAM(2, 10));
                SendMessageW(wnd, WM_LBUTTONUP, 0, MAKELPARAM(2, 10));
            };
            for (int side : {-1, 1})
            {
                axis = side;
                mode = 2;
                pinned = expanded = false;
                layout();
                RECT r;
                GetWindowRect(wnd, &r);
                auto a = work();
                if (width() != px(6) || (side == 1 ? r.right != a.right : r.left != a.left))
                    return 21;
                click();
                if (!pinned || width() != px(300))
                    return 22;
                SendMessageW(wnd, WM_MOUSEWHEEL, MAKEWPARAM(0, -120), 0);
                if (page != 1)
                    return 23;
                page = 0;
                pinned = expanded = false;
                layout();
                SendMessageW(wnd, WM_TIMER, 3, 0);
                if (!expanded)
                    return 24;
                SendMessageW(wnd, WM_TIMER, 4, 0);
                if (expanded || width() != px(6))
                    return 25;
            }
            mode = 1;
            layout();
            if (width() != px(76))
                return 26;
            mode = 0;
            layout();
            if (width() != px(302))
                return 27;
            if (!flush())
                return 28;
            PostMessageW(wnd, WM_CLOSE, 0, 0);
        }
        SetTimer(wnd, 5, 100000, [](HWND h, UINT, UINT_PTR, DWORD) { PostMessageW(h, WM_CLOSE, 0, 0); });
    }
    MSG msg;
    while (GetMessageW(&msg, nullptr, 0, 0) > 0)
    {
        TranslateMessage(&msg);
        DispatchMessageW(&msg);
    }
    if (hook)
        UnhookWinEvent(hook);
    if (power)
        UnregisterPowerSettingNotification(power);
    if (!testing)
    {
        WTSUnRegisterSessionNotification(wnd);
        Shell_NotifyIconW(NIM_DELETE, &ni);
    }
    if (needsFlush())
        flush();
    event(L"停止监控");
    sqlite3_close(db);
    if (query)
        PdhCloseQuery(query);
    return 0;
}
