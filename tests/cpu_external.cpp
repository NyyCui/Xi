#define NOMINMAX
#define WIN32_LEAN_AND_MEAN
#define UNICODE
#define _UNICODE
#include <windows.h>
#include <algorithm>
#include <cstdio>
#include <limits>
#include "../Core/cpu_external.h"

#define CHECK(x) do { if (!(x)) { printf("FAIL %d\n", __LINE__); return 1; } } while (false)

using namespace std;
// Synthetic WMI records exercise both schemas without opening a real provider.
struct NumericRecord
{
    bool isDell = false;
    int status = 2;
    VARTYPE rate = VT_EMPTY;
    HRESULT Get(xiExternal::Text key, long, VARIANT *out, CIMTYPE *, long *) const
    {
        if (key == (isDell ? L"ElementName" : L"Name"))
        {
            out->vt = VT_BSTR;
            out->bstrVal = SysAllocString(isDell ? L"Temperature Sensor: Processor 1" : L"CPU Temperature");
            return S_OK;
        }
        if (key == L"OperationalStatus" && isDell)
        {
            out->vt = VT_ARRAY | VT_I4;
            out->parray = SafeArrayCreateVector(VT_I4, 1, 1);
            LONG index = 1, value = status;
            return SafeArrayPutElement(out->parray, &index, &value);
        }
        if (key == L"RateUnits")
        {
            if (rate == VT_EMPTY) return HRESULT(WBEM_E_NOT_FOUND);
            out->vt = rate;
            out->lVal = 0;
            return S_OK;
        }
        out->vt = VT_I4;
        if (key == L"OperationalStatus") out->lVal = status;
        else if (key == L"UnitModifier") out->lVal = -1;
        else if (key == L"CurrentReading") out->lVal = 534;
        else if (key == L"BaseUnits" || key == L"SensorType") out->lVal = 2;
        else return HRESULT(WBEM_E_NOT_FOUND);
        return S_OK;
    }
};

int main()
{
    using namespace xiExternal;
    CoreFrame frame{};
    CHECK(hottest(frame) == -1);
    frame.cores = 2;
    frame.packages = 2;
    frame.degrees[0] = 45;
    frame.degrees[1] = 30;
    frame.degrees[2] = 75.6f;
    frame.degrees[3] = 999.f;
    frame.degrees[4] = 101;
    CHECK(hottest(frame) == 76);
    HANDLE map = CreateFileMappingW(INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, sizeof(frame), nullptr);
    CHECK(map != nullptr);
    auto *writer = MapViewOfFile(map, FILE_MAP_WRITE, 0, 0, sizeof(frame));
    CHECK(writer != nullptr);
    memcpy(writer, &frame, sizeof(frame));
    CHECK(readFrame(map) == 76);
    CHECK(UnmapViewOfFile(writer));
    frame.fahrenheit = 1;
    frame.degrees[2] = 131;
    CHECK(hottest(frame) == 55);
    frame.delta = 1;
    CHECK(hottest(frame) == -1);
    frame.fahrenheit = 0;
    frame.tjMax[0] = 100;
    frame.tjMax[1] = 90;
    frame.degrees[2] = 15;
    CHECK(hottest(frame) == 75);
    frame.packages = 0xffffffff;
    CHECK(hottest(frame) == -1);
    frame.packages = 2;
    frame.cores = 129;
    CHECK(hottest(frame) == -1);
    frame.cores = 1;
    frame.tjMax[0] = 0;
    frame.tjMax[1] = 99999;
    CHECK(hottest(frame) == -1);
    frame.degrees[0] = numeric_limits<float>::quiet_NaN();
    frame.degrees[1] = numeric_limits<float>::infinity();
    frame.delta = 0;
    CHECK(hottest(frame) == -1);
    puts("PASS Core Temp multi-package, Fahrenheit, TjMax delta, bounds and non-finite readings");

    CpuReading r;
    r.add(L"/intelcpu/0", L"CPU Core #1 Distance to TjMax", 45);
    r.add(L"/amdcpu/", L"CPU Package", 30);
    r.add(L"/genericcpu/0", L"CPU Package Power", 58);
    r.add(L"/gpu-amd/0", L"CPU Package", 30);
    r.add(L"/motherboard/0", L"CPU Package", 80);
    r.add(L"/amdcpu/0", L"Core (Tctl/Tdie)", 140);
    CHECK(r.peak == -1);
    r.add(L"/intelcpu/0", L"CPU Core #12", 38);
    CHECK(r.peak == 38);
    r.add(L"/intelcpu/0", L"Core Max", 83);
    r.add(L"/intelcpu/0", L"CPU Core #2", 90);
    CHECK(r.peak == 83);
    r.add(L"/intelcpu/0", L"CPU Package", 64.5);
    r.add(L"/intelcpu/1", L"CPU Package", 57);
    CHECK(r.peak == 65);
    r.add(L"/amdcpu/1", L"Core (Tctl/Tdie)", 68);
    CHECK(r.peak == 68);
    CHECK(selectMask(0) == 3 && selectMask(4) == 1 && selectMask(5) == 2 && selectMask(3) == 0);
    Property value;
    CHECK(value.number() == -1 && value.string().empty());
    value.item.vt = VT_R4;
    value.item.fltVal = 44.5f;
    CHECK(value.number() == 44.5);
    value.item.vt = VT_BSTR;
    value.item.bstrVal = SysAllocString(L"CPU Package");
    CHECK(value.number() == -1 && value.string() == L"CPU Package");
    CHECK(monitor(42).source == 0);
    puts("PASS WMI CPU ownership, package precedence, duplicate sensors, source filtering and value types");

    CHECK(manufacturer(L"HP") == hp && manufacturer(L"Hewlett-Packard") == hp);
    CHECK(manufacturer(L"DELL INC.") == dell && manufacturer(L"Dell Computer Corporation") == dell);
    CHECK(!manufacturer(L"Dell Technologies Other") && !manufacturer(L"ASUSTeK") && !manufacturer(L""));
    CHECK(monitor(7, true).source == 0 && monitor(8, true).source == 0);
    CHECK(value.integer() == INT_MIN);
    Property scalar;
    scalar.item.vt = VT_UI2;
    scalar.item.uiVal = 2;
    CHECK(scalar.integer() == 2);
    scalar.item.vt = VT_I4;
    scalar.item.lVal = -2;
    CHECK(scalar.integer() == -2);
    scalar.item.vt = VT_UI4;
    scalar.item.ulVal = 0xffffffff;
    CHECK(scalar.integer() == INT_MIN);
    CHECK(numericTemperature(L"CPU Temperature", 2, 2, 0, 0, 52) == 52);
    CHECK(numericTemperature(L"CPU0 Temperature", 2, 2, 0, -1, 523) == 52);
    CHECK(numericTemperature(L"CPU #1 Package", 2, 2, 0, -3, 54500) == 55);
    CHECK(numericTemperature(L"Temperature Sensor: CPU", 2, 2, 0, 0, 43) == 43);
    CHECK(numericTemperature(L"Temperature Sensor: Processor 1", 2, 2, 0, -2, 4271) == 43);
    for (auto name : {L"GPU", L"CPU Fan", L"CPU Socket", L"CPU Thermal Index", L"CPU #",
                      L"Temperature Sensor: System", L"ACPI\\ThermalZone\\TZ00", L"CPU Sensor 1", L""})
        CHECK(numericTemperature(name, 2, 2, 0, 0, 52) == -1);
    CHECK(numericTemperature(L"CPU", 3, 2, 0, 0, 52) == -1);
    CHECK(numericTemperature(L"CPU", 2, 3, 0, 0, 52) == -1);
    CHECK(numericTemperature(L"CPU", 2, 2, 1, 0, 52) == -1);
    CHECK(numericTemperature(L"CPU", 2, 2, 0, INT_MIN, 52) == -1);
    CHECK(numericTemperature(L"CPU", 2, 2, 0, -4, 520000) == -1);
    for (int raw : {INT_MIN, -1, 0, 136, INT_MAX})
        CHECK(numericTemperature(L"CPU", 2, 2, 0, 0, raw) == -1);
    NumericRecord record;
    CHECK(readNumeric(&record, hp) == 53 && readNumeric(&record, dell) == -1);
    record.rate = VT_NULL;
    CHECK(readNumeric(&record, hp) == -1);
    record.rate = VT_I4;
    CHECK(readNumeric(&record, hp) == 53);
    record.status = 6;
    CHECK(readNumeric(&record, hp) == -1);
    record.isDell = true;
    CHECK(readNumeric(&record, dell) == -1);
    record.status = 2;
    CHECK(readNumeric(&record, dell) == 53 && readNumeric(&record, hp) == -1);
    record.rate = VT_EMPTY;
    CHECK(readNumeric(&record, dell) == -1);
    puts("PASS HP and Dell vendor gates, numeric CPU labels, Celsius scales, missing and invalid readings");
}
