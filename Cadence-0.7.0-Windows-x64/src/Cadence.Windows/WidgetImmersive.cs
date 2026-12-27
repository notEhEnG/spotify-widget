using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Cadence.Core;

namespace Cadence.Windows;

public partial class WidgetWindow
{
    private ImmersiveWindow? _immersive;
    private bool _immersiveMarked;
    private bool _spotifyVolume;
    internal string ImmersiveVolumeLabel { get; private set; } = "";
    internal WidgetSettings ImmersivePreferences => _settings;
    internal void ImmersiveNotice(string message) => _immersive?.Notify(message);

    internal (int Percent, bool Muted) ImmersiveVolume()
    {
        var state = Audio.GetSpotifyVolume();
        _spotifyVolume = state.HasAppSession;
        ImmersiveVolumeLabel = state.HasAppSession ? "Spotify volume" : "System volume";
        return (state.VolumePercent, state.IsMuted);
    }

    internal async Task ImmersiveCommandAsync(string command, double value = 0)
    {
        if (_immersive is not { } scene || _disposed) return;
        switch (command)
        {
            case "exit": scene.Close(); break;
            case "library": scene.Library.SetOpen(!scene.Library.IsOpen); break;
            case "next" when !_snapshot.CanNext:
            case "previous" when !_snapshot.CanPrevious:
            case "toggle" when !_snapshot.CanToggle:
                scene.Notify("Playback control unavailable");
                break;
            case "scene": ChangeVisualizer(); break;
            case "mark": ToggleTrackMark(this, new()); RenderPosition(); break;
            case "mute":
                if (_spotifyVolume) Audio.ToggleSpotifyOrMasterMute(allowMasterFallback: false);
                else Audio.ToggleMasterMute();
                scene.Player.RefreshVolume();
                scene.Notify(ImmersiveVolume().Muted ? "Muted" : "Sound on");
                break;
            case "volume":
                // Keep a gesture on the device/session that was labelled when it began.
                if (_spotifyVolume) Audio.SetSpotifyOrMasterVolume((int)Math.Round(value), allowMasterFallback: false);
                else Audio.SetMasterVolume((int)Math.Round(value));
                break;
            default: await SendCommandAsync(command, value); break;
        }
    }

    private static string NextChoice(string[] names, string value) => names[(Array.IndexOf(names, value) + 1) % names.Length];
    internal void ChangeVisualizer() => SetImmersiveView(NextChoice(ImmersivePicker.Scenes, _settings.Visualizer));
    internal void ChangeLyricLayout() => SetImmersiveView(NextChoice(ImmersivePicker.Layouts, _settings.ImmersiveLayout));
    internal void ChangeInk() => SetImmersiveView(NextChoice(ImmersivePicker.Inks, _settings.LyricInk));
    internal void ToggleEnglish()
    {
        _settings = _settings with { EnglishSubtitles = !_settings.EnglishSubtitles };
        ImmersiveNotice(_settings.EnglishSubtitles ? "English subtitles on" : "English subtitles off");
        RenderPosition();
        ScheduleSave();
    }

    internal async Task TogglePhraseAsync()
    {
        if (_immersive is not { } scene || _commandBusy) return;
        if (_loop is { IsPhrase: true })
        {
            ClearLoop();
            RenderPosition();
            scene.Notify("Line loop off");
            return;
        }
        if (_loop != null || !_snapshot.CanSeek || _document is not { IsSynced: true } song) return;
        int line = song.ActiveIndex(_clock.Position(_watch.Elapsed.TotalSeconds) - CurrentLyricOffset);
        if (song.Phrase(line, CurrentLyricOffset, _clock.Duration, 2) is not { } range) return;
        var loop = new PlaybackLoop(range.Start, range.End, IsPhrase: true);
        SetLoop(loop);
        // Keep the app's normal A–B guard against repeated seeks until the
        // media session confirms that it has moved into the requested phrase.
        _loopSeekDeadline = _watch.Elapsed.TotalSeconds + 3;
        if (!await SendCommandAsync("seek", range.Start, _snapshot) && ReferenceEquals(_loop, loop))
        {
            ClearLoop();
            if (_immersive == scene)
            {
                RenderPosition();
                scene.ReportLoopFailure();
            }
            return;
        }
        if (_immersive == scene) RenderPosition();
    }

    internal void SetImmersiveView(string choice)
    {
        if (_immersive is not { } scene) return;
        if (ImmersivePicker.Scenes.Contains(choice) && choice != _settings.Visualizer)
        {
            _settings = _settings with { Visualizer = choice };
            scene.SelectVisualizer(choice);
            scene.Notify("Scene · " + choice);
        }
        else if (ImmersivePicker.Layouts.Contains(choice) && choice != _settings.ImmersiveLayout)
        {
            _settings = _settings with { ImmersiveLayout = choice };
            scene.Lyrics.SetLayout(choice);
            scene.FitGallery();
            scene.Notify("Layout · " + choice);
        }
        else if (ImmersivePicker.Inks.Contains(choice) && choice != _settings.LyricInk)
        {
            _settings = _settings with { LyricInk = choice };
            scene.Notify("Lyric color · " + choice);
        }
        else return;
        scene.Picker.Select(_settings.Visualizer, _settings.ImmersiveLayout, _settings.LyricInk);
        RenderPosition();
        ScheduleSave();
    }

    private void RenderImmersive(ImmersiveWindow scene, double position)
    {
        double lyricTime = position - CurrentLyricOffset;
        int line = _document?.ActiveIndex(lyricTime) ?? -1;
        var art = LargeArtwork.Source as BitmapSource;
        scene.ReducedMotion = _settings.ReducedMotion;
        int remaining = _sleep is { } sleep
            ? (int)Math.Max(0, Math.Ceiling((sleep.EndsAt - DateTimeOffset.UtcNow).TotalSeconds)) : -1;
        scene.UpdateHud(_settings, _snapshot, art, LyricSource.Text, _document, CurrentLyricOffset,
            remaining, _loop is { IsPhrase: false }, _loop?.End.HasValue == true);
        scene.Lyrics.Readability(_settings.LyricScale, _settings.Visualizer, art, _settings.BackgroundDim);
        scene.Player.Update(_snapshot, art, position, _immersiveMarked);
        scene.Player.UpdateLoop(_loop?.Start, _loop?.End);
        scene.Lyrics.CanSeek = _snapshot.CanSeek;
        scene.Lyrics.Update(_document, line, scene.ReducedMotion, LyricsEmptyTitle.Text, LyricsEmptyDescription.Text);
        scene.English.Sync(_document, line, _settings.EnglishSubtitles,
            !_demo || _arguments.Contains("--bilingual"));
        bool looping = _loop is { IsPhrase: true };
        scene.SetPhraseState(looping, looping || (_loop == null && _snapshot.CanSeek &&
            _document?.Phrase(line, CurrentLyricOffset, _clock.Duration, 2) != null), _loop?.Start, _loop?.End);
        if (scene.Visualizer is ImmersiveBackdrop ribbons)
            ribbons.Update(art, CurrentAccent, _snapshot.Playing, scene.ReducedMotion, line);

        double energy = 0;
        bool moving = !scene.ReducedMotion && _snapshot.Playing;
        bool reactive = moving && WaveEnabled && _settings.AudioReactiveWave;
        bool live = reactive && !_demo && _spectrum.TryCopyBands(_spectrumBands, out energy);
        var rhythm = moving ? scene.Rhythm.Sample(position, live ? _spectrumBands : [], energy, reactive && _demo) : default;
        if (!scene.ControlsHidden)
            scene.Player.UpdateWave(WaveEnabled && _snapshot.HasTrack, scene.ReducedMotion,
                (Brush)Resources["PlayedTrackBrush"], live ? _spectrumBands : null);
        double phase = 0.5 - 0.5 * Math.Cos(position * 0.68);
        double arrival = 0, progress = 0;
        if (_document?.Phrase(line, CurrentLyricOffset, _clock.Duration) is { } range)
        {
            double elapsed = Math.Max(0, position - range.Start);
            progress = Math.Clamp(elapsed / (range.End - range.Start), 0, 1);
            phase = 0.5 - 0.5 * Math.Cos(Math.PI * progress);
            if (line % 2 == 1) phase = 1 - phase;
            arrival = Math.Exp(-elapsed * 2.7);
        }
        scene.Lyrics.UpdateInk(_settings.LyricInk, CurrentAccent, rhythm, progress, _snapshot.Playing, scene.ReducedMotion);
        if (scene.Visualizer is VinylScene record)
        {
            record.SetCover(art, CurrentAccent);
            record.Advance(position, _clock.Duration, scene.ReducedMotion ? .5 : phase, rhythm, scene.PointerTarget, scene.ReducedMotion);
        }
        if (!moving) { scene.Rhythm.Reset(); return; }
        switch (scene.Visualizer)
        {
            case EclipseScene space: space.Advance(position, phase, arrival, rhythm, scene.PointerTarget); break;
            case MidnightScene city: city.Advance(position, phase, arrival, rhythm, scene.PointerTarget); break;
            case AfterglowScene lake: lake.Advance(position, phase, arrival, rhythm, scene.PointerTarget); break;
            case OpalScene glass: glass.Advance(position, phase, arrival, rhythm, scene.PointerTarget); break;
            case ImmersiveBackdrop ambient:
                ambient.Tide.PointerTarget = scene.PointerTarget;
                ambient.Tide.Advance(position, phase, arrival, rhythm);
                break;
        }
    }

    private void ImmersiveClicked(object sender, RoutedEventArgs e) => OpenImmersive();

    private void OpenImmersive()
    {
        if (_disposed || !IsVisible || _cardMoving || _seeking) return;
        if (_immersive is not null) { _immersive.Activate(); return; }

        CloseOverflow(false);
        DismissSettings(false);
        EndEdgePeek();
        SeekPreview.Visibility = Visibility.Collapsed;

        // Keep the original HWND and its dock geometry. An owned window inherits
        // topmost status, so temporarily unpin the player to allow Alt+Tab.
        Topmost = false;
        var scene = _immersive = new ImmersiveWindow(this);
        scene.ReducedMotion = _settings.ReducedMotion;
        scene.Picker.ShowMotionHint(scene.ReducedMotion);
        scene.Lyrics.SetLayout(_settings.ImmersiveLayout);
        scene.Lyrics.LineRequested += async index => await SeekToLyricLineAsync(index);
        scene.SelectVisualizer(_settings.Visualizer);
        scene.Picker.Select(_settings.Visualizer, _settings.ImmersiveLayout, _settings.LyricInk);
        if (_verify)
        {
            scene.ShowActivated = false;
            scene.ShowInTaskbar = false;
            scene.Left = scene.Top = -20000;
            // WPF otherwise caps an offscreen HWND to the host desktop's tracking limits.
            scene.MinWidth = 1440;
            scene.MinHeight = 900;
            scene.Width = 1440;
            scene.Height = 900;
        }
        scene.Closed += (_, _) =>
        {
            _immersive = null;
            if (_disposed) return;
            if (_loop is { IsPhrase: true }) ClearLoop();
            Topmost = _settings.AlwaysOnTop;
            _activeLine = int.MinValue;
            RefreshScene();
        };
        RefreshScene();
        scene.Show();

        void RefreshScene()
        {
            UpdateTickInterval();
            RefreshPlaybackTimer();
            RefreshAudioCaptureState();
            RenderPosition();
        }
    }

    private async Task VerifyImmersiveAsync(string directory)
    {
        static void Press(Window window, Key key)
        {
            var source = PresentationSource.FromVisual(window)!;
            window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        }

        ApplyMode("Lyrics");
        SetReducedEffects(false);
        ApplyDemo(48);
        ApplySnapshot(_snapshot with { Playing = true, Position = 48 });
        var bounds = new Rect(Left, Top, Width, Height);
        ImmersiveButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var scene = _immersive ?? throw new InvalidOperationException("Immersive button failed.");
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        RenderPosition();
        scene.UpdateLayout();
        Require(scene.IsVisible && !Topmost && scene.Lyrics.CurrentLine?.Text == "Let the music find its way",
            "Immersive opens on the current lyric with the widget unpinned");
        var words = scene.Lyrics.CurrentLine!;
        var point = words.TranslatePoint(new Point(words.ActualWidth / 2, words.ActualHeight / 2), scene.Lyrics);
        Require(scene.Lyrics.LineAt(point) == 6 && scene.Lyrics.LineAt(new Point(1, point.Y)) == null,
            "Only a visible synchronized phrase can seek, not a blank margin");
        var corner = scene.InputHitTest(new Point(scene.ActualWidth - 1, 1)) as DependencyObject;
        Require(corner != null && (corner == scene.ExitButton || scene.ExitButton.IsAncestorOf(corner)),
            "The top-right screen pixel belongs to the fullscreen exit target");
        ScreenshotElement((FrameworkElement)scene.Content, directory, "30-immersive");
        Require(scene.Lyrics.CurrentLine?.Foreground is LinearGradientBrush { GradientStops.Count: 5 } &&
            scene.Lyrics.InkMode == "Prism", "Prism renders the active line in five reactive color stops");
        Require(scene.Player.WaveFront.Data != null && scene.Player.WaveBack.Data != null &&
            scene.Player.WaveFront.Fill == PlaybackWave.Fill && scene.Player.WaveBack.Fill == WaveBackLayer.Fill,
            "Fullscreen wave shares the original player's two layers and palette");
        var thumb = ((System.Windows.Controls.Primitives.Track)scene.Player.Timeline.Template
            .FindName("PART_Track", scene.Player.Timeline)).Thumb;
        var thumbX = thumb.TranslatePoint(new Point(thumb.ActualWidth / 2, 0), scene.Player.WaveFront).X;
        Require(Math.Abs(thumbX - scene.Player.WaveFront.Data!.Bounds.Right) < 1.5, "Wave ends at the fullscreen playhead");
        var wave = scene.Player.WaveFront.Data;
        await Task.Delay(140);
        Require(!ReferenceEquals(wave, scene.Player.WaveFront.Data), "Immersive wave advances with playback");
        scene.Player.PlayButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(!_snapshot.Playing && scene.Player.Timeline.IsEnabled, "Fullscreen transport pauses demo playback");
        wave = scene.Player.WaveFront.Data;
        RenderPosition();
        Require(ReferenceEquals(wave, scene.Player.WaveFront.Data), "Paused fullscreen wave stays steady");
        SetWaveEnabled(false);
        RenderPosition();
        Require(scene.Player.WaveFront.Data == null && scene.Player.WaveBack.Data == null, "Waveform off clears both fullscreen layers");
        SetWaveEnabled(true);
        RenderPosition();
        scene.Player.Timeline.Value = 58;
        Require(scene.Lyrics.CurrentLine?.Text == "Down the fire escape" && _snapshot.Position == 58,
            "Fullscreen seek changes the synced line and the shared clock");
        scene.Player.PlayButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(_snapshot.Playing && scene.Player.IsHitTestVisible, "Fullscreen transport resumes demo playback");
        await ImmersiveCommandAsync("volume", 37);
        await ImmersiveCommandAsync("mute");
        Require(ImmersiveVolume() == (37, true) && Audio.GetMasterVolume() == (48, false),
            "Fullscreen volume and mute target the demo app without changing master volume");
        await ImmersiveCommandAsync("mute");
        await Task.Delay(3150);
        Require(scene.ControlsHidden && ((Grid)scene.Player.Parent).Opacity == 0 && !scene.Player.IsHitTestVisible &&
            !scene.KeyboardCue.IsVisible && scene.Player.VisualizerButton.FocusVisualStyle == null &&
            scene.Cursor == Cursors.None && scene.ForceCursor, "Idle hides pointer and controls and prevents invisible seeks");
        ScreenshotElement((FrameworkElement)scene.Content, directory, "31-lyrics-only");
        Press(scene, Key.B);
        Require(scene.Sparks.ActiveCount == 1 && scene.ControlsHidden, "B launches lights without revealing controls");
        Press(scene, Key.V);
        await Task.Delay(540);
        Require(scene.Visualizer is MidnightScene && _settings.Visualizer == "Midnight", "V selects Midnight");
        scene.Player.PreviewAt(42, scene.Player.ActualWidth * .39);
        Require(scene.Player.PreviewLine.Text == "As the daylight fades" && _snapshot.Position == 58,
            "Timeline hover previews a lyric without seeking");
        ScreenshotElement((FrameworkElement)scene.Content, directory, "37-midnight-seek");
        scene.Player.HidePreview();
        Press(scene, Key.L);
        Require(scene.Lyrics.Layout == "Focus" && scene.Lyrics.CurrentLine != null, "Focus shows the active lyric");
        await Task.Delay(3100);
        Require(scene.ControlsHidden && !scene.KeyboardCue.IsVisible && !scene.Picker.IsHitTestVisible,
            "Idle removes the full control layer after changing visualizer and layout");
        ScreenshotElement((FrameworkElement)scene.Content, directory, "35-midnight-focus");
        Press(scene, Key.G);
        await scene.Picker.PreviewsReady;
        await Task.Delay(200);
        scene.UpdateLayout();
        Require(scene.Picker.IsOpen && scene.Picker.Choices.Count == 13,
            "G opens six scene previews, three layouts and four ink options");
        var wordsStart = scene.Lyrics.TranslatePoint(new Point(), scene).X;
        var galleryEnd = scene.Picker.TranslatePoint(new Point(scene.Picker.ActualWidth, 0), scene).X;
        Require(wordsStart >= galleryEnd, $"Gallery ends at {galleryEnd}, before the lyrics at {wordsStart}");
        ScreenshotElement((FrameworkElement)scene.Content, directory, "36-gallery");
        scene.Picker.Choices["Scene"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(scene.Picker.IsOpen && !scene.Lyrics.IsVisible && _settings.ImmersiveLayout == "Scene", "Desktop picker stays open to compare scenes");
        Press(scene, Key.Escape);
        scene.Player.Timeline.Value = 38;
        Press(scene, Key.L);
        Require(scene.Lyrics.IsVisible && scene.Lyrics.CurrentLine?.Text == "One small moment stays",
            "Returning to Flow catches up to playback while the scene is visible");
        Press(scene, Key.G);
        Press(scene, Key.Escape);
        Require(!scene.Picker.IsOpen && scene.IsVisible, "Escape dismisses the gallery before exiting");
        scene.Picker.Toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        scene.Picker.Choices["Opal"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Press(scene, Key.Escape);
        await Task.Delay(510);
        Require(scene.Visualizer is OpalScene && _settings.Visualizer == "Opal", "Gallery switches to Opal");
        ScreenshotElement((FrameworkElement)scene.Content, directory, "33-opal");
        scene.Player.VisualizerButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(scene.Visualizer is ImmersiveBackdrop, "The scene button selects Tide");
        await Task.Delay(510);
        ScreenshotElement((FrameworkElement)scene.Content, directory, "34-tide");
        Press(scene, Key.V);
        await Task.Delay(610);
        Require(scene.Visualizer is EclipseScene && !scene.KeyboardCue.IsVisible, "Eclipse follows Tide with no lingering shortcut outline");
        Press(scene, Key.B);
        Press(scene, Key.B);
        await Task.Delay(320);
        ScreenshotElement((FrameworkElement)scene.Content, directory, "38-eclipse");
        Press(scene, Key.C);
        Require(scene.Lyrics.InkMode == "Album" && _settings.LyricInk == "Album", "C applies album-derived ink");
        Press(scene, Key.V);
        await Task.Delay(610);
        Require(scene.Visualizer is VinylScene, "Vinyl follows Eclipse");
        double rotation = ((VinylScene)scene.Visualizer).Rotation;
        await Task.Delay(110);
        Require(rotation != ((VinylScene)scene.Visualizer).Rotation, "Artwork spins while playing");
        ScreenshotElement((FrameworkElement)scene.Content, directory, "39-vinyl");
        scene.Sparks.Clear();
        Press(scene, Key.V);
        Require(scene.Visualizer is AfterglowScene && _settings.Visualizer == "Afterglow",
            "Cycling the scene restores Afterglow without changing the track");
        Press(scene, Key.Tab);
        await Task.Delay(180);
        Require(scene.Player.IsHitTestVisible && !scene.ControlsHidden && !scene.ForceCursor && ((Grid)scene.Player.Parent).Opacity == 1,
            "Input reveals the controls and releases the hidden cursor");

        var now = DateTimeOffset.UtcNow;
        StartSleepTimer(TimeSpan.FromMinutes(15), now);
        await UpdateSleepTimerAsync(now.AddMinutes(15));
        Require(!_snapshot.Playing && _sleep is null && _immersive == scene, "Sleep timer pauses the immersive session");
        ApplySnapshot(_snapshot with { Playing = false, Position = 32 });
        SetLoopStart();
        ApplySnapshot(_snapshot with { Position = 48 });
        SetLoopEnd();
        ApplySnapshot(_snapshot with { Playing = true, Position = 48 });
        Require(scene.Lyrics.CurrentLine?.Text == "One small moment stays" && _snapshot.Position == 32,
            "Immersive follows an A–B loop back to its opening line");
        ClearLoop();
        ApplySnapshot(_snapshot with { Playing = false, Position = 50.5 });
        Press(scene, Key.C);
        Require(scene.Lyrics.InkMode == "Sweep" && Math.Abs(scene.Lyrics.SweepProgress - .5) < .01,
            "Sweep follows actual elapsed phrase time while paused");
        await Task.Delay(480);
        ScreenshotElement((FrameworkElement)scene.Content, directory, "40-sweep");
        Press(scene, Key.C);
        Require(scene.Lyrics.CurrentLine?.Foreground == Brushes.White, "White disables the gradient");
        Press(scene, Key.C);
        scene.PhraseButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(_loop is { IsPhrase: true, Start: 48, End: 53 } && _snapshot.Position == 48 &&
            scene.Player.LoopRange.IsVisible && scene.Player.LoopRange.Width > 0,
            "Loop line rewinds to the start of the selected lyric");
        ApplySnapshot(_snapshot with { Playing = true, Position = 53 });
        Require(_snapshot.Position == 48 && _loop is { IsPhrase: true }, "Phrase repeats at next timestamp");
        Press(scene, Key.R);
        Require(_loop is null && !scene.Player.LoopRange.IsVisible, "R releases phrase loop and removes its timeline mark");
        ApplySnapshot(_snapshot with { Playing = false, Position = 53.1 });
        AdjustOffset(0.5);
        scene.Player.PreviewAt(53.1, 0);
        Require(scene.Player.PreviewLine.Text == "Let the music find its way", "Fullscreen preview honors the track offset");
        scene.Player.HidePreview();
        Require(scene.Lyrics.CurrentLine?.Text == "Let the music find its way", "Immersive honors per-track timing");
        Press(scene, Key.R);
        Require(_loop is { Start: 48.5, End: 53.5 }, "Phrase loop uses the saved timing offset");
        scene.Player.Timeline.Value = 54;
        Require(_loop is null, "Seeking beyond a phrase returns to normal playback");
        AdjustOffset(-0.5);
        Require(scene.Lyrics.CurrentLine?.Text == "Through the open window", "Paused seeks update immersive lyrics");
        await VerifyLibraryAsync(scene, directory);
        await VerifyHudAsync(scene, directory, Press);
        scene.ExitButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(_immersive is null && !scene.IsVisible && Topmost == _settings.AlwaysOnTop &&
            new Rect(Left, Top, Width, Height) == bounds && _settings.Mode == "Lyrics" &&
            _lyricLines[3].Text == "Through the open window", "X restores view, size, pin and current lyric");

        ApplyMode("Mini");
        SetReducedEffects(true);
        OpenOverflow(this, new RoutedEventArgs());
        _overflowRows.Single(row => row.Label == "Immersive lyrics").Control.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        scene = _immersive ?? throw new InvalidOperationException("Immersive menu action failed.");
        scene.MinWidth = 430;
        scene.MinHeight = 820;
        scene.Width = 430;
        scene.Height = 820;
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        scene.UpdateLayout();
        Require(Math.Abs(scene.ActualWidth - 430) < 1 && Math.Abs(scene.ActualHeight - 820) < 1,
            $"Portrait viewport is 430 × 820, measured {scene.ActualWidth} × {scene.ActualHeight}");
        await SendCommandAsync("next");
        Require(_overflowWindow is null && scene.ReducedMotion && scene.Lyrics.CurrentLine?.Text == "Rain on the windowsill",
            "More options opens from Mini, follows track changes and respects Reduce motion");
        Press(scene, Key.V);
        Require(scene.Visualizer is MidnightScene && !scene.Visualizer.HasAnimatedProperties, "Reduced motion switches to a static Midnight scene");
        Press(scene, Key.B);
        Require(scene.Sparks.ActiveCount == 0, "Reduced motion suppresses interactive particles");
        scene.Player.Timeline.Value = 16;
        Require(scene.Player.WaveFront.Data != null, "Reduced motion keeps the visible fullscreen waveform");
        scene.ClearNotice();
        scene.UpdateLayout();
        Require(scene.UtilityFits && scene.Player.LibraryButton.IsVisible, "Portrait lyric controls and library access fit");
        ScreenshotElement((FrameworkElement)scene.Content, directory, "32-portrait");
        Press(scene, Key.F1);
        scene.UpdateLayout();
        Require(scene.HelpOpen && scene.HoldControls, "Portrait shortcut sheet holds the HUD open");
        ScreenshotElement((FrameworkElement)scene.Content, directory, "54-shortcuts-portrait");
        Press(scene, Key.Escape);
        Require(!scene.HelpOpen && scene.IsVisible, "Escape dismisses portrait shortcut help first");
        Press(scene, Key.G);
        await scene.Picker.PreviewsReady;
        scene.UpdateLayout();
        Require(scene.Picker.ActualWidth <= scene.ActualWidth - 44 && scene.Picker.ActualHeight < scene.ActualHeight - 145,
            "Portrait picker fits above playback controls");
        scene.Picker.Choices["Eclipse"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(!scene.Picker.IsOpen && scene.Visualizer is EclipseScene, "A narrow selection closes the picker to show the result");
        ScreenshotElement((FrameworkElement)scene.Content, directory, "41-portrait-eclipse");
        Press(scene, Key.V);
        Require(scene.Visualizer is VinylScene && ((VinylScene)scene.Visualizer).Rotation == 0,
            "Vinyl stays still under Reduce motion");
        Press(scene, Key.G);
        scene.ClearNotice();
        ScreenshotElement((FrameworkElement)scene.Content, directory, "42-portrait-gallery");
        scene.Picker.Choices["Afterglow"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        SetDocument(LrcParser.Parse("[00:00]A long line that wraps across the narrow screen without running into its neighbours"), "Local");
        scene.UpdateLayout();
        var line = scene.Lyrics.CurrentLine!;
        var rect = line.TransformToAncestor(scene).TransformBounds(new Rect(line.RenderSize));
        Require(rect.Left >= 0 && rect.Right <= scene.ActualWidth && rect.Height <= scene.ActualHeight * 0.23 &&
            Math.Abs(rect.Top + rect.Height / 2 - scene.ActualHeight / 2) < 2, "Portrait lyrics wrap inside the central area");
        SetDocument(new([], string.Join("\n", Enumerable.Repeat("Rain on the windowsill", 60))), "Local");
        Require(!scene.PhraseButton.IsEnabled, "Unsynced text does not offer phrase looping");
        scene.UpdateLayout();
        Require(scene.Lyrics.PlainScroll.IsVisible && scene.Lyrics.PlainScroll.ScrollableHeight > 0,
            "Untimed lyrics can scroll in fullscreen");
        if (_arguments.Contains("--verify-english"))
        {
            ApplySnapshot(_snapshot with { Position = 50, Playing = false });
            SetImmersiveView("Midnight");
            var sample = JapaneseDemo();
            scene.English.Sync(sample, sample.ActiveIndex(50), true, true);
            SetDocument(sample, "Local translation fixture");
            await scene.English.Ready;
            scene.UpdateLayout();
            RenderPosition();
            Require(scene.Lyrics.CurrentEnglish is { Text.Length: > 0 } translated &&
                translated.Text.Contains("train", StringComparison.OrdinalIgnoreCase) &&
                translated.FontSize < scene.Lyrics.CurrentLine!.FontSize * .6, "Offline worker translates the current Japanese lyric in smaller type");
            ScreenshotElement((FrameworkElement)scene.Content, directory, "43-english-portrait");
            var english = scene.Lyrics.CurrentEnglish!;
            var midpoint = english.TranslatePoint(new Point(english.ActualWidth * .5, english.ActualHeight * .5), scene.Lyrics);
            Require(scene.Lyrics.LineAt(midpoint) == sample.ActiveIndex(50), "The English line seeks to its original timestamp");
            Press(scene, Key.T);
            Require(!_settings.EnglishSubtitles && scene.Lyrics.CurrentEnglish == null &&
                scene.Lyrics.CurrentLine!.Text == sample.Lines[sample.ActiveIndex(50)].Text, "T hides subtitles without losing the original lyric");
            scene.Picker.EnglishButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(scene.Lyrics.CurrentEnglish != null && _settings.EnglishSubtitles, "Gallery restores translations without a new job");
            int fixture = Array.IndexOf(_arguments, "--english-sample");
            if (fixture >= 0 && fixture + 1 < _arguments.Length)
            {
                using var json = System.Text.Json.JsonDocument.Parse(await System.IO.File.ReadAllTextAsync(_arguments[fixture + 1]));
                var source = LrcParser.Parse(json.RootElement.GetProperty("SyncedLrc").GetString()!);
                scene.MinWidth = 1440;
                scene.MinHeight = 810;
                scene.Width = 1440;
                scene.Height = 810;
                SetImmersiveView("Album");
                ApplySnapshot(_snapshot with { Position = 55, Duration = 289, Title = "打上花火", Artist = "Daoko", Playing = false });
                SetDocument(source, "Local reviewed translation fixture");
                await scene.English.Ready;
                scene.UpdateLayout();
                RenderPosition();
                Require(scene.Lyrics.CurrentEnglish != null && scene.Lyrics.VisiblePairs == 5,
                    "Five synchronized original and English pairs are visible in Flow");
                Require(scene.Lyrics.PairsFit(), "English rows sit below their originals without overlap");
                await Task.Delay(3100);
                ScreenshotElement((FrameworkElement)scene.Content, directory, "44-english-flow");
                Press(scene, Key.G);
                await scene.Picker.PreviewsReady;
                scene.UpdateLayout();
                ScreenshotElement((FrameworkElement)scene.Content, directory, "46-english-settings");
                Press(scene, Key.Escape);
                scene.Player.Timeline.Value = 96;
                scene.UpdateLayout();
                RenderPosition();
                Require(scene.Lyrics.PairsFit(), "A wrapped bilingual phrase also fits without collisions");
                scene.Player.Timeline.Value = 55;
                Press(scene, Key.L);
                scene.UpdateLayout();
                RenderPosition();
                Require(scene.Lyrics.CurrentEnglish != null && scene.Lyrics.VisiblePairs == 1, "Focus keeps a single bilingual pair");
                ScreenshotElement((FrameworkElement)scene.Content, directory, "45-english-focus");
                Press(scene, Key.L);
                Require(!scene.Lyrics.IsVisible && scene.Lyrics.CurrentEnglish == null, "Scene mode hides both languages");
                Press(scene, Key.L);
            }
            SetDocument(LrcParser.Parse("[00:00]English only"), "Replacement");
            Require(scene.Lyrics.CurrentEnglish == null, "Track replacement removes stale subtitles");
        }
        ApplySnapshot(MediaSnapshot.Empty("Waiting"));
        Require(scene.Lyrics.CurrentLine is null && !scene.Lyrics.PlainScroll.IsVisible,
            "Disconnect removes the previous song's words from fullscreen");
        Press(scene, Key.Escape);
        Require(_immersive is null && IsVisible && _settings.Mode == "Mini", "Escape returns to Mini");
        Press(this, Key.F11);
        Require(_immersive is { IsVisible: true }, "F11 opens immersive lyrics");
        Press(_immersive!, Key.F11);
        Require(_immersive is null && IsVisible, "F11 exits without hiding the player");
        OpenImmersive();
        scene = _immersive!;
        HideWidget();
        Require(_immersive is null && !scene.IsVisible && !_tick.IsEnabled, "Hiding ends immersive playback rendering");
    }

    private async Task VerifyHudAsync(ImmersiveWindow scene, string directory, Action<Window, Key> press)
    {
        double originalSize = scene.Lyrics.CurrentLine!.FontSize;
        double originalOffset = CurrentLyricOffset;
        string originalScale = _settings.LyricScale;
        double originalDim = _settings.BackgroundDim;
        var doc = _document;
        string source = LyricSource.Text;
        press(scene, Key.H);
        Require(_settings.PinHud && scene.HoldControls, "H keeps the HUD visible");
        press(scene, Key.OemCloseBrackets);
        Require(CurrentLyricOffset == originalOffset + .5 && scene.OffsetText == "+0.5s", "Timing strip follows the track offset");
        scene.ClearNotice();
        scene.UpdateLayout();
        Require(scene.UtilityFits && scene.SourceLabel is "Demo" or "Local", "Source, timing and actions fit across the top");
        ScreenshotElement((FrameworkElement)scene.Content, directory, "50-lyric-utility");
        press(scene, Key.OemOpenBrackets);
        Require(CurrentLyricOffset == originalOffset, "Bracket shortcuts move timing in both directions");
        press(scene, Key.G);
        scene.Picker.Larger.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        scene.Picker.Larger.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        scene.Picker.Dimmer.Value = 35;
        Require(_settings.LyricScale == "ExtraLarge" && _settings.BackgroundDim == .35 && scene.HoldControls,
            "Gallery size and dim controls apply live");
        press(scene, Key.Escape);
        SetImmersiveView("Opal");
        DimScene(0);
        scene.ClearNotice();
        await Task.Delay(460);
        scene.UpdateLayout();
        Require(scene.Lyrics.CurrentLine!.FontSize > originalSize && scene.Lyrics.ScrimOpacity > .85,
            "Extra Large lyrics and a strong scrim apply on Opal");
        ScreenshotElement((FrameworkElement)scene.Content, directory, "51-opal-extra-large");
        press(scene, Key.F1);
        await Task.Delay(160);
        scene.UpdateLayout();
        Require(scene.HelpOpen && scene.HoldControls, "F1 displays shortcut help and holds controls");
        ScreenshotElement((FrameworkElement)scene.Content, directory, "52-keyboard-shortcuts");
        press(scene, Key.Escape);
        Require(!scene.HelpOpen && scene.IsVisible, "Escape dismisses shortcuts before fullscreen");
        StartSleepTimer(TimeSpan.FromMinutes(15), DateTimeOffset.UtcNow);
        SetLoopStart();
        ApplySnapshot(_snapshot with { Position = 62 });
        SetLoopEnd();
        RenderPosition();
        scene.UpdateLayout();
        Require(scene.SleepBadge.IsVisible && scene.LoopBadge.IsVisible, "Active timer and loop have separate controls");
        ScreenshotElement((FrameworkElement)scene.Content, directory, "53-active-tools");
        scene.SleepBadge.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        scene.LoopBadge.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(_sleep == null && _loop == null && !scene.SleepBadge.IsVisible && !scene.LoopBadge.IsVisible,
            "Fullscreen badges cancel their own playback tool");
        ApplySnapshot(_snapshot with { Position = 54 });
        _settings = _settings with { LyricScale = originalScale, BackgroundDim = originalDim };
        SetImmersiveView("Afterglow");
        SetDocument(null, "No lyrics found");
        scene.ClearNotice();
        await Task.Delay(450);
        scene.UpdateLayout();
        Require(scene.SourceLabel == "Missing" && scene.MissingActions, "Missing lyrics offer retry and import");
        ScreenshotElement((FrameworkElement)scene.Content, directory, "55-missing-lyrics");
        await LoadImmersiveFileAsync(scene);
        Require(scene.SourceLabel == "Local" && scene.Lyrics.CurrentLine != null, "Demo import loads an offline local fixture");
        await RetryImmersiveAsync();
        Require(scene.Lyrics.CurrentLine != null, "Demo retry restores the fixture without a network request");
        press(scene, Key.H);
        Require(!_settings.PinHud, "H releases the pinned HUD");
        await Task.Delay(3120);
        Require(scene.ControlsHidden, "Released HUD returns to idle");
        await SendCommandAsync("next");
        await Task.Delay(180);
        scene.UpdateLayout();
        Require(scene.ShowingTrack && scene.ControlsHidden && scene.ForceCursor,
            "Song changes show a quiet corner notice without revealing the player");
        ScreenshotElement((FrameworkElement)scene.Content, directory, "56-now-playing");
        await SendCommandAsync("previous");
        ApplySnapshot(_snapshot with { Position = 54, Playing = false });
        SetDocument(doc, source);
        press(scene, Key.Tab);
    }
}
