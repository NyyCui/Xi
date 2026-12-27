// Compile as a console program with the same link libraries as Xi.exe.
// This test never invokes the monitoring entry point. The DB is in memory.
// Test-only API boundary. No keyboard device, input hooks or messages to
// other windows. All button data is synthetic and stays in this process.
#define UNICODE
#define _UNICODE
#define NOMINMAX
#define WIN32_LEAN_AND_MEAN
#include <winsock2.h>
#include <windows.h>

static RAWINPUT fixturePacket{};
static UINT fixtureInput(HRAWINPUT handle, UINT command, LPVOID data, PUINT size, UINT headerSize)
{
    if (handle || command != RID_INPUT || headerSize != sizeof(RAWINPUTHEADER) || !data || *size < sizeof(RAWINPUT))
        return UINT(-1);
    *static_cast<RAWINPUT *>(data) = fixturePacket;
    return sizeof(RAWINPUT);
}
static bool fixtureDay = false;
static void fixtureTime(SYSTEMTIME *now)
{
    if (fixtureDay)
        *now = SYSTEMTIME{2026, 12, 5, 25, 12, 0, 0, 0};
    else
        GetLocalTime(now);
}

static unsigned long long simulatedMs;
static void fixtureClock(FILETIME *t)
{
    if (!fixtureDay) { GetSystemTimeAsFileTime(t); return; }
    ULARGE_INTEGER ft;
    ft.QuadPart = simulatedMs * 10000 + 116444736000000000ULL;
    *t = FILETIME{ft.LowPart, ft.HighPart};
}
#define GetSystemTimeAsFileTime fixtureClock
#define GetRawInputData fixtureInput
#define GetLocalTime fixtureTime
#define GetLastInputInfo(info) FALSE
#define wWinMain XiUnusedMain
#include "../Core/main.cpp"
#undef wWinMain
#undef GetLastInputInfo
#undef GetLocalTime
#undef GetRawInputData
#undef GetSystemTimeAsFileTime
#include <stdexcept>

void check(bool b, const char *message)
{
    if (!b)
        throw runtime_error(message);
}
sqlite3_int64 scalar(const char *query)
{
    sqlite3_stmt *s = nullptr;
    check(sqlite3_prepare_v2(db, query, -1, &s, nullptr) == SQLITE_OK, "fixture query");
    check(sqlite3_step(s) == SQLITE_ROW, "fixture result");
    auto v = sqlite3_column_int64(s, 0);
    sqlite3_finalize(s);
    return v;
}
void heatTest()
{
    testing = true;
    paused = false;
    fixtureDay = true;
    tm date{};
    date.tm_year=126; date.tm_mon=11; date.tm_mday=25; date.tm_isdst=-1;
    const U midnight = U(mktime(&date)) * 1000;
    simulatedMs = midnight + 43200000;
    day = localDay();
    check(sqlite3_open(":memory:", &db) == SQLITE_OK, "heat fixture DB");
    check(sql("CREATE TABLE usage(t,app,ms,k,l,r,mid,wheel,px,entries,image_id);"
              "CREATE TABLE keys(day TEXT,v INTEGER,n INTEGER,PRIMARY KEY(day,v));"),
          "heat fixture tables");

    fixturePacket.header.dwType = RIM_TYPEKEYBOARD;
    auto key = [](USHORT code, USHORT flags = 0) {
        fixturePacket.data.keyboard.VKey = code;
        fixturePacket.data.keyboard.Flags = flags;
        input(0);
    };
    auto refresh = []() { proc(nullptr, flushMsg, 0, 0); };
    auto expect = [](int total, int mapped, const char *message) {
        check(scalar("SELECT coalesce(sum(k),0) FROM usage") == total &&
                  scalar("SELECT coalesce(sum(n),0) FROM keys") == mapped,
              message);
    };

    cfg.keys = true;
    cfg.heat = false;
    key('A');
    key('A'); // held repeat, not a second press
    key('A', RI_KEY_BREAK);
    refresh();
    expect(1, 0, "keyboard count without per-key recording");

    cfg.heat = true;
    key('A');
    key('A');
    refresh();
    expect(2, 1, "first enabled press and held repeat");
    key('A'); // still held across refresh
    key('A', RI_KEY_BREAK);
    key('A');
    key('A', RI_KEY_BREAK);
    key(VK_SPACE);
    key(VK_SPACE, RI_KEY_BREAK);
    key(255); // invalid VK must be ignored
    refresh();
    refresh(); // no double flush
    expect(4, 3, "release, next press, and refresh idempotence");
    check(scalar("SELECT count(*) FROM keys WHERE day='2026-12-25'") == 2 &&
              scalar("SELECT sum(n) FROM keys WHERE day>='2026-12-25' AND day<'2026-12-26' AND v=65") == 2,
          "same day upsert and display date range");

    key(VK_NUMPAD1);
    key(VK_NUMPAD1, RI_KEY_BREAK);
    check(sql("CREATE TRIGGER reject_heat BEFORE INSERT ON keys BEGIN SELECT RAISE(ABORT,'busy'); END;"),
          "heat failure fixture");
    check(!flush(), "heat write failure reported");
    expect(4, 3, "failed heat write rolls back keyboard and heat together");
    check(sql("DROP TRIGGER reject_heat"), "remove heat failure fixture");
    refresh();
    expect(5, 4, "heat recovery exactly once");

    cfg.heat = false;
    key('Z');
    key('Z', RI_KEY_BREAK);
    refresh();
    expect(6, 4, "heat disabled, total continues and history survives");
    cfg.heat = true;
    cfg.keys = false;
    key('Q');
    key('Q', RI_KEY_BREAK);
    refresh();
    expect(6, 4, "keyboard master switch disables both counts");
    cfg.keys = true;
    paused = true;
    key('Q');
    key('Q', RI_KEY_BREAK);
    paused = false;
    refresh();
    expect(6, 4, "paused input ignored");
    simulatedMs = midnight - 200;
    key('P'); key('P',RI_KEY_BREAK);
    // A full disk or I/O error can roll the whole transaction back inside sqlite3_step.
    // No later row may then escape into an implicit transaction before we retry.
    check(sql("CREATE TRIGGER retry BEFORE INSERT ON usage BEGIN SELECT RAISE(ROLLBACK,'busy'); END;") &&
        !flush() && sql("DROP TRIGGER retry"), "midnight rollback");
    expect(6, 4, "automatic rollback must stop the entire write batch");
    simulatedMs = midnight + 300;
    key('N'); key('N',RI_KEY_BREAK);
    addDuration(simulatedMs,500);
    paused = true;
    check(flush() && flush(), "retry over midnight");
    check(scalar("SELECT sum(n) FROM keys WHERE day='2026-12-24' AND v=80")==1 &&
          scalar("SELECT sum(n) FROM keys WHERE day='2026-12-25' AND v=78")==1 &&
          scalar(("SELECT sum(k) FROM usage WHERE t<"+to_string(midnight/1000)).c_str())==1 &&
          scalar(("SELECT sum(ms) FROM usage WHERE t="+to_string(midnight/1000)).c_str())==300 &&
          scalar(("SELECT sum(ms) FROM usage WHERE t="+to_string(midnight/1000-1)).c_str())>=200,
          "usage and heat by event date");
    paused = false;
    puts("PASS midnight duration split and heat retry");

    check(ensureImageSchema() &&
              appheat::schema() && appheat::schema(), "upgrade with existing global heat data");
    check(scalar("SELECT sum(n) FROM keys") == 6 && !scalar("SELECT count(*) FROM app_keys"),
          "no retroactive key attribution");
    auto press = [&](USHORT v) {
        key(v);
        key(v); // auto-repeat
        key(v, RI_KEY_BREAK);
    };
    cfg.apps = true;
    ProcessImage one{L"Browser.exe", 1, 110, L"C:\\Test\\Browser.exe"};
    ProcessImage two{L"Browser.exe", 2, 220, one.path};
    ProcessImage other{L"Browser.exe", 1, 330, L"D:\\Test\\Browser.exe"};
    selectProcess(one);
    press('Z'); // new setting off
    cfg.appHeat = true;
    cfg.apps = false;
    press('Z');
    cfg.apps = true;
    cfg.keys = false;
    press('Z');
    cfg.keys = true;
    cfg.heat = false;
    press('Z');
    cfg.heat = true;
    paused = true;
    press('Z');
    paused = false;
    selectProcess({});
    press('Z');
    check(appheat::pending.empty() && flush() && !scalar("SELECT count(*) FROM app_key_source"),
          "per-app collection is opt-in, requires a known app and respects all switches");
    simulatedMs = midnight - 100;
    selectProcess(one);
    press('A');
    press('A');
    selectProcess(two);
    press('A');
    check(appheat::pending.size() == 1, "same app and day share a fixed-size tally");
    selectProcess(other);
    press('B');
    auto before = scalar("SELECT sum(k) FROM usage");
    auto beforeHeat = scalar("SELECT sum(n) FROM keys");
    check(sql("CREATE TRIGGER reject_app BEFORE INSERT ON app_keys WHEN new.v=66 "
              "BEGIN SELECT RAISE(ABORT,'busy'); END;") && !flush(), "per-app failure");
    check(!scalar("SELECT count(*) FROM app_keys") && !scalar("SELECT count(*) FROM app_key_source") &&
              scalar("SELECT sum(k) FROM usage") == before && scalar("SELECT sum(n) FROM keys") == beforeHeat,
          "atomic recovery across key and usage tables");
    check(sql("DROP TRIGGER reject_app"), "drop per-app failure");
    simulatedMs = midnight + 500;
    selectProcess(one);
    press('A');
    press(VK_SPACE);
    check(flush() && appheat::pending.empty() && flush(), "per-app retry across day boundary");
    check(scalar("SELECT count(*) FROM app_key_source") == 2 && scalar("SELECT sum(n) FROM app_keys") == 6 &&
              scalar("SELECT n FROM app_keys k JOIN app_key_source s ON s.id=k.source_id "
                     "WHERE day='2026-12-24' AND v=65 AND s.path='c:\\test\\browser.exe'") == 3 &&
              scalar("SELECT n FROM app_keys k JOIN app_key_source s ON s.id=k.source_id "
                     "WHERE day='2026-12-24' AND v=66 AND s.path='D:\\Test\\Browser.exe'") == 1 &&
              scalar("SELECT sum(n) FROM app_keys WHERE day='2026-12-25'") == 2,
          "per-day totals, paths, repeated PIDs, idempotent retry");
    selectProcess(two);
    press('A');
    cfg.appHeat = false;
    press('A'); // settings changed halfway through the minute
    check(flush() && scalar("SELECT n FROM app_keys WHERE day='2026-12-25' AND v=65") == 2 &&
              scalar("SELECT sum(n) FROM app_keys") == 7 && scalar("SELECT sum(n) FROM keys") == beforeHeat + 8,
          "same-day update without retroactive collection or loss on disable");
    selectProcess({});
    puts("PASS per-app day totals, independent privacy gates, held keys, path separation and rollback");

    check(sqlite3_close(db) == SQLITE_OK, "heat test statement cleanup");
    db = nullptr;
    fixtureDay = false;
    cfg = {};
    day = 0;
    todayK = todayM = todayMs = 0;
    activeMs = lastAccount = 0;
    puts("PASS synthetic heatmap, privacy switches, held keys, date, refresh, rollback and retry");
}

void run()
{
    testing = true;
    paused = true; // Freeze account() so fixture totals are deterministic.
    check(sqlite3_open(":memory:", &db) == SQLITE_OK, "fixture DB");
    check(sql("CREATE TABLE usage(t,app,ms,k,l,r,mid,wheel,px,entries);"
              "INSERT INTO usage VALUES(1,'Legacy.exe',100,1,0,0,0,0,0,1);"),
          "legacy data");
    check(ensureImageSchema() && ensureImageSchema(), "repeatable upgrade");
    check(scalar("SELECT ms FROM usage WHERE image_id IS NULL") == 100,
          "untouched history");

    ProcessImage a{L"Browser.exe", 12, 133000000000000000ULL, L"C:\\测试\\Browser.exe"};
    ProcessImage b = a;
    b.pid = 23;
    ProcessImage c = a;
    c.born += 1;
    selectProcess(a);
    counts().ms += 70;
    counts().k += 4;
    selectProcess(b);
    counts().l += 2;
    counts().ms += 55;
    selectProcess(a);
    counts().ms += 5;
    selectProcess(c);
    counts().ms += 50;
    check(sql("CREATE TRIGGER block_usage BEFORE INSERT ON usage BEGIN SELECT RAISE(ABORT,'busy'); END;"),
          "test trigger");
    check(sql("CREATE TABLE metrics(t,cpu,ram,rx,tx,rd,wr,free,battery,ac,elapsed);"
              "INSERT INTO metrics VALUES(1,80,40,0,0,0,0,0,-1,1,10)") &&
          ensureMetricSchema() && ensureMetricSchema(), "old schema migration is idempotent");
    auto &minute = pendingMetrics[{59,1,true}];
    minute.stamp = 3599;
    check(sql("CREATE TABLE link(t,duration,connected,wireless,ethernet,peakRx,peakTx)"),"link table");
    minute.elapsed = 4000;
    minute.rx = 310;
    minute.tx = 125;
    minute.wifiBytes = 400;
    minute.ethBytes = 35;
    minute.cpu.add(100,3596);
    minute.cpu.add(12,3598);
    minute.cpu.add(100,3599);
    minute.ram.add(58,3599);
    minute.level.add(-1,3599);
    pendingMetrics[{60,0,false}].stamp = 3601;
    pendingMetrics[{60,0,false}].cpu.add(0,3601);
    check(!flush() && scalar("SELECT COUNT(*) FROM process_image") == 0, "atomic failed flush");
    check(pendingMetrics.size()==2 && scalar("SELECT COUNT(*) FROM metrics")==1,"pending stats on rollback");
    check(paused && needsFlush() && sql("DROP TRIGGER block_usage"), "paused with pending retry");
    proc(nullptr, flushMsg, 0, 0);
    check(!needsFlush(), "retry while paused must leave no outstanding data");
    check(pendingMetrics.empty() && scalar("SELECT count(*) FROM metrics")==3 &&
          scalar("SELECT count(*) FROM metrics WHERE t=3599 AND cpu_sum=212 AND cpu_n=3 AND cpu_min=12 AND cpu_max=100 AND cpu_at=3596 AND ram_n=1 AND battery_n=0")==1 &&
          scalar("SELECT count(*) FROM metrics WHERE t=3601 AND cpu_n=1 AND cpu_max=0 AND ram_n=0")==1 &&
          scalar("SELECT count(*) FROM metrics WHERE t=1 AND cpu_n IS NULL")==1, "sample ranges and hour split");
    check(scalar("SELECT count(*) FROM link WHERE t=3599 AND wireless+ethernet=435 AND duration=4000")==1 &&
          scalar("SELECT count(*) FROM metrics WHERE t=3599 AND rx+tx=435 AND ac=1")==1 &&
          scalar("SELECT count(*) FROM metrics WHERE t=3601 AND rx IS NULL AND tx IS NULL AND ac=0")==1 &&
          scalar("SELECT count(*) FROM link")==1,"network attribution and disabled network");
    puts("PASS metric migration, transient peak, hour split, rollback and retry");
    check(scalar("SELECT COUNT(*) FROM process_image") == 3, "PID and birth identity");
    check(scalar("SELECT SUM(entries) FROM usage WHERE app='Browser.exe'") == 1, "entry count");
    check(scalar("SELECT SUM(ms) FROM usage WHERE app='Browser.exe'") == 180, "duration");
    check(scalar("SELECT SUM(k) FROM usage JOIN process_image ON image_id=id WHERE pid=12") == 4, "keys");
    check(scalar("SELECT SUM(l) FROM usage JOIN process_image ON image_id=id WHERE pid=23") == 2, "clicks");
    counts().ms += 1;
    check(flush() && scalar("SELECT COUNT(*) FROM process_image") == 3, "reuse on next interval");
    cfg.apps = false;
    selectForeground(nullptr);
    counts().k += 1;
    check(flush() && scalar("SELECT COUNT(*) FROM usage WHERE image_id IS NULL AND app='' AND k=1") == 1,
          "no attribution while disabled");

    SnapshotMap groups;
    groups[a.name].append({a, 75, 120, 70, 5});
    groups[b.name].append({b, 65, 10, 20, 4});
    for (int i = 0; i < 10; i++)
    {
        W name = L"Other" + to_wstring(i) + L".exe";
        groups[name].append({{name}, U(100 + i)});
    }
    check(sql("CREATE TABLE replay(t,span_ms,app,pid,cpu,ram,fg,path,reason);") && ensureReplaySchema() &&
          replay::saveRows(replay::selectRows(groups, false), 10, 2000, 0), "snapshot");
    check(scalar("SELECT COUNT(DISTINCT app) FROM replay WHERE t=10") == 10 &&
              scalar("SELECT COUNT(*) FROM replay WHERE t=10") == 11,
          "top names include all instances");
    check(scalar("SELECT SUM(ram) FROM replay WHERE t=10 AND app='Browser.exe'") == 140, "working sets");
    check(scalar("SELECT SUM(cpu_ms) FROM replay WHERE t=10 AND app='Browser.exe'") == 9, "CPU");
    check(scalar("SELECT SUM(rd+wr) FROM replay WHERE t=10 AND app='Browser.exe'") == 220, "I/O");
    check(scalar("SELECT COUNT(*) FROM replay WHERE pid IN (12,23)") == 2,
          "same identifiers");
    check(sqlite3_close(db) == SQLITE_OK, "all statements released");
    db = nullptr;
}
void displayTest()
{
    wchar_t temp[MAX_PATH], scratch[MAX_PATH];
    check(GetTempPathW(MAX_PATH, temp) && GetTempFileNameW(temp, L"XiT", 0, scratch), "test ini");
    ini = scratch;
    SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
    wnd = CreateWindowExW(WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_LAYERED, L"STATIC", L"Xi.DisplayTest", WS_POPUP,
                          0, 0, 1, 1, nullptr, nullptr, GetModuleHandle(nullptr), nullptr);
    check(wnd != nullptr, "test display");
    dpi = GetDpiForWindow(wnd);
    paused = false;
    Widget::skipMotion = true;
    for (int next : {1, 2})
    {
        chooseMenuMode(next);
        check(IsWindowVisible(wnd) && mode == next && !trayOnly, "dock");
        expanded = pinned = true;
        layout(true);
        chooseMenuMode(next);
        check(trayOnly && opt(L"Mode") == 3 && opt(L"LastMode") == next, "toggle to tray");
        check(!IsWindowVisible(wnd) && !Widget::duration && !Widget::canvas.bmp && !expanded && !pinned,
              "no desktop component");
        check(!inactive(), "still collecting");
        // Simulate a fresh launch and another preference update.
        trayOnly = false;
        mode = 0;
        configure();
        configure();
        check(trayOnly && !IsWindowVisible(wnd) && mode == next, "hidden across restart and preference change");
        chooseMenuMode(next);
        check(!trayOnly && IsWindowVisible(wnd) && opt(L"Mode") == next, "tray restore");
        chooseMenuMode(trayMode);
        chooseMenuMode(trayMode);
        check(!trayOnly && mode == next && IsWindowVisible(wnd), "uncheck tray");
        save(L"Mode", 3);
        configure();
        check(trayOnly && !IsWindowVisible(wnd), "settings tray");
        chooseMenuMode(0);
        check(!trayOnly && mode == 0 && IsWindowVisible(wnd), "horizontal restore");
    }
    // Settings unrelated to collection preserve the active input and NIC samples.
    configure();
    prevTick = 1;
    held['A'] = true;
    lastMove = 2;
    MIB_IF_ROW2 nic{};
    nic.InterfaceAndOperStatusFlags.HardwareInterface = 1;
    nic.InterfaceLuid.Value = 42;
    nic.Type = IF_TYPE_IEEE80211;
    nic.OperStatus = IfOperStatusUp;
    U in = 0, out = 0;
    LinkSample link;
    sampleAdapters(&nic, 1, 0, in, out, link);
    save(L"Theme", 2);
    configure();
    check(held['A'] && lastMove == 2 && adapters.size() == 1, "theme retains input and adapter baselines");
    nic.InOctets = 21;
    nic.OutOctets = 7;
    sampleAdapters(&nic, 1, 1000, in, out, link);
    check(in == 21 && out == 7 && link.wifiBytes == 28 && !link.ethBytes, "valid zero traffic baseline");
    nic.InOctets = 0;
    nic.OutOctets = 0;
    sampleAdapters(&nic, 1, 1000, in, out, link);
    check(in == 21 && out == 7, "counter reset cannot underflow");
    sampleAdapters(nullptr, 0, 1000, in, out, link);
    check(adapters.empty(), "unused adapter released");
    nic.InOctets = 400;
    sampleAdapters(&nic, 1, 1000, in, out, link);
    check(in == 21 && out == 7, "returning adapter gets a fresh baseline");
    save(L"Network", 0);
    save(L"Keys", 0);
    save(L"Mouse", 0);
    configure();
    check(!held['A'] && !lastMove && adapters.empty() && wasUp == -1, "disabled input and network reset");

    page = 0;
    auto wheel = [](int n) { proc(wnd, WM_MOUSEWHEEL, MAKEWPARAM(0, n), 0); };
    wheel(-60);
    check(page == 0, "partial wheel");
    wheel(-180);
    check(page == 2, "two wheel notches");
    wheel(240);
    check(page == 0, "two reverse wheel notches");
    wheel(360);
    check(page == 0, "whole wheel cycle");
    dragging = true;
    Widget::pressed = Widget::Body;
    proc(wnd, WM_CAPTURECHANGED, 0, 0);
    check(!dragging && Widget::pressed == -1 && Widget::actual.w == px(302), "cancelled capture");

    // Simulate a three-second pause. Resume must not turn that gap into activity.
    paused = true;
    const auto resumed = GetTickCount64();
    lastAccount = resumed - 3000;
    activeMs = 1000;
    toggleCollection();
    check(!inactive() && lastAccount >= resumed && activeMs == 0, "resume resets activity boundary");
    DestroyWindow(wnd);
    DeleteFileW(scratch);
}

void intervalTest()
{
    prevTick = 0;
    check(beginInterval(100) == 0 && sampleCpu(15, 20, 30) == -1, "prime CPU");
    check(beginInterval(10100) == 10000 && sampleCpu(20, 30, 40) == 75, "normal CPU interval");
    check(sampleCpu(21, 22, 41) == -1, "counter rollback is not a CPU peak");
    check(sampleCpu(0, 0, 0) == -1 && sampleCpu(11, 35, 50) == -1, "failed sample invalidates CPU baseline");
    Activity::since = 90;
    Activity::logged = true;
    replay::previous.tick = 98;
    sensors::latest.cpuTemp = 52;
    sensors::nextSample = 50000;
    adapters[1] = {500, 600, false};
    wasUp = 1;
    check(beginInterval(30100) == 0 && sampleCpu(12, 38, 52) == -1, "resume gap cannot accrue duration");
    check(!Activity::since && !Activity::logged && !replay::previous.tick &&
          sensors::latest.cpuTemp == -1 && !sensors::nextSample && adapters.empty() && wasUp == -1,
          "resume resets alerts, snapshots, sensors and link baselines");
    Activity::since = 30100;
    prevTick = 0;
    check(beginInterval(31000) == 0 && !Activity::since, "short lock breaks sustained CPU interval");
    prevTick = 0;
    puts("PASS CPU counter rollback, missed suspend, restart and short lock");
}

int main(int argc, char **argv)
{
    try
    {
        intervalTest();
        heatTest();
        if (argc == 2 && string(argv[1]) == "--heat-only")
            return 0;
        run();
        displayTest();
        puts("PASS both dock items toggle to tray, no render surface, active counters, restart, restore");
        puts("PASS network baselines, preference reload, wheel, lost capture, short pause and resume");
        puts("PASS migration, same exe, PID reuse, totals, retry, no identity when disabled, snapshot members");
        return 0;
    }
    catch (const exception &ex)
    {
        puts(ex.what());
        return 1;
    }
}
