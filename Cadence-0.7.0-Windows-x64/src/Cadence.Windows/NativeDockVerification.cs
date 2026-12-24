using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using DrawingPoint = System.Drawing.Point;
using DrawingRectangle = System.Drawing.Rectangle;
using Forms = System.Windows.Forms;

namespace Cadence.Windows;

public partial class WidgetWindow
{
    private async Task VerifyNativeDockingAsync()
    {
        // Exercise the production drag path with controlled positions and real Win32 bounds.
        // The check does not take ownership of the desktop pointer.
        if (_source is not { } source) throw new InvalidOperationException("Cadence has no native window.");
        var work = Forms.Screen.FromHandle(source.Handle).WorkingArea;
        var dpi = DockScale;
        int X(double dip) => (int)Math.Round(dip * dpi.M11);
        int Y(double dip) => (int)Math.Round(dip * dpi.M22);
        int center = work.Left + work.Width / 2;
        DrawingRectangle Bounds() => NativeGlass.WindowBounds(source.Handle)
            ?? throw new InvalidOperationException("Cannot read the native window bounds.");
        void ResetToMiddle()
        {
            var bounds = Bounds();
            NativeGlass.MoveWindow(source.Handle, center - bounds.Width / 2, work.Top + Y(175));
        }
        void Drag(DrawingPoint from, DrawingPoint to, bool sendMove = true)
        {
            StartDrag(from, Bounds().Location);
            if (sendMove)
                MoveDraggedCard(new DrawingPoint((from.X + to.X) / 2, (from.Y + to.Y) / 2));
            CompleteCardDrag(to);
            UpdateLayout();
        }
        void DockRight()
        {
            ResetToMiddle();
            var r = Bounds();
            Drag(new DrawingPoint(r.Left + X(66), r.Top + Y(20)), new DrawingPoint(work.Right - X(10), r.Top + Y(20)), sendMove: false);
        }
        void DockTop()
        {
            ResetToMiddle();
            var r = Bounds();
            Drag(new DrawingPoint(center, r.Top + Y(28)), new DrawingPoint(center + X(115), work.Top + Y(4)));
        }

        await Task.Delay(120);
        var size = Bounds().Size;
        DockRight();
        var tab = Bounds();
        Require(_dockLayout == DockLayout.RightTab && tab.Right == work.Right && Math.Abs(tab.Width - X(EdgeTabWidth)) <= 1,
            "A drag that reaches the right edge on mouse-up creates an actual right-edge window");
        var tabCenter = new DrawingPoint(tab.Left + tab.Width / 2, tab.Top + tab.Height / 2);
        Drag(tabCenter, tabCenter);
        Require(_dockLayout == DockLayout.Floating && Bounds().Size == size && work.Contains(Bounds()),
            "Clicking the tab restores the full player inside the monitor");

        DockRight();
        tab = Bounds();
        tabCenter = new DrawingPoint(tab.Left + tab.Width / 2, tab.Top + tab.Height / 2);
        Drag(tabCenter, new DrawingPoint(work.Right - X(188), tabCenter.Y));
        Require(_dockLayout == DockLayout.Floating && Bounds().Size == size && work.Contains(Bounds()),
            "Dragging the tab inward restores the floating player without re-docking");

        DockTop();
        var top = Bounds();
        Require(_dockLayout == DockLayout.TopPlayer && top.Top == work.Top + Y(8) &&
            Math.Abs(top.Left + top.Width / 2 - center) <= 1 && Math.Abs(top.Height - Y(TopPlayerHeight)) <= 1,
            "Dropping slightly off-center still places the compact player in the exact top center");
        var title = new DrawingPoint(top.Left + X(90), top.Top + Y(22));
        Drag(title, new DrawingPoint(center, work.Top + Y(162)));
        Require(_dockLayout == DockLayout.Floating && Bounds().Size == size && work.Contains(Bounds()),
            "Dragging the top player down restores the full-sized window");

        DockTop();
        top = Bounds();
        SetDockDetails(true);
        UpdateLayout();
        var expanded = Bounds();
        Require(_dockLayout == DockLayout.TopPlayer && expanded.Top == top.Top && expanded.Left == top.Left &&
            expanded.Width == top.Width && Math.Abs(expanded.Height - Y(TopDetailsHeight)) <= 1,
            "The top details panel expands down without moving the native dock position");
        SetDockDetails(false);
        UpdateLayout();
        Require(Bounds() == top, "The collapsed details panel restores the original dock rectangle");
        OpenImmersive();
        var scene = _immersive ?? throw new InvalidOperationException("No immersive window.");
        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        var fullscreen = NativeGlass.WindowBounds(new System.Windows.Interop.WindowInteropHelper(scene).Handle);
        Require(fullscreen == Forms.Screen.FromHandle(source.Handle).Bounds,
            $"Immersive covers the full native monitor including the taskbar ({fullscreen})");
        var button = scene.Player.VisualizerButton;
        var keyboard = System.Windows.Input.Keyboard.PrimaryDevice;
        scene.RaiseEvent(new System.Windows.Input.KeyEventArgs(keyboard,
            System.Windows.PresentationSource.FromVisual(scene)!, Environment.TickCount, System.Windows.Input.Key.Tab)
            { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent });
        button.Focus();
        Require(button.IsKeyboardFocused && scene.KeyboardCue.IsVisible, "Tab navigation shows a local keyboard indicator");
        button.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,
            Environment.TickCount, System.Windows.Input.MouseButton.Left)
            { RoutedEvent = System.Windows.Input.Mouse.PreviewMouseDownEvent });
        button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Require(scene.Visualizer is MidnightScene && !scene.KeyboardCue.IsVisible &&
            System.Windows.Documents.AdornerLayer.GetAdornerLayer(button)?.GetAdorners(button) is not { Length: > 0 },
            "A pointer press clears keyboard feedback without leaving an outline on the scene icon");
        scene.ExitButton.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Require(_immersive is null && Bounds() == top && _dockLayout == DockLayout.TopPlayer,
            "Closing immersive preserves the native dock position and layout");
        RestoreFloatingFromDock();
        Require(_dockLayout == DockLayout.Floating && Bounds().Size == size && work.Contains(Bounds()),
            "Expanding the top player restores the full card below the dock");

        NativeGlass.MoveWindow(source.Handle, work.Left + X(24), work.Top + Y(145));
        var start = Bounds();
        Drag(new DrawingPoint(start.Left + X(58), start.Top + Y(23)), new DrawingPoint(work.Left + X(30), work.Top + Y(2)));
        Require(_dockLayout == DockLayout.Floating && work.Contains(Bounds()),
            "A drop outside both snap zones clamps the entire floating widget to the work area");

        string directory = VerificationDirectory();
        await File.WriteAllTextAsync(Path.Combine(directory, "native-dock-verification.json"), JsonSerializer.Serialize(new
        {
            status = "PASS", checks = _checks, dpi = dpi.M11 * 96,
            workArea = new { work.Left, work.Top, work.Width, work.Height },
            pointerInput = "Simulated coordinates through the production drag path",
            windowPositions = "Read with GetWindowRect from the actual Cadence HWND",
            liveSpotifyCommandsSent = 0
        }, new JsonSerializerOptions { WriteIndented = true }));
        await QuitAsync();
    }
}
