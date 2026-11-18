using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Cadence.Windows;

internal static class NativeGlass
{
    public static void AnchorPopover(Window popup, FrameworkElement anchor)
    {
        var handle = new WindowInteropHelper(popup).Handle;
        if (!GetWindowRect(handle, out var bounds)) return;
        var top = anchor.PointToScreen(new Point());
        var bottomRight = anchor.PointToScreen(new Point(anchor.ActualWidth, anchor.ActualHeight));
        var screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)top.X, (int)top.Y));
        var work = screen.WorkingArea;
        int width = bounds.Right - bounds.Left, height = bounds.Bottom - bounds.Top;
        int preferredTop = (int)top.Y - height - 8;
        if (preferredTop < work.Top + 8) preferredTop = (int)bottomRight.Y + 8;
        int x = Math.Clamp((int)bottomRight.X - width, work.Left + 8, Math.Max(work.Left + 8, work.Right - width - 8));
        int y = Math.Clamp(preferredTop, work.Top + 8, Math.Max(work.Top + 8, work.Bottom - height - 8));
        SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0, 0x0015);
    }
    public static bool IsInsideWorkArea(FrameworkElement element)
    {
        if (PresentationSource.FromVisual(element) is not HwndSource source ||
            !GetWindowRect(source.Handle, out var bounds)) return false;
        var work = System.Windows.Forms.Screen.FromHandle(source.Handle).WorkingArea;
        return bounds.Left >= work.Left && bounds.Top >= work.Top &&
            bounds.Right <= work.Right && bounds.Bottom <= work.Bottom;
    }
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
