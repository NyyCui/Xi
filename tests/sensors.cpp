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
int opt(const wchar_t *, int fallback = 0) { return fallback; }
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
