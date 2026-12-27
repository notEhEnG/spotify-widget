using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Cadence.Core;

namespace Cadence.Windows;

internal sealed partial class ImmersiveWindow
{
    private void BuildHelp()
    {
        (string Key, string Label)[] commands =
        [
            ("Space", "Play or pause"), ("P", "Library & playlists"),
            ("←   →", "Seek 5 seconds"), ("G", "Scene gallery"),
            ("Shift + ←  →", "Seek 1 second"), ("V", "Next scene"),
            ("↑   ↓", "Volume ±5%"), ("L", "Lyric layout"),
            ("M", "Mute or unmute"), ("C", "Lyric color"),
            ("N", "Next track"), ("Ctrl + −  +", "Lyric size"),
            ("Shift + P", "Previous track"), ("[   ]", "Lyric timing ±0.5s"),
            ("R", "Loop current line"), ("T", "English subtitles"),
            ("H", "Pin or unpin controls"), ("B", "Send up sparks"),
            ("Shift + M", "Switch monitor"), ("?   F1", "Show or hide shortcuts"),
            ("Esc", "Close panel or exit"), ("F11", "Exit immersive mode")
        ];
        foreach (var (key, label) in commands)
        {
            var shortcut = Copy(12, Mint, key);
            shortcut.TextAlignment = TextAlignment.Center;
            var name = Copy(13, Brushes.White, label);
            name.TextWrapping = TextWrapping.Wrap;
            _bindings.Children.Add(new DockPanel { Margin = new Thickness(4, 5, 8, 5), Children =
            {
                new Border { Width = 90, CornerRadius = new CornerRadius(7), Padding = new Thickness(3, 6, 3, 6),
                    BorderThickness = new Thickness(1), BorderBrush = Rim, Child = shortcut,
                    Background = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)), Margin = new Thickness(0, 0, 11, 0) },
                name
            } });
        }
        var header = new DockPanel { Margin = new Thickness(4, 0, 0, 15) };
        DockPanel.SetDock(_closeHelp, Dock.Right);
        _closeHelp.Background = new SolidColorBrush(Color.FromRgb(41, 60, 67));
        _closeHelp.Foreground = Mint;
        _closeHelp.Click += (_, _) => ToggleHelp();
        header.Children.Add(_closeHelp);
        var title = Copy(19, Brushes.White, "Keyboard shortcuts");
        title.TextWrapping = TextWrapping.Wrap;
        header.Children.Add(title);
        _helpScroll.Content = _bindings;
        _help.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(21), BorderBrush = Rim, BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(Color.FromArgb(241, 18, 23, 36)), VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(14), Padding = new Thickness(16), MaxWidth = 690,
            Child = new StackPanel { Children = { header, _helpScroll } }
        });
        _help.MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource == _help) ToggleHelp();
            e.Handled = true;
        };
        KeyboardNavigation.SetTabNavigation(_help, KeyboardNavigationMode.Cycle);
    }

    private void ToggleHelp()
    {
        if (HelpOpen)
        {
            _help.Visibility = Visibility.Collapsed;
            _chrome.IsEnabled = true;
            if (_beforeHelp is UIElement { IsVisible: true, IsEnabled: true } element) element.Focus();
            else Focus();
            _beforeHelp = null;
            RevealControls();
            return;
        }
        // Keep the underlying panel and drafts intact while the modal owns input.
        _beforeHelp = Keyboard.FocusedElement;
        _keyboardMode = false;
        UpdateCue();
        _noticeTimer.Stop();
        Fade(_actionToast, 0);
        _chrome.IsEnabled = false;
        _help.Visibility = Visibility.Visible;
        _helpScroll.ScrollToTop();
        _closeHelp.Focus();
    }

    private async void OnShortcut(object sender, KeyEventArgs e)
    {
        // Synthetic offscreen keystrokes must not inherit a user's physical modifiers.
        var modifiers = _owner.VerificationModifiers ?? Keyboard.Modifiers;
        if (e.Handled || (modifiers & (ModifierKeys.Alt | ModifierKeys.Windows)) != 0) return;
        bool editing = e.OriginalSource is TextBoxBase or PasswordBox or ComboBox ||
            (IsKeyboardFocusWithin && Keyboard.FocusedElement is TextBoxBase or PasswordBox or ComboBox);
        var action = ImmersiveRules.Shortcut(e.Key.ToString(), modifiers.HasFlag(ModifierKeys.Shift),
            modifiers.HasFlag(ModifierKeys.Control), editing);
        if (HelpOpen)
        {
            if (e.Key == Key.Tab) return;
            e.Handled = true;
            if (action is ImmersiveAction.Back or ImmersiveAction.Help || e.Key is Key.Enter or Key.Space)
            {
                if (!e.IsRepeat) ToggleHelp();
            }
            else if (action == ImmersiveAction.Exit) Close();
            else if (e.Key is Key.Down or Key.PageDown) _helpScroll.PageDown();
            else if (e.Key is Key.Up or Key.PageUp) _helpScroll.PageUp();
            return;
        }
        if (action != ImmersiveAction.Spark) RevealControls();
        if (e.Key == Key.Tab)
        {
            _keyboardMode = true;
            UpdateCue();
            return;
        }
        if (action == ImmersiveAction.None || (e.Key == Key.Space && Keyboard.FocusedElement is ButtonBase)) return;
        if (Picker.Dimmer.IsKeyboardFocusWithin && e.Key is Key.Left or Key.Right or Key.Up or Key.Down) return;
        e.Handled = true;
        if (e.IsRepeat && e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down)) return;
        _keyboardMode = false;
        UpdateCue();
        switch (action)
        {
            case ImmersiveAction.Spark:
                if (!ReducedMotion) Emit(new Point(_tap % 2 == 0 ? .18 : .82, .25 + (_tap * .317 % .5)));
                break;
            case ImmersiveAction.Back:
                if (Library.IsOpen) Library.SetOpen(false);
                else if (Picker.IsOpen) Picker.SetOpen(false);
                else Close();
                break;
            case ImmersiveAction.Exit: Close(); break;
            case ImmersiveAction.Help: ToggleHelp(); break;
            case ImmersiveAction.Gallery: Picker.SetOpen(!Picker.IsOpen); break;
            case ImmersiveAction.Library: Library.SetOpen(!Library.IsOpen); break;
            case ImmersiveAction.Pin: _owner.PinImmersive(); break;
            case ImmersiveAction.Monitor: SwitchMonitor(); break;
            case ImmersiveAction.Larger: _owner.ResizeLyrics(1); break;
            case ImmersiveAction.Smaller: _owner.ResizeLyrics(-1); break;
            case ImmersiveAction.Scene: _owner.ChangeVisualizer(); break;
            case ImmersiveAction.Layout: _owner.ChangeLyricLayout(); break;
            case ImmersiveAction.Ink: _owner.ChangeInk(); break;
            case ImmersiveAction.English: _owner.ToggleEnglish(); break;
            case ImmersiveAction.Phrase: await _owner.TogglePhraseAsync(); break;
            case ImmersiveAction.Earlier: _owner.MoveLyrics(-.5); break;
            case ImmersiveAction.Later: _owner.MoveLyrics(.5); break;
            case ImmersiveAction.ForwardOne: await _owner.NudgePlaybackAsync(1); break;
            case ImmersiveAction.BackOne: await _owner.NudgePlaybackAsync(-1); break;
            case ImmersiveAction.ForwardFive: await _owner.NudgePlaybackAsync(5); break;
            case ImmersiveAction.BackFive: await _owner.NudgePlaybackAsync(-5); break;
            case ImmersiveAction.Louder: await _owner.NudgeVolumeAsync(5); break;
            case ImmersiveAction.Quieter: await _owner.NudgeVolumeAsync(-5); break;
            case ImmersiveAction.Mute: await _owner.ImmersiveCommandAsync("mute"); break;
            case ImmersiveAction.Next: await _owner.ImmersiveCommandAsync("next"); break;
            case ImmersiveAction.Previous: await _owner.ImmersiveCommandAsync("previous"); break;
            case ImmersiveAction.Toggle: await _owner.ImmersiveCommandAsync("toggle"); break;
        }
    }
}
