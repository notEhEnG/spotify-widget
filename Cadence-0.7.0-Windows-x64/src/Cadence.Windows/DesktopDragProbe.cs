using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Cadence.Windows;

/// <summary>Explicit developer-only desktop interaction check. Moves only this demo window.</summary>
internal static class DesktopDragProbe
{
    public static string LastClick { get; private set; } = "";
    public static string LastDrag { get; private set; } = "";
    public static void CaptureWindow(FrameworkElement element, string path)
    {
        var source = (HwndSource?)PresentationSource.FromVisual(element);
        if (source is null) return;
        GetWindowRect(source.Handle, out var rectangle);
        using var bitmap = new System.Drawing.Bitmap(rectangle.Right - rectangle.Left, rectangle.Bottom - rectangle.Top);
        using (var graphics = System.Drawing.Graphics.FromImage(bitmap)) graphics.CopyFromScreen(rectangle.Left, rectangle.Top, 0, 0, bitmap.Size);
        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }
    public static async Task ClickAsync(FrameworkElement element)
    {
        var point = element.PointToScreen(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
        var source = (HwndSource?)PresentationSource.FromVisual(element);
        GetWindowRect(source?.Handle ?? IntPtr.Zero, out var rectangle);
        LastClick = $"point={point}, hwnd={source?.Handle}, hwndRect={rectangle.Left},{rectangle.Top},{rectangle.Right},{rectangle.Bottom}, size={element.ActualWidth},{element.ActualHeight}";
        GetCursorPos(out var cursor);
        try
        {
            await Task.Run(() => { bool moved = SetCursorPos((int)point.X, (int)point.Y); Thread.Sleep(60); GetCursorPos(out var actual); LastClick += $", moved={moved}, physical={actual.X},{actual.Y}, hit={WindowFromPoint(actual)}"; Mouse(0x0002); Thread.Sleep(50); Mouse(0x0004); });
            await Task.Delay(150);
        }
        finally { Mouse(0x0004); SetCursorPos(cursor.X, cursor.Y); }
    }
    public static async Task HoverAsync(FrameworkElement element, int waitMilliseconds)
    {
        var point = element.PointToScreen(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
        GetCursorPos(out var cursor);
        try
        {
            if (!SetCursorPos((int)point.X, (int)point.Y))
                throw new InvalidOperationException("Windows rejected the hover probe mouse move.");
            await Task.Delay(waitMilliseconds);
        }
        finally { SetCursorPos(cursor.X, cursor.Y); }
    }
    public static async Task<bool> DragAsync(Window window, FrameworkElement surface, double xFraction = 0.5, double yFraction = 0.5, bool resize = false, Func<bool>? check = null,
        Action<int, int>? duringDrag = null)
    {
        var origin = new Point(window.Left, window.Top);
        var originalSize = new Size(window.Width, window.Height);
        var start = surface.PointToScreen(new Point(surface.ActualWidth * xFraction, surface.ActualHeight * yFraction));
        var source = (HwndSource?)PresentationSource.FromVisual(surface);
        GetCursorPos(out var cursor);
        try
        {
            await Task.Run(() =>
            {
                SetCursorPos((int)start.X, (int)start.Y);
                Thread.Sleep(80);
                GetCursorPos(out var actual);
                LastDrag = $"target={source?.Handle}, pointer={actual.X},{actual.Y}, hit={WindowFromPoint(actual)}";
                Mouse(0x0002);
                for (int step = 1; step <= 6; step++)
                {
                    Thread.Sleep(40);
                    int x = step * 12, y = step * 6;
                    SetCursorPos((int)start.X + x, (int)start.Y + y);
                    if (duringDrag is not null)
                    {
                        // Give the injected pointer move time to reach the window before probing its position.
                        Thread.Sleep(20);
                        window.Dispatcher.Invoke(() => duringDrag(x, y), System.Windows.Threading.DispatcherPriority.Background);
                    }
                }
                Thread.Sleep(60);
                Mouse(0x0004);
            });
            await Task.Delay(100);
            LastDrag += $", before={origin}/{originalSize}, after={window.Left},{window.Top}/{window.Width},{window.Height}";
            if (check is not null) return check();
            return resize
                ? window.Width > originalSize.Width + 20 && window.Height > originalSize.Height + 10 &&
                    Math.Abs(window.Left - origin.X) < 1 && Math.Abs(window.Top - origin.Y) < 1
                : window.Left > origin.X + 20 && window.Top > origin.Y + 10;
        }
        finally
        {
            Mouse(0x0004);
            SetCursorPos(cursor.X, cursor.Y);
            window.Left = origin.X; window.Top = origin.Y;
            if (resize) { window.Width = originalSize.Width; window.Height = originalSize.Height; }
        }
    }
    private static void Mouse(uint flags)
    {
        var input = new Input { Type = 0, Mouse = new MouseInput { Flags = flags } };
        if (SendInput(1, new[] { input }, Marshal.SizeOf<Input>()) != 1) throw new InvalidOperationException("Windows rejected the drag probe mouse input.");
    }
    public static async Task PressKeyAsync(ushort key)
    {
        var down = new Input { Type = 1, Keyboard = new KeyboardInput { Key = key } };
        var up = new Input { Type = 1, Keyboard = new KeyboardInput { Key = key, Flags = 2 } };
        if (SendInput(2, new[] { down, up }, Marshal.SizeOf<Input>()) != 2)
            throw new InvalidOperationException("Windows rejected the demo keyboard input.");
        await Task.Delay(110);
    }
    [StructLayout(LayoutKind.Sequential)] private struct PointInt { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct RectangleInt { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MouseInput { public int X, Y; public uint Data, Flags, Time; public UIntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct KeyboardInput { public ushort Key, Scan; public uint Flags, Time; public UIntPtr Extra; }
    [StructLayout(LayoutKind.Explicit, Size = 40)] private struct Input
    { [FieldOffset(0)] public uint Type; [FieldOffset(8)] public MouseInput Mouse; [FieldOffset(8)] public KeyboardInput Keyboard; }
    [DllImport("user32.dll", EntryPoint = "GetPhysicalCursorPos")] private static extern bool GetCursorPos(out PointInt point);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RectangleInt rectangle);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(PointInt point);
    [DllImport("user32.dll", EntryPoint = "SetPhysicalCursorPos")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, Input[] inputs, int size);
}
