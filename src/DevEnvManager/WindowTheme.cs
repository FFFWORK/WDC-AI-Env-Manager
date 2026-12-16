using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace DevEnvManager;

public static class WindowTheme
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int attribute,
        ref int attributeValue,
        int attributeSize);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int command);

    public static void ForceShow(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd != IntPtr.Zero)
            {
                ShowWindow(hwnd, 5); // SW_SHOW
            }
        }
        catch
        {
            // The normal Show path already ran.
        }
    }

    public static void ApplyDarkTitleBar(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            var enabled = 1;
            DwmSetWindowAttribute(hwnd, 20, ref enabled, sizeof(int));
            DwmSetWindowAttribute(hwnd, 19, ref enabled, sizeof(int));

            var corner = 2;
            DwmSetWindowAttribute(hwnd, 33, ref corner, sizeof(int));

            var caption = ColorRef(13, 15, 20);
            var text = ColorRef(237, 241, 248);
            var border = ColorRef(42, 48, 60);
            DwmSetWindowAttribute(hwnd, 35, ref caption, sizeof(int));
            DwmSetWindowAttribute(hwnd, 36, ref text, sizeof(int));
            DwmSetWindowAttribute(hwnd, 34, ref border, sizeof(int));
        }
        catch
        {
            // The standard title bar remains usable if DWM attributes aren't supported.
        }
    }

    private static int ColorRef(byte r, byte g, byte b)
        => r | (g << 8) | (b << 16);
}
