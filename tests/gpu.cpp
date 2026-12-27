#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <winternl.h>
#include <d3dkmthk.h>
#include <climits>
#include <cstdlib>
#include <cstdio>
#include <initializer_list>

struct Sample
{
    int gpuTemp = -1, gpuSource = 0, gpuVendor = 0;
    int fan = -1, gpuPowerTenths = -1, capacityMB = -1;
};
#include "../Core/gpu_temperature.h"
#define CHECK(test) do { if (!(test)) { fprintf(stderr, "GPU check failed at line %d\n", __LINE__); return 1; } } while (false)

int main(int argc, char **argv)
{
    using namespace gpuSensor;
    Reading primary;
    D3DKMT_ADAPTER_PERFDATA sensor{};
    sensor.Temperature = 645;
    sensor.Power = 525;
    sensor.FanRPM = 1300;
    decode(primary,sensor,true);
    CHECK(primary.temperature == 65 && primary.power == 525 && primary.fan == 1300 && primary.source == 1);
    Reading other;
    sensor.Temperature = 604;
    decode(other,sensor,false);
    CHECK(other.temperature == 60 && other.source == 2);
    for (unsigned n : {0u, 9u, 1351u, UINT_MAX})
    {
        Reading bad;
        sensor.Temperature = n;
        sensor.Power = 3000;
        sensor.FanRPM = 31000;
        decode(bad,sensor,false);
        CHECK(bad.temperature == -1 && bad.source == 0 && bad.fan == -1 && bad.power == -1);
    }
    static int fakeGpu;
    NvApi api{
        [](const char *pci, void **device) {
            if (strcmp(pci,"00000000:0D:1A.0")) return 1;
            *device = &fakeGpu;
            return 0;
        },
        [](void *device, NvTemperature *temp) {
            if (device != &fakeGpu || temp->version != 0x100000c || temp->sensor != 0) return 1;
            temp->degrees = 74;
            return 0;
        },
        [](void *device, unsigned sensor, unsigned *degrees) {
            if (device != &fakeGpu || sensor != 0) return 1;
            *degrees = 65;
            return 0;
        }
    };
    CHECK(api.read({13,26,0}) == 74);
    CHECK(api.read({13,26,1}) == -1 && api.read({14,26,0}) == -1);
    api.current = nullptr;
    CHECK(api.read({13,26,0}) == 65);
    api.legacy = nullptr;
    CHECK(api.read({13,26,0}) == -1);
    puts("PASS NVML PCI address, sensor version, legacy API and missing readings");
    Sample s;
    LUID id{};
    Choice c;
    CHECK(!c.apply(s,id));
    primary.valid = true;
    primary.id = {64,0};
    primary.vendor = 0x8086;
    primary.capacity = 1024;
    c.best = primary;
    c.fallback.valid = true;
    c.fallback.id = {9001,42};
    c.fallback.vendor = nvidia;
    c.fallback.capacity = 12288;
    c.address = {3,0,0};
    int calls = 0;
    auto probe = [&](const auto &bus) { ++calls; return bus.BusNumber == 3 ? 82 : -1; };
    c.complete(true,probe);
    CHECK(calls == 0 && c.apply(s,id) && same(id,primary.id) && s.gpuTemp == 65 && s.gpuVendor == 0x8086);
    c.best.temperature = -1;
    c.best.source = 0;
    c.complete(false,probe);
    CHECK(calls == 0 && c.apply(s,id) && s.gpuSource == 0 && s.gpuVendor == 0);
    c.fallback.vendor = 0x1002;
    c.complete(true,probe);
    CHECK(calls == 0 && c.apply(s,id) && same(id,primary.id));
    c.fallback.vendor = nvidia;
    c.complete(true,[](auto) { return 256; });
    CHECK(c.apply(s,id) && same(id,primary.id) && s.capacityMB == 1024);
    c.complete(true,probe);
    CHECK(calls == 1 && c.apply(s,id) && same(id,c.fallback.id) && s.gpuTemp == 82 && s.gpuSource == 4);
    CHECK(s.capacityMB == 12288 && s.fan == -1 && s.gpuPowerTenths == -1 && s.gpuVendor == nvidia);
    puts("PASS GPU units, primary/secondary identity, fallback, manual-only NVML and rejected samples");
    if (argc == 2 && !strcmp(argv[1],"--probe"))
    {
        for (int i = 0; i < 2; ++i)
        {
            Choice trial;
            bool manual = i != 0;
            trial.attached(true,true,true,manual);
            if (trial.best.temperature < 0) trial.attached(false,true,true,manual);
            if (manual && trial.best.temperature < 0)
            {
                trial.allAdapters(true);
                trial.complete(true,nvml);
            }
            Sample value;
            if (!trial.apply(value,id)) puts("No display adapter");
            else printf("manual=%d source=%d vendor=%04X GPU=%d C, VRAM=%d MiB\n",
                i,value.gpuSource,value.gpuVendor,value.gpuTemp,value.capacityMB);
        }
    }
    return 0;
}
