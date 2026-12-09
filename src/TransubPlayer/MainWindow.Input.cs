using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using TransubPlayer.Services;

namespace TransubPlayer;

public partial class MainWindow
{
    private DateTime _lastVideoClickUtc;
    private bool _videoDoubleClickArmed;

    private void WireMpvHostInput()
    {
        PlayerHost.NativeRightButtonUp += OpenPlayerContextMenu;
        if (PlayerContextMenu is not null)
            PlayerContextMenu.Opened += (_, _) =>
            {
                if (AppMenu is { IsOpen: true })
                    AppMenu.IsOpen = false;
                RefreshModelMenus();
                RefreshLutMenu();
                RefreshVideoEnhanceMenu();
                RefreshClipUi();
                RefreshExportSubtitleMenus();
            };
        PlayerHost.NativeLeftButtonDown += clickCount =>
            HandleVideoSurfaceClick(clickCount >= 2);
        PlayerHost.NativeMouseWheel += delta =>
        {
            if (!HasMedia) return;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                if (_preview?.CanSeek == true)
                {
                    _preview.SeekRelative(delta > 0 ? 2 : -2);
                    NotifySeekPastReady(_preview.Position);
                }
            }
            else
            {
                _preview!.AdjustVolume(delta > 0 ? 5 : -5);
                SyncVolumeUi();
            }

            BumpChrome();
        };
        PlayerHost.NativeMouseMove += () =>
        {
            if (!_isFullscreen) return;
            // Only real pointer displacement reveals chrome (ignores SetCursor synthetic moves).
            OnFullscreenPointerActivity();
        };
        // Keys land on mpv HWND after clicking the video — forward so Space etc. still work.
        PlayerHost.NativeKeyDown += (key, isRepeat) =>
        {
            if (isRepeat && key == Key.Space)
                return;
            // mpv HWND often misses KeyUp — clear compare hold on any other key.
            if (key != Key.Y)
                _preview?.SetSceneToneCompareHold(false);
            HandlePlaybackKey(key, isRepeat);
        };
    }

    private void OpenPlayerContextMenu()
    {
        var menu = PlayerContextMenu;
        if (menu is null) return;
        if (AppMenu is { IsOpen: true })
            AppMenu.IsOpen = false;
        // Close first so a second right-click repositions correctly.
        menu.IsOpen = false;
        menu.Placement = PlacementMode.MousePoint;
        menu.PlacementTarget = VideoArea;
        menu.IsOpen = true;
        BumpChrome();
    }

    private void Window_PreviewKeyUp(object sender, KeyEventArgs e)
    {
        var key = ResolvePhysicalKey(e);
        if (key == Key.Y)
            _preview?.SetSceneToneCompareHold(false);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Editable fields (subtitle font, etc.) keep IME / typing.
        if (e.OriginalSource is TextBox)
            return;

        // CN/JP/KR IME often reports Key.ImeProcessed instead of Key.E / Key.V / …
        // — letter shortcuts (画质增强 E, 字幕 V, 静音 M, …) look "dead" until resolved.
        var key = ResolvePhysicalKey(e);

        // Space must always toggle play/pause on the main shell. ComboBox keeps
        // focus after a pick and would otherwise swallow Space (open/select);
        // focused Buttons can also activate on Space and cancel a TogglePause.
        if (key == Key.Space)
        {
            if (ControlBarComboStealsFocus(e))
                CloseControlBarDropdowns();
            if (HandlePlaybackKey(Key.Space, e.IsRepeat))
                e.Handled = true;
            return;
        }

        var playbackArrow = IsPlaybackArrowKey(key);
        if (playbackArrow && ControlBarComboStealsFocus(e))
            CloseControlBarDropdowns();

        // Only yield keys to an *open* dropdown (list nav). A closed ComboBox that
        // still has focus (e.g. after switching 清晰度) must not eat E/V/M/….
        if (!playbackArrow && ControlBarDropdownIsOpen())
            return;

        if (HandlePlaybackKey(key, e.IsRepeat))
            e.Handled = true;
    }

    /// <summary>Unwrap IME / Alt-system / dead-char wrappers to the physical key.</summary>
    private static Key ResolvePhysicalKey(KeyEventArgs e)
    {
        if (e.Key == Key.ImeProcessed && e.ImeProcessedKey != Key.None)
            return e.ImeProcessedKey;
        if (e.Key == Key.System && e.SystemKey != Key.None)
            return e.SystemKey;
        if (e.Key == Key.DeadCharProcessed && e.DeadCharProcessedKey != Key.None)
            return e.DeadCharProcessedKey;
        return e.Key;
    }

    /// <returns>True when the key was consumed as a player shortcut.</returns>
    private bool HandlePlaybackKey(Key key, bool isRepeat = false)
    {
        // 全屏：任意播放快捷键都唤出控制区（含 Space 暂停后保持显示）。
        if (_isFullscreen && _settings.HideChromeInFullscreen)
            RevealFullscreenChrome();

        if (!HasMedia)
        {
            switch (key)
            {
                case Key.O when Keyboard.Modifiers.HasFlag(ModifierKeys.Control):
                    if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
                        OpenUrl_Click(this, new RoutedEventArgs());
                    else
                        Open_Click(this, new RoutedEventArgs());
                    return true;
                case Key.L:
                    TogglePlaylist_Click(this, new RoutedEventArgs());
                    return true;
                case Key.N:
                    PlaylistNext_Click(this, new RoutedEventArgs());
                    return true;
                case Key.P:
                    PlaylistPrev_Click(this, new RoutedEventArgs());
                    return true;
                case Key.F1:
                    ShortcutsHelp_Click(this, new RoutedEventArgs());
                    return true;
                case Key.T:
                    AlwaysOnTopMenu.IsChecked = !AlwaysOnTopMenu.IsChecked;
                    AlwaysOnTop_Click(this, new RoutedEventArgs());
                    return true;
                case Key.Escape:
                    if (_isFullscreen) ToggleFullscreen();
                    else if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
                    return true;
                default:
                    return false;
            }
        }

        if (_preview is null && key is not (Key.O or Key.Escape or Key.F11 or Key.F or Key.Enter))
            return false;

        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        var stream = _preview?.IsStreamPlayback == true;
        var liveOnly = _preview?.IsLiveStreamPlayback == true;
        var canSeek = _preview?.CanSeek == true;

        switch (key)
        {
            case Key.Space:
                _preview?.TogglePause();
                return true;
            case Key.Left:
                if (!canSeek) return true;
                _preview?.SeekRelative(ctrl ? -SeekLargeStep() : shift ? -SeekFineStep() : -SeekStep());
                NotifySeekPastReady(_preview?.Position ?? 0);
                return true;
            case Key.Right:
                if (!canSeek) return true;
                _preview?.SeekRelative(ctrl ? SeekLargeStep() : shift ? SeekFineStep() : SeekStep());
                NotifySeekPastReady(_preview?.Position ?? 0);
                return true;
            case Key.Up:
                _preview?.AdjustVolume(5);
                SyncVolumeUi();
                return true;
            case Key.Down:
                _preview?.AdjustVolume(-5);
                SyncVolumeUi();
                return true;
            case Key.PageUp:
                if (!canSeek) return true;
                _preview?.SeekRelative(60);
                NotifySeekPastReady(_preview?.Position ?? 0);
                return true;
            case Key.PageDown:
                if (!canSeek) return true;
                _preview?.SeekRelative(-60);
                NotifySeekPastReady(_preview?.Position ?? 0);
                return true;
            case Key.Home:
                if (!canSeek) return true;
                _preview?.Seek(0);
                return true;
            case Key.End when _preview is { Duration: > 0 }:
                if (!canSeek) return true;
                _preview.Seek(Math.Max(0, _preview.Duration - 1));
                NotifySeekPastReady(_preview.Position);
                return true;
            case Key.OemPeriod:
            case Key.Decimal:
                _preview?.FrameStep(true);
                return true;
            case Key.OemComma:
                _preview?.FrameStep(false);
                return true;
            case Key.M:
                _preview?.ToggleMute();
                return true;
            case Key.V:
                _preview?.ToggleSubVisible();
                RefreshModeButtons();
                return true;
            case Key.S when !ctrl:
                Screenshot_Click(this, new RoutedEventArgs());
                return true;
            case Key.C when !ctrl && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt):
                if (isRepeat) return true;
                if (shift)
                    CancelClipMark();
                else
                    _ = ToggleVideoClipAsync();
                return true;
            case Key.OemOpenBrackets:
                _preview?.CycleSpeed();
                RefreshSpeedButton();
                return true;
            case Key.OemCloseBrackets:
                _preview?.ResetSpeed();
                RefreshSpeedButton();
                return true;
            case Key.F1:
                ShortcutsHelp_Click(this, new RoutedEventArgs());
                return true;
            case Key.T:
                AlwaysOnTopMenu.IsChecked = !AlwaysOnTopMenu.IsChecked;
                AlwaysOnTop_Click(this, new RoutedEventArgs());
                return true;
            case Key.O when ctrl:
                if (shift)
                    OpenUrl_Click(this, new RoutedEventArgs());
                else
                    Open_Click(this, new RoutedEventArgs());
                return true;
            case Key.R when ctrl && shift:
                _ = ToggleStreamRecordAsync();
                return true;
            case Key.D1:
            case Key.NumPad1:
                if (!liveOnly) SetMode(SubtitleDisplayMode.Zh);
                return true;
            case Key.D2:
            case Key.NumPad2:
                if (!liveOnly) SetMode(SubtitleDisplayMode.Source);
                return true;
            case Key.D3:
            case Key.NumPad3:
                if (!liveOnly) SetMode(SubtitleDisplayMode.Dual);
                return true;
            case Key.D0:
            case Key.NumPad0:
                if (!liveOnly)
                {
                    _preview?.ToggleSubVisible();
                    RefreshModeButtons();
                }
                return true;
            case Key.E when !ctrl && !shift:
                CycleVideoEnhanceFromUi();
                return true;
            case Key.Y when !ctrl && !shift:
                // Hold Y: bypass scene tone + picture enhance for A/B compare (PreviewKeyUp).
                if (!isRepeat && _preview is { CanPictureCompare: true })
                    _preview.SetSceneToneCompareHold(true);
                return true;
            case Key.Q when !ctrl && !shift:
                if (stream)
                    CycleStreamQualityFromUi();
                return true;
            case Key.L:
                TogglePlaylist_Click(this, new RoutedEventArgs());
                return true;
            case Key.N:
                PlaylistNext_Click(this, new RoutedEventArgs());
                return true;
            case Key.P:
                PlaylistPrev_Click(this, new RoutedEventArgs());
                return true;
            case Key.Z:
                if (!liveOnly) _preview?.NudgeSubDelay(0.5);
                return true;
            case Key.X:
                if (!liveOnly) _preview?.NudgeSubDelay(-0.5);
                return true;
            case Key.Escape:
                if (_isFullscreen) ToggleFullscreen();
                else if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
                return true;
            case Key.Enter:
            case Key.F:
            case Key.F11:
                ToggleFullscreen();
                return true;
            default:
                return false;
        }
    }

    private void DropHint_Click(object sender, MouseButtonEventArgs e)
    {
        if (HasMedia) return;
        // Recent-file buttons handle their own clicks; ignore bubbling from them.
        if (e.OriginalSource is DependencyObject src
            && FindAncestor<Button>(src) is not null)
            return;
        Open_Click(this, new RoutedEventArgs());
        e.Handled = true;
    }

    private void Video_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!HasMedia)
        {
            Open_Click(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }

        HandleVideoSurfaceClick(e.ClickCount >= 2);
        e.Handled = true;
    }

    /// <summary>
    /// 单击：延迟切换播放/暂停；双击：全屏 ↔ 退出全屏（取消挂起的单击暂停）。
    /// mpv 子窗口未必带 CS_DBLCLKS，故用系统双击间隔做时间判定兜底。
    /// </summary>
    private void HandleVideoSurfaceClick(bool systemDoubleClick)
    {
        if (!HasMedia) return;

        var now = DateTime.UtcNow;
        var limitMs = Math.Clamp(GetDoubleClickTime(), 200, 800);
        var timedDouble = _videoDoubleClickArmed
                          && (now - _lastVideoClickUtc).TotalMilliseconds <= limitMs;

        if (systemDoubleClick || timedDouble)
        {
            _videoDoubleClickArmed = false;
            _lastVideoClickUtc = DateTime.MinValue;
            _clickTimer.Stop();
            ToggleFullscreen();
            if (_isFullscreen)
                RevealFullscreenChrome();
            return;
        }

        _videoDoubleClickArmed = true;
        _lastVideoClickUtc = now;
        _clickTimer.Stop();
        // Wait past system double-click window so a double-click does not also toggle pause.
        _clickTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(limitMs + 40, 300, 850));
        _clickTimer.Start();
    }

    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();

    private void Video_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!HasMedia) return;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            if (_preview?.CanSeek == true)
            {
                _preview.SeekRelative(e.Delta > 0 ? 2 : -2);
                NotifySeekPastReady(_preview.Position);
            }
        }
        else
        {
            _preview!.AdjustVolume(e.Delta > 0 ? 5 : -5);
            SyncVolumeUi();
        }

        e.Handled = true;
        BumpChrome();
    }

    private static bool IsPlaybackArrowKey(Key key)
        => key is Key.Left or Key.Right or Key.Up or Key.Down;

    /// <summary>底栏 ComboBox 展开或焦点在其内部时，方向键/空格用于播放而非菜单导航。</summary>
    private bool ControlBarComboStealsFocus(KeyEventArgs e)
    {
        if (ControlBarDropdownIsOpen())
            return true;

        if (e.OriginalSource is ComboBox or ComboBoxItem)
            return true;

        if (e.OriginalSource is not DependencyObject src)
            return false;

        return IsDescendantOf(SubSourceBox, src)
               || IsDescendantOf(LocalSubBox, src)
               || IsDescendantOf(SourceLangBox, src)
               || IsDescendantOf(TranslateTargetBarBox, src)
               || IsDescendantOf(StreamQualityBox, src);
    }

    private bool ControlBarDropdownIsOpen()
        => SubSourceBox is { IsDropDownOpen: true }
           || LocalSubBox is { IsDropDownOpen: true }
           || SourceLangBox is { IsDropDownOpen: true }
           || TranslateTargetBarBox is { IsDropDownOpen: true }
           || StreamQualityBox is { IsDropDownOpen: true }
           || ColorGradePopup is { IsOpen: true };

    private void CloseControlBarDropdowns()
    {
        if (SubSourceBox is { IsDropDownOpen: true })
            SubSourceBox.IsDropDownOpen = false;
        if (LocalSubBox is { IsDropDownOpen: true })
            LocalSubBox.IsDropDownOpen = false;
        if (SourceLangBox is { IsDropDownOpen: true })
            SourceLangBox.IsDropDownOpen = false;
        if (TranslateTargetBarBox is { IsDropDownOpen: true })
            TranslateTargetBarBox.IsDropDownOpen = false;
        if (StreamQualityBox is { IsDropDownOpen: true })
            StreamQualityBox.IsDropDownOpen = false;
        if (ColorGradePopup is { IsOpen: true })
            ColorGradePopup.IsOpen = false;
    }

    private static bool IsDescendantOf(DependencyObject? root, DependencyObject node)
    {
        if (root is null) return false;
        for (var p = node; p is not null; p = VisualTreeHelper.GetParent(p))
            if (ReferenceEquals(p, root))
                return true;
        return false;
    }
}
