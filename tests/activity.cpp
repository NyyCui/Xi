// Standalone deterministic tests. No live processes, registration or trace sessions.
#define UNICODE
#define _UNICODE
#define NOMINMAX
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <winsqlite/winsqlite3.h>
#include <vector>
#include <string>
#include <ctime>
#include <algorithm>
#include <cstdio>
#include <stdexcept>
using namespace std;
using W = wstring;
using U = unsigned long long;
bool paused, testing, quitting;
struct
{
    bool apps = true;
} cfg;
struct
{
    int cpu;
} perf;
sqlite3 *db;
int day;
W ini;
int opt(const wchar_t *k, int d = 0)
{
    return GetPrivateProfileIntW(L"Xi", k, d, ini.c_str());
}
void save(const wchar_t *k, int n)
{
    WritePrivateProfileStringW(L"Xi", k, to_wstring(n).c_str(), ini.c_str());
}
vector<W> notices, events;
void notify(const wchar_t *x)
{
    notices.emplace_back(x);
}
void event(const wchar_t *x)
{
    events.emplace_back(x);
}
static ULONGLONG sampleClock;
#define GetTickCount64() sampleClock
#include "../Core/activity_extras.h"
#undef GetTickCount64
#include "../Core/traffic_sample.h"
void check(bool ok, const char *label)
{
    if (!ok)
        throw runtime_error(label);
}
int main()
{
    wchar_t temp[MAX_PATH]{}, file[MAX_PATH]{};
    auto n = GetTempPathW(MAX_PATH, temp);
    if (!n || n >= MAX_PATH || !GetTempFileNameW(temp, L"xif", 0, file))
        return 2;
    ini = file;
    int rc = 0;
    try
    {
        check(sqlite3_open(":memory:", &db) == SQLITE_OK, "db");
        SYSTEMTIME t;
        GetLocalTime(&t);
        day = t.wYear * 10000 + t.wMonth * 100 + t.wDay;
        W key(64, L'A');
        // UTF-8 hex: 汐, Xi.exe, XiCenter.exe.
        check(WritePrivateProfileStringW(L"DailyLimits", key.c_str(),
                                         L"30|E6B190|433A2F58692E657865|586943656E7465722E657865", ini.c_str()),
              "write test rule");
        extrasConfigure();
        check(Activity::rules.size() == 1 && Activity::rules[0].title == L"汐", "parse unicode");
        auto exec = [](const char *sql) {
            check(sqlite3_exec(db, sql, nullptr, nullptr, nullptr) == SQLITE_OK, "sql");
        };
        exec("CREATE TABLE process_image(id INTEGER PRIMARY KEY,path TEXT);INSERT INTO process_image "
             "VALUES(1,'C:/Xi.exe'),(2,'D:/Xi.exe');CREATE TABLE usage(t INTEGER,app TEXT,ms INTEGER,image_id INTEGER);"
             "INSERT INTO usage "
             "VALUES(strftime('%s','now'),'Xi.exe',1500000,1),(strftime('%s','now'),'Xi.exe',600000,2),"
             "(strftime('%s','now')-172800,'Xi.exe',600000,1),"
             "(strftime('%s','now')+172800,'Xi.exe',600000,1),"
             "(strftime('%s','now'),'Other.exe',500000,NULL);");
        sampleClock = 1000;
        extrasFlush();
        check(Activity::rules[0].used == 1500000 && notices.empty(), "civil-day boundary");
        exec("INSERT INTO usage VALUES(strftime('%s','now'),'xicenter.EXE',300000,NULL);");
        sampleClock += 60000;
        extrasFlush();
        check(notices.size() == 1, "combined daily reminder");
        extrasConfigure();
        sampleClock += 60000;
        extrasFlush();
        check(notices.size() == 1, "restart suppression");
        cfg.apps = false;
        extrasConfigure();
        check(Activity::rules.empty(), "disabled");
        perf.cpu = 97;
        for (int j = 0; j < 50; j++)
        {
            sampleClock += 5000;
            extrasTick();
        }
        check(events.size() == 1 && notices.size() == 1, "sustained CPU");
        XiText::selectLanguage(2);
        Activity::highNotice = true;
        sampleClock += 120000;
        for (int j = 0; j < 36; j++)
        {
            sampleClock += 5000;
            extrasTick();
        }
        check(events.size() == 1, "ignore pause");
        sampleClock += 5000;
        extrasTick();
        check(events.size() == 2, "new high interval");
        check(events[0] == events[1] && notices.back().starts_with(L"High CPU usage"), "localized notice, stable event data");
        auto data = make_unique<TrafficSample::Stats>();
        EVENT_RECORD e{};
        e.UserContext = data.get();
        e.EventHeader.ProviderId = TrafficSample::provider;
        ULONG fields[]{8, 12345};
        e.UserData = fields;
        e.UserDataLength = sizeof(fields);
        for (USHORT id : {10, 11, 26, 27, 42, 43, 58, 59, 12, 28})
        {
            e.EventHeader.EventDescriptor.Id = id;
            TrafficSample::Stats::count(&e);
        }
        e.UserDataLength = 4;
        e.EventHeader.EventDescriptor.Id = 10;
        TrafficSample::Stats::count(&e);
        check(data->table[2].sent == 49380 && data->table[2].received == 49380, "network event filtering");
        puts("PASS civil-day limit, app grouping, restart suppression, pause, CPU episodes, TCP/UDP byte accounting");
    }
    catch (const exception &ex)
    {
        puts(ex.what());
        rc = 1;
    }
    if (db)
        sqlite3_close(db);
    DeleteFileW(file);
    return rc;
}
