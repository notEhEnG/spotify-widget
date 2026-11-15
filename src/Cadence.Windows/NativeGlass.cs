using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Cadence.Windows;

internal static class NativeGlass
{
    public static void KeepVisible(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        GetWindowRect(handle, out var bounds);
        var work = System.Windows.Forms.Screen.FromHandle(handle).WorkingArea;
        int left = Math.Clamp(bounds.Left, work.Left + 12, Math.Max(work.Left + 12, work.Right - (bounds.Right - bounds.Left) - 12));
        int top = Math.Clamp(bounds.Top, work.Top + 12, Math.Max(work.Top + 12, work.Bottom - (bounds.Bottom - bounds.Top) - 12));
        SetWindowPos(handle, IntPtr.Zero, left, top, 0, 0, 0x0015);
    }
    public static bool Apply(Window window)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621) || SystemParameters.HighContrast) return false;
        var handle = new WindowInteropHelper(window).Handle;
        int dark = 1, acrylic = 3;
        _ = DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
        if (DwmSetWindowAttribute(handle, 38, ref acrylic, sizeof(int)) != 0) return false;
        var margins = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        if (DwmExtendFrameIntoClientArea(handle, ref margins) != 0) return false;
        if (HwndSource.FromHwnd(handle)?.CompositionTarget is { } target) target.BackgroundColor = Colors.Transparent;
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins { public int Left, Right, Top, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct RectangleInt { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RectangleInt bounds);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins margins);
}
