using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Cadence.Core;

namespace Cadence.Windows;

internal sealed class ImmersiveLibraryDrawer : Border
{
    private readonly WidgetWindow _owner;
    private ISpotifyClient Client => _owner.Connect;
    private static readonly Brush Mint = Solid(155, 246, 204), Secondary = Solid(187, 197, 218);
    private static readonly Brush Active = Solid(42, 75, 75), Surface = Solid(42, 48, 66);
    private static readonly Brush[] Swatches =
    [
        Solid(91, 74, 170), Solid(28, 116, 122), Solid(174, 75, 99),
        Solid(70, 99, 164), Solid(161, 94, 57), Solid(65, 125, 93)
    ];
    private readonly StackPanel _body = new();
    private readonly StackPanel _tools = new();
    private readonly UniformGrid _tabs = new() { Rows = 1, Margin = new Thickness(0, 9, 0, 9) };
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, PanningMode = PanningMode.VerticalOnly };
    private readonly Button _local, _spotify;
    private readonly DispatcherTimer _updates = new() { Interval = TimeSpan.FromSeconds(25) };
    private readonly TranslateTransform _slide = new();
    private readonly TextBlock _notice = Label("", 12, Mint);
    private CancellationTokenSource? _request;
    private string _page = "Pinned";
    private bool _busy, _manage;
    private TextBox? _input;
    private string _query = "";
    internal event Action? OpenChanged;
    internal bool IsOpen => Visibility == Visibility.Visible;
    internal double ReservedWidth => Width + 38;
    private bool Remote => _page is "Playlists" or "Tracks" or "Liked" or "Queue" or "Search";
    private static SolidColorBrush Solid(byte r, byte g, byte b) => new(Color.FromRgb(r, g, b));

    internal ImmersiveLibraryDrawer(WidgetWindow owner)
    {
        _owner = owner;
        _scroll.Resources[typeof(ScrollBar)] = owner.SettingsScroll.Resources[typeof(ScrollBar)];
        Visibility = Visibility.Collapsed;
        HorizontalAlignment = HorizontalAlignment.Right;
        Width = 398;
        RenderTransform = _slide;
        CornerRadius = new CornerRadius(21);
        BorderBrush = new SolidColorBrush(Color.FromArgb(65, 206, 223, 255));
        BorderThickness = new Thickness(1);
        Background = new LinearGradientBrush(Color.FromArgb(249, 33, 42, 58), Color.FromArgb(252, 13, 16, 27), 70);
        Padding = new Thickness(16, 13, 16, 14);
        AutomationProperties.SetName(this, "Music library");
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        var shell = new DockPanel();
        var heading = new StackPanel();
        var title = Label("Library", 24, Brushes.White, true);
        var close = Btn("Close library", "✕", () => SetOpen(false));
        close.Width = 34;
        var line = new DockPanel();
        Right(line, close);
        if (owner.OfflineLibrary)
        {
            var demo = Label("DEMO", 10, Mint, true);
            demo.Margin = new Thickness(0, 0, 10, 0);
            Right(line, demo);
        }
        line.Children.Add(title);
        heading.Children.Add(line);
        var switcher = new UniformGrid { Rows = 1, Margin = new Thickness(0, 12, 0, 0) };
        _local = Btn("Local library", "This PC", () => Navigate("Pinned"));
        _spotify = Btn("Spotify library", "Spotify", () => Navigate("Playlists"));
        switcher.Children.Add(_local);
        switcher.Children.Add(_spotify);
        heading.Children.Add(new Border { CornerRadius = new CornerRadius(11), Child = switcher });
        heading.Children.Add(_tabs);
        heading.Children.Add(_tools);
        DockPanel.SetDock(heading, Dock.Top);
        shell.Children.Add(heading);
        _notice.TextWrapping = TextWrapping.Wrap;
        _notice.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(_notice, System.Windows.Automation.AutomationLiveSetting.Polite);
        DockPanel.SetDock(_notice, Dock.Bottom);
        shell.Children.Add(_notice);
        _scroll.Content = _body;
        shell.Children.Add(_scroll);
        Child = shell;
        _updates.Tick += (_, _) =>
        {
            if (IsOpen && _page == "Queue" && !_body.IsKeyboardFocusWithin)
                _ = LoadAsync("Queue", background: true);
        };
        Unloaded += (_, _) => SetOpen(false);
    }

    internal void Fit(Size size)
    {
        double edge = size.Width < 500 ? 8 : 20;
        Width = Math.Clamp(size.Width - edge * 2, 0, 410);
        double bottom = size.Height >= 620 ? (size.Width < 960 ? 145 : 126) : size.Height >= 500 ? 90 : 8;
        Margin = new Thickness(edge, size.Height >= 500 ? 74 : 8, edge, bottom);
        Padding = new Thickness(Width < 350 ? 9 : 16, size.Height < 500 ? 5 : 13, Width < 350 ? 9 : 16, 10);
    }

    internal void SetOpen(bool open)
    {
        if (IsOpen == open) return;
        Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        _slide.BeginAnimation(TranslateTransform.XProperty, null);
        if (open)
        {
            Navigate("Pinned");
            if (!_owner.LibraryReduced)
                _slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(Width + 28, 0, TimeSpan.FromMilliseconds(230))
                    { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
        }
        else
        {
            Cancel();
            _body.Children.Clear();
            _tools.Children.Clear();
            _input = null;
            _query = "";
        }
        OpenChanged?.Invoke();
    }

    private void Cancel()
    {
        _updates.Stop();
        _request?.Cancel();
        _request?.Dispose();
        _request = null;
    }

    internal void ConnectionChanged() { if (IsOpen) Navigate("Playlists"); }
    internal void TrackChanged()
    {
        if (!IsOpen) return;
        if (_page is "Recent" or "Marked") LocalRows();
        else if (_page == "Queue" && !IsMouseOver) _ = LoadAsync("Queue", background: true);
    }

    private static TextBlock Label(string text, double size = 13, Brush? brush = null, bool bold = false) =>
        new() { Text = text, FontSize = size, Foreground = brush ?? Brushes.White, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
    private static Button Btn(string name, string text, Action run)
    {
        var b = new Button { Content = text, ToolTip = name, MinHeight = 32, MinWidth = 30, Padding = new Thickness(6, 5, 6, 5),
            Margin = new Thickness(1), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => run();
        return b;
    }
    private static void Highlight(Button b, bool selected)
    {
        b.Background = selected ? Active : Brushes.Transparent;
        b.Foreground = selected ? Mint : Secondary;
        AutomationProperties.SetItemStatus(b, selected ? "Selected" : "");
    }
    private static void Right(DockPanel host, UIElement child)
    {
        DockPanel.SetDock(child, Dock.Right);
        host.Children.Add(child);
    }

    private void Section(string text)
    {
        var label = Label(text, 11, Secondary, true);
        label.Margin = new Thickness(4, 11, 0, 6);
        _body.Children.Add(label);
    }
    private void Hint(string message)
    {
        var status = Label(message, 13, Secondary);
        status.TextWrapping = TextWrapping.Wrap;
        status.Margin = new Thickness(5, 10, 4, 12);
        _body.Children.Add(status);
    }
    private void Notice(string message)
    {
        _notice.Text = message;
        _notice.Margin = new Thickness(4, 9, 4, 0);
        _notice.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Tabs()
    {
        _tabs.Children.Clear();
        Highlight(_local, !Remote);
        Highlight(_spotify, Remote);
        foreach (string tab in Remote ? new[] { "Playlists", "Liked", "Queue", "Search" } : new[] { "Pinned", "Recent", "Marked" })
        {
            string title = tab switch { "Liked" => "Liked Songs", "Queue" => "Up Next", "Search" => "Search and devices", _ => tab };
            var button = Btn(title, tab, () => Navigate(tab));
            Highlight(button, tab == _page || tab == "Playlists" && _page == "Tracks");
            _tabs.Children.Add(button);
        }
    }

    private void Navigate(string tab) => _ = LoadAsync(tab);
    internal async Task LoadAsync(string page, SpotifyPlaylist? playlist = null, bool background = false)
    {
        Cancel();
        _request = new();
        var ct = _request.Token;
        _page = page;
        _manage = false;
        _input = null;
        if (!background)
        {
            Tabs();
            _tools.Children.Clear();
            _body.Children.Clear();
            _scroll.ScrollToTop();
            Notice("");
        }
        try
        {
            if (!Remote) { LocalRows(); return; }
            if (!Client.IsConnected) { OfferConnect(); return; }
            if (!background) Hint("Loading from Spotify…");
            switch (page)
            {
                case "Playlists":
                    var lists = await Client.GetPlaylistsAsync(ct);
                    ct.ThrowIfCancellationRequested();
                    Filter("Filter playlists", () => Rows(lists.Where(p => Match(p.Name)), "YOUR PLAYLISTS", PlaylistRow));
                    break;
                case "Tracks" when playlist != null:
                    var back = Btn("Back to playlists", "‹  Playlists", () => Navigate("Playlists"));
                    var play = Btn("Play Playlist", "▶  Play Playlist", () => Run(() => Client.PlayAsync(playlist.Uri, ct: ct), "Playing playlist"));
                    Highlight(play, true);
                    _tools.Children.Add(new UniformGrid { Rows = 1, Children = { back, play } });
                    var name = Label(playlist.Name, 17, Brushes.White, true);
                    name.Margin = new Thickness(5, 8, 4, 5);
                    _tools.Children.Add(name);
                    var tracks = await Client.GetPlaylistTracksAsync(playlist.Uri, ct);
                    ct.ThrowIfCancellationRequested();
                    Filter("Filter tracks", () => Rows(tracks.Where(TrackMatch), "TRACKS", track => TrackRow(track, playlist.Uri)));
                    break;
                case "Liked":
                    var liked = await Client.GetLikedSongsAsync(ct);
                    ct.ThrowIfCancellationRequested();
                    Filter("Filter liked songs", () => Rows(liked.Where(TrackMatch), "LIKED SONGS", t => TrackRow(t)));
                    break;
                case "Queue":
                    var queue = await Client.GetQueueAsync(ct);
                    ct.ThrowIfCancellationRequested();
                    if (!background) _tools.Children.Add(Btn("Refresh queue", "Refresh queue", () => Navigate("Queue")));
                    var position = _scroll.VerticalOffset;
                    _body.Children.Clear();
                    if (queue.Current is { } now) { Section("NOW PLAYING"); TrackRow(now, queue: false); }
                    Section("UP NEXT  ·  " + queue.Upcoming.Count);
                    foreach (var song in queue.Upcoming) TrackRow(song, queue: false);
                    if (queue.Upcoming.Count == 0) Hint("Nothing queued. Add songs from a playlist or search.");
                    _updates.Start();
                    if (background) _scroll.ScrollToVerticalOffset(position);
                    break;
                case "Search":
                    var box = WidgetWindow.LibraryInput("Search Spotify");
                    box.Text = _query;
                    void Search()
                    {
                        _query = box.Text.Trim();
                        Navigate("Search");
                    }
                    box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Search(); } };
                    var row = new DockPanel();
                    Right(row, Btn("Search Spotify", "Search", Search));
                    row.Children.Add(box);
                    _tools.Children.Add(row);
                    if (_query.Length > 0)
                    {
                        var result = await Client.SearchAsync(_query, ct);
                        ct.ThrowIfCancellationRequested();
                        _body.Children.Clear();
                        if (result.Tracks.Count > 0) { Section("TRACKS"); foreach (var song in result.Tracks) TrackRow(song); }
                        if (result.Playlists.Count > 0) { Section("PLAYLISTS"); foreach (var item in result.Playlists) PlaylistRow(item); }
                        if (_body.Children.Count == 0) Hint("No matches. Try another title or artist.");
                    }
                    else _body.Children.Clear();
                    await DevicesAsync(ct);
                    break;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (ct.IsCancellationRequested) return;
            if (!background && _page != "Search") _body.Children.Clear();
            if (_page == "Search" && _body.Children.Count == 1 && _body.Children[0] is TextBlock { Text: "Loading from Spotify…" })
                _body.Children.Clear();
            Hint(WidgetWindow.LibraryError(error));
            _body.Children.Add(Btn("Retry", "Try again", () => _ = LoadAsync(page, playlist)));
            if (!Client.IsConnected) OfferConnect();
            else if (playlist != null) _body.Children.Add(Btn("Open in Spotify", "Open in Spotify", () => _owner.OpenSpotifyUri(playlist.Uri, playlist.Name)));
        }
    }

    private async Task DevicesAsync(CancellationToken ct)
    {
        Section("CONNECT DEVICES");
        var devices = await Client.GetDevicesAsync(ct);
        ct.ThrowIfCancellationRequested();
        if (devices.Count == 0) Hint("Open Spotify on a device, then refresh.");
        foreach (var device in devices)
        {
            var button = Btn(device.Name, (device.IsActive ? "✓  " : "") + device.Name, () =>
                Run(() => Client.TransferAsync(device.Id, ct), "Playback transferred", () => Navigate("Search")));
            button.Content = Label((device.IsActive ? "✓  " : "") + device.Name + "  ·  " + device.Type,
                13, device.IsActive ? Mint : Brushes.White, true);
            button.ToolTip = device.IsRestricted ? "Unavailable for playback transfer" : device.Name;
            if (device.IsActive || device.IsRestricted)
            {
                button.IsHitTestVisible = false;
                button.Focusable = false;
                if (device.IsRestricted) button.Content = Label(device.Name + "  ·  Unavailable", 12, Secondary);
            }
            button.Background = device.IsActive ? Active : Surface;
            _body.Children.Add(button);
        }
        _body.Children.Add(Btn("Refresh devices", "Refresh devices", () => Navigate("Search")));
    }

    private void Filter(string hint, Action render)
    {
        _input = WidgetWindow.LibraryInput(hint);
        var watermark = Label(hint, 12, Secondary);
        watermark.Margin = new Thickness(11, 0, 0, 2);
        watermark.IsHitTestVisible = false;
        _tools.Children.Add(new Grid { Children = { _input, watermark } });
        _input.TextChanged += (_, _) =>
        {
            watermark.Visibility = _input.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
            _scroll.ScrollToTop();
            render();
        };
        render();
    }
    private bool Match(string value) => value.Contains(_input?.Text.Trim() ?? "", StringComparison.OrdinalIgnoreCase);
    private bool TrackMatch(SpotifyTrack song) => Match(song.Title + " " + song.Artist);
    private void Rows<T>(IEnumerable<T> matches, string kind, Action<T> draw)
    {
        _body.Children.Clear();
        var items = matches.ToList();
        Section(kind + "  ·  " + items.Count);
        if (items.Count == 0) { Hint("Nothing here yet. Try a different filter."); return; }
        int index = 0;
        void More()
        {
            int stop = Math.Min(index + 35, items.Count);
            while (index < stop) draw(items[index++]);
            if (index < items.Count)
            {
                Button? next = null;
                next = Btn("Show more", "Show more", () => { _body.Children.Remove(next!); More(); });
                _body.Children.Add(next);
            }
        }
        More();
    }

    private void PlaylistRow(SpotifyPlaylist p) => Row(p.Name, p.TrackCount < 0 ? "Playlist" : $"{p.TrackCount} tracks",
        () => _ = LoadAsync("Tracks", p), p.ImageUrl, null, "›", p.Uri);

    private void TrackRow(SpotifyTrack t, string? context = null, bool queue = true)
    {
        var ct = _request!.Token;
        var row = Row(t.Title, t.Artist, () => Run(() => Client.PlayAsync(context ?? t.Uri, context == null ? null : t.Offset, ct),
            "Playing " + t.Title), t.ImageUrl, spotifyUri: t.Uri);
        if (queue) AddAction(row, "Add to queue", "+ Queue", () => Run(() => Client.QueueAsync(t.Uri, ct), "Added to queue"));
    }

    private async void Run(Func<Task> action, string message, Action? finished = null)
    {
        if (_busy || _request == null) return;
        var ct = _request.Token;
        _busy = true;
        Notice("Working…");
        try
        {
            await action();
            if (ct.IsCancellationRequested) return;
            Notice("");
            _owner.LibraryNotice(message);
            finished?.Invoke();
        }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested) Notice(WidgetWindow.LibraryError(ex));
        }
        finally { _busy = false; }
    }

    private void OfferConnect()
    {
        Section("SPOTIFY CONNECT  ·  OPTIONAL");
        Hint("Use your playlists, Liked Songs, queue and playback devices. Local pins and Windows controls always work without signing in.");
        var setup = Btn("Set up Spotify Connect", "Set up Spotify Connect", _owner.OpenConnectSettings);
        Highlight(setup, true);
        _body.Children.Add(setup);
    }

    private void LocalRows()
    {
        _body.Children.Clear();
        if (_page == "Pinned")
        {
            _tools.Children.Clear();
            var store = _owner.Pins;
            try { store.Reload(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or
                InvalidDataException or System.Text.Json.JsonException)
            {
                Hint("Could not read data/pinned-playlists.json. Check the names and Spotify links. Your file was left unchanged.");
                _body.Children.Add(Btn("Reload pins", "Reload pins", () => Navigate("Pinned")));
                return;
            }
            var add = Btn("Pin a Spotify link", "+  Pin link", () => EditPin(null));
            Highlight(add, true);
            var manage = Btn("Manage pins", _manage ? "Done" : "Manage", () => { _manage = !_manage; LocalRows(); });
            manage.IsEnabled = store.Items.Count > 0;
            _tools.Children.Add(new UniformGrid { Rows = 1, Children = { add, manage } });
            Section("PINNED  ·  " + store.Items.Count);
            if (store.Items.Count == 0) Hint("Copy a playlist, album or song link in Spotify. Choose Pin link to keep it here.");
            var pins = store.Items;
            for (int i = 0; i < pins.Count; i++)
            {
                int index = i;
                var pin = pins[index];
                var row = Row(pin.Name, char.ToUpperInvariant(pin.Kind[0]) + pin.Kind[1..],
                    () => _owner.OpenSpotifyUri(pin.Uri, pin.Name), glyph: _manage ? null : "↗");
                if (!_manage) continue;
                AddAction(row, "Move up", "↑", () => SavePins(() => store.Move(index, index - 1))).IsEnabled = index > 0;
                AddAction(row, "Move down", "↓", () => SavePins(() => store.Move(index, index + 1))).IsEnabled = index < pins.Count - 1;
                AddAction(row, "Rename or remove", "Edit", () => EditPin(index));
            }
            if (!Client.IsConnected) OfferConnect();
        }
        else
        {
            var tracks = (_page == "Recent" ? _owner.Recent : _owner.Favorites()).ToList();
            Section((_page == "Recent" ? "THIS SESSION" : "MARKED ON THIS PC") + "  ·  " + tracks.Count);
            if (tracks.Count == 0) Hint(_page == "Recent" ? "Play a song to start this session’s history." : "Use + on a song to mark it here.");
            foreach (var track in tracks)
            {
                string text = (track.Title + " " + track.Artist).Trim();
                var row = Row(track.Title, track.Artist, () => _owner.OpenSpotifyUri(track.Uri, text), art: track.Cover);
                AddAction(row, "Copy track and artist", "Copy", () => _owner.CopySong(text));
                AddAction(row, "Open in Spotify", "↗", () => _owner.OpenSpotifyUri(track.Uri, text));
            }
        }
    }

    private void SavePins(Action change)
    {
        try
        {
            change();
            if (_owner.Pins.Items.Count == 0) _manage = false;
            Notice("");
            LocalRows();
        }
        catch (ArgumentException ex) { Notice(ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Notice("Could not save pins. Check write access to the data folder."); }
    }

    private void EditPin(int? index)
    {
        _body.Children.Clear();
        _tools.Children.Clear();
        Notice("");
        var store = _owner.Pins;
        var item = index.HasValue ? store.Items[index.Value] : null;
        Section(item == null ? "PIN A SPOTIFY LINK" : "EDIT PIN");
        var name = WidgetWindow.LibraryInput("Name", 96);
        var url = WidgetWindow.LibraryInput("Spotify link", 2048);
        name.Text = item?.Name ?? "";
        url.Text = item?.Uri ?? "";
        url.IsReadOnly = item != null;
        _body.Children.Add(Label("Name"));
        _body.Children.Add(name);
        _body.Children.Add(Label("Spotify link or URI"));
        _body.Children.Add(url);
        Hint("Playlist, album or track · Saved only on this PC");
        void Save() => SavePins(() =>
        {
            if (index is int i) store.Rename(i, name.Text);
            else store.Pin(name.Text, url.Text);
        });
        var save = Btn("Save pin", "Save", Save);
        Highlight(save, true);
        _body.Children.Add(new UniformGrid { Rows = 1, Children = { save, Btn("Cancel", "Cancel", () => Navigate("Pinned")) } });
        if (index is int remove)
        {
            var delete = Btn("Remove pin", "Remove pin", () => SavePins(() => store.Remove(remove)));
            delete.Foreground = Brushes.LightSalmon;
            _body.Children.Add(delete);
        }
        _scroll.ScrollToTop();
        name.SelectAll();
        name.Focus();
    }

    private static Button AddAction(StackPanel slot, string title, string caption, Action action)
    {
        var button = Btn(title, caption, action);
        button.Background = Surface;
        button.FontSize = 11.5;
        slot.Children.Add(button);
        return button;
    }

    private StackPanel Row(string title, string subtitle, Action primary, string? url = null, ImageSource? art = null,
        string? glyph = null, string? spotifyUri = null)
    {
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var grid = new Grid { MinHeight = 61, Margin = new Thickness(0, 1, 0, 1) };
        var open = Btn(title + " · " + subtitle, "", primary);
        open.Background = new SolidColorBrush(Color.FromArgb(14, 213, 230, 255));
        grid.Children.Add(open);
        var line = new DockPanel { Margin = new Thickness(7, 4, 5, 4) };
        Right(line, actions);
        if (glyph != null) actions.Children.Add(Label(glyph, 17, Secondary));
        var image = new Border { Width = 42, Height = 42, CornerRadius = new CornerRadius(7),
            Margin = new Thickness(0, 0, 10, 0), IsHitTestVisible = false,
            Background = Swatches[_body.Children.Count % Swatches.Length] };
        image.Child = new TextBlock { FontFamily = new FontFamily("Segoe MDL2 Assets"), Text = "\uE8D6", FontSize = 18,
            Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (art != null) SetArt(image, art);
        else if (url != null && !Client.IsDemo && _request != null) _ = CoverAsync(image, url, _request.Token);
        if (spotifyUri != null)
        {
            var cover = Btn("Open " + title + " in Spotify", "", () => _owner.OpenSpotifyUri(spotifyUri, title));
            cover.Content = image;
            cover.Margin = image.Margin;
            cover.Padding = image.Margin = new Thickness(0);
            line.Children.Add(cover);
        }
        else line.Children.Add(image);
        var copy = new StackPanel { IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
        copy.Children.Add(Label(title, 13.5, Brushes.White, true));
        copy.Children.Add(Label(subtitle, 11.5, Secondary));
        line.Children.Add(copy);
        grid.Children.Add(line);
        _body.Children.Add(grid);
        return actions;
    }

    private static void SetArt(Border box, ImageSource image)
    {
        box.Child = null;
        box.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
    }
    private static readonly HttpClient Artwork = new(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false, MaxConnectionsPerServer = 4 })
        { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 2 * 1024 * 1024 };
    private readonly Dictionary<string, ImageSource> _covers = new();

    private async Task CoverAsync(Border target, string url, CancellationToken ct)
    {
        if (_covers.TryGetValue(url, out var cached)) { SetArt(target, cached); return; }
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            !uri.IsDefaultPort || uri.UserInfo.Length > 0 ||
            !(uri.Host.EndsWith(".scdn.co", StringComparison.OrdinalIgnoreCase) ||
              uri.Host.EndsWith(".spotifycdn.com", StringComparison.OrdinalIgnoreCase))) return;
        try
        {
            var bytes = await Artwork.GetByteArrayAsync(uri, ct);
            var image = await Task.Run(() =>
            {
                using var stream = new MemoryStream(bytes);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.StreamSource = stream;
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 96;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }, ct);
            if (ct.IsCancellationRequested) return;
            if (_covers.Count >= 100) _covers.Remove(_covers.Keys.First());
            _covers[url] = image;
            SetArt(target, image);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or
            NotSupportedException or ArgumentException or FileFormatException or COMException)
        { /* The placeholder stays visible when a CDN cover is unavailable. */ }
    }
}
