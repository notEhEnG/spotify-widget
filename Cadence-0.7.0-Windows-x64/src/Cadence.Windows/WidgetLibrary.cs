using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Cadence.Core;

namespace Cadence.Windows;

internal sealed record HeardTrack(string Key, string Title, string Artist, ImageSource? Cover, string? Uri = null);

public partial class WidgetWindow
{
    private readonly List<HeardTrack> _heard = [];
    private readonly CancellationTokenSource _libraryLife = new();
    private CancellationTokenSource? _signIn;
    private StackPanel? _connectSettings;
    private ISpotifyClient? _connect;
    private PinnedPlaylistStore? _pinStore;
    private int _markVersion;
    private string? _likedKey;
    internal bool OfflineLibrary => _demo || _verify || _arguments.Contains("--probe");
    internal bool LibraryReduced => _settings.ReducedMotion;
    private static string LibraryData => Path.Combine(AppContext.BaseDirectory, "data");
    internal ISpotifyClient Connect => _connect ??= OfflineLibrary ? new DemoSpotifyClient() : new SpotifyClient(LibraryData);
    internal PinnedPlaylistStore Pins
    {
        get
        {
            if (_pinStore != null) return _pinStore;
            var store = new PinnedPlaylistStore(OfflineLibrary ? null : Path.Combine(LibraryData, "pinned-playlists.json"));
            if (OfflineLibrary)
            {
                store.Pin("Evening commute", "spotify:playlist:0000000000000000000001");
                store.Pin("After the rain", "spotify:album:0000000000000000000002");
                store.Pin("Blue Hour", "spotify:track:0000000000000000000004");
            }
            return _pinStore = store;
        }
    }
    internal IReadOnlyList<HeardTrack> Recent => _heard;
    internal IEnumerable<HeardTrack> Favorites()
    {
        foreach (var key in _settings.MarkedTracks.Reverse())
        {
            var stored = _heard.Find(row => row.Key == key);
            if (stored != null) { yield return stored; continue; }
            var parts = key.Split('\u001f');
            if (parts.Length >= 2) yield return new(key, parts[1], parts[0], null);
        }
    }

    private void OnLibraryTrackChanged()
    {
        _markVersion++;
        SpotifyMarkBusy = false;
        _likedKey = null;
        if (MarkKey is { } key)
        {
            var prior = _heard.Find(row => row.Key == key);
            if (prior != null) _heard.Remove(prior);
            _heard.Insert(0, new(key, _snapshot.Title, _snapshot.Artist, prior?.Cover, prior?.Uri));
            if (_heard.Count > 100) _heard.RemoveAt(100);
            OnLibraryArtworkChanged();
        }
        UpdateTrackMark();
        _immersive?.Library.TrackChanged();
        if (UseRemoteMarks) _ = SyncLikeAsync(null);
    }

    private void OnLibraryArtworkChanged()
    {
        if (_heard.Count == 0 || _heard[0].Key != MarkKey || LargeArtwork.Source is not BitmapSource art ||
            _heard[0].Cover == art) return;
        // Small detached thumbnails keep the history bounded; original covers stay out of the journal.
        var thumbnail = new RenderTargetBitmap(56, 56, 96, 96, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) dc.DrawImage(art, new Rect(0, 0, 56, 56));
        thumbnail.Render(visual);
        thumbnail.Freeze();
        _heard[0] = _heard[0] with { Cover = thumbnail };
        _immersive?.Library.TrackChanged();
    }

    private bool UseRemoteMarks => _settings.SyncSpotifyLikes && Connect.IsConnected && MarkKey != null &&
        (OfflineLibrary || _snapshot.Source.Contains("spotify", StringComparison.OrdinalIgnoreCase));
    internal bool SpotifyMarkActive => UseRemoteMarks && _likedKey != null && _likedKey == MarkKey;
    internal bool SpotifyMarkBusy { get; private set; }

    private void OnLocalMarkChanged(bool marked)
    {
        _immersive?.Library.TrackChanged();
        if (UseRemoteMarks) _ = SyncLikeAsync(marked);
        else _immersive?.Notify(marked ? "Marked on this PC" : "Local mark removed");
    }

    private async Task SyncLikeAsync(bool? desired)
    {
        if (!UseRemoteMarks || MarkKey is not { } key) return;
        int version = ++_markVersion;
        var ct = _libraryLife.Token;
        bool Current() => !_disposed && version == _markVersion && key == MarkKey;
        SpotifyMarkBusy = desired.HasValue;
        UpdateTrackMark();
        try
        {
            var remote = await Connect.GetCurrentTrackAsync(ct);
            if (!Current()) return;
            if (remote == null || !string.Equals(_snapshot.Title.Trim(), remote.Title.Trim(), StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(_snapshot.Artist.Trim(), remote.Artist.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                if (desired.HasValue) LibraryNotice("Local change only. Spotify is playing a different track.");
                return;
            }
            if (_heard.Count > 0 && _heard[0].Key == key) _heard[0] = _heard[0] with { Uri = remote.Uri };
            bool liked;
            if (desired is bool value)
            {
                await Connect.SetLikedAsync(remote.Uri, value, ct);
                liked = value;
                if (Current()) LibraryNotice(value ? "Liked on Spotify" : "Removed from Liked Songs");
            }
            else liked = await Connect.IsLikedAsync(remote.Uri, ct);
            if (Current()) _likedKey = liked ? key : null;
        }
        catch (Exception error)
        {
            if (Current()) LibraryNotice("Local marks available. " + LibraryError(error));
        }
        finally
        {
            if (Current())
            {
                SpotifyMarkBusy = false;
                UpdateTrackMark();
                RenderPosition();
                _immersive?.Library.TrackChanged();
            }
        }
    }

    internal static string LibraryError(Exception error) => error switch
    {
        SpotifyException e => e.Message,
        OperationCanceledException => "Request cancelled or timed out.",
        InvalidDataException => "Check the format of pinned-playlists.json.",
        ArgumentException e => e.Message,
        _ => "Connection unavailable. Try again shortly."
    };

    internal void LibraryNotice(string message)
    {
        if (_immersive is { } scene) scene.Notify(message);
        else ShowNotice(message);
    }

    internal void OpenSpotifyUri(string? uri, string text)
    {
        if (OfflineLibrary) { LibraryNotice("Demo only · Spotify stays closed"); return; }
        string target = PinnedPlaylistStore.ParseUri(uri) ?? "spotify:search:" + Uri.EscapeDataString(text);
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        { LibraryNotice("Install Spotify desktop to open this link."); }
    }

    internal void CopySong(string text)
    {
        if (OfflineLibrary) { LibraryNotice("Demo only · Clipboard unchanged"); return; }
        try { Clipboard.SetText(text); LibraryNotice("Track copied"); }
        catch (ExternalException) { LibraryNotice("Clipboard is busy. Try again."); }
    }

    internal static TextBox LibraryInput(string label, int max = 120)
    {
        var input = new TextBox { MaxLength = max, FontSize = 13, Foreground = Brushes.White, CaretBrush = Brushes.White,
            Background = new SolidColorBrush(Color.FromRgb(25, 30, 43)), Padding = new Thickness(9, 7, 9, 7),
            BorderBrush = new SolidColorBrush(Color.FromRgb(98, 111, 135)), Margin = new Thickness(0, 4, 0, 6), ToolTip = label };
        AutomationProperties.SetName(input, label);
        return input;
    }

    private void AddSpotifySettings(StackPanel panel)
    {
        _connectSettings = panel;
        panel.Children.Clear();
        panel.Children.Add(new TextBlock { Text = "Spotify Connect (optional)", Foreground = Brushes.White,
            FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 10, 0, 5), FontSize = 13 });
        TextBlock Hint(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightGray,
            FontSize = 12, Margin = new Thickness(4, 4, 4, 6) };
        panel.Children.Add(Hint(Connect.IsDemo ? "Demo library · Offline sample data only" : Connect.IsConnected
            ? "Connected · Your playback buttons still use Windows." : "No login needed for playback or pins. Connect to browse playlists, likes and devices."));
        var setup = new Expander { Header = "Four-step setup guide", Foreground = Brushes.White, Margin = new Thickness(4, 2, 0, 5) };
        var guide = new StackPanel();
        guide.Children.Add(Hint("1. Create a Web API app at developer.spotify.com/dashboard.\n2. Register this exact redirect URI:"));
        var callback = LibraryInput("Redirect URI");
        callback.Text = SpotifyClient.RedirectUri;
        callback.IsReadOnly = true;
        callback.GotKeyboardFocus += (_, _) => callback.SelectAll();
        guide.Children.Add(callback);
        guide.Children.Add(Hint("3. Paste the Client ID below. Never enter a secret.\n4. Connect and approve in your browser."));
        var docs = new Button { Content = "Open SPOTIFY-CONNECT.md", HorizontalAlignment = HorizontalAlignment.Left };
        docs.Click += (_, _) =>
        {
            if (OfflineLibrary) { LibraryNotice("Demo only · Use the four steps above"); return; }
            string? folder = AppContext.BaseDirectory;
            for (int i = 0; i < 6 && folder != null; i++, folder = Directory.GetParent(folder.TrimEnd('\\'))?.FullName)
            {
                string file = Path.Combine(folder, "docs", "SPOTIFY-CONNECT.md");
                if (!File.Exists(file)) continue;
                try { Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { file }, UseShellExecute = false }); return; }
                catch (Win32Exception) { break; }
            }
            LibraryNotice("See docs/SPOTIFY-CONNECT.md in the release.");
        };
        guide.Children.Add(docs);
        setup.Content = guide;
        panel.Children.Add(setup);
        var id = LibraryInput("Spotify Client ID", 32);
        if (!Connect.IsConnected)
        {
            panel.Children.Add(Hint("Client ID"));
            id.Text = Connect.ClientId;
            panel.Children.Add(id);
        }
        var status = Hint("");
        status.Visibility = Visibility.Collapsed;
        var action = new Button { Content = Connect.IsConnected ? "Disconnect Spotify" : "Connect Spotify",
            Background = new SolidColorBrush(Color.FromArgb(42, 113, 237, 177)), Margin = new Thickness(0, 5, 0, 3) };
        action.Click += async (_, _) =>
        {
            if (_signIn != null) { _signIn.Cancel(); return; }
            bool disconnect = Connect.IsConnected;
            status.Text = disconnect ? "Disconnecting…" : "Finish in your browser. Click Cancel to stop.";
            status.Visibility = Visibility.Visible;
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(_libraryLife.Token);
            _signIn = cancel;
            action.Content = "Cancel";
            try
            {
                if (disconnect)
                {
                    await Connect.SignOutAsync(cancel.Token);
                    _settings = _settings with { SyncSpotifyLikes = false };
                    ScheduleSave();
                }
                else await Connect.SignInAsync(id.Text.Trim(), uri =>
                {
                    if (!OfflineLibrary) Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
                }, cancel.Token);
                if (_disposed) return;
                OnLibraryTrackChanged();
                AddSpotifySettings(panel);
                _immersive?.Library.ConnectionChanged();
            }
            catch (Exception ex)
            {
                action.Content = disconnect ? "Disconnect Spotify" : "Connect Spotify";
                status.Text = LibraryError(ex);
            }
            finally { _signIn = null; }
        };
        panel.Children.Add(action);
        panel.Children.Add(status);
        if (!Connect.IsConnected) return;
        var sync = new CheckBox { Style = (Style)FindResource("SwitchStyle"), Content = "Sync marks with Liked Songs",
            IsChecked = _settings.SyncSpotifyLikes, ToolTip = "Send future mark changes for matching Spotify tracks. Local marks are kept." };
        sync.Click += (_, _) =>
        {
            _settings = _settings with { SyncSpotifyLikes = sync.IsChecked == true };
            ScheduleSave();
            OnLibraryTrackChanged();
        };
        panel.Children.Add(sync);
    }

    internal void OpenConnectSettings()
    {
        _immersive?.Close();
        if (_signIn == null && _connectSettings != null) AddSpotifySettings(_connectSettings);
        SettingsOpen = true;
        if (_connectSettings is { } panel)
            Dispatcher.InvokeAsync(() => { panel.UpdateLayout(); panel.BringIntoView(); });
    }

    private void DisposeLibrary()
    {
        _libraryLife.Cancel();
        _connect?.Dispose();
        _libraryLife.Dispose();
    }
}
