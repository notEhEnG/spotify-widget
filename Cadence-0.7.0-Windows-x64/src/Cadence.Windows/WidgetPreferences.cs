using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;

namespace Cadence.Windows;

public partial class WidgetWindow
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupName = "Cadence";
    private bool _demoStartup;
    private bool SimulatedPreferences => _demo || _verify || _arguments.Contains("--probe");

    private void InitializeWidgetPreferences()
    {
        CardOpacitySlider.Value = Math.Round(_settings.CardOpacity * 100);
        GhostOpacitySlider.Value = Math.Round(_settings.GhostOpacity * 100);
        CardOpacityValue.Text = $"{CardOpacitySlider.Value:0}%";
        GhostOpacityValue.Text = $"{GhostOpacitySlider.Value:0}%";
        CardOpacitySlider.ValueChanged += (_, e) =>
        {
            _settings = _settings with { CardOpacity = e.NewValue / 100 };
            CardOpacityValue.Text = $"{e.NewValue:0}%";
            UpdateBackdrop();
            ScheduleSave();
        };
        GhostOpacitySlider.ValueChanged += (_, e) =>
        {
            _settings = _settings with { GhostOpacity = e.NewValue / 100 };
            GhostOpacityValue.Text = $"{e.NewValue:0}%";
            if (_settings.GhostMode) UpdateGhostWindowStyle();
            ScheduleSave();
        };
    }

    // This is machine state, never an instruction replayed from a portable settings journal.
    private void RefreshStartupState(bool? requested = null)
    {
        StartupNotice.Visibility = Visibility.Collapsed;
        StartupMenu.IsEnabled = true;
        if (SimulatedPreferences)
        {
            _demoStartup = requested ?? _demoStartup;
            StartupMenu.IsChecked = _demoStartup;
            if (requested.HasValue)
            {
                StartupNotice.Text = "Demo only. Windows startup is unchanged.";
                StartupNotice.Visibility = Visibility.Visible;
            }
            return;
        }

        try
        {
            string? exe = Environment.ProcessPath;
            if (!string.Equals(Path.GetFileName(exe), "Cadence.exe", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Run Cadence.exe to enable Windows startup.");
            string command = $"\"{exe}\"";
            using var key = requested == true ? Registry.CurrentUser.CreateSubKey(RunKey) :
                Registry.CurrentUser.OpenSubKey(RunKey, writable: requested == false);
            var current = key?.GetValue(StartupName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (current is not null && !string.Equals(current as string, command, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("A different startup entry already uses Cadence. It was left unchanged.");

            if (requested == true && current is null)
                key!.SetValue(StartupName, command, RegistryValueKind.String);
            else if (requested == false && current is not null)
                key!.DeleteValue(StartupName, throwOnMissingValue: false);
            StartupMenu.IsChecked = string.Equals(key?.GetValue(StartupName) as string, command, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception error) when (error is SecurityException or UnauthorizedAccessException or IOException or InvalidOperationException)
        {
            StartupMenu.IsChecked = false;
            StartupMenu.IsEnabled = false;
            StartupNotice.Text = error is InvalidOperationException ? error.Message : "Windows startup is unavailable for this account.";
            StartupNotice.Visibility = Visibility.Visible;
        }
    }

    private void StartupClicked(object sender, RoutedEventArgs e) => RefreshStartupState(StartupMenu.IsChecked == true);

    private void OpenLyricsFolder(object sender, RoutedEventArgs e)
    {
        LyricsFolderNotice.Visibility = Visibility.Visible;
        LyricsFolderNotice.Text = "Save Artist - Title.lrc or .txt in data/lyrics. Cadence checks it when the track starts.";
        if (SimulatedPreferences) return;
        try
        {
            string folder = Path.Combine(AppContext.BaseDirectory, "data", "lyrics");
            Directory.CreateDirectory(folder);
            using var explorer = Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception error) when (error is SecurityException or UnauthorizedAccessException or IOException or Win32Exception or InvalidOperationException)
        {
            LyricsFolderNotice.Text = "Couldn’t open data/lyrics. Check that the Cadence folder is writable.";
        }
    }

    private bool CanCrossfade => !_settings.ReducedMotion && IsVisible && !_cardMoving;

    private static void FadeTrackElement(UIElement element, double from, double to)
    {
        element.BeginAnimation(OpacityProperty, new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(200))
        {
            EasingFunction = new QuadraticEase { EasingMode = from > to ? EasingMode.EaseOut : EasingMode.EaseIn },
            FillBehavior = FillBehavior.Stop
        });
    }

    private void BeginTrackTransition(bool hasTrack)
    {
        ClearTrackTransition();
        if (!CanCrossfade || !hasTrack || !_snapshot.HasTrack) return;
        if (DockMetadata.IsVisible)
        {
            DockOutgoingTitle.Text = DockTrackTitle.Text;
            DockOutgoingArtist.Text = DockTrackArtist.Text;
            DockOutgoingArtist.Visibility = DockTrackArtist.Visibility;
            FadeTrackElement(DockOutgoingTrack, 1, 0);
            FadeTrackElement(DockTrackLine, 0, 1);
        }
        else if (TrackLine.IsVisible)
        {
            OutgoingTitle.Text = TrackTitle.Text;
            OutgoingArtist.Text = TrackArtist.Text;
            FadeTrackElement(OutgoingTrack, 1, 0);
            FadeTrackElement(TrackLine, 0, 1);
        }
    }

    private void ClearTrackTransition()
    {
        TrackLine.BeginAnimation(OpacityProperty, null);
        OutgoingTrack.BeginAnimation(OpacityProperty, null);
        DockTrackLine.BeginAnimation(OpacityProperty, null);
        DockOutgoingTrack.BeginAnimation(OpacityProperty, null);
        DockOutgoingTitle.Text = DockOutgoingArtist.Text = OutgoingTitle.Text = OutgoingArtist.Text = "";
    }

    private void BeginArtworkTransition(ImageSource? next)
    {
        ClearArtworkTransition();
        if (!CanCrossfade || next is null) return;
        if (LargeArtwork.Source is not { } previous)
        {
            // SMTC often delivers the new metadata before the bitmap.
            if (LargeArtwork.IsVisible) FadeTrackElement(LargeArtwork, 0, 1);
            if (GlassSurface.IsVisible && _settings.BackgroundStyle == "Album")
                FadeTrackElement(BackdropArtwork, 0, _settings.Mode == "Mini" ? 1 : 0.76);
            return;
        }
        // The incoming bitmap is opaque underneath. Fade only the previous layer.
        if (LargeArtwork.IsVisible)
        {
            OutgoingArtwork.Source = previous;
            FadeTrackElement(OutgoingArtwork, 1, 0);
        }
        if (BackdropArtwork.IsVisible)
        {
            OutgoingBackdrop.Source = previous;
            FadeTrackElement(OutgoingBackdrop, BackdropArtwork.Opacity, 0);
        }
        if (DockThumbnail.IsVisible)
        {
            DockOutgoingArtwork.Source = previous;
            FadeTrackElement(DockOutgoingArtwork, 1, 0);
        }
    }

    private void ClearArtworkTransition()
    {
        LargeArtwork.BeginAnimation(OpacityProperty, null);
        BackdropArtwork.BeginAnimation(OpacityProperty, null);
        OutgoingArtwork.BeginAnimation(OpacityProperty, null);
        OutgoingBackdrop.BeginAnimation(OpacityProperty, null);
        DockOutgoingArtwork.BeginAnimation(OpacityProperty, null);
        OutgoingArtwork.Source = OutgoingBackdrop.Source = DockOutgoingArtwork.Source = null;
    }
}
