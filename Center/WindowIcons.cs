using System.Runtime.InteropServices;
using WinRT.Interop;

namespace Xi;

public partial class App
{
    // The .NET apphost embeds the brand as its first icon group. Request both
    // window sizes explicitly so the shell never scales its generic WinUI icon.
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern uint PrivateExtractIconsW(string path, int index, int width, int height, out nint icon, nint iconId, uint count, uint flags);
    [DllImport("user32.dll")]
    static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll", ExactSpelling = true)]
    static extern nint SendMessageW(nint hwnd, uint msg, nint wParam, nint lParam);
    [DllImport("user32.dll")]
    static extern int GetSystemMetricsForDpi(int index, uint dpi);

    nint smallIcon, largeIcon;
    uint iconDpi;
    void UpdateWindowIcons()
    {
        var hwnd = WindowNative.GetWindowHandle(win);
        var dpi = GetDpiForWindow(hwnd);
        if (dpi == iconDpi || Environment.ProcessPath is not string path) return;
        void Apply(int kind, int size, ref nint current)
        {
            if (PrivateExtractIconsW(path, 0, size, size, out var icon, 0, 1, 0) != 1 || icon == 0) return;
            SendMessageW(hwnd, 0x0080, kind, icon); // WM_SETICON
            if (current != 0) DestroyIcon(current);
            current = icon;
        }
        Apply(0, GetSystemMetricsForDpi(49, dpi), ref smallIcon); // SM_CXSMICON
        Apply(1, GetSystemMetricsForDpi(11, dpi), ref largeIcon); // SM_CXICON
        if (smallIcon != 0 && largeIcon != 0) iconDpi = dpi;
    }
    void CheckWindowIcons(nint hwnd)
    {
        const uint WM_GETICON = 0x007F;
        if (smallIcon == 0 || largeIcon == 0 ||
            SendMessageW(hwnd, WM_GETICON, 0, 0) != smallIcon ||
            SendMessageW(hwnd, WM_GETICON, 1, 0) != largeIcon)
            throw new InvalidOperationException("Window icon handles not installed");
    }
    void ReleaseWindowIcons()
    {
        if (largeIcon != 0) DestroyIcon(largeIcon);
        if (smallIcon != 0) DestroyIcon(smallIcon);
        largeIcon = smallIcon = 0;
    }
}
