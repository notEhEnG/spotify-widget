using System;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Windows.Media;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace Cadence.Windows;

public sealed record MediaSnapshot(string Title, string Artist, string Album, string Source, double Position, double Duration,
    bool Playing, bool CanToggle, bool CanNext, bool CanPrevious, bool CanSeek, byte[]? Artwork, string Message)
{
    public bool HasTrack => !string.IsNullOrWhiteSpace(Title);
    public bool IsSameTrack(MediaSnapshot other) =>
        Title == other.Title && Artist == other.Artist && Album == other.Album && Source == other.Source;
    public bool? ShuffleActive { get; init; }
    public MediaPlaybackAutoRepeatMode? RepeatMode { get; init; }
    public double PlaybackRate { get; init; } = 1;
    public bool CanSetRate { get; init; }
    public static MediaSnapshot Empty(string message) => new("", "", "", "", 0, 0, false, false, false, false, false, null, message);
}

/// <summary>Event-driven SMTC bridge. No Spotify credentials, UI-thread I/O or keyboard simulation.</summary>
public sealed class MediaBridge : IAsyncDisposable
{
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Channel<int> _signal = Channel.CreateBounded<int>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private MediaSnapshot _last = MediaSnapshot.Empty("Open Spotify and play a song.");
    private Task? _worker, _reconnect;
    private int _needsMedia = 1;
    private int _needsRebind;
    private bool _readingTrack;
    private readonly object _artworkLock = new();
    private CancellationTokenSource? _artworkCancellation;
    private volatile bool _allMedia;
    public event Action<MediaSnapshot>? Changed;
    public void Start(bool allMedia)
    {
        _allMedia = allMedia;
        _worker = PumpAsync();
        _reconnect = ReconnectAsync();
    }
    public void SetAllMedia(bool value) { _allMedia = value; Signal(true); }
    private void Signal(bool metadata = false)
    {
        if (metadata) Interlocked.Exchange(ref _needsMedia, 1);
        _signal.Writer.TryWrite(0);
    }
    private async Task ReconnectAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
        try
        {
            do
            {
                if (_manager is null)
                {
                    try
                    {
                        _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask(_lifetime.Token).WaitAsync(TimeSpan.FromSeconds(5), _lifetime.Token);
                        _manager.SessionsChanged += SessionsChanged;
                        _manager.CurrentSessionChanged += CurrentChanged;
                    }
                    catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { return; }
                    catch (Exception) { Changed?.Invoke(MediaSnapshot.Empty("Windows media access is unavailable. Retrying…")); }
                }
                Signal(_session is null);
            } while (await timer.WaitForNextTickAsync(_lifetime.Token));
        }
        catch (OperationCanceledException) { }
    }
    private void CancelArtwork() { lock (_artworkLock) _artworkCancellation?.Cancel(); }
    private void SessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args) { CancelArtwork(); Interlocked.Exchange(ref _needsRebind, 1); Signal(true); }
    private void CurrentChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args) { CancelArtwork(); Interlocked.Exchange(ref _needsRebind, 1); Signal(true); }
    private void MediaChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args) { CancelArtwork(); Signal(true); }
    private void PlaybackChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args) => Signal();
    private void TimelineChanged(GlobalSystemMediaTransportControlsSession sender, TimelinePropertiesChangedEventArgs args) => Signal();
    private void Detach()
    {
        if (_session is null) return;
        _session.MediaPropertiesChanged -= MediaChanged;
        _session.PlaybackInfoChanged -= PlaybackChanged;
        _session.TimelinePropertiesChanged -= TimelineChanged;
        _session = null;
    }
    private GlobalSystemMediaTransportControlsSession? ChooseSession()
    {
        if (_manager is null) return null;
        var sessions = _manager.GetSessions();
        var spotify = sessions.FirstOrDefault(item => item.SourceAppUserModelId.Contains("spotify", StringComparison.OrdinalIgnoreCase));
        return spotify ?? (_allMedia ? _manager.GetCurrentSession() ?? sessions.FirstOrDefault() : null);
    }
    private async Task PumpAsync()
    {
        try
        {
            await foreach (var unused in _signal.Reader.ReadAllAsync(_lifetime.Token))
            {
                try
                {
                    var selected = ChooseSession();
                    var metadata = Interlocked.Exchange(ref _needsMedia, 0) != 0;
                    if (Interlocked.Exchange(ref _needsRebind, 0) != 0 || selected?.SourceAppUserModelId != _session?.SourceAppUserModelId)
                    {
                        Detach();
                        _session = selected;
                        _last = MediaSnapshot.Empty("");
                        metadata = true;
                        if (_session is not null)
                        {
                            _session.MediaPropertiesChanged += MediaChanged;
                            _session.PlaybackInfoChanged += PlaybackChanged;
                            _session.TimelinePropertiesChanged += TimelineChanged;
                        }
                    }
                    if (_session is null)
                    {
                        Changed?.Invoke(MediaSnapshot.Empty(_allMedia ? "Play music in a Windows media app." : "Open Spotify desktop and play a song."));
                        continue;
                    }
                    if (metadata)
                    {
                        GlobalSystemMediaTransportControlsSessionMediaProperties properties;
                        bool sameTrack;
                        Volatile.Write(ref _readingTrack, true);
                        try
                        {
                            properties = await _session.TryGetMediaPropertiesAsync().AsTask(_lifetime.Token).WaitAsync(TimeSpan.FromSeconds(4), _lifetime.Token);
                            sameTrack = _last.Title == properties.Title && _last.Artist == properties.Artist && _last.Album == properties.AlbumTitle;
                            _last = _last with { Title = properties.Title, Artist = properties.Artist, Album = properties.AlbumTitle, Source = _session.SourceAppUserModelId,
                                Artwork = sameTrack ? _last.Artwork : null };
                        }
                        finally { Volatile.Write(ref _readingTrack, false); }
                        // Publish text/controls immediately; cover decoding must never delay a track change.
                        PublishCurrentState();
                        byte[]? artwork = null;
                        if (properties.Thumbnail is not null && (!sameTrack || _last.Artwork is null))
                        {
                            using var artCancel = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
                            lock (_artworkLock) _artworkCancellation = artCancel;
                            try
                            {
                                using var stream = await properties.Thumbnail.OpenReadAsync().AsTask(artCancel.Token).WaitAsync(TimeSpan.FromSeconds(3), artCancel.Token);
                                if (stream.Size is > 0 and <= 8_000_000)
                                {
                                    using var reader = new DataReader(stream.GetInputStreamAt(0));
                                    await reader.LoadAsync((uint)stream.Size).AsTask(artCancel.Token);
                                    artwork = new byte[checked((int)stream.Size)];
                                    reader.ReadBytes(artwork);
                                    if (artCancel.IsCancellationRequested) artwork = null;
                                }
                            }
                            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { return; }
                            catch (Exception) { /* Missing artwork must not suppress playback controls. */ }
                            finally { lock (_artworkLock) { if (ReferenceEquals(_artworkCancellation, artCancel)) _artworkCancellation = null; } }
                        }
                        if (artwork is not null) _last = _last with { Artwork = artwork };
                    }
                    PublishCurrentState();
                }
                catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { return; }
                catch (Exception) { Detach(); Changed?.Invoke(MediaSnapshot.Empty("Reconnecting to Windows media…")); }
            }
        }
        catch (OperationCanceledException) { }
    }
    private void PublishCurrentState()
    {
        if (_session is null) return;
        var info = _session.GetPlaybackInfo();
        var timeline = _session.GetTimelineProperties();
        var duration = Math.Max(0, (timeline.EndTime - timeline.StartTime).TotalSeconds);
        var playing = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        var position = (timeline.Position - timeline.StartTime).TotalSeconds;
        double rate = info.PlaybackRate is > 0 and <= 4 ? info.PlaybackRate.Value : 1;
        if (playing && timeline.LastUpdatedTime.Year > 2000)
            position += Math.Clamp((DateTimeOffset.UtcNow - timeline.LastUpdatedTime).TotalSeconds, 0, duration) * rate;
        _last = _last with { Position = Math.Clamp(position, 0, duration), Duration = duration, Playing = playing,
            CanToggle = info.Controls.IsPlayPauseToggleEnabled || (playing ? info.Controls.IsPauseEnabled : info.Controls.IsPlayEnabled), CanNext = info.Controls.IsNextEnabled,
            CanPrevious = info.Controls.IsPreviousEnabled, CanSeek = info.Controls.IsPlaybackPositionEnabled && duration > 0,
            ShuffleActive = info.Controls.IsShuffleEnabled ? info.IsShuffleActive : null,
            RepeatMode = info.Controls.IsRepeatEnabled ? info.AutoRepeatMode : null,
            PlaybackRate = rate, CanSetRate = info.Controls.IsPlaybackRateEnabled, Message = "" };
        Changed?.Invoke(_last);
    }
    public async Task<bool> CommandAsync(string command, double seconds = 0, MediaSnapshot? expected = null)
    {
        var session = _session;
        if (session is null) return false;
        try
        {
            if (expected is not null)
            {
                if (session.SourceAppUserModelId != expected.Source || Volatile.Read(ref _needsRebind) != 0 ||
                    !ReferenceEquals(session, _session)) return false;
                if (command == "seek" && (!expected.IsSameTrack(_last) || Volatile.Read(ref _needsMedia) != 0 ||
                    Volatile.Read(ref _readingTrack))) return false;
            }
            var playback = session.GetPlaybackInfo();
            if (command == "pause" && playback.PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                return true;
            var operation = command switch
            {
                "pause" => session.TryPauseAsync(),
                "toggle" when playback.Controls.IsPlayPauseToggleEnabled => session.TryTogglePlayPauseAsync(),
                "toggle" when playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing => session.TryPauseAsync(),
                "toggle" => session.TryPlayAsync(),
                "confirm-current-state" when playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing &&
                    playback.Controls.IsPlayEnabled => session.TryPlayAsync(),
                "confirm-current-state" when playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused &&
                    playback.Controls.IsPauseEnabled => session.TryPauseAsync(),
                "confirm-current-position" when playback.Controls.IsPlaybackPositionEnabled &&
                    playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused =>
                    session.TryChangePlaybackPositionAsync(session.GetTimelineProperties().Position.Ticks),
                "confirm-current-repeat" when playback.Controls.IsRepeatEnabled && playback.AutoRepeatMode is { } repeat =>
                    session.TryChangeAutoRepeatModeAsync(repeat),
                "next" => session.TrySkipNextAsync(),
                "previous" => session.TrySkipPreviousAsync(),
                "shuffle" when playback.Controls.IsShuffleEnabled && playback.IsShuffleActive is bool active => session.TryChangeShuffleActiveAsync(!active),
                "repeat" when playback.Controls.IsRepeatEnabled && playback.AutoRepeatMode.HasValue && seconds is 0 or 1 or 2 =>
                    session.TryChangeAutoRepeatModeAsync((MediaPlaybackAutoRepeatMode)(int)seconds),
                "rate" when playback.Controls.IsPlaybackRateEnabled && seconds is 0.75 or 1 or 1.25 or 1.5 or 2 =>
                    session.TryChangePlaybackRateAsync(seconds),
                "seek" when playback.Controls.IsPlaybackPositionEnabled => session.TryChangePlaybackPositionAsync(
                    (session.GetTimelineProperties().StartTime + TimeSpan.FromSeconds(Math.Clamp(seconds, 0, _last.Duration))).Ticks),
                _ => throw new ArgumentException("Unknown playback command", nameof(command))
            };
            var result = await operation.AsTask(_lifetime.Token).WaitAsync(TimeSpan.FromSeconds(3), _lifetime.Token);
            Signal();
            return result;
        }
        catch (Exception) { return false; }
    }
    public async ValueTask DisposeAsync()
    {
        _lifetime.Cancel();
        _signal.Writer.TryComplete();
        if (_manager is not null) { _manager.SessionsChanged -= SessionsChanged; _manager.CurrentSessionChanged -= CurrentChanged; }
        if (_worker is not null) await _worker;
        if (_reconnect is not null) await _reconnect;
        Detach();
        _lifetime.Dispose();
    }
}
