using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Cadence.Windows;

public partial class WidgetWindow
{
    private AudioBridge? _audioBridge;
    private readonly DispatcherTimer _volumeHudTimer = new() { Interval = TimeSpan.FromMilliseconds(1300) };

    private AudioBridge Audio => _audioBridge ??= new AudioBridge(_demo || _verify);

    private void InitializeAudioControls()
    {
        _volumeHudTimer.Tick += (_, _) =>
        {
            _volumeHudTimer.Stop();
            VolumeHudPill.Visibility = Visibility.Collapsed;
        };
    }

    private void OpenAudioPopover(object sender, RoutedEventArgs e)
    {
        if (_overflowWindow is not null && _overflowTrigger == OutputButton)
        {
            CloseOverflow(true);
            return;
        }
        CloseOverflow(false);
        _overflowTrigger = OutputButton;
        ShowAudioPopover();
    }

    private void ShowAudioPopover()
    {
        _overflowRows.Clear();
        var rows = new StackPanel();
        rows.Children.Add(new TextBlock
        {
            Text = "Audio & Output",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
            Margin = new Thickness(10, 6, 10, 8)
        });

        var appState = Audio.GetSpotifyVolume();
        AddVolumeSliderRow(rows, appState.HasAppSession ? "Spotify" : "Master", appState.VolumePercent, appState.IsMuted,
            val => Audio.SetSpotifyOrMasterVolume(val),
            () => Audio.ToggleSpotifyOrMasterMute());

        if (appState.HasAppSession)
        {
            var (masterVol, masterMuted) = Audio.GetMasterVolume();
            AddVolumeSliderRow(rows, "Master", masterVol, masterMuted,
                val => { Audio.SetMasterVolume(val); return new(false, "Master", val, false); },
                () => { var m = Audio.ToggleMasterMute(); var (v, _) = Audio.GetMasterVolume(); return new(false, "Master", v, m); });
        }

        rows.Children.Add(new Border
        {
            Height = 1,
            Margin = new Thickness(9, 6, 9, 4),
            Background = (Brush)FindResource("MenuDividerBrush")
        });

        rows.Children.Add(new TextBlock
        {
            Text = "Output device",
            Style = (Style)FindResource("SettingsLabel"),
            Margin = new Thickness(10, 2, 10, 4)
        });

        var devices = Audio.GetPlaybackDevices();
        if (devices.Count == 0)
        {
            rows.Children.Add(new TextBlock
            {
                Text = "No active playback devices found.",
                Foreground = (Brush)FindResource("MutedBrush"),
                FontSize = 11,
                Margin = new Thickness(10, 4, 10, 6)
            });
        }
        else
        {
            foreach (var dev in devices)
            {
                var captured = dev;
                string glyph = captured.Name.Contains("head", StringComparison.OrdinalIgnoreCase) ||
                               captured.Name.Contains("buds", StringComparison.OrdinalIgnoreCase) ||
                               captured.Name.Contains("airpod", StringComparison.OrdinalIgnoreCase)
                    ? "\uE7F6" : "\uE767";
                AddOptionButton(rows, new Option(captured.Name, glyph, () =>
                {
                    if (Audio.SwitchPlaybackDevice(captured.Id))
                    {
                        ShowVolumeHud($"Output: {captured.Name}");
                        if (_overflowWindow is not null && _overflowTrigger == OutputButton) ShowAudioPopover();
                    }
                    else ShowNotice("Could not switch Windows audio device.");
                }, Selected: captured.IsDefault, Close: false));
            }
        }

        rows.Children.Add(new Border
        {
            Height = 1,
            Margin = new Thickness(9, 6, 9, 4),
            Background = (Brush)FindResource("MenuDividerBrush")
        });

        AddOptionButton(rows, new Option("Windows sound settings", "\uE713", () => OpenSoundSettings(this, new RoutedEventArgs())));

        var scroll = new ScrollViewer
        {
            Content = rows,
            MaxHeight = 420,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Focusable = false
        };
        var surface = new Border
        {
            Style = (Style)FindResource("WidgetMenuSurface"),
            Padding = new Thickness(5),
            Child = scroll
        };

        if (_overflowWindow is null)
        {
            var window = new Window
            {
                Owner = this,
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                ShowInTaskbar = false,
                Title = "Audio volume and output",
                Width = 272,
                SizeToContent = SizeToContent.Height,
                Topmost = Topmost,
                Left = Left,
                Top = Top,
                ShowActivated = !_verify
            };
            window.Deactivated += (_, _) => CloseOverflow(false);
            window.PreviewKeyDown += OverflowKeyDown;
            _overflowWindow = window;
        }

        var popup = _overflowWindow;
        popup.Width = 272;
        popup.Content = surface;
        if (!popup.IsVisible) popup.Show();
        popup.UpdateLayout();
        if (!_verify) NativeGlass.AnchorPopover(popup, OutputButton, scroll);
        OutputButton.SetResourceReference(Control.BackgroundProperty, "MenuHoverBrush");
        AutomationProperties.SetItemStatus(OutputButton, "Expanded");
    }

    private void AddVolumeSliderRow(
        StackPanel rows,
        string label,
        int initialPercent,
        bool initialMuted,
        Func<int, AppAudioVolumeState> onSetVolume,
        Func<AppAudioVolumeState> onToggleMute)
    {
        var box = new StackPanel { Margin = new Thickness(8, 2, 8, 6) };
        var header = new Grid { Margin = new Thickness(2, 0, 2, 3) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var title = new TextBlock { Text = label, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
        var pctText = new TextBlock { Text = initialMuted ? "Muted" : $"{initialPercent}%", FontSize = 11, Foreground = (Brush)FindResource("MutedBrush"), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(pctText, 1);
        header.Children.Add(title);
        header.Children.Add(pctText);
        box.Children.Add(header);

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var muteBtn = new Button
        {
            FontFamily = new FontFamily("Segoe Fluent Icons"),
            Content = initialMuted ? "\uE74F" : "\uE767",
            FontSize = 13,
            Width = 24,
            Height = 24,
            Padding = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = $"Mute or unmute {label}"
        };
        AutomationProperties.SetName(muteBtn, $"Toggle {label} mute");

        bool updating = false;
        var slider = new Slider
        {
            Minimum = 0,
            Maximum = 100,
            Value = initialPercent,
            TickFrequency = 2,
            IsSnapToTickEnabled = false,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 2, 0),
            Cursor = Cursors.Hand,
            Template = BuildModernVolumeSliderTemplate()
        };
        AutomationProperties.SetName(slider, $"{label} volume");

        slider.ValueChanged += (_, args) =>
        {
            if (updating) return;
            int target = (int)Math.Round(args.NewValue);
            var updated = onSetVolume(target);
            pctText.Text = updated.IsMuted ? "Muted" : $"{updated.VolumePercent}%";
            muteBtn.Content = updated.IsMuted ? "\uE74F" : "\uE767";
        };

        muteBtn.Click += (_, _) =>
        {
            var updated = onToggleMute();
            updating = true;
            slider.Value = updated.VolumePercent;
            updating = false;
            pctText.Text = updated.IsMuted ? "Muted" : $"{updated.VolumePercent}%";
            muteBtn.Content = updated.IsMuted ? "\uE74F" : "\uE767";
        };

        Grid.SetColumn(slider, 1);
        row.Children.Add(muteBtn);
        row.Children.Add(slider);
        box.Children.Add(row);
        rows.Children.Add(box);
    }

    private void CardMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!_snapshot.HasTrack || _dockLayout == DockLayout.RightTab) return;
        if (PlainScroll.IsVisible && e.OriginalSource is DependencyObject src && IsDescendantOf(src, PlainScroll)) return;

        int delta = e.Delta > 0 ? 4 : -4;
        var state = Audio.AdjustSpotifyOrMasterVolume(delta);
        ShowVolumeHud(state.IsMuted ? $"{state.Label} Muted" : $"{state.Label} {state.VolumePercent}%");
        e.Handled = true;
    }

    private void ShowVolumeHud(string text)
    {
        VolumeHudText.Text = text;
        VolumeHudPill.Visibility = Visibility.Visible;
        _volumeHudTimer.Stop();
        _volumeHudTimer.Start();
    }

    private static ControlTemplate BuildModernVolumeSliderTemplate()
    {
        const string xaml = """
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                             TargetType="Slider">
              <Grid Height="20" Background="Transparent">
                <Track x:Name="PART_Track" IsDirectionReversed="False">
                  <Track.DecreaseRepeatButton>
                    <RepeatButton Command="Slider.DecreaseLarge" Focusable="False">
                      <RepeatButton.Template>
                        <ControlTemplate TargetType="RepeatButton">
                          <Border Height="4" Background="{DynamicResource CardAccentBrush}" CornerRadius="2"/>
                        </ControlTemplate>
                      </RepeatButton.Template>
                    </RepeatButton>
                  </Track.DecreaseRepeatButton>
                  <Track.Thumb>
                    <Thumb Width="14" Height="14" Cursor="Hand">
                      <Thumb.Template>
                        <ControlTemplate TargetType="Thumb">
                          <Ellipse Fill="#F5F8FC" Stroke="{DynamicResource CardAccentBrush}" StrokeThickness="2"/>
                        </ControlTemplate>
                      </Thumb.Template>
                    </Thumb>
                  </Track.Thumb>
                  <Track.IncreaseRepeatButton>
                    <RepeatButton Command="Slider.IncreaseLarge" Focusable="False">
                      <RepeatButton.Template>
                        <ControlTemplate TargetType="RepeatButton">
                          <Border Height="4" Background="#44556B" CornerRadius="2"/>
                        </ControlTemplate>
                      </RepeatButton.Template>
                    </RepeatButton>
                  </Track.IncreaseRepeatButton>
                </Track>
              </Grid>
            </ControlTemplate>
            """;
        return (ControlTemplate)System.Windows.Markup.XamlReader.Parse(xaml);
    }

    private static bool IsDescendantOf(DependencyObject node, DependencyObject ancestor)
    {
        for (DependencyObject? cur = node; cur is not null; cur = cur is Visual ? VisualTreeHelper.GetParent(cur) : LogicalTreeHelper.GetParent(cur))
            if (ReferenceEquals(cur, ancestor)) return true;
        return false;
    }
}
