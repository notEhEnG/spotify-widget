using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Cadence.Windows;

internal static class NativeGlass
{
    public static void AnchorPopover(Window popup, FrameworkElement anchor, System.Windows.Controls.ScrollViewer rows)
    {
        var handle = new WindowInteropHelper(popup).Handle;
        var top = anchor.PointToScreen(new Point());
        var bottomRight = anchor.PointToScreen(new Point(anchor.ActualWidth, anchor.ActualHeight));
        var screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)top.X, (int)top.Y));
        var work = screen.WorkingArea;
        if (!GetWindowRect(handle, out var bounds) ||
            !GetWindowRect(new WindowInteropHelper(popup.Owner).Handle, out var card)) return;
        const int gap = 8;
        double scale = VisualTreeHelper.GetDpi(popup).DpiScaleY;
        int width = bounds.Right - bounds.Left, height = bounds.Bottom - bounds.Top;
        int aboveEdge = Math.Min(card.Top, (int)top.Y), belowEdge = Math.Max(card.Bottom, (int)bottomRight.Y);
        int above = aboveEdge - work.Top - 2 * gap;
        int below = work.Bottom - belowEdge - 2 * gap;
        int right = work.Right - card.Right - 2 * gap, left = card.Left - work.Left - 2 * gap;
        if (height > Math.Max(above, below) && width <= Math.Max(left, right))
        {
            rows.MaxHeight = Math.Clamp((work.Height - 2 * gap) / scale - 12, 1, rows.MaxHeight);
            popup.UpdateLayout();
            if (!GetWindowRect(handle, out bounds)) return;
            height = bounds.Bottom - bounds.Top;
            MoveWindow(handle, right >= width ? card.Right + gap : card.Left - width - gap,
                Math.Clamp((int)top.Y, work.Top + gap, Math.Max(work.Top + gap, work.Bottom - height - gap)));
            return;
        }
        if (Math.Max(above, below) / scale < 150)
        {
            aboveEdge = (int)top.Y;
            belowEdge = (int)bottomRight.Y;
            above = aboveEdge - work.Top - 2 * gap;
            below = work.Bottom - belowEdge - 2 * gap;
        }
        rows.MaxHeight = Math.Clamp(Math.Max(above, below) / scale - 12, 1, rows.MaxHeight);
        popup.UpdateLayout();
        if (!GetWindowRect(handle, out bounds)) return;
        height = bounds.Bottom - bounds.Top;
        int x = Math.Clamp((int)bottomRight.X - width, work.Left + gap, Math.Max(work.Left + gap, work.Right - width - gap));
        int y = height <= below || below >= above ? belowEdge + gap : aboveEdge - height - gap;
        MoveWindow(handle, x, y);
    }

    public static void PlaceBesideOwner(Window window, Window owner)
    {
        var handle = new WindowInteropHelper(window).Handle;
        var ownerHandle = new WindowInteropHelper(owner).Handle;
        if (!GetWindowRect(handle, out var bounds) || !GetWindowRect(ownerHandle, out var player)) return;
        var work = System.Windows.Forms.Screen.FromHandle(ownerHandle).WorkingArea;
        const int gap = 12;
        int width = bounds.Right - bounds.Left, height = bounds.Bottom - bounds.Top;
        int right = work.Right - player.Right - 2 * gap;
        int left = player.Left - work.Left - 2 * gap;
        int x = right >= width || right >= left ? player.Right + gap : player.Left - width - gap;
        int y = player.Top;
        if (Math.Max(left, right) < width)
        {
            if (work.Bottom - player.Bottom >= height + 2 * gap) { x = player.Left; y = player.Bottom + gap; }
            else if (player.Top - work.Top >= height + 2 * gap) { x = player.Left; y = player.Top - height - gap; }
        }
        MoveWindow(handle,
            Math.Clamp(x, work.Left + gap, Math.Max(work.Left + gap, work.Right - width - gap)),
            Math.Clamp(y, work.Top + gap, Math.Max(work.Top + gap, work.Bottom - height - gap)));
    }
    public static bool IsInsideWorkArea(FrameworkElement element)
    {
        if (PresentationSource.FromVisual(element) is not HwndSource source ||
            !GetWindowRect(source.Handle, out var bounds)) return false;
        var work = System.Windows.Forms.Screen.FromHandle(source.Handle).WorkingArea;
        return bounds.Left >= work.Left && bounds.Top >= work.Top &&
            bounds.Right <= work.Right && bounds.Bottom <= work.Bottom;
    }
    public static void KeepVisible(Window window, System.Drawing.Rectangle? workArea = null)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (!GetWindowRect(handle, out var bounds)) return;
        var work = workArea ?? System.Windows.Forms.Screen.FromHandle(handle).WorkingArea;
        int left = Math.Clamp(bounds.Left, work.Left + 12, Math.Max(work.Left + 12, work.Right - (bounds.Right - bounds.Left) - 12));
        int top = Math.Clamp(bounds.Top, work.Top + 12, Math.Max(work.Top + 12, work.Bottom - (bounds.Bottom - bounds.Top) - 12));
        MoveWindow(handle, left, top);
    }
    public static System.Drawing.Rectangle? WindowBounds(IntPtr handle) =>
        GetWindowRect(handle, out var bounds)
            ? System.Drawing.Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom)
            : null;

    public static System.Drawing.Point? WindowOrigin(IntPtr handle) =>
        GetWindowRect(handle, out var bounds) ? new System.Drawing.Point(bounds.Left, bounds.Top) : null;

    public static void MoveWindow(IntPtr handle, int left, int top)
    {
        const uint noSize = 0x0001, noZOrder = 0x0004, noActivate = 0x0010;
        SetWindowPos(handle, IntPtr.Zero, left, top, 0, 0, noSize | noZOrder | noActivate);
    }
    [StructLayout(LayoutKind.Sequential)] private struct RectangleInt { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RectangleInt bounds);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
}
