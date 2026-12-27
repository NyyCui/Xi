#pragma once
// Included in the sensors namespace. Each snapshot belongs to one adapter.
// Only the one-shot sensor helper may look for dormant, render-only devices.
namespace gpuSensor
{
constexpr UINT nvidia = 0x10de;
struct Reading
{
    LUID id{};
    int temperature = -1, fan = -1, power = -1, capacity = -1;
    int vendor = 0, source = 0;
    bool valid = false;
};
inline bool same(LUID a, LUID b)
{
    return a.HighPart == b.HighPart && a.LowPart == b.LowPart;
}
inline void decode(Reading &r, const D3DKMT_ADAPTER_PERFDATA &p, bool primary)
{
    // Windows reports deci-Celsius and tenths of a percentage, not watts.
    if (p.Temperature >= 10 && p.Temperature <= 1350)
    {
        r.temperature = int((p.Temperature + 5) / 10);
        r.source = primary ? 1 : 2;
    }
    if (p.FanRPM && p.FanRPM <= 30000) r.fan = int(p.FanRPM);
    if (p.Power && p.Power <= 2500) r.power = int(p.Power);
}

template<class T> inline bool query(D3DKMT_HANDLE device, KMTQUERYADAPTERINFOTYPE type, T &data)
{
    D3DKMT_QUERYADAPTERINFO request{device, type, &data, sizeof(data)};
    return D3DKMTQueryAdapterInfo(&request) >= 0;
}
inline void close(D3DKMT_HANDLE device)
{
    if (!device) return;
    D3DKMT_CLOSEADAPTER request{device};
    (void)D3DKMTCloseAdapter(&request);
}

// NVML's GPU sensor reports whole degrees. Prefer the versioned API while
// allowing drivers predating nvmlDeviceGetTemperatureV. No NVML redistributable.
struct NvTemperature { unsigned version, sensor; int degrees; };
static_assert(sizeof(NvTemperature) == 12);
struct NvApi
{
    using Find = int (*)(const char *, void **);
    using Current = int (*)(void *, NvTemperature *);
    using Legacy = int (*)(void *, unsigned, unsigned *);
    Find find;
    Current current;
    Legacy legacy;

    int read(const D3DKMT_ADAPTERADDRESS &address) const
    {
        // Match the adapter using its bus and slot. Never guess index zero.
        if (address.BusNumber > 255 || address.DeviceNumber > 31 || address.FunctionNumber != 0) return -1;
        char pci[32];
        sprintf_s(pci, "00000000:%02X:%02X.0", address.BusNumber, address.DeviceNumber);
        void *device = nullptr;
        if (!find || find(pci, &device) != 0 || !device) return -1;
        NvTemperature sensor{sizeof(NvTemperature) | (1u << 24), 0, -1};
        unsigned value = 0;
        if (current && !current(device, &sensor))
            return sensor.degrees > 0 && sensor.degrees <= 135 ? sensor.degrees : -1;
        if (legacy && !legacy(device, 0, &value) && value > 0 && value <= 135) return int(value);
        return -1;
    }
};
inline int nvml(const D3DKMT_ADAPTERADDRESS &address)
{
    auto lib = LoadLibraryExW(L"nvml.dll", nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
    if (!lib) return -1;
    auto init = reinterpret_cast<int (*)()>(GetProcAddress(lib, "nvmlInit_v2"));
    auto shutdown = reinterpret_cast<int (*)()>(GetProcAddress(lib, "nvmlShutdown"));
    NvApi api{
        reinterpret_cast<NvApi::Find>(GetProcAddress(lib, "nvmlDeviceGetHandleByPciBusId_v2")),
        reinterpret_cast<NvApi::Current>(GetProcAddress(lib, "nvmlDeviceGetTemperatureV")),
        reinterpret_cast<NvApi::Legacy>(GetProcAddress(lib, "nvmlDeviceGetTemperature"))
    };
    int result = -1;
    if (init && shutdown && api.find && (api.current || api.legacy) && init() == 0)
    {
        result = api.read(address);
        shutdown();
    }
    FreeLibrary(lib);
    return result;
}

struct Choice
{
    Reading best, fallback;
    D3DKMT_ADAPTERADDRESS address{};

    template<class Probe> void complete(bool manual, Probe read)
    {
        if (best.temperature > 0 || !manual || !fallback.valid || fallback.vendor != nvidia) return;
        int value = read(address);
        if (value < 1 || value > 135) return;
        best = fallback;
        best.temperature = value;
        best.source = 4;
    }

    void inspect(D3DKMT_HANDLE device, LUID id, bool primary, bool details, bool thermal, bool manual)
    {
        if (best.valid && same(id,best.id)) return;
        Reading r;
        r.valid = true;
        r.id = id;
        if (thermal || details)
        {
            D3DKMT_ADAPTER_PERFDATA data{};
            if (query(device,KMTQAITYPE_ADAPTERPERFDATA,data)) decode(r,data,primary);
        }
        if (r.temperature >= 0 || manual)
        {
            D3DKMT_QUERY_DEVICE_IDS ids{};
            if (query(device,KMTQAITYPE_PHYSICALADAPTERDEVICEIDS,ids) && ids.DeviceIds.VendorID < 65535)
                r.vendor = int(ids.DeviceIds.VendorID);
        }
        bool candidate = manual && !fallback.valid && r.temperature < 0 && r.vendor == nvidia;
        if (best.valid && r.temperature < 0 && !candidate) return;
        if (details)
        {
            D3DKMT_SEGMENTSIZEINFO mem{};
            if (query(device,KMTQAITYPE_GETSEGMENTSIZE,mem) && mem.DedicatedVideoMemorySize >= 1048576 &&
                (mem.DedicatedVideoMemorySize >> 20) <= INT_MAX)
                r.capacity = int(mem.DedicatedVideoMemorySize >> 20);
        }
        if (candidate && query(device,KMTQAITYPE_ADAPTERADDRESS,address)) fallback = r;
        if (!best.valid || r.temperature > 0) best = r;
    }

    void attached(bool primary, bool details, bool thermal, bool manual)
    {
        DISPLAY_DEVICEW screen{sizeof(screen)};
        for (DWORD i = 0; EnumDisplayDevicesW(nullptr,i,&screen,0); ++i)
        {
            if (primary != bool(screen.StateFlags & DISPLAY_DEVICE_PRIMARY_DEVICE) ||
                !(screen.StateFlags & DISPLAY_DEVICE_ATTACHED_TO_DESKTOP) ||
                (screen.StateFlags & DISPLAY_DEVICE_MIRRORING_DRIVER)) continue;
            D3DKMT_OPENADAPTERFROMGDIDISPLAYNAME a{};
            wcsncpy_s(a.DeviceName,screen.DeviceName,_TRUNCATE);
            if (D3DKMTOpenAdapterFromGdiDisplayName(&a) < 0) continue;
            inspect(a.hAdapter,a.AdapterLuid,primary,details,thermal,manual);
            close(a.hAdapter);
            if (primary || !thermal || best.temperature > 0) return;
        }
    }

    void allAdapters(bool details)
    {
        D3DKMT_ENUMADAPTERS2 request{};
        D3DKMT_ADAPTERINFO devices[64]{};
        if (D3DKMTEnumAdapters2(&request) < 0 || !request.NumAdapters || request.NumAdapters > _countof(devices)) return;
        request.pAdapters = devices;
        if (D3DKMTEnumAdapters2(&request) < 0) return;
        for (UINT i = 0; i < request.NumAdapters && i < _countof(devices); ++i)
        {
            const auto &a = devices[i];
            D3DKMT_ADAPTERTYPE type{};
            if (best.temperature < 0 && a.hAdapter && !same(best.id,a.AdapterLuid) &&
                query(a.hAdapter,KMTQAITYPE_ADAPTERTYPE,type) && type.RenderSupported &&
                !type.SoftwareDevice && !type.IndirectDisplayDevice)
                inspect(a.hAdapter,a.AdapterLuid,false,details,true,true);
            // Enumeration opens every handle, including skipped adapters.
            close(a.hAdapter);
        }
    }

    bool apply(Sample &v, LUID &id) const
    {
        if (!best.valid) return false;
        id = best.id;
        v.gpuTemp = best.temperature;
        v.gpuVendor = best.temperature > 0 ? best.vendor : 0;
        v.gpuSource = best.source;
        v.fan = best.fan;
        v.gpuPowerTenths = best.power;
        v.capacityMB = best.capacity;
        return true;
    }
};
} // namespace gpuSensor
