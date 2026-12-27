#pragma once
#include <windows.h>
#include <tlhelp32.h>
#include <wbemidl.h>
#include <wrl/client.h>
#include <climits>
#include <cmath>
#include <cstddef>
#include <cstring>
#include <string_view>
#pragma comment(lib, "advapi32.lib")
#pragma comment(lib, "ole32.lib")
#pragma comment(lib, "oleaut32.lib")
#pragma comment(lib, "wbemuuid.lib")

namespace xiExternal
{
// https://www.alcpu.com/CoreTemp/developers.html
// Only the common prefix of CoreTempSharedData and CoreTempSharedDataEx.
// Both use four-byte alignment. No DLL, plugin or persistent mapping.
struct CoreFrame
{
    unsigned load[256], tjMax[128], cores, packages;
    float degrees[256];
    unsigned char unused[116], fahrenheit, delta;
};
static_assert(offsetof(CoreFrame, degrees) == 1544 && offsetof(CoreFrame, fahrenheit) == 2684 &&
              sizeof(CoreFrame) == 2688);

inline int hottest(const CoreFrame &data)
{
    if (!data.cores || !data.packages || data.packages > 128 || data.cores > 256 / data.packages ||
        data.fahrenheit > 1 || data.delta > 1 || (data.fahrenheit && data.delta)) return -1;
    int peak = -1;
    for (unsigned i = 0; i < data.cores * data.packages; ++i)
    {
        double t = data.degrees[i];
        if (!std::isfinite(t) || t < 0) continue;
        if (data.delta)
        {
            unsigned limit = data.tjMax[i / data.cores];
            if (!limit || limit > 135) continue;
            t = limit - t;
        }
        else if (data.fahrenheit) t = (t - 32.) / 1.8;
        if (t >= 1 && t <= 135 && int(t + .5) > peak) peak = int(t + .5);
    }
    return peak;
}

inline int readFrame(HANDLE map)
{
    if (!map) return -1;
    auto *view = MapViewOfFile(map, FILE_MAP_READ, 0, 0, sizeof(CoreFrame));
    CloseHandle(map);
    if (!view) return -1;
    CoreFrame frame;
    std::memcpy(&frame, view, sizeof(frame));
    MemoryBarrier();
    bool stable = !std::memcmp(&frame, view, sizeof(frame));
    UnmapViewOfFile(view);
    return stable ? hottest(frame) : -1;
}

inline int coreTemp()
{
    HANDLE map = OpenFileMappingW(FILE_MAP_READ, FALSE, L"CoreTempMappingObjectEx");
    if (!map) map = OpenFileMappingW(FILE_MAP_READ, FALSE, L"CoreTempMappingObject");
    return readFrame(map);
}

using Text = std::wstring_view;
inline bool digits(Text x) { return !x.empty() && x.find_first_not_of(L"0123456789") == Text::npos; }

// Sensor.Value in the local hardware monitor providers is Celsius. Match
// the hardware identifier as well as the sensor type and original label.
// Never treat a board's CPU socket, TjMax distance or GPU as a CPU sensor.
struct CpuReading
{
    int rank = 0, peak = -1;
    void add(Text parent, Text name, double t)
    {
        if (!std::isfinite(t) || t < 1 || t > 135) return;
        auto cpu = [parent](Text p) { return parent.starts_with(p) && digits(parent.substr(p.size())); };
        if (!cpu(L"/intelcpu/") && !cpu(L"/amdcpu/") && !cpu(L"/genericcpu/")) return;
        int priority = 0;
        if (name == L"CPU Package" || name == L"Core (Tctl/Tdie)" || name == L"Core (Tdie)") priority = 3;
        else if (name == L"Core Max" || name == L"CPU Core Max") priority = 2;
        else if (name == L"CPU Core" || name == L"CPU Cores" ||
                 (name.starts_with(L"CPU Core #") && digits(name.substr(10)))) priority = 1;
        if (priority && (priority > rank || (priority == rank && int(t + .5) > peak)))
        {
            rank = priority;
            peak = int(t + .5);
        }
    }
};

inline unsigned monitorMask()
{
    HANDLE processes = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    if (processes == INVALID_HANDLE_VALUE) return 0;
    PROCESSENTRY32W entry{sizeof(entry)};
    unsigned found = 0;
    for (BOOL ok = Process32FirstW(processes, &entry); ok && found != 3; ok = Process32NextW(processes, &entry))
    {
        if (_wcsicmp(entry.szExeFile, L"LibreHardwareMonitor.exe") == 0) found |= 1;
        if (_wcsicmp(entry.szExeFile, L"OpenHardwareMonitor.exe") == 0) found |= 2;
    }
    CloseHandle(processes);
    return found;
}

inline unsigned selectMask(int source)
{
    return source == 0 ? 3u : source == 4 ? 1u : source == 5 ? 2u : 0u;
}

// The resident process only checks executable names. Skip process scans for
// 30 s on a miss. Recheck in the helper before attempting any WMI operation.
inline unsigned runningMask()
{
    static SRWLOCK gate = SRWLOCK_INIT;
    static ULONGLONG next = 0;
    static unsigned cached = 0;
    AcquireSRWLockExclusive(&gate);
    auto now = GetTickCount64();
    if (now >= next)
    {
        cached = monitorMask();
        next = now + (cached ? 5000 : 30000);
    }
    unsigned found = cached;
    ReleaseSRWLockExclusive(&gate);
    return found;
}

inline bool running(int source = 0) { return (runningMask() & selectMask(source)) != 0; }

inline constexpr unsigned hp = 4, dell = 8;
inline unsigned manufacturer(Text name)
{
    auto is = [name](Text label) {
        return name.size() == label.size() &&
               CompareStringOrdinal(name.data(), int(name.size()), label.data(), int(label.size()), TRUE) == CSTR_EQUAL;
    };
    if (is(L"HP") || is(L"Hewlett-Packard") || is(L"HP Inc.")) return hp;
    if (is(L"Dell Inc.") || is(L"Dell Computer Corporation") || is(L"Dell Technologies Inc.")) return dell;
    return 0;
}

// Main process only reads the machine vendor once. All queries stay in the helper.
inline unsigned platformBit()
{
    static const unsigned bit = [] {
        wchar_t name[128]{};
        DWORD bytes = sizeof(name);
        if (RegGetValueW(HKEY_LOCAL_MACHINE, L"HARDWARE\\DESCRIPTION\\System\\BIOS", L"SystemManufacturer",
                         RRF_RT_REG_SZ, nullptr, name, &bytes) != ERROR_SUCCESS) return 0u;
        return manufacturer(name);
    }();
    return bit;
}
inline bool hasPlatform() { return platformBit() != 0; }

// HP CMI / Dell Command Monitor numeric sensors. Match the whole CPU label,
// excluding thermal indices, board/socket probes and generic ACPI zones.
inline int numericTemperature(Text label, int type, int units, int rate, int modifier, int raw)
{
    if (type != 2 || units != 2 || rate != 0 || modifier < -3 || modifier > 2 || raw <= 0 ||
        label.empty() || label.size() > 64) return -1;
    wchar_t lower[64];
    for (size_t i = 0; i < label.size(); ++i)
    {
        wchar_t c = label[i];
        lower[i] = c >= L'A' && c <= L'Z' ? wchar_t(c + 32) : c;
    }
    Text name(lower, label.size());
    constexpr Text prefix = L"temperature sensor: ";
    if (name.starts_with(prefix)) name.remove_prefix(prefix.size());
    if (name.starts_with(L"cpu")) name.remove_prefix(3);
    else if (name.starts_with(L"processor")) name.remove_prefix(9);
    else return -1;
    if (name.ends_with(L" temperature")) name.remove_suffix(12);
    if (name.ends_with(L" package")) name.remove_suffix(8);
    if (!name.empty())
    {
        if (name.starts_with(L" ")) name.remove_prefix(1);
        if (name.starts_with(L"#")) name.remove_prefix(1);
        if (!digits(name) || name.size() > 2) return -1;
    }
    constexpr double scale[] = {.001, .01, .1, 1., 10., 100.};
    const double t = raw * scale[modifier + 3];
    return t >= 1 && t <= 135 ? int(t + .5) : -1;
}

struct Property
{
    VARIANT item{};
    ~Property() { VariantClear(&item); }
    Text string() const
    {
        return item.vt == VT_BSTR && item.bstrVal ? Text(item.bstrVal, SysStringLen(item.bstrVal)) : Text();
    }
    int integer() const
    {
        if (item.vt == VT_I4) return item.lVal; // WMI also encodes CIM_UINT32 as VT_I4.
        if (item.vt == VT_UI4 && item.ulVal <= INT_MAX) return int(item.ulVal);
        if (item.vt == VT_I2) return item.iVal;
        if (item.vt == VT_UI2) return item.uiVal;
        if (item.vt == VT_UI1) return item.bVal;
        return INT_MIN;
    }
    double number() const
    {
        if (item.vt == VT_R4) return item.fltVal;
        if (item.vt == VT_R8) return item.dblVal;
        return -1;
    }
};

// HP returns a scalar, Dell CIM returns the primary status first in an array.
inline bool operationOk(const Property &status, unsigned bit)
{
    if (bit == hp) return status.integer() == 2;
    const VARIANT &v = status.item;
    if (v.vt != (VT_ARRAY | VT_I4) && v.vt != (VT_ARRAY | VT_I2) && v.vt != (VT_ARRAY | VT_UI2)) return false;
    LONG first = 0, code = 0;
    auto *a = v.parray;
    return a && SafeArrayGetDim(a) == 1 && SafeArrayGetElemsize(a) <= sizeof(code) &&
           SUCCEEDED(SafeArrayGetLBound(a, 1, &first)) && SUCCEEDED(SafeArrayGetElement(a, &first, &code)) &&
           code == 2;
}

inline int readNumeric(auto *record, unsigned bit)
{
    auto get = [record](LPCWSTR key, int missing = INT_MIN) {
        Property p;
        const HRESULT hr = record->Get(key, 0, &p.item, nullptr, nullptr);
        return hr == HRESULT(WBEM_E_NOT_FOUND) ? missing : SUCCEEDED(hr) ? p.integer() : INT_MIN;
    };
    Property name;
    if (FAILED(record->Get(bit == hp ? L"Name" : L"ElementName", 0, &name.item, nullptr, nullptr))) return -1;
    Property status;
    if (FAILED(record->Get(L"OperationalStatus", 0, &status.item, nullptr, nullptr)) || !operationOk(status, bit))
        return -1;
    // Only the original HP CMI schema lacks RateUnits. Null or bad types still fail.
    return numericTemperature(name.string(), get(L"SensorType"), get(L"BaseUnits"),
                              get(L"RateUnits", bit == hp ? 0 : INT_MIN),
                              get(L"UnitModifier"), get(L"CurrentReading"));
}

inline int sensorQuery(IWbemServices *services, unsigned bit, LPCWSTR wql)
{
    using Microsoft::WRL::ComPtr;
    ComPtr<IEnumWbemClassObject> records;
    BSTR lang = SysAllocString(L"WQL");
    BSTR query = SysAllocString(wql);
    HRESULT hr = lang && query ? services->ExecQuery(lang, query, WBEM_FLAG_FORWARD_ONLY | WBEM_FLAG_RETURN_IMMEDIATELY,
                                                    nullptr, records.GetAddressOf()) : E_OUTOFMEMORY;
    SysFreeString(lang);
    SysFreeString(query);
    if (hr == HRESULT(WBEM_E_INVALID_CLASS)) return -2;
    if (FAILED(hr) || !records) return -1;
    CpuReading result;
    auto end = GetTickCount64() + 800;
    for (int n = 0; n < 512 && GetTickCount64() < end; ++n)
    {
        ComPtr<IWbemClassObject> record;
        ULONG returned = 0;
        hr = records->Next(350, 1, record.GetAddressOf(), &returned);
        if (hr == HRESULT(WBEM_E_INVALID_CLASS)) return -2;
        if (hr == WBEM_S_FALSE && !returned) return result.peak;
        if (hr != WBEM_S_NO_ERROR || returned != 1 || !record) return -1;
        if (bit == hp || bit == dell)
        {
            const int t = readNumeric(record.Get(), bit);
            if (t > result.peak) result.peak = t;
            continue;
        }
        Property parent, name, value;
        if (SUCCEEDED(record->Get(L"Parent", 0, &parent.item, nullptr, nullptr)) &&
            SUCCEEDED(record->Get(L"Name", 0, &name.item, nullptr, nullptr)) &&
            SUCCEEDED(record->Get(L"Value", 0, &value.item, nullptr, nullptr)))
            result.add(parent.string(), name.string(), value.number());
    }
    return -1; // Interrupted or unexpectedly large query.
}

inline int readWmi(IWbemLocator *locator, unsigned bit)
{
    using Microsoft::WRL::ComPtr;
    ComPtr<IWbemServices> services;
    BSTR path = SysAllocString(bit == hp ? L"ROOT\\HP\\InstrumentedBIOS" : bit == dell ? L"ROOT\\dcim\\sysman" :
                               bit == 1 ? L"ROOT\\LibreHardwareMonitor" : L"ROOT\\OpenHardwareMonitor");
    if (!path) return -1;
    auto hr = locator->ConnectServer(path, nullptr, nullptr, nullptr, WBEM_FLAG_CONNECT_USE_MAX_WAIT,
                                     nullptr, nullptr, services.GetAddressOf());
    SysFreeString(path);
    if (FAILED(hr) || !services || FAILED(CoSetProxyBlanket(services.Get(), RPC_C_AUTHN_WINNT, RPC_C_AUTHZ_NONE,
        nullptr, RPC_C_AUTHN_LEVEL_CALL, RPC_C_IMP_LEVEL_IMPERSONATE, nullptr, EOAC_NONE))) return -1;
    if (bit == hp)
    {
        // HP's CMI specification and firmware MOFs use different class names.
        static thread_local bool firmwareName = false;
        if (!firmwareName)
        {
            int cpu = sensorQuery(services.Get(), bit, L"SELECT * FROM HP_BIOSNumericSensor WHERE SensorType=2");
            if (cpu != -2) return cpu;
            firmwareName = true;
        }
        return sensorQuery(services.Get(), bit, L"SELECT * FROM HPBIOS_BIOSNumericSensor WHERE SensorType=2");
    }
    return sensorQuery(services.Get(), bit, bit == dell ? L"SELECT * FROM DCIM_NumericSensor WHERE SensorType=2" :
                       L"SELECT Name, Parent, Value FROM Sensor WHERE SensorType='Temperature'");
}

struct Reading { int cpu = -1, source = 0; };
inline Reading monitor(int source = 0, bool allowPlatform = false)
{
    // Called only in the isolated helper; caller enforces a hard timeout.
    unsigned mask = selectMask(source);
    if (source == 0 && allowPlatform) mask |= platformBit();
    if (!mask) return {};
    // A version without a WMI provider can run beside another utility
    // that does return data. Do not retry a failed namespace on every tick.
    static thread_local ULONGLONG retry[4]{};
    const auto now = GetTickCount64();
    for (int i = 0; i < 4; ++i)
        if (now < retry[i]) mask &= ~(1u << i);
    if (mask & 3u) mask &= runningMask() | hp | dell;
    if (!mask) return {};
    HRESULT hr = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    if (FAILED(hr) && hr != RPC_E_CHANGED_MODE) return {};
    struct Apartment { bool mine; ~Apartment() { if (mine) CoUninitialize(); } } apartment{SUCCEEDED(hr)};
    Microsoft::WRL::ComPtr<IWbemLocator> locator;
    if (FAILED(CoCreateInstance(CLSID_WbemLocator, nullptr, CLSCTX_INPROC_SERVER,
                                IID_PPV_ARGS(locator.GetAddressOf()))) || !locator) return {};
    for (int i = 0; i < 4; ++i)
    {
        unsigned bit = 1u << i;
        if (!(mask & bit)) continue;
        int cpu = readWmi(locator.Get(), bit);
        if (cpu > 0) return {cpu, bit == hp ? 7 : bit == dell ? 8 : 4 + i};
        retry[i] = GetTickCount64() + (bit >= hp ? 300000 : 30000);
    }
    return {};
}
}
