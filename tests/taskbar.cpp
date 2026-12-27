// Build as a console test with the core link libraries. No instance, hooks,
// sensor sampling, user settings or persistent database are started here.
#define wWinMain XiUnusedMain
#include "../Core/main.cpp"
#undef wWinMain
#include <stdexcept>

static void check(bool ok, const char *why)
{
    if (!ok)
        throw runtime_error(why);
}
static void languageTests()
{
    constexpr LANGID zh = MAKELANGID(LANG_CHINESE, SUBLANG_CHINESE_SIMPLIFIED);
    constexpr LANGID en = MAKELANGID(LANG_ENGLISH, SUBLANG_ENGLISH_US);
    check(!XiText::useEnglish(0, zh) && XiText::useEnglish(0, en), "follow display language");
    check(!XiText::useEnglish(1, en) && XiText::useEnglish(2, zh), "explicit language");
    check(!XiText::useEnglish(0, MAKELANGID(LANG_CHINESE, SUBLANG_CHINESE_TRADITIONAL)) &&
          XiText::useEnglish(0, MAKELANGID(LANG_GERMAN, SUBLANG_GERMAN)), "language fallback");
    for (int choice : {2, 1})
    {
        XiText::selectLanguage(choice);
        const bool en = choice == 2;
        check(W(XiText::name()) == (en ? L"Xi" : L"汐"), "language round trip");
        check(wcslen(XiText::trayTip()) < std::size(ni.szTip), "tray hint length");
        HMENU parent = CreatePopupMenu();
        Taskbar::appendMenu(parent);
        wchar_t label[80]{};
        GetMenuStringW(GetSubMenu(parent, 0), 24, label, 80, MF_BYCOMMAND);
        DestroyMenu(parent);
        check(W(label) == (en ? L"Network speed" : L"网速"), "taskbar menu language");
        check(Taskbar::reading(5, Taskbar::colors()).detail.starts_with(en ? L"Keys " : L"键 "), "card language");
    }
    puts("PASS follow Windows, explicit languages, tray hint, taskbar menu and card");
}
static void visibilityTests()
{
    using namespace Taskbar;
    RECT monitor{0,0,2560,1440}, normal{0,0,2560,1380};
    check(coversBarDisplay(monitor,monitor,true), "fullscreen on taskbar display");
    check(!coversBarDisplay(monitor,monitor,false) && !coversBarDisplay(normal,monitor,true), "secondary/windowed");
    check(captureOverlay(L"Windows.UI.Core.CoreWindow",L"ScreenClippingHost.exe",0) &&
          captureOverlay(L"WinUI",L"SnippingTool.exe",0) &&
          captureOverlay(L"QtWindow",L"Weixin.exe",WS_EX_TOPMOST) &&
          captureOverlay(L"TXGuiFoundation",L"QQ.exe",WS_EX_LAYERED) &&
          captureOverlay(L"ScreenShotWindow",L"",0) &&
          captureOverlay(L"Tool",L"",WS_EX_LAYERED|WS_EX_TOOLWINDOW), "capture overlays");
    check(!captureOverlay(L"Game",L"Game.exe",WS_EX_TOPMOST) &&
          !captureOverlay(L"Chrome_WidgetWin_1",L"msedge.exe",0), "normal fullscreen");
    FullGate g;
    HWND one=reinterpret_cast<HWND>(1),two=reinterpret_cast<HWND>(2);
    check(!g.ready(one,10) && !g.ready(one,325) && !g.ready(nullptr,335), "transient");
    check(!g.ready(one,400) && !g.ready(two,760) && g.ready(two,1160) && !g.ready(nullptr,1161), "stable");
    puts("PASS capture, transient, secondary, stable fullscreen");
}
static void layouts()
{
    using namespace Taskbar;
    for (int scale : {96, 120, 144, 168, 192, 240})
    {
        Gap g;
        g.dpi = scale;
        g.bar = {-g.px(1920), 0, 0, g.px(48)};
        vector<pair<int,int>> controls{{-g.px(1610),-g.px(1350)}, {-g.px(850),-g.px(250)},
                                       {-g.px(240),0}, {-g.px(1920),-g.px(1700)}};
        g.choose(controls);
        check(g.first == -g.px(1350) + g.px(9) && g.last == -g.px(850) - g.px(9), "largest padded gap");
        for (int mask = 1; mask < 64; ++mask)
        {
            for (int sequence : {123456,234561,345612,456123,561234,612345})
            {
                cfg.taskOrder = sequence;
                setOrder(mask);
                for (int style = 0; style < 3; ++style)
                {
                    Plan p = arrange(g, style);
                    check(p.count && p.count <= 12 && g.px(p.width) <= g.last - g.first, "fit");
                    check(p.cells[0].kind == order[0], "first enabled metric remains first");
                    check(g.px(p.height) <= g.thickness(), "cross axis");
                    for (int i = 0; i < p.count; i++)
                    {
                        auto &c = p.cells[i];
                        check(mask & (1 << c.kind), "opted in only");
                        check(p.hit(c.x + c.w / 2, c.y + c.h / 2) == c.kind, "click destination");
                    }
                }
            }
        }
        cfg.taskOrder = 123456;
        setOrder(63);
        g.first = 0;
        g.last = g.px(45);
        check(!arrange(g, 1).count, "crowded bar hidden");
        g.last = g.px(120);
        check(arrange(g, 1).count == 2, "partial bar");
        g.vertical = true;
        g.bar = {0, 0, g.px(62), g.px(1080)};
        check(arrange(g, 2).count == 2, "vertical bar");
    }
    cfg.taskOrder = 546231;
    setOrder(63);
    check(order[0] == 4 && order[5] == 0 && moveFirst(1) == 254631, "custom order");
    cfg.taskOrder = 111234;
    setOrder(15);
    check(order[0] == 0 && order[3] == 3, "invalid order fallback");
    Gap g;
    g.bar = {0, 0, 1920, 48};
    g.last = 500;
    Plan b = arrange(g, 1);
    check(b.count == 6 && b.cells[4].kind == 3 && b.cells[5].kind == 3, "paired temperature");
    check(b.cells[2].kind == 1 && b.cells[3].kind == 2, "CPU/GPU order");
    check(b.cells[4].alignedTemp && b.cells[5].alignedTemp, "pair temperature by row");
    cfg.taskOrder = 132456;
    setOrder(15);
    check(!arrange(g,1).cells[4].alignedTemp, "labels retained for custom order");
    cfg.taskOrder = 123456;
    setOrder(15);
    setOrder(8);
    sensors::latest.cpuTemp = -1;
    sensors::latest.gpuTemp = 58;
    auto verifyTemperatures = [&](Gap gap) {
        for (int mode : {0, 1, 2})
        {
            cfg.taskTemperature = mode;
            for (int style : {0, 1, 2})
            {
                visible = arrange(gap, style);
                check(visible.count == (mode ? 1 : 2), "temperature selection");
                for (int i = 0; i < visible.count; ++i)
                {
                    const auto &slot = visible.cells[i];
                    bool gpu = mode ? mode == 2 : i == 1;
                    auto row = reading(3, colors(), slot.part);
                    check(row.caption == (gpu ? L"GPU" : L"CPU"), "correct sensor label");
                    check(row.value == (gpu ? L"58°" : L"—"), "no GPU fallback as CPU");
                    check(slot.x + slot.w <= visible.width && slot.y + slot.h <= visible.height,
                          "temperature slot bounds");
                }
                auto detail = reading(3, colors()).detail;
                check((detail.find(L"CPU —") != W::npos) == (mode != 2) &&
                      (detail.find(L"GPU 58°C") != W::npos) == (mode != 1), "hover follows selection");
            }
        }
    };
    verifyTemperatures(g);
    g.last = 78;
    verifyTemperatures(g);
    g.bar.bottom = 28;
    verifyTemperatures(g);
    g.vertical = true;
    g.bar = {0, 0, 60, 1080};
    verifyTemperatures(g);
    g.last = 500;
    verifyTemperatures(g);
    sensors::latest.cpuTemp = 92;
    sensors::latest.gpuTemp = -1;
    check(reading(3, colors()).value == L"—", "no CPU fallback as GPU");
    cfg.taskTemperature = 0;
    visible = {};
    check(!pending && !strip && !fly && !railPixels.dc && !cardPixels.dc, "idle resources");
}
static void inspectShell()
{
    using namespace Taskbar;
    Probe p;
    p.shell = FindWindowW(L"Shell_TrayWnd", nullptr);
    if (!geometry(p.shell, p.gap.bar))
    {
        puts("No visible primary shell, skip UIA.");
        return;
    }
    p.gap.dpi = max(96, int(GetDpiForWindow(p.shell)));
    p.gap.vertical = p.gap.bar.bottom - p.gap.bar.top > p.gap.bar.right - p.gap.bar.left;
    auto start = GetTickCount64();
    HRESULT hr = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    bool ok = SUCCEEDED(hr) && inspect(p);
    if (SUCCEEDED(hr)) CoUninitialize();
    printf("UIA supported=%d dpi=%d gap=%d..%d elapsed=%llums\n", ok, p.gap.dpi, p.gap.first, p.gap.last,
           GetTickCount64()-start);
}
// Opt-in live geometry check. Render strictly off the virtual desktop. Never
// start the app entry point, open settings or enable the statistics collector.
static LRESULT CALLBACK fixtureProc(HWND h, UINT m, WPARAM w, LPARAM l)
{
    if (m == Taskbar::ready)
    {
        Taskbar::update();
        return 0;
    }
    if (m == WM_TIMER && w == Taskbar::rescan)
    {
        KillTimer(h, w);
        Taskbar::invalidated = false;
        Taskbar::update(true);
        return 0;
    }
    return DefWindowProcW(h, m, w, l);
}
static void exerciseHost()
{
    using namespace Taskbar;
    WNDCLASSW wc{};
    wc.hInstance = GetModuleHandleW(nullptr);
    wc.lpfnWndProc = fixtureProc;
    wc.lpszClassName = L"Xi.OffscreenTaskFixture";
    check(RegisterClassW(&wc) != 0, "fixture class");
    wnd = CreateWindowExW(0, wc.lpszClassName, L"", 0, 0, 0, 1, 1, HWND_MESSAGE, nullptr, wc.hInstance, nullptr);
    check(wnd != nullptr, "fixture window");
    taskBenchmark = true;
    cfg.taskbar = true;
    cfg.taskHide = false;
    cfg.taskStyle = 1;
    cfg.taskItems = 15;
    Taskbar::configure();
    auto until = GetTickCount64() + 3600;
    while (GetTickCount64() < until)
    {
        MsgWaitForMultipleObjectsEx(0, nullptr, 100, QS_ALLINPUT, MWMO_INPUTAVAILABLE);
        MSG msg;
        while (PeekMessageW(&msg, nullptr, 0, 0, PM_REMOVE))
            DispatchMessageW(&msg);
    }
    printf("shell probes=%llu, rendered=%d, gap=%d px\n", (U)GetPropW(wnd, L"Xi.Taskbar.Probes"),
           showing, space.last - space.first);
    if (showing)
    {
        check(visible.count && IsWindowVisible(strip), "async visible strip");
        RECT r;
        check(GetWindowRect(strip, &r) && r.left >= GetSystemMetrics(SM_XVIRTUALSCREEN) +
                                                   GetSystemMetrics(SM_CXVIRTUALSCREEN), "strictly offscreen");
        schedule();
        check(showing && IsWindowVisible(strip), "hold frame across shell event");
        const auto before = visible;
        for (auto h : {strip,fly})
            for (int delta : {-120,120,30,90,-360})
            {
                SendMessageW(h, WM_MOUSEWHEEL, MAKEWPARAM(0,delta), 0);
                check(visible.count == before.count && visible.width == before.width, "stable wheel layout");
                for (int i=0;i<before.count;++i)
                {
                    const auto &a=before.cells[i], &b=visible.cells[i];
                    check(a.kind==b.kind && a.part==b.part && a.x==b.x && a.y==b.y, "wheel preserves item order");
                }
            }
        puts("PASS taskbar and details ignore wheel, including partial deltas");
    }
    cfg.taskbar = false;
    Taskbar::configure();
    check(!showing && !strip && !fly && !railPixels.bmp && !cardPixels.bmp &&
          !locationHook && !structureHook && !invalidated, "disabled host releases UI");
    DestroyWindow(wnd);
    wnd = nullptr;
    puts("PASS optional offscreen host, shell observation and disable");
}
static void saveRaster(const Widget::Surface &s, const char *name)
{
    BITMAPFILEHEADER file{};
    BITMAPINFOHEADER frame{};
    frame.biSize = sizeof(frame);
    frame.biWidth = s.w;
    frame.biHeight = -s.h;
    frame.biPlanes = 1;
    frame.biBitCount = 32;
    file.bfType = 0x4d42;
    file.bfOffBits = sizeof(file) + sizeof(frame);
    file.bfSize = file.bfOffBits + s.w * s.h * 4;
    FILE *out;
    check(!fopen_s(&out, name, "wb"), "open capture");
    fwrite(&file, sizeof(file), 1, out);
    fwrite(&frame, sizeof(frame), 1, out);
    fwrite(s.pixel, 4, s.w*s.h, out);
    fclose(out);
}
static void renderSamples(bool capture)
{
    using namespace Taskbar;
    space.dpi = 144;
    space.bar = {0,0,2560,72};
    space.last = 1340;
    cfg.taskOrder = 123456;
    cfg.keys = cfg.mouse = cfg.net = true;
    setOrder(15);
    perf.cpu = 23;
    perf.ram = 64;
    perf.rx = 8.6 * 1048576;
    perf.tx = 1.2 * 1048576;
    sensors::latest.cpuTemp = 52;
    sensors::latest.gpuTemp = 45;
    sensors::latest.gpuLoad = 16;
    dpi = 144;
    for (int d = 0; d < 2; ++d)
    {
        dark = systemDark = d != 0;
        for (int style = 0; style < 3; ++style)
        {
            visible = arrange(space, style);
            paintStrip();
            check(railPixels.bmp && railPixels.w == space.px(visible.width), "render strip");
            int center=railPixels.w*(railPixels.h/2)+space.px(3);
            check((railPixels.pixel[center]>>24)==1, "no opaque background");
            for(int i=0;i<railPixels.w*railPixels.h;++i)
            {
                DWORD color=railPixels.pixel[i], a=color>>24;
                check((color&255)<=a && ((color>>8)&255)<=a && ((color>>16)&255)<=a,"premultiplied");
            }
            for (int mode : {1,2,0})
            {
                cfg.taskBackground=mode;
                cfg.taskSeparators=mode==1;
                paintStrip();
                auto a=railPixels.pixel[center]>>24;
                check(mode==1?a>=64 && a<=65:mode==2?a>230 && a<240:a==1,"background mode");
            }
            if (capture)
                saveRaster(railPixels, ("strip"+to_string(d)+to_string(style)+".bmp").c_str());
            // Inspect the icon region, not just labels that could belong to load cells.
            for (int selection : {0,1,2})
            {
                cfg.taskTemperature=selection;
                sensors::latest.cpuTemp=-1;
                sensors::latest.gpuTemp=selection ? 105 : 44;
                visible=arrange(space,style);
                paintStrip();
                int first=0;
                while(first<visible.count && visible.cells[first].kind!=3) ++first;
                check(first<visible.count,"temperature in available gap");
                const auto &c=visible.cells[first];
                int left=c.x+(style==1 && selection ? (c.w-36)/2 : 3);
                int warm=0;
                for(int x=space.px(left);x<space.px(left+12);++x)
                    for(int y=0;y<railPixels.h;++y)
                    {
                        DWORD pixel=railPixels.pixel[y*railPixels.w+x];
                        if((pixel>>24)>60 && ((pixel>>16)&255)>(pixel&255)+20) ++warm;
                    }
                check(warm>4,"thermometer remains visible with missing CPU reading");
                if(capture)
                    saveRaster(railPixels,("strip"+to_string(d)+to_string(style)+"s"+to_string(selection)+".bmp").c_str());
            }
            cfg.taskTemperature=0;
            sensors::latest.cpuTemp=52;
            sensors::latest.gpuTemp=45;
            visible=arrange(space,style);
        }
        paintCard();
        check(cardPixels.bmp && cardPixels.h == space.px(cardHeight()), "render details");
        if (capture)
            saveRaster(cardPixels, ("card"+to_string(d)+".bmp").c_str());
        for (int shape = 0; shape < 4; ++shape)
        {
            mode = shape % 3;
            expanded = shape == 3;
            const auto bounds = Widget::destination();
            Widget::Surface pxs;
            check(pxs.ensure(bounds.w, bounds.h), "desktop pixels");
            Widget::Painter{pxs}.compose();
            Widget::corners(pxs, bounds.r, Widget::palette().edge);
            if (capture)
                saveRaster(pxs, ("float"+to_string(d)+to_string(shape)+".bmp").c_str());
        }
    }
    railPixels.reset();
    cardPixels.reset();
    check(!railPixels.dc && !cardPixels.dc, "released GDI");
    puts("PASS direct rendering in both themes, all desktop and taskbar styles, surface release");
}
int main(int argc, char **argv)
{
    testing = true;
    SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
    try
    {
        languageTests();
        visibilityTests();
        layouts();
        renderSamples(argc == 2 && string(argv[1]) == "--capture");
        XiText::selectLanguage(2);
        renderSamples(argc == 2 && string(argv[1]) == "--capture-en");
        XiText::selectLanguage(1);
        puts("PASS layouts, hit regions, compact fallback, unavailable bars, user order, idle resources");
        if (argc == 2 && string(argv[1]) == "--inspect-shell")
        {
            inspectShell();
            exerciseHost();
        }
        return 0;
    }
    catch (const exception &ex)
    {
        puts(ex.what());
        return 1;
    }
}
