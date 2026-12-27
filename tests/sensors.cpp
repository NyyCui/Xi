#define UNICODE
#define _UNICODE
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <winsqlite/winsqlite3.h>
#include <pdh.h>
#include <map>
#include <vector>
#include <algorithm>
#include <cmath>
#include <cstdio>
#include <ctime>
using namespace std;
struct { bool low = false; } cfg;
struct { int ac = 1; } perf;
bool testing = true;
bool inactive() { return false; }
bool enhanced = false;
int source = 0;
int opt(const wchar_t *key, int fallback = 0)
{
    if (!wcscmp(key, L"EnhancedTemp")) return enhanced;
    if (!wcscmp(key, L"TempSource")) return source;
    return fallback;
}
int warnings = 0, events = 0;
void event(const wchar_t *) { ++events; }
void notify(const wchar_t *) { ++warnings; }
#include "../Core/sensors.h"
#define CHECK(test) do { if (!(test)) { fprintf(stderr, "FAIL line %d\n", __LINE__); return 1; } } while (false)

int main(int argc, char **argv)
{
    using namespace sensors;
    if (argc == 2 && !strcmp(argv[1], "--sensor-query")) return query();
    if (argc == 2 && !strcmp(argv[1], "--sensor-live")) return query(false);
    if (argc == 2 && !strcmp(argv[1], "--sensor-stream"))
    {
        if (GetEnvironmentVariableW(L"XI_FIXTURE_TIMEOUT", nullptr, 0)) { Sleep(10000); return 1; }
        return stream();
    }
    enhanced = true;
    configure(8, 2);
    CHECK(cpuMode == 0); // GPU-only
    configure(8, 1);
    CHECK(cpuMode == 1);
    source = 1;
    configure(8);
    CHECK(cpuMode == 0); // HWiNFO-only
    source = 2;
    configure(8);
    CHECK(cpuMode == 2);
    enhanced = false;
    configure(8);
    CHECK(cpuMode == 0);
    if (argc == 2 && !strcmp(argv[1], "--test-timeout"))
    {
        CHECK(SetEnvironmentVariableW(L"XI_FIXTURE_TIMEOUT", L"1"));
        CHECK(xiTemp::worker.read().status == xiTemp::Timeout);
        auto after = GetTickCount64();
        CHECK(xiTemp::worker.read().status == xiTemp::Timeout);
        CHECK(GetTickCount64() - after < 500);
        xiTemp::worker.stop();
        puts("PASS driver timeout, isolated termination and cooldown");
        return 0;
    }
    xiTemp::Log log{};
    log.sensors[28] = {1, 49};
    log.sensors[29] = {1, 50};
    CHECK(xiTemp::decode(log).status == xiTemp::Unsupported);
    log.sensors[32] = {1, 0};
    CHECK(xiTemp::decode(log).cpu < 0);
    log.sensors[32] = {1, 255};
    CHECK(xiTemp::decode(log).cpu < 0);
    log.sensors[32] = {1, 72};
    CHECK(xiTemp::decode(log).cpu == 72);
    Sample sharedCpu;
    sharedCpu.cpuTemp = 54;
    resolveCpu(sharedCpu, 1);
    CHECK(sharedCpu.cpuSource == 1 && sharedCpu.cpuTemp == 54);
    if (argc == 2 && !strcmp(argv[1], "--test-adl"))
    {
        for (int i = 0; i < 5; ++i)
        {
            Sample v;
            resolveCpu(v, 2);
            printf("AMD CPU %d C, source %d status %d\n", v.cpuTemp, v.cpuSource, v.sensorStatus);
            CHECK(v.cpuSource == 2 && v.cpuTemp > 0);
            Sleep(500);
        }
        benchmark = true;
        enhanced = true;
        configure(8, 1);
        historyEnabled = true;
        tick();
        for (int i = 0; i < 120 && InterlockedCompareExchange(&job.state, 0, 0) == 1; ++i) Sleep(50);
        tick();
        CHECK(latest.cpuSource == 2 && latest.cpuTemp > 0 && latest.cpuTemp == pending.cpu);
        sqlite3 *memory = nullptr;
        CHECK(!sqlite3_open(":memory:", &memory) && schema(memory) && write(memory));
        sqlite3_stmt *check = nullptr;
        CHECK(!sqlite3_prepare_v2(memory, "SELECT cpu FROM thermal", -1, &check, nullptr));
        CHECK(sqlite3_step(check) == SQLITE_ROW && sqlite3_column_int(check, 0) == latest.cpuTemp);
        sqlite3_finalize(check);
        sqlite3_close(memory);
        configure(0);
        tick();
        CHECK(latest.cpuTemp < 0 && job.state == 0);
        puts("PASS taskbar sensor, historical CPU peak and stop");
        return 0;
    }
    configure(0); tick();
    CHECK(job.state == 0 && !historyEnabled && !alertEnabled);
    configure(12); tick();
    CHECK(job.state == 0);
    struct Fixture { SharedHead h{}; SensorName s{}; SensorValue r{}; };
    Fixture f;
    f.h = {0x53695748, 2, 1, 1000, offsetof(Fixture, s), sizeof(f.s), 1, offsetof(Fixture, r), sizeof(f.r), 1};
    auto bytes = reinterpret_cast<const BYTE *>(&f);
    strcpy_s(f.s.original, "CPU [#0]: Test");
    strcpy_s(f.r.original, "CPU Package");
    strcpy_s(f.r.unit, "\xb0" "C");
    f.r.type = 1; f.r.value = 68.5;
    Sample v;
    CHECK(decodeShared(bytes, sizeof(f), 1002, v) && v.cpuTemp == 69);
    CHECK(!decodeShared(bytes, sizeof(f), 1110, v));
    CHECK(!decodeShared(bytes, sizeof(f) - 1, 1000, v));
    f.h.readingCount = UINT_MAX;
    CHECK(!decodeShared(bytes, sizeof(f), 1000, v));
    f.h.readingCount = 1;
    v = {};
    strcpy_s(f.s.original, "ACPI");
    CHECK(decodeShared(bytes, sizeof(f), 1000, v) && v.cpuTemp == -1);
    strcpy_s(f.s.original, "CPU [#0]: Test");
    strcpy_s(f.r.unit, "F");
    CHECK(decodeShared(bytes, sizeof(f), 1000, v) && v.cpuTemp == -1);
    f.r.type = 5;
    strcpy_s(f.r.original, "CPU Package Power");
    strcpy_s(f.r.unit, "W");
    CHECK(decodeShared(bytes, sizeof(f), 1000, v) && v.cpuWatts == 69);

    struct Device { STORAGE_PROTOCOL_DATA_DESCRIPTOR meta{}; NVME_HEALTH_INFO_LOG log{}; } device;
    device.meta.Version = device.meta.Size = sizeof(device.meta);
    auto &p = device.meta.ProtocolSpecificData;
    p.ProtocolType = ProtocolTypeNvme;
    p.DataType = NVMeDataTypeLogPage;
    p.ProtocolDataOffset = sizeof(p);
    p.ProtocolDataLength = sizeof(device.log);
    device.log.PercentageUsed = 105;
    device.log.Temperature[0] = 64;
    device.log.Temperature[1] = 1;
    device.log.CriticalWarning.AsUchar = 4;
    Disk disk;
    auto response = reinterpret_cast<const BYTE *>(&device);
    CHECK(nvmeLog(response, sizeof(device), disk));
    CHECK(disk.temperature == 47 && disk.wear == 105 && disk.warning == 4);
    p.ProtocolDataOffset = UINT_MAX;
    CHECK(!nvmeLog(response, sizeof(device), disk));

    sqlite3 *db = nullptr;
    CHECK(sqlite3_open(":memory:", &db) == SQLITE_OK && schema(db) && schema(db));
    historyEnabled = true;
    v.cpuTemp = 69;
    v.gpuTemp = 88;
    pending.add(v, 1000, true);
    v.gpuTemp = 66;
    pending.add(v, 1015, false);
    CHECK(pending.gpu == 88 && pending.disk == -1);
    CHECK(!sqlite3_exec(db, "BEGIN", nullptr, nullptr, nullptr) && write(db));
    CHECK(!sqlite3_exec(db, "ROLLBACK", nullptr, nullptr, nullptr) && write(db));
    committed();
    CHECK(!pending.stamp);
    sqlite3_stmt *st = nullptr;
    CHECK(!sqlite3_prepare_v2(db, "SELECT cpu,gpu,disk FROM thermal WHERE t=1015", -1, &st, nullptr));
    CHECK(sqlite3_step(st) == SQLITE_ROW && sqlite3_column_int(st,0) == 69 && sqlite3_column_int(st,1) == 88 &&
          sqlite3_column_type(st,2) == SQLITE_NULL);
    sqlite3_finalize(st);
    sqlite3_close(db);
    alertEnabled = true;
    v.cpuTemp = 84;
    checkAlert(v, 10);
    CHECK(warnings == 0);
    v.cpuTemp = 85;
    checkAlert(v, 11); checkAlert(v, 12);
    CHECK(warnings == 1 && events == 1);
    checkAlert(v, 900011);
    CHECK(warnings == 2 && events == 2);
    puts("PASS sensor bounds, units, alert cooldown, peak history and rollback");
    return 0;
}
