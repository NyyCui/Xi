#define UNICODE
#define _UNICODE
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <winsqlite/winsqlite3.h>
#include <pdh.h>
#include <map>
#include <string>
#include <vector>
#include <algorithm>
#include <cmath>
#include <cstdio>
#include <ctime>
#include "../Core/cpu_external.h"
using namespace std;
struct { bool low = false; } cfg;
struct { int ac = 1; } perf;
bool testing = true;
bool inactive() { return false; }
int enhanced = -1, source = -1;
int opt(const wchar_t *key, int fallback = 0)
{
    if (!wcscmp(key, L"EnhancedTemp") && enhanced >= 0) return enhanced;
    if (!wcscmp(key, L"CpuTempSource") && source >= 0) return source;
    return fallback;
}
int warnings = 0, events = 0;
wstring lastEvent, lastNotice;
void event(const wchar_t *s) { ++events; lastEvent = s; }
void notify(const wchar_t *s) { ++warnings; lastNotice = s; }
#include "../Core/sensors.h"
#define CHECK(test) do { if (!(test)) { fprintf(stderr, "FAIL line %d\n", __LINE__); return 1; } } while (false)

int main(int argc, char **argv)
{
    using namespace sensors;
    if (argc == 2 && !strcmp(argv[1], "--sensor-query")) return query(true, xiTemp::Automatic, nullptr, true);
    if (argc == 2 && !strcmp(argv[1], "--sensor-live")) return query(false);
    if (argc == 2 && !strcmp(argv[1], "--sensor-stream"))
    {
        if (GetEnvironmentVariableW(L"XI_FIXTURE_TIMEOUT", nullptr, 0)) { Sleep(10000); return 1; }
        return stream();
    }
    configure(8, 2);
    CHECK(cpuMode == xiTemp::Skip && wantGpuTemp); // GPU-only
    configure(8, 1);
    CHECK(cpuMode == xiTemp::Automatic && !wantGpuTemp); // CPU-only
    source = 1;
    configure(8);
    CHECK(cpuMode == 0 && wantGpuTemp); // HWiNFO-only
    auto previousGeneration = generation;
    configure(8, 1);
    CHECK(cpuMode == 0 && !wantGpuTemp && generation != previousGeneration);
    configure(8);
    CHECK(cpuMode == 0 && wantGpuTemp);
    source = 2;
    configure(8);
    CHECK(cpuMode == (xiTemp::amdCpu() ? xiTemp::AdlOnly : xiTemp::Automatic));
    source = -1;
    enhanced = 0;
    configure(8);
    CHECK(cpuMode == xiTemp::AutoShared);
    source = 0;
    configure(8);
    CHECK(cpuMode == xiTemp::Automatic);
    source = enhanced = -1;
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
    // Cross-provider precedence and explicit selection are independent of
    // the hardware and optional monitoring programs installed on the host.
    {
        int calls = 0;
        auto ct = [&] { calls += 1; return 49; };
        auto ai = [&] { calls += 10; return 63; };
        auto extra = [&](int mode) { calls += 100; return xiTemp::Result{78,xiTemp::Ready,xiTemp::Libre}; };
        auto missing = [] { return -1; };
        auto r = chooseCpu(xiTemp::AutoShared,64,ct,ai,extra);
        CHECK(r.source == xiTemp::HwInfo && r.cpu == 64 && !calls);
        r = chooseCpu(xiTemp::Automatic,-1,ct,ai,extra);
        CHECK(r.source == xiTemp::CoreTemp && r.cpu == 49 && calls == 1);
        r = chooseCpu(xiTemp::AutoShared,-1,missing,ai,extra);
        CHECK(r.source == xiTemp::Aida && r.cpu == 63 && calls == 11);
        r = chooseCpu(xiTemp::HwOnly,-1,ct,ai,extra);
        CHECK(!r.source && r.cpu == -1 && calls == 11);
        r = chooseCpu(xiTemp::CoreOnly,77,missing,ai,extra);
        CHECK(!r.source && r.cpu == -1 && calls == 11);
        r = chooseCpu(xiTemp::LibreOnly,70,ct,ai,extra);
        CHECK(r.source == xiTemp::Libre && r.cpu == 78 && calls == 111);
        r = chooseCpu(xiTemp::OpenOnly,70,ct,ai,extra);
        CHECK(!r.source && r.cpu == -1 && calls == 211);
        r = chooseCpu(xiTemp::Skip,70,ct,ai,extra);
        CHECK(!r.source && r.cpu == -1 && calls == 211);
        CHECK(!xiTemp::valid({73,xiTemp::Ready,xiTemp::Amd},xiTemp::AutoShared));
        for (int id=3; id<=6; ++id)
            CHECK(xiTemp::modeFor(id,false)==id && xiTemp::modeFor(id,true)==id);
        CHECK(xiTemp::modeFor(0,false)==xiTemp::Automatic && xiTemp::modeFor(0,true)==xiTemp::Automatic);
        CHECK(xiTemp::modeFor(2,false)==xiTemp::Automatic && xiTemp::modeFor(2,true)==xiTemp::AdlOnly);
        CHECK(xiTemp::modeFor(7,false)==xiTemp::AutoShared && xiTemp::modeFor(7,true)==xiTemp::AutoShared);
        for (int id : {xiTemp::Hp, xiTemp::Dell})
        {
            auto oem = [id](int) { return xiTemp::Result{58,xiTemp::Ready,id}; };
            CHECK(chooseCpu(xiTemp::Automatic,-1,missing,missing,oem).source == id);
            for (auto m : {xiTemp::AutoShared,xiTemp::OpenOnly,xiTemp::LibreOnly,xiTemp::AdlOnly})
                CHECK(chooseCpu(m,-1,missing,missing,oem).cpu == -1);
        }
        struct Driver
        {
            int calls = 0;
            xiTemp::Result result{-1, xiTemp::Missing};
            xiTemp::Result read() { ++calls; return result; }
        } driver;
        int probes = 0;
        auto provider = [&](int id, bool platform) {
            ++probes;
            return id == 0 && platform ? xiExternal::Reading{51, xiTemp::Dell} : xiExternal::Reading{};
        };
        CHECK(probeCpu(xiTemp::Automatic,false,driver,provider).source == xiTemp::Dell);
        CHECK(probeCpu(xiTemp::AdlOnly,false,driver,provider).cpu == -1);
        CHECK(driver.calls == 0 && probes == 1);
        CHECK(probeCpu(xiTemp::Automatic,true,driver,provider).source == xiTemp::Dell);
        CHECK(probeCpu(xiTemp::AutoShared,true,driver,provider).cpu == -1);
        CHECK(driver.calls == 1 && probes == 3);
        driver.result = {65,xiTemp::Ready,xiTemp::Amd};
        CHECK(probeCpu(xiTemp::Automatic,true,driver,provider).cpu == 65);
        CHECK(driver.calls == 2 && probes == 3);
        puts("PASS automatic CPU selection, OEM routing, source pinning, GPU-only and shared-only");
    }
    {
        using xiShared::aidaCpu;
        const string cores = "<temp><id>TCC-1-1</id><value>53.9</value></temp>"
                             "<temp><id>TCC-1-2</id><value>71</value></temp>";
        CHECK(aidaCpu(cores)==71);
        HANDLE map = CreateFileMappingW(INVALID_HANDLE_VALUE,nullptr,PAGE_READWRITE,0,4096,nullptr);
        CHECK(map);
        auto view = static_cast<char *>(MapViewOfFile(map,FILE_MAP_WRITE,0,0,0));
        CHECK(view);
        memcpy(view,cores.c_str(),cores.size()+1);
        CHECK(xiShared::readAida(map)==71);
        UnmapViewOfFile(view);
        CHECK(xiShared::readAida(nullptr)==-1);
        CHECK(aidaCpu(cores+"<temp><id>TCPUPKG</id><label>CPU Package</label><value>63</value></temp>")==63);
        CHECK(aidaCpu("<temp><id>TCPU</id><value>50</value></temp><temp><id>TC0</id><value>91</value></temp>")==-1);
        for (string x : {"140","NaN","-1","35F","","1e2","9.5.7"})
            CHECK(aidaCpu("<temp><id>TCPUPKG</id><value>"+x+"</value></temp>")==-1);
        CHECK(aidaCpu(cores+"<temp><id>TCPUPKG</id><value>80</value>")==-1);
        puts("PASS AIDA64 package/core ranking, partial and invalid XML, no motherboard readings");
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
        xiTemp::worker.stop();
        CHECK(source == -1 && enhanced == -1);
        configure(8, 1);
        CHECK(cpuMode == xiTemp::Automatic);
        historyEnabled = true;
        tick();
        for (int i = 0; i < 120 && InterlockedCompareExchange(&job.state, 0, 0) == 1; ++i) Sleep(50);
        tick();
        CHECK(latest.cpuSource == 2 && latest.cpuTemp > 0 && pending.size() == 1 && latest.cpuTemp == pending.begin()->second.cpu);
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
    strcpy_s(f.r.unit, "C");
    strcpy_s(f.r.original, "Core 12");
    CHECK(decodeShared(bytes, sizeof(f), 1000, v) && v.cpuTemp == 69);
    v = {};
    strcpy_s(f.r.original, "Core 0 Distance to TjMAX");
    CHECK(decodeShared(bytes, sizeof(f), 1000, v) && v.cpuTemp == -1);
    strcpy_s(f.s.original, "GPU [#1]: Example");
    strcpy_s(f.r.original, "GPU Temperature");
    CHECK(decodeShared(bytes, sizeof(f), 1000, v) && v.gpuTemp == 69 && v.gpuSource == 3);
    v.gpuSource = 1; v.gpuVendor = 0x8086; v.gpuTemp = 45;
    CHECK(decodeShared(bytes, sizeof(f), 1000, v, true) && v.gpuTemp == 45 && v.gpuSource == 1 && v.gpuVendor == 0x8086);
    f.r.type = 3;
    strcpy_s(f.r.original, "GPU Fan"); strcpy_s(f.r.unit,"RPM");
    CHECK(decodeShared(bytes, sizeof(f), 1000, v, true) && v.fan == -1);
    v = {};
    strcpy_s(f.s.original, "CPU [#0]: Intel");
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
    record(v, 1000, true);
    v.gpuTemp = 66;
    record(v, 1015, false);
    CHECK(pending.size() == 1 && pending.begin()->second.gpu == 88 && pending.begin()->second.disk == -1);
    CHECK(!sqlite3_exec(db, "BEGIN", nullptr, nullptr, nullptr) && write(db));
    CHECK(!sqlite3_exec(db, "ROLLBACK", nullptr, nullptr, nullptr));
    // A retry on the next day must preserve the original peak and NULLs.
    Sample next;
    next.cpuTemp = 55;
    record(next, 86400, false);
    CHECK(pending.size() == 2 && write(db));
    committed();
    CHECK(pending.empty());
    next.cpuTemp = 51;
    next.diskTemp = 44;
    record(next, 86400, true);
    CHECK(write(db));
    committed();
    sqlite3_stmt *st = nullptr;
    CHECK(!sqlite3_prepare_v2(db, "SELECT cpu,gpu,disk FROM thermal WHERE t=1015", -1, &st, nullptr));
    CHECK(sqlite3_step(st) == SQLITE_ROW && sqlite3_column_int(st,0) == 69 && sqlite3_column_int(st,1) == 88 &&
          sqlite3_column_type(st,2) == SQLITE_NULL);
    sqlite3_finalize(st);
    CHECK(!sqlite3_prepare_v2(db, "SELECT cpu,gpu,disk FROM thermal WHERE t=86400", -1, &st, nullptr));
    CHECK(sqlite3_step(st) == SQLITE_ROW && sqlite3_column_int(st,0) == 55 && sqlite3_column_type(st,1) == SQLITE_NULL &&
          sqlite3_column_int(st,2) == 44);
    sqlite3_finalize(st);
    CHECK(!sqlite3_close(db));
    alertEnabled = true;
    v.cpuTemp = 84;
    checkAlert(v, 10);
    CHECK(warnings == 0);
    v.cpuTemp = 85;
    checkAlert(v, 11); checkAlert(v, 12);
    CHECK(warnings == 1 && events == 1);
    CHECK(lastEvent == lastNotice && lastEvent.find(L"CPU 85°C") != wstring::npos);
    const auto savedEvent = lastEvent;
    XiText::selectLanguage(2);
    checkAlert(v, 900011);
    CHECK(warnings == 2 && events == 2);
    CHECK(lastEvent == savedEvent && lastNotice.starts_with(L"High temperature"));
    v.diskTemp = 90;
    checkAlert(v, 1800011);
    CHECK(lastEvent.find(L"磁盘 90°C") != wstring::npos && lastNotice.find(L"Disk at 90°C") != wstring::npos);
    puts("PASS sensor bounds, units, alert cooldown, peak history and rollback");
    return 0;
}
