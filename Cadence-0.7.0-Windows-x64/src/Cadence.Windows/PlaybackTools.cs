using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Cadence.Core;

namespace Cadence.Windows;

public partial class WidgetWindow
{
    private sealed record PlaybackLoop(double Start, double? End, bool IsPhrase = false);
    private sealed record SleepTimer(DateTimeOffset EndsAt, MediaSnapshot Session);
    private readonly DispatcherTimer _sleepTick = new() { Interval = TimeSpan.FromSeconds(1) };
    private PlaybackLoop? _loop;
    private double? _loopSeekDeadline;
    private SleepTimer? _sleep;

    private void OpenPlaybackTools(object sender, RoutedEventArgs e)
    {
        var trigger = sender as Button ?? PlaybackToolsButton;
        if (_overflowWindow is not null)
        {
            bool sameTrigger = _overflowTrigger == trigger;
            CloseOverflow(sameTrigger);
            if (sameTrigger) return;
        }

        _overflowTrigger = trigger;
        ShowPlaybackTools();
    }

    private void ShowPlaybackTools()
    {
        var sleep = new List<Option>();
        if (_sleep is not null)
            sleep.Add(new("Cancel sleep timer", "\uE711", CancelSleepTimer));

        if (_snapshot.HasTrack)
        {
            foreach (int minutes in new[] { 15, 30, 60 })
                sleep.Add(new($"Pause in {minutes} minutes", "\uE916", () =>
                    StartSleepTimer(TimeSpan.FromMinutes(minutes), DateTimeOffset.UtcNow)));
        }

        var loop = new List<Option>();
        if (_snapshot.CanSeek)
        {
            loop.Add(new(_loop is null ? "Set loop start (A)" : "Reset loop start (A)", "\uE7C1", SetLoopStart));
            if (_loop is not null)
            {
                loop.Add(new($"Set loop end (B) · A {PlaybackClock.Format(_loop.Start)}", "\uE8EE", SetLoopEnd));
                loop.Add(new("Clear loop", "\uE711", ClearLoop));
            }
        }

        var navigation = new Option("Player options", "\uE712", ShowMainOptions, Close: false);
        ShowOptions("Playback tools", [sleep, loop, [navigation]]);
    }

    private void StartSleepTimer(TimeSpan duration, DateTimeOffset now)
    {
        if (!_snapshot.HasTrack) return;
        _sleep = new(now + duration, _snapshot);
        _sleepTick.Start();
        UpdateToolsLabel(now);
        RevealContent(PlaybackToolsLabel);
    }

    private void CancelSleepTimer()
    {
        _sleep = null;
        _sleepTick.Stop();
        UpdateToolsLabel(DateTimeOffset.UtcNow);
    }

    private async Task UpdateSleepTimerAsync(DateTimeOffset now)
    {
        if (_sleep is not { } timer || _disposed) return;
        UpdateToolsLabel(now);
        if (now < timer.EndsAt || _commandBusy) return;

        CancelSleepTimer();
        if (!await SendCommandAsync("pause", expected: timer.Session))
            ShowNotice("The media app did not accept the sleep timer’s pause.");
    }

    private void SetLoopStart()
    {
        if (!_snapshot.CanSeek) return;
        double start = _clock.Position(_watch.Elapsed.TotalSeconds);
        if (_clock.Duration - start < 2)
        {
            ShowNotice("Choose a loop start at least 2 seconds before the track ends.");
            return;
        }
        SetLoop(new(start, null));
    }

    private void SetLoopEnd()
    {
        if (!_snapshot.CanSeek || _loop is not { } loop) return;
        double end = _clock.Position(_watch.Elapsed.TotalSeconds);
        if (end - loop.Start < 2)
        {
            ShowNotice("Choose a loop end at least 2 seconds after A.");
            return;
        }
        SetLoop(loop with { End = end });
    }

    private void SetLoop(PlaybackLoop loop)
    {
        _loop = loop;
        _loopSeekDeadline = null;
        RefreshPlaybackTimer();
        RenderLoopMarkers();
        UpdateToolsLabel(DateTimeOffset.UtcNow);
        RevealContent(PlaybackToolsLabel);
    }

    private void ClearLoop()
    {
        if (_loop is null) return;
        _loop = null;
        _loopSeekDeadline = null;
        RefreshPlaybackTimer();
        RenderLoopMarkers();
        UpdateToolsLabel(DateTimeOffset.UtcNow);
    }

    private async Task UpdateLoopAsync(double position, double now)
    {
        if (_loop is not { End: double end } loop || _seeking || !IsVisible || _disposed) return;

        if (_loopSeekDeadline is double deadline)
        {
            // An updated position within the loop acknowledges the rewind.
            if (position < end - 0.5) _loopSeekDeadline = null;
            else if (now >= deadline && !_commandBusy)
            {
                ClearLoop();
                ShowNotice("The media app did not confirm the loop seek.");
            }
            return;
        }

        if (!_snapshot.Playing || position < end || _commandBusy) return;
        _loopSeekDeadline = now + 3;
        if (!await SendCommandAsync("seek", loop.Start, _snapshot) && ReferenceEquals(_loop, loop))
        {
            ClearLoop();
            ShowNotice("The media app did not accept the loop seek.");
        }
    }

    private void LoopTimelineSizeChanged(object sender, SizeChangedEventArgs e) => RenderLoopMarkers();

    private void RenderLoopMarkers()
    {
        if (_loop is not { } loop || _clock.Duration <= 0 || ProgressSlider.ActualWidth <= 18)
        {
            LoopMarkers.Visibility = Visibility.Collapsed;
            return;
        }

        double width = ProgressSlider.ActualWidth - 18;
        double start = 9 + width * Math.Clamp(loop.Start / _clock.Duration, 0, 1);
        double end = 9 + width * Math.Clamp((loop.End ?? loop.Start) / _clock.Duration, 0, 1);
        double middle = ProgressSlider.ActualHeight / 2;
        LoopMarkers.Visibility = Visibility.Visible;
        LoopBand.Visibility = LoopEndMarker.Visibility = loop.End.HasValue ? Visibility.Visible : Visibility.Collapsed;
        LoopBand.Width = Math.Max(0, end - start);
        Canvas.SetLeft(LoopBand, start);
        Canvas.SetTop(LoopBand, middle + 5);
        Canvas.SetLeft(LoopStartMarker, start - 1);
        Canvas.SetTop(LoopStartMarker, middle + 3);
        Canvas.SetLeft(LoopEndMarker, end - 1);
        Canvas.SetTop(LoopEndMarker, middle + 3);
    }

    private void UpdateToolsLabel(DateTimeOffset now)
    {
        string label = _loop?.End is not null ? "A–B" : _loop is not null ? "A set" : "Tools";
        string help = _loop switch
        {
            { End: double end } loop => $"Loop from {PlaybackClock.Format(loop.Start)} to {PlaybackClock.Format(end)}",
            { } loop => $"Loop start set at {PlaybackClock.Format(loop.Start)}",
            _ => "Sleep timer and A–B loop"
        };

        if (_sleep is { } timer)
        {
            double seconds = Math.Max(0, Math.Ceiling((timer.EndsAt - now).TotalSeconds));
            label = PlaybackClock.Format(seconds);
            help = $"Sleep timer: {label} remaining. {help}";
        }

        PlaybackToolsLabel.Text = label;
        PlaybackToolsIcon.Text = _sleep is not null || _loop is null ? "\uE916" : "\uE8EE";
        PlaybackToolsButton.ToolTip = help;
        AutomationProperties.SetHelpText(PlaybackToolsButton, help);
    }
}
