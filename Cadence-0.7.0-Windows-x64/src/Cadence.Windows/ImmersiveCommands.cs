using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Cadence.Core;

namespace Cadence.Windows;

public partial class WidgetWindow
{
    internal void PinImmersive()
    {
        _settings = _settings with { PinHud = !_settings.PinHud };
        RenderPosition();
        ScheduleSave();
        ImmersiveNotice(_settings.PinHud ? "HUD pinned" : "HUD auto-hide on");
    }

    internal void PreferMonitor(string device)
    {
        _settings = _settings with { ImmersiveMonitor = device };
        ScheduleSave();
    }

    internal void ResizeLyrics(int step)
    {
        string scale = ImmersiveRules.Resize(_settings.LyricScale, step);
        if (scale != _settings.LyricScale)
        {
            _settings = _settings with { LyricScale = scale };
            RenderPosition();
            ScheduleSave();
        }
        ImmersiveNotice("Text size · " + ImmersiveRules.SizeLabel(scale));
    }

    internal void DimScene(double value)
    {
        if (_settings.BackgroundDim == value) return;
        _settings = _settings with { BackgroundDim = value };
        RenderPosition();
        ScheduleSave();
        ImmersiveNotice($"Background dim · {value * 100:0}%");
    }

    internal void MoveLyrics(double amount)
    {
        if (!_snapshot.HasTrack || _document?.IsSynced != true || string.IsNullOrWhiteSpace(_trackKey))
        {
            ImmersiveNotice("Timing needs synchronized lyrics");
            return;
        }
        // Do not change the legacy default for every other track.
        var offsets = new Dictionary<string, double>(_settings.TrackOffsets)
        {
            [_trackKey] = Math.Clamp(CurrentLyricOffset + amount, -10, 10)
        };
        _settings = (_settings with { TrackOffsets = offsets }).Sanitize();
        if (_loop is { IsPhrase: true }) ClearLoop();
        _activeLine = int.MinValue;
        RenderPosition();
        ScheduleSave();
        ImmersiveNotice("Lyric offset · " + _immersive?.OffsetText);
    }

    internal async Task NudgePlaybackAsync(int seconds)
    {
        if (!_snapshot.CanSeek || _clock.Duration <= 0) { ImmersiveNotice("Seeking unavailable"); return; }
        double at = Math.Clamp(_clock.Position(_watch.Elapsed.TotalSeconds) + seconds, 0, _clock.Duration);
        if (await SendCommandAsync("seek", at)) ImmersiveNotice(PlaybackClock.Format(at));
    }

    internal async Task NudgeVolumeAsync(int delta)
    {
        int value = Math.Clamp(ImmersiveVolume().Percent + delta, 0, 100);
        await ImmersiveCommandAsync("volume", value);
        _immersive?.Player.RefreshVolume();
        ImmersiveNotice($"{ImmersiveVolumeLabel} · {ImmersiveVolume().Percent}%");
    }

    internal void CancelImmersiveTool(bool sleep)
    {
        if (sleep) CancelSleepTimer();
        else ClearLoop();
        RenderPosition();
        ImmersiveNotice(sleep ? "Sleep timer cancelled" : "A–B loop cleared");
    }

    internal async Task LoadImmersiveFileAsync(ImmersiveWindow scene)
    {
        if (!_snapshot.HasTrack) return;
        string key = _trackKey;
        try
        {
            string text;
            if (_verify || _demo)
                text = "[00:00]Local file preview\n[00:30]Timing follows this track";
            else
            {
                var picker = new Microsoft.Win32.OpenFileDialog
                {
                    Filter = "Lyrics|*.lrc;*.txt", CheckFileExists = true, Title = "Load lyrics for " + _snapshot.Title
                };
                if (picker.ShowDialog(scene) != true) return;
                if (new FileInfo(picker.FileName).Length > 1_000_000)
                {
                    scene.Notify("Choose a lyrics file smaller than 1 MB");
                    return;
                }
                text = await File.ReadAllTextAsync(picker.FileName);
            }
            if (_disposed || _immersive != scene) return;
            if (key != _trackKey) { scene.Notify("The song changed. Choose a file for this track."); return; }
            if (string.IsNullOrWhiteSpace(text)) { scene.Notify("That lyrics file is empty"); return; }
            _lyricRequest?.Cancel();
            SetDocument(LrcParser.Parse(text), "Local lyrics · this track only");
            scene.Notify(_demo ? "Demo lyrics file loaded" : "Local lyrics loaded");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            scene.Notify("Couldn’t read that lyrics file");
        }
    }

    internal async Task RetryImmersiveAsync()
    {
        if (!_snapshot.HasTrack) return;
        if (_verify || _demo)
        {
            ApplyDemo(_clock.Position(_watch.Elapsed.TotalSeconds));
            ImmersiveNotice("Demo lyrics refreshed");
            return;
        }
        var track = CurrentTrack();
        if (!_settings.OnlineLyrics)
        {
            if (_localLyrics?.TryLoad(track) is { Document: not null } local)
            {
                SetDocument(local.Document, local.Status);
                ImmersiveNotice("Local lyrics found");
            }
            else ImmersiveNotice("Online lyrics are off. Load a file or enable lyrics in Settings.");
            return;
        }
        _lyricRequest?.Cancel();
        _lyricRequest?.Dispose();
        var request = _lyricRequest = new CancellationTokenSource();
        var previous = LyricSource.Text;
        LyricSource.Text = "Searching lyrics…";
        RenderPosition();
        try
        {
            var result = await _lyrics.GetAsync(track, request.Token, refresh: true);
            if (request.IsCancellationRequested || _disposed || track.Key != _trackKey || !_settings.OnlineLyrics) return;
            if (result.Document == null && _document != null)
            {
                LyricSource.Text = previous;
                RenderPosition();
            }
            else SetDocument(result.Document, result.Status);
            ImmersiveNotice(result.Document == null ? result.Status : "Lyrics refreshed");
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
    }
}
