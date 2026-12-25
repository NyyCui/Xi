// Isolated visual test. No shell integration, input hooks or production database.
#define wWinMain XiUnusedMain
#include "../Core/main.cpp"
#undef wWinMain
#include <stdexcept>
void check(bool ok, const char *message)
{
    if (!ok)
        throw runtime_error(message);
}
void image(const W &kind)
{
    auto &s = Widget::canvas;
    BITMAPINFOHEADER hdr{sizeof(BITMAPINFOHEADER), s.w, -s.h, 1, 32, BI_RGB};
    FILE *f = nullptr;
    W path = L"outmotion\\" + kind + L"-" + to_wstring(dpi) + L".bmp";
    check(!_wfopen_s(&f, path.c_str(), L"wb"), "image");
    BITMAPFILEHEADER file{};
    file.bfType = 0x4D42;
    file.bfOffBits = sizeof(file) + sizeof(hdr);
    file.bfSize = file.bfOffBits + s.w * s.h * 4;
    fwrite(&file, sizeof(file), 1, f);
    fwrite(&hdr, sizeof(hdr), 1, f);
    for (int i = 0; i < s.w * s.h; i++)
    {
        DWORD p = s.pixel[i], q = (p & 0xFFFFFF) + Widget::mix(0, 0xBDCCE7, 255 - (p >> 24));
        fwrite(&q, 4, 1, f);
    }
    fclose(f);
}
void test()
{
    testing = true;
    SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
    wnd = CreateWindowExW(WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_LAYERED, L"STATIC", L"Xi.MotionTest", WS_POPUP, 0,
                          0, 1, 1, nullptr, nullptr, GetModuleHandle(nullptr), nullptr);
    check(wnd != nullptr, "window");
    cfg.glass = cfg.net = true;
    perf.cpu = 18;
    perf.ram = 62;
    perf.rx = 3565158;
    for (int i = 0; i < 36; i++)
        for (int k = 0; k < 3; k++)
            history[k][i] = k == 0 ? 10 + i % 5 * 10 : k == 1 ? 54 + i % 8 : 40 + int(36 * sin(i * .5));
    for (int scale : {96, 120, 144, 192})
    {
        dpi = scale;
        for (int n : {-1, 1})
        {
            axis = n;
            auto a = work();
            yPos = n == 1 ? a.top + px(24) : a.bottom - px(102);
            for (int compact : {0, 1, 2})
            {
                mode = compact;
                dark = n < 0;
                pinned = expanded = false;
                layout();
                check(Widget::actual.w == px(mode == 2 ? 6 : mode == 1 ? 76 : 302), "rest");
                if (n > 0)
                    image(mode == 0 ? L"bar" : mode == 1 ? L"vertical" : L"strip");
                auto edge = [&]() {
                    auto b = Widget::actual;
                    check(n > 0 ? b.left + b.w == a.right : b.left == a.left, "drift");
                    check(b.top >= a.top && b.top + b.h <= a.bottom, "vertical overflow");
                };
                edge();
                expanded = true;
                layout(true);
                if (Widget::duration)
                {
                    Widget::frame(Widget::started + 75);
                    edge();
                    auto old = Widget::actual;
                    expanded = false;
                    layout(true);
                    Widget::frame(Widget::started);
                    check(Widget::actual.w == old.w && Widget::actual.h == old.h, "interruption jump");
                    Widget::frame(Widget::started + 45);
                    edge();
                    expanded = true;
                    layout(true);
                    for (int t = 1; t < 260; t += 10)
                    {
                        Widget::frame(Widget::started + t);
                        edge();
                    }
                }
                check(!Widget::duration && Widget::actual.w == px(300), "panel");
                if (mode == 2)
                    image(dark ? L"dark" : L"light");
                expanded = false;
                layout(true);
                for (int t = 1; t < 230; t += 15)
                {
                    Widget::frame(Widget::started + t);
                    edge();
                }
                check(!Widget::duration && !Widget::source.bmp && !Widget::target.bmp, "resources");
            }
        }
    }
    cfg.low = true;
    expanded = true;
    layout(true);
    check(!Widget::duration, "power saver");
    check(Widget::hit(270, 210) == Widget::Preferences && Widget::hit(266, 23) == Widget::Pin, "buttons");
    DestroyWindow(wnd);
}
int main()
{
    try
    {
        test();
        puts("PASS horizontal, vertical, strip, both sides, DPI 100/125/150/200, reverse, power saver");
        return 0;
    }
    catch (const exception &e)
    {
        puts(e.what());
        return 1;
    }
}
