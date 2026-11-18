using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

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
    [StructLayout(LayoutKind.Sequential)] private struct RectangleInt { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RectangleInt bounds);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
}
