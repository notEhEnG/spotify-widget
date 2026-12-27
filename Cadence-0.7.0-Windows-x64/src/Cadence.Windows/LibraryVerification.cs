using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Cadence.Core;

namespace Cadence.Windows;

public partial class WidgetWindow
{
    private async Task VerifyLibraryAsync(ImmersiveWindow scene, string directory)
    {
        static IEnumerable<T> Elements<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T match) yield return match;
                foreach (var item in Elements<T>(child)) yield return item;
            }
        }
        var drawer = scene.Library;
        void Press(Key key) => scene.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(scene)!, Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        async Task Layout()
        {
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
            scene.UpdateLayout();
        }
        void Click(string label)
        {
            scene.UpdateLayout();
            var button = Elements<Button>(drawer).First(b => AutomationProperties.GetName(b) == label);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        async Task Capture(string name, string expected)
        {
            scene.ClearNotice();
            await Layout();
            var area = drawer.TranslatePoint(new Point(), scene);
            Require(drawer.IsOpen && drawer.ActualWidth > 300 && drawer.ActualHeight > 390 &&
                area.X >= 0 && area.Y >= 0 && area.X + drawer.ActualWidth <= scene.ActualWidth &&
                area.Y + drawer.ActualHeight <= scene.ActualHeight, name + " drawer stays within window");
            var row = Elements<TextBlock>(drawer).FirstOrDefault(t => t.Text == expected && t.IsVisible);
            Require(row != null && row.ActualWidth > 40 && row.TranslatePoint(new Point(), drawer).Y < drawer.ActualHeight,
                name + " shows " + expected);
            ScreenshotElement((FrameworkElement)scene.Content, directory, name);
        }
        Require(Connect is DemoSpotifyClient && OfflineLibrary, "Library verification cannot use the Spotify service");
        var original = (scene.ActualWidth, scene.ActualHeight, scene.MinWidth, scene.MinHeight);
        for (int i = 0; i < 2; i++)
        {
            int width = i == 0 ? 1440 : 390, height = i == 0 ? 900 : 844;
            scene.MinWidth = width;
            scene.MinHeight = height;
            scene.Width = width;
            scene.Height = height;
            string suffix = i == 0 ? "" : "-portrait";
            await Layout();
            if (i == 0) Press(Key.P);
            else scene.Player.LibraryButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(280);
            var root = (FrameworkElement)scene.Content;
            Require(Math.Abs(root.ActualWidth - width) < 1 && Math.Abs(root.ActualHeight - height) < 1,
                "Requested library viewport is rendered at " + width + " × " + height +
                "; measured " + root.ActualWidth + " × " + root.ActualHeight);
            await Capture("60-pinned" + suffix, "Evening commute");
            if (i == 0)
            {
                Click("Pin a Spotify link");
                await Layout();
                var fields = Elements<TextBox>(drawer).ToArray();
                fields[0].Text = "Sunday coffee";
                fields[1].Text = "https://open.spotify.com/playlist/1234567890123456789012?si=sample";
                Click("Save pin");
                Require(Pins.Items.Count == 4 && Pins.Items[^1].Name == "Sunday coffee", "Drawer adds an in-memory pin without tracking");
                Click("Manage pins");
                Click("Move down");
                Click("Rename or remove");
                await Layout();
                Elements<TextBox>(drawer).First().Text = "Renamed";
                Click("Save pin");
                Require(Pins.Items[0].Name == "Renamed" && Pins.Items[1].Name == "Evening commute", "Pin order and title change independently");
                Click("Rename or remove");
                Click("Remove pin");
                Require(Pins.Items.Count == 3, "Pin removal leaves other links intact");
                Click("Recent");
                await Layout();
                Require(Elements<TextBlock>(drawer).Any(t => t.Text == _snapshot.Title), "Local history shows the current fixture");
                Click("Marked");
                await Layout();
                Require(Elements<TextBlock>(drawer).Any(t => t.Text.StartsWith("MARKED ON THIS PC", StringComparison.Ordinal)),
                    "Local marks remain available independently");
                Click("Pinned");
            }
            Require(!scene.ControlsHidden && scene.HoldControls &&
                (i == 0 ? scene.Lyrics.Margin.Right >= drawer.ActualWidth : scene.Lyrics.Margin.Right < drawer.ActualWidth),
                "Library keeps HUD visible and adapts to screen width" + suffix);
            Click("Spotify library");
            await Capture("61-playlists" + suffix, "Night train");
            var search = Elements<TextBox>(drawer).First();
            search.Text = "Night";
            await Layout();
            Require(!Elements<TextBlock>(drawer).Any(t => t.Text == "Window seat"), "Instant playlist filtering" + suffix);
            Click("Night train · 8 tracks");
            await Capture("62-track-list" + suffix, "Sign");
            Click("Add to queue");
            Click("Up Next");
            await Capture("63-queue" + suffix, "Sign");
            Require((await Connect.GetQueueAsync()).Upcoming.Count == 6 + i, "Queue action changes only the demo fixture" + suffix);
            Click("Liked Songs");
            await Capture("64-liked" + suffix, "After the Rain");
            Click("Search and devices");
            await Layout();
            Elements<TextBox>(drawer).First().Text = "Blue";
            Click("Search Spotify");
            await Capture("65-devices" + suffix, "Blue Hour");
            Press(Key.Escape);
            Require(!drawer.IsOpen && scene.IsVisible, "Escape closes the library before leaving fullscreen" + suffix);
        }
        scene.MinWidth = original.MinWidth;
        scene.MinHeight = original.MinHeight;
        scene.Width = original.ActualWidth;
        scene.Height = original.ActualHeight;
        await Layout();
    }
}
