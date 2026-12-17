using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using TransubPlayer.Core;
using TransubPlayer.Localization;
using TransubPlayer.Services;

namespace TransubPlayer;

public partial class MainWindow
{
    private string? _openingPath;
    private bool _lagBarDismissed;
    private int _lagSeekStreak;
    private DateTime _lagSeekUtc;
    /// <summary>松手后短暂冻结进度条，避免 mpv 尚未回报新 time-pos 时被 RefreshChrome 拉回旧位置。</summary>
    private double _seekHoldTarget = -1;
    private DateTime _seekHoldUntilUtc;
    private DispatcherTimer? _resumeOfferTimer;
    private int _resumeOfferSecondsLeft;
    private double _resumeOfferTrackingAt;

    private void SeekArea_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!SeekBar.IsEnabled || _preview is null)
            return;

        _seeking = true;
        _seekHoldTarget = -1;

        // 点在拇指上：交给 Thumb 拖拽（ValueChanged 里实时 Seek）
        if (FindAncestor<Thumb>(e.OriginalSource as DependencyObject) is not null)
            return;

        var pos = e.GetPosition(SeekBar);
        if (pos.X < 0 || pos.X > SeekBar.ActualWidth || pos.Y < -4 || pos.Y > SeekBar.ActualHeight + 4)
        {
            _seeking = false;
            return;
        }

        ApplySeekRatio(pos.X / Math.Max(1, SeekBar.ActualWidth));
        SeekArea.CaptureMouse();
        e.Handled = true;
    }

    private void SeekArea_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_seeking || !SeekArea.IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed)
            return;
        var pos = e.GetPosition(SeekBar);
        ApplySeekRatio(pos.X / Math.Max(1, SeekBar.ActualWidth));
    }

    private void SeekArea_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_seeking)
            return;

        if (SeekArea.IsMouseCaptured)
            SeekArea.ReleaseMouseCapture();
        else
            FinishSeekInteraction(commit: true);

        e.Handled = true;
    }

    private void SeekArea_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (!_seeking) return;
        FinishSeekInteraction(commit: true);
    }

    private void SeekBar_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_seeking && _seekHoldTarget < 0)
            return;

        PosLabel.Text = MediaTimeFormat.Format(e.NewValue);
        // 拖拇指时 Slider 只改 Value，这里同步推到 mpv
        if (_seeking && !SeekArea.IsMouseCaptured)
        {
            _preview?.Seek(e.NewValue);
            // Live drag: only count lag streak; announce on mouse-up.
            NoteSeekWhileLagging();
        }
    }

    private void FinishSeekInteraction(bool commit)
    {
        if (!_seeking) return;
        var target = SeekBar.Value;
        if (commit && _preview is not null)
        {
            _preview.Seek(target);
            NotifySeekPastReady(target);
        }

        ArmSeekHold(target);
        _seeking = false;
    }

    private void ArmSeekHold(double target)
    {
        _seekHoldTarget = Math.Max(0, target);
        _seekHoldUntilUtc = DateTime.UtcNow.AddSeconds(1.5);
    }

    private bool ShouldSyncSeekBarFromPlayer()
    {
        if (_seeking) return false;
        if (_seekHoldTarget < 0) return true;

        if (_preview is not null && Math.Abs(_preview.Position - _seekHoldTarget) <= 1.0)
        {
            _seekHoldTarget = -1;
            return true;
        }

        if (DateTime.UtcNow >= _seekHoldUntilUtc)
        {
            _seekHoldTarget = -1;
            return true;
        }

        return false;
    }

    private void ApplySeekRatio(double ratio)
    {
        ratio = Math.Clamp(ratio, 0, 1);
        var value = SeekBar.Minimum + (SeekBar.Maximum - SeekBar.Minimum) * ratio;
        value = Math.Clamp(value, SeekBar.Minimum, SeekBar.Maximum);
        SeekBar.Value = value;
        _preview?.Seek(value);
        PosLabel.Text = MediaTimeFormat.Format(value);
        // Track-click seeks commit immediately via FinishSeekInteraction on mouse-up;
        // while dragging the track, only update lag streak.
        NoteSeekWhileLagging();
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match) return match;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    private void VolumeBar_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded || _volumeDrag) return;
        var vol = (int)e.NewValue;
        VolumeLabel.Text = vol.ToString();
        if (_preview is not null)
            _preview.SetVolume(vol, clearMute: true);
        else
        {
            _settings.Volume = vol;
            if (vol > 0)
                _settings.Muted = false;
            _settings.SaveSoon();
        }

        ApplyMuteButton(e.NewValue <= 0 || (_preview?.Muted ?? _settings.Muted));
    }

    private void SyncVolumeUi()
    {
        if (_preview is null) return;
        var vol = _preview.Volume;
        _volumeDrag = true;
        try
        {
            if ((int)VolumeBar.Value != vol)
                VolumeBar.Value = vol;
            VolumeLabel.Text = vol.ToString();
            ApplyMuteButton(_preview.Muted || vol == 0);
        }
        finally
        {
            _volumeDrag = false;
        }
    }

    private void ApplyMuteButton(bool muted)
    {
        MuteButton.Content = muted ? "🔇" : "🔊";
        if (MuteMenu is not null)
            MuteMenu.IsChecked = muted;
    }

    private void RefreshSpeedButton()
    {
        var speed = _preview?.Speed ?? (_settings.Speed <= 0 ? 1.0 : _settings.Speed);
        SpeedButton.Content = $"{speed:0.##}x";
    }

    private void RefreshMaxButton()
    {
        var maximized = WindowState == WindowState.Maximized;
        MaxButton.ToolTip = maximized ? Loc.Get("Common.Restore") : Loc.Get("Common.Maximize");
        MaxIcon.Data = Geometry.Parse(maximized ? "M3,1 H9 V7 H8 V8 H2 V2 H3 Z M4,3 H8 V7" : "M1,1 H9 V9 H1 Z");
        if (!_isFullscreen)
            RootBorder.BorderThickness = maximized ? new Thickness(0) : new Thickness(1);
    }

    private void RefreshPlaybackEnabled()
    {
        var on = HasMedia;
        var stream = _preview?.IsStreamPlayback == true;
        var liveOnly = _preview?.IsLiveStreamPlayback == true;
        var canSeek = on && _preview?.CanSeek == true;
        // 直播 / 尚无时长的流隐藏进度条；网络点播拿到 duration 后显示。本地空状态仍保留禁用轨道。
        SeekBar.IsEnabled = canSeek;
        if (SeekRow is not null)
            SeekRow.Visibility = stream && !canSeek ? Visibility.Collapsed : Visibility.Visible;
        PlayButton.IsEnabled = on;
        StopButton.IsEnabled = on;
        SeekBackButton.IsEnabled = canSeek;
        SeekFwdButton.IsEnabled = canSeek;
        // 网络点播有时长后可切原文/译文；真直播仍禁用。
        ModeZhButton.IsEnabled = on && !liveOnly;
        ModeSrcButton.IsEnabled = on && !liveOnly;
        ModeDualButton.IsEnabled = on && !liveOnly;
        if (SubSourceBox is not null)
            SubSourceBox.IsEnabled = on && !liveOnly;
        if (TransubButton is not null)
        {
            // Local files only — Transub handoff / export need a file path.
            // Keep enabled without media so users can still open / install Transub.
            TransubButton.Visibility = stream ? Visibility.Collapsed : Visibility.Visible;
            TransubButton.IsEnabled = !stream;
        }
        MuteButton.IsEnabled = on;
        VolumeBar.IsEnabled = on;
        SpeedButton.IsEnabled = on;
        ScreenshotButton.IsEnabled = on;
        RefreshStreamQualityUi();
        RefreshRecordUi();
        UpdateFavoriteCurrentEnabled();
        FullscreenButton.IsEnabled = on;
        PlayMenu.IsEnabled = on;
        StopMenu.IsEnabled = on;
        if (MuteMenu is not null)
            MuteMenu.IsEnabled = on;
        FullscreenMenu.IsEnabled = on;
        SubMenu.IsEnabled = on && !stream;
        SubMenu.Visibility = stream ? Visibility.Collapsed : Visibility.Visible;
        if (ExportSubtitlesMenu is not null)
        {
            ExportSubtitlesMenu.IsEnabled = on && !stream;
            ExportSubtitlesMenu.Visibility = stream ? Visibility.Collapsed : Visibility.Visible;
        }
        FindOnlineSubMenu.IsEnabled = on && !stream;
        PresetMenu.IsEnabled = on && !stream && _presetReady;
        PresetMenu.Visibility = stream ? Visibility.Collapsed : Visibility.Visible;
        if (AsrModelMenu is not null)
        {
            AsrModelMenu.IsEnabled = !stream && _presetReady;
            AsrModelMenu.Visibility = stream ? Visibility.Collapsed : Visibility.Visible;
        }
        if (TranslateModelMenu is not null)
        {
            TranslateModelMenu.IsEnabled = !stream && _presetReady;
            TranslateModelMenu.Visibility = stream ? Visibility.Collapsed : Visibility.Visible;
        }
        // 流媒体不等于禁用语言：实时字幕（网络点播 / 已开 Live ASR 的直播）仍要能改片源语和译文语。
        // 外挂/本地字幕会把 ShowPreviewChrome 关掉，下拉随之禁用；未打开媒体时保持可预选。
        var langOn = AreLangBoxesEnabled();
        if (SourceLangBox is not null)
            SourceLangBox.IsEnabled = langOn;
        if (TranslateTargetBarBox is not null)
            TranslateTargetBarBox.IsEnabled = langOn;
        if (PlaylistMenu is not null)
        {
            PlaylistMenu.IsEnabled = true;
            PlaylistMenu.Visibility = Visibility.Visible;
        }
        if (PlaylistToggleMenu is not null)
        {
            PlaylistToggleMenu.IsEnabled = true;
            PlaylistToggleMenu.Visibility = Visibility.Visible;
        }
        if (PlaylistButton is not null)
        {
            PlaylistButton.Visibility = Visibility.Visible;
            PlaylistButton.IsEnabled = true;
        }
        SpeedMenu.IsEnabled = on;
        if (ColorGradeMenu is not null)
            ColorGradeMenu.IsEnabled = on;
        if (SceneToneToggle is not null)
            SceneToneToggle.IsEnabled = on;
        SetRtxVsrToggleEnabled(on);
        if (ColorGradeButton is not null)
            ColorGradeButton.IsEnabled = on;
        if (on)
        {
            RefreshSceneToneToggle();
            RefreshRtxVsrToggle();
        }
        else
        {
            // Keep unsupported-HW tip clickable even with no media.
            RefreshRtxVsrToggle();
        }
        if (!on && ColorGradePopup is { IsOpen: true })
            ColorGradePopup.IsOpen = false;
        if (VideoEnhanceMenu is not null)
            VideoEnhanceMenu.IsEnabled = on;
        ScreenshotMenu.IsEnabled = on;
        RefreshClipUi();
        RePreviewMenu.IsEnabled = on && !stream && (_preview?.ShowSwitchToPreviewAction == true || _preview?.PreviewRetryAvailable == true);
        if (RestartFromPlayheadMenu is not null)
            RestartFromPlayheadMenu.IsEnabled = on && !stream && _preview?.CanRestartFromPlayhead == true;
        StartPreviewMenu.Visibility = on && !stream && _preview?.ShowPreviewChrome == true && !_settings.AutoStartPreview
            ? Visibility.Visible
            : Visibility.Collapsed;
        StartPreviewMenu.IsEnabled = on && !stream && _preview?.ShowPreviewChrome == true;
        RetryPreviewButton.Visibility = on && !stream && _preview?.PreviewRetryAvailable == true
            ? Visibility.Visible
            : Visibility.Collapsed;
        StartPreviewButton.Visibility = on && !stream && _preview?.ShowStartPreviewAction == true
            ? Visibility.Visible
            : Visibility.Collapsed;
        SwitchToPreviewButton.Visibility = on && !stream && _preview?.ShowSwitchToPreviewAction == true
            ? Visibility.Visible
            : Visibility.Collapsed;
        InstallPresetButton.Visibility = on && !stream && _preview?.PresetInstallAvailable == true
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private DateTime _lastChromeHeavyUtc;
    private bool _lastChromePaused = true;
    private string? _lastChromePosText;
    private string? _lastChromeDurText;

    private void RefreshChrome()
    {
        if (_preview is null) return;

        var paused = _preview.Paused;
        var now = DateTime.UtcNow;
        // Throttle even while playing — _uiTimer already ticks ~200ms; StateChanged floods
        // during ASR/MT must not re-run full chrome on every cue flush.
        var heavyDue = (now - _lastChromeHeavyUtc).TotalMilliseconds >= 180
            || paused != _lastChromePaused;
        // Pause unchanged and within throttle window: skip chrome. Do not touch
        // PlayButton here — an inverted glyph was flipping ▶/⏸ on every ASR cue flush.
        if (!heavyDue)
            return;

        _lastChromeHeavyUtc = now;
        _lastChromePaused = paused;
        if (_isFullscreen)
            SyncFullscreenChromeForPause(paused);
        _preview.TickLiveClock();
        _preview.TickFirstCueEta();
        PlayButton.Content = paused ? "▶" : "⏸";
        var syncSeek = ShouldSyncSeekBarFromPlayer();
        if (_preview.Duration > 0)
        {
            SeekBar.Maximum = _preview.Duration;
            if (syncSeek)
                SeekBar.Value = Math.Clamp(_preview.Position, 0, _preview.Duration);
            var durText = MediaTimeFormat.Format(_preview.Duration);
            if (!string.Equals(durText, _lastChromeDurText, StringComparison.Ordinal))
            {
                _lastChromeDurText = durText;
                DurLabel.Text = durText;
            }
        }

        var posText = MediaTimeFormat.Format(syncSeek ? _preview.Position : SeekBar.Value);
        if (!string.Equals(posText, _lastChromePosText, StringComparison.Ordinal))
        {
            _lastChromePosText = posText;
            PosLabel.Text = posText;
        }

        SyncVolumeUi();
        RefreshSpeedButton();
        RefreshModeButtons();
        RefreshPlaybackEnabled();
        BindSeekThumbMedia();
        UpdateSubtitleProgress();
        UpdatePresetHint();
        UpdateOpeningOverlay();
        UpdateWaitZhOverlay();
        MaybeShowSubtitleLagOsd();
        UpdateResumeOffer();
        UpdateFinishedSubOffer();
        MaybeRefreshPlaylistReadyBadges();
    }

    private const int ResumeOfferCountdownSec = 8;

    private void UpdateResumeOffer()
    {
        if (_preview is null || !_preview.HasResumeOffer)
        {
            StopResumeOfferTimer();
            _resumeOfferTrackingAt = 0;
            if (ResumeOfferPopup.IsOpen)
                ResumeOfferPopup.IsOpen = false;
            return;
        }

        var at = _preview.PendingResumeAt;
        if (Math.Abs(at - _resumeOfferTrackingAt) > 0.05)
        {
            _resumeOfferTrackingAt = at;
            StartResumeOfferTimer();
        }
        else
            EnsureResumeOfferTimer();

        if (!ShouldShowFloatingPopups())
        {
            if (ResumeOfferPopup.IsOpen)
                ResumeOfferPopup.IsOpen = false;
            return;
        }

        // Prefer resume offer over lag / finished-sub bars while it is active.
        if (LagActionPopup.IsOpen)
            LagActionPopup.IsOpen = false;
        if (FinishedSubPopup.IsOpen)
            FinishedSubPopup.IsOpen = false;

        ResumeOfferTitle.Text = Loc.Format("Main.Resume.Title", MediaTimeFormat.Format(at));
        ResumeOfferCloseButton.Content = Loc.Format("Main.Resume.CloseCountdown", _resumeOfferSecondsLeft);
        SyncResumeOfferPopupLayout();
        if (!ResumeOfferPopup.IsOpen)
            ResumeOfferPopup.IsOpen = true;
        else
            NudgeResumeOfferPopup();
    }

    private void StartResumeOfferTimer()
    {
        StopResumeOfferTimer();
        _resumeOfferSecondsLeft = ResumeOfferCountdownSec;
        _resumeOfferTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _resumeOfferTimer.Tick += ResumeOfferTimer_Tick;
        _resumeOfferTimer.Start();
    }

    private void EnsureResumeOfferTimer()
    {
        if (_resumeOfferTimer is not null) return;
        StartResumeOfferTimer();
    }

    private void StopResumeOfferTimer()
    {
        if (_resumeOfferTimer is null) return;
        _resumeOfferTimer.Stop();
        _resumeOfferTimer.Tick -= ResumeOfferTimer_Tick;
        _resumeOfferTimer = null;
    }

    private void ResumeOfferTimer_Tick(object? sender, EventArgs e)
    {
        _resumeOfferSecondsLeft--;
        if (_resumeOfferSecondsLeft <= 0)
        {
            StopResumeOfferTimer();
            _preview?.DismissResumeOffer();
            UpdateResumeOffer();
            return;
        }

        if (ResumeOfferPopup.IsOpen)
            ResumeOfferCloseButton.Content = Loc.Format("Main.Resume.CloseCountdown", _resumeOfferSecondsLeft);
    }

    private void SyncResumeOfferPopupLayout()
    {
        var w = Math.Max(1, VideoArea.ActualWidth);
        var h = Math.Max(1, VideoArea.ActualHeight);
        ResumeOfferBar.Measure(new Size(w, h));
        var barW = ResumeOfferBar.DesiredSize.Width > 1 ? ResumeOfferBar.DesiredSize.Width : 420;
        var barH = ResumeOfferBar.DesiredSize.Height > 1 ? ResumeOfferBar.DesiredSize.Height : 72;
        ResumeOfferPopup.HorizontalOffset = Math.Max(16, (w - barW) / 2);
        ResumeOfferPopup.VerticalOffset = Math.Max(16, h - barH - 16);
    }

    private void NudgeResumeOfferPopup()
    {
        if (!ResumeOfferPopup.IsOpen) return;
        var x = ResumeOfferPopup.HorizontalOffset;
        ResumeOfferPopup.HorizontalOffset = x + 0.1;
        ResumeOfferPopup.HorizontalOffset = x;
    }

    private void ResumeOfferJump_Click(object sender, RoutedEventArgs e)
    {
        StopResumeOfferTimer();
        _preview?.AcceptResumeOffer();
        UpdateResumeOffer();
    }

    private void ResumeOfferClose_Click(object sender, RoutedEventArgs e)
    {
        StopResumeOfferTimer();
        _preview?.DismissResumeOffer();
        UpdateResumeOffer();
    }

    private void UpdateFinishedSubOffer()
    {
        if (_preview is null || !_preview.HasFinishedSubtitleOffer || _preview.UsingExistingSub)
        {
            if (FinishedSubPopup.IsOpen)
                FinishedSubPopup.IsOpen = false;
            return;
        }

        // Resume offer takes the bottom bar slot while active.
        if (_preview.HasResumeOffer)
        {
            if (FinishedSubPopup.IsOpen)
                FinishedSubPopup.IsOpen = false;
            return;
        }

        if (!ShouldShowFloatingPopups())
        {
            if (FinishedSubPopup.IsOpen)
                FinishedSubPopup.IsOpen = false;
            return;
        }

        // Prefer finished-sub offer over lag bar when both could show.
        if (LagActionPopup.IsOpen)
            LagActionPopup.IsOpen = false;

        SyncFinishedSubPopupLayout();
        if (!FinishedSubPopup.IsOpen)
        {
            FinishedSubPopup.IsOpen = true;
            SetStatus(Loc.Get("Main.Status.FinishedSubReady"));
        }
        else
            NudgeFinishedSubPopup();
    }

    private void SyncFinishedSubPopupLayout()
    {
        var w = Math.Max(1, VideoArea.ActualWidth);
        var h = Math.Max(1, VideoArea.ActualHeight);
        FinishedSubBar.Measure(new Size(w, h));
        var barW = FinishedSubBar.DesiredSize.Width > 1 ? FinishedSubBar.DesiredSize.Width : 360;
        var barH = FinishedSubBar.DesiredSize.Height > 1 ? FinishedSubBar.DesiredSize.Height : 72;
        FinishedSubPopup.HorizontalOffset = Math.Max(16, (w - barW) / 2);
        FinishedSubPopup.VerticalOffset = Math.Max(16, h - barH - 16);
    }

    private void NudgeFinishedSubPopup()
    {
        if (!FinishedSubPopup.IsOpen) return;
        var x = FinishedSubPopup.HorizontalOffset;
        FinishedSubPopup.HorizontalOffset = x + 0.1;
        FinishedSubPopup.HorizontalOffset = x;
    }

    private async void FinishedSubLoad_Click(object sender, RoutedEventArgs e)
    {
        if (_preview is null) return;
        try
        {
            await _preview.AcceptFinishedSubtitleAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            UserFacingErrors.Show(this, ex);
        }
        finally
        {
            UpdateFinishedSubOffer();
            RefreshChrome();
        }
    }

    private void FinishedSubLater_Click(object sender, RoutedEventArgs e)
    {
        _preview?.DismissFinishedSubtitleOffer();
        UpdateFinishedSubOffer();
    }

    private void UpdateWaitZhOverlay()
    {
        if (_preview is null || !_preview.WaitingForZh)
        {
            if (WaitZhPopup.IsOpen)
                WaitZhPopup.IsOpen = false;
            return;
        }

        WaitZhTitleLabel.Text = string.IsNullOrWhiteSpace(_preview.WaitZhOverlayTitle)
            ? Loc.Get("Main.WaitZh.Title")
            : _preview.WaitZhOverlayTitle;
        WaitZhDetailLabel.Text = string.IsNullOrWhiteSpace(_preview.WaitZhOverlayDetail)
            ? Loc.Get("Main.Bootstrap.PleaseWait")
            : _preview.WaitZhOverlayDetail;

        var coverageWait = _preview.WaitShowsCoverageActions;
        if (WaitCoverageActionsPanel is not null)
            WaitCoverageActionsPanel.Visibility = coverageWait ? Visibility.Visible : Visibility.Collapsed;
        if (WaitZhSkipOnlyButton is not null)
            WaitZhSkipOnlyButton.Visibility = coverageWait ? Visibility.Collapsed : Visibility.Visible;
        if (WaitZhHintLabel is not null)
        {
            WaitZhHintLabel.Text = coverageWait
                ? Loc.Get("Main.WaitLang.Hint")
                : Loc.Get("Main.WaitZh.Hint");
        }

        // Popup 是独立 HWND，主窗失活时仍置顶会挡住其它应用
        if (!ShouldShowFloatingPopups())
        {
            if (WaitZhPopup.IsOpen)
                WaitZhPopup.IsOpen = false;
            return;
        }

        SyncWaitZhPopupLayout();
        if (!WaitZhPopup.IsOpen)
            WaitZhPopup.IsOpen = true;
        else
            NudgeWaitZhPopup();
    }

    /// <summary>仅主窗前台且未最小化时显示独立 HWND 的 Popup，避免挡住其它窗口。</summary>
    private bool ShouldShowFloatingPopups()
        => IsActive && WindowState != WindowState.Minimized;

    private void HideFloatingPopups()
    {
        SetOpeningDimmerVisible(false);
        if (WaitZhPopup.IsOpen)
            WaitZhPopup.IsOpen = false;
        if (LagActionPopup.IsOpen)
            LagActionPopup.IsOpen = false;
        if (ResumeOfferPopup.IsOpen)
            ResumeOfferPopup.IsOpen = false;
        if (FinishedSubPopup.IsOpen)
            FinishedSubPopup.IsOpen = false;
    }

    private void ShowOpeningOverlay(string path)
    {
        _openingPath = path;
        UpdateOpeningOverlay();
    }

    private void EndOpeningFilePhase()
    {
        _openingPath = null;
        UpdateOpeningOverlay();
    }

    private void HideOpeningOverlay()
    {
        _openingPath = null;
        SetOpeningDimmerVisible(false);
    }

    private void UpdateOpeningOverlay()
    {
        // Live / network often plays while OpenMediaAsync still probes duration — drop the
        // file-open dimmer as soon as mpv has accepted the media.
        if (!string.IsNullOrWhiteSpace(_openingPath) && _preview?.MediaSurfaceReady == true)
            _openingPath = null;

        var showBootstrap = _preview?.ShowOpeningBootstrap == true;
        if (string.IsNullOrWhiteSpace(_openingPath) && !showBootstrap)
        {
            SetOpeningDimmerVisible(false);
            return;
        }

        if (showBootstrap && _preview is not null)
        {
            OpeningTitleLabel.Text = _preview.OpeningBootstrapTitle;
            OpeningDetailLabel.Text = string.IsNullOrWhiteSpace(_preview.OpeningBootstrapDetail)
                ? Loc.Get("Main.Bootstrap.PleaseWait")
                : _preview.OpeningBootstrapDetail;
        }
        else
        {
            OpeningTitleLabel.Text = Loc.Get("Main.Opening.Title");
            OpeningDetailLabel.Text = MediaSourceHelper.DisplayName(_openingPath ?? "");
        }

        if (!ShouldShowFloatingPopups())
        {
            SetOpeningDimmerVisible(false);
            return;
        }

        SetOpeningDimmerVisible(true);
    }

    private void SetOpeningDimmerVisible(bool visible)
    {
        // In-tree dimmer only — never Collapse PlayerHost here. Hiding the HwndHost destroys the
        // HWND that libmpv's D3D swapchain is bound to and can freeze Present on the UI thread
        // (whole window stops accepting clicks; seek bar never moves).
        OpeningDimmer.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SyncWaitZhPopupLayout()
    {
        var w = Math.Max(1, VideoArea.ActualWidth);
        var h = Math.Max(1, VideoArea.ActualHeight);
        WaitZhDimmer.Width = w;
        WaitZhDimmer.Height = h;
    }

    /// <summary>Popup 不跟随主窗移动时，微调 Offset 强制重算位置。</summary>
    private void NudgeWaitZhPopup()
    {
        if (!WaitZhPopup.IsOpen) return;
        var x = WaitZhPopup.HorizontalOffset;
        WaitZhPopup.HorizontalOffset = x + 0.1;
        WaitZhPopup.HorizontalOffset = x;
    }

    private void VideoArea_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_bottomBarOverlay && BottomBarPopup.IsOpen)
            SyncBottomBarPopupLayout();
        if (FullscreenHitPopup.IsOpen)
            SyncFullscreenHitPopupLayout();

        if (WaitZhPopup.IsOpen)
        {
            SyncWaitZhPopupLayout();
            NudgeWaitZhPopup();
        }

        if (LagActionPopup.IsOpen)
        {
            SyncLagActionPopupLayout();
            NudgeLagActionPopup();
        }

        if (FinishedSubPopup.IsOpen)
        {
            SyncFinishedSubPopupLayout();
            NudgeFinishedSubPopup();
        }

        if (ResumeOfferPopup.IsOpen)
        {
            SyncResumeOfferPopupLayout();
            NudgeResumeOfferPopup();
        }

        // 仅在片源尺寸已到、先前因布局未完成而挂起时补试
        if (_fitWindowPending && _preview is { VideoWidth: > 0, VideoHeight: > 0 })
            FitWindowToVideo(_preview.VideoWidth, _preview.VideoHeight);
    }

    private void SyncLagActionPopupLayout()
    {
        var w = Math.Max(1, VideoArea.ActualWidth);
        var h = Math.Max(1, VideoArea.ActualHeight);
        LagActionBar.Measure(new Size(w, h));
        var barW = LagActionBar.DesiredSize.Width > 1 ? LagActionBar.DesiredSize.Width : 420;
        var barH = LagActionBar.DesiredSize.Height > 1 ? LagActionBar.DesiredSize.Height : 72;
        LagActionPopup.HorizontalOffset = Math.Max(16, (w - barW) / 2);
        LagActionPopup.VerticalOffset = Math.Max(16, h - barH - 16);
    }

    private void NudgeLagActionPopup()
    {
        if (!LagActionPopup.IsOpen) return;
        var x = LagActionPopup.HorizontalOffset;
        LagActionPopup.HorizontalOffset = x + 0.1;
        LagActionPopup.HorizontalOffset = x;
    }

    private void SeekArea_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateSubtitleProgress();

    private void UpdateSubtitleProgress()
    {
        if (_preview is null || !_preview.ShowPreviewChrome || _preview.Duration <= 1)
        {
            SourceFill.Visibility = Visibility.Collapsed;
            ZhFill.Visibility = Visibility.Collapsed;
            SeekArea.ToolTip = Loc.Get(TranslateTargetUi.SubProgressLegendKey(_settings, _preview?.IsEnglishSource == true));
            SeekBar.ToolTip = null;
            return;
        }

        var width = FrontierCanvas.ActualWidth;
        if (width <= 1)
        {
            SourceFill.Visibility = Visibility.Collapsed;
            ZhFill.Visibility = Visibility.Collapsed;
            return;
        }

        var src = _preview.SubFrontier;
        var zh = _preview.ZhFrontier;
        SetFill(SourceFill, src, _preview.Duration, width);
        SetFill(ZhFill, zh, _preview.Duration, width);
        ZhFill.Opacity = _preview.IsRetranslating ? 0.42 : 1.0;

        var tip = src <= 0
            ? (_preview.FirstCueEtaSeconds is int eta
                ? Loc.Format("Main.Seek.NoFrontierEta", eta)
                : Loc.Get("Main.Seek.NoFrontier"))
            : zh > 0
                ? Loc.Format("Main.Seek.Both", MediaTimeFormat.Format(src), MediaTimeFormat.Format(zh))
                : Loc.Format("Main.Seek.SourceOnly", MediaTimeFormat.Format(src));
        if (src > 0)
            tip += "\n" + Loc.Get("Main.Seek.PastReadyHint");
        SeekBar.ToolTip = tip;
        SeekArea.ToolTip = tip;

        if (src > 0 && _preview is not null)
        {
            var enSrc = _preview.IsEnglishSource;
            var legendTip = TranslateTargetUi.FrontierLegendTipId(_settings, enSrc);
            var legendKey = TranslateTargetUi.FrontierLegendKey(_settings, enSrc);
            if (UserTips.ShouldShow(_settings, legendTip))
            {
                UserTips.Dismiss(_settings, legendTip);
                _preview.ShowOsd(Loc.Get(legendKey), 2800);
            }
        }
    }

    private static void SetFill(System.Windows.Controls.Border fill, double frontier, double duration, double width)
    {
        if (frontier <= 0)
        {
            fill.Visibility = Visibility.Collapsed;
            fill.Width = 0;
            return;
        }

        fill.Visibility = Visibility.Visible;
        fill.Width = Math.Clamp(frontier / duration, 0, 1) * width;
    }

    private void MaybeShowSubtitleLagOsd()
    {
        if (_preview is null || !_preview.ShowPreviewChrome)
        {
            HideLagActionBar();
            return;
        }

        if (_preview.Paused)
        {
            HideLagActionBar();
            return;
        }

        var ready = _preview.EffectiveReadyFrontier();
        var gap = ready <= 0 ? _preview.Position : _preview.Position - ready;
        if (ready > 0 && gap < 3)
        {
            _lagOsdShown = false;
            _lagBarDismissed = false;
            HideLagActionBar();
            return;
        }

        // Mid-file with no frontier yet: still offer "recognize from here".
        if (ready <= 0 && (_preview.Position < 15 || !_preview.CanRestartFromPlayhead))
        {
            HideLagActionBar();
            return;
        }

        // Quiet OSD only slows the toast; keep the lag action bar so fullscreen viewers can self-rescue.
        var quiet = _isFullscreen && _settings.FullscreenQuietOsd;
        var interval = quiet ? 90 : 45;
        var now = DateTime.UtcNow;
        if (!_lagOsdShown || (now - _lagOsdUtc).TotalSeconds >= interval)
        {
            _lagOsdShown = true;
            _lagOsdUtc = now;
            var lagOsdKey = _preview.DisplayMode == SubtitleDisplayMode.Source ? "Main.Lag.Osd.Source" : "Main.Lag.Osd.Sub";
            _preview.ShowOsd(Loc.Get(lagOsdKey), 1800);
            MaybeOfferWaitFirstZh();
            MaybeOfferSubDelayHint();
        }

        if (!_lagBarDismissed)
            ShowLagActionBar(ready);
    }

    private void ShowLagActionBar(double ready)
    {
        if (_preview?.HasResumeOffer == true)
        {
            if (LagActionPopup.IsOpen)
                LagActionPopup.IsOpen = false;
            return;
        }

        if (!ShouldShowFloatingPopups())
        {
            if (LagActionPopup.IsOpen)
                LagActionPopup.IsOpen = false;
            return;
        }

        LagActionTitle.Text = ready > 0.05
            ? Loc.Format("Main.Lag.TitleWithReady", MediaTimeFormat.Format(ready))
            : Loc.Get("Main.Lag.Title");
        if (LagRestartFromHereButton is not null)
            LagRestartFromHereButton.Visibility = _preview?.CanRestartFromPlayhead == true
                ? Visibility.Visible
                : Visibility.Collapsed;
        SyncLagActionPopupLayout();
        if (!LagActionPopup.IsOpen)
            LagActionPopup.IsOpen = true;
        else
            NudgeLagActionPopup();
    }

    private async void LagRestartFromHere_Click(object sender, RoutedEventArgs e)
    {
        _lagBarDismissed = true;
        HideLagActionBar();
        await RestartFromPlayheadCoreAsync(confirm: false);
    }

    private void HideLagActionBar()
    {
        if (LagActionPopup.IsOpen)
            LagActionPopup.IsOpen = false;
    }

    private void LagJumpReady_Click(object sender, RoutedEventArgs e)
    {
        if (_preview is null) return;
        var ready = Math.Max(0, _preview.EffectiveReadyFrontier() - 0.5);
        _preview.Seek(ready);
        _lagBarDismissed = true;
        HideLagActionBar();
        SetStatus(Loc.Format("Main.Status.JumpReady", MediaTimeFormat.Format(ready)));
    }

    private void LagSwitchSource_Click(object sender, RoutedEventArgs e)
    {
        _preview?.SetDisplayMode(SubtitleDisplayMode.Source);
        _lagBarDismissed = true;
        HideLagActionBar();
        RefreshModeButtons();
        SetStatus(Loc.Get("Main.Status.SwitchToSource"));
    }

    private void LagDismiss_Click(object sender, RoutedEventArgs e)
    {
        _lagBarDismissed = true;
        HideLagActionBar();
    }

    private void MaybeOfferWaitFirstZh()
    {
        if (_preview is null) return;
        if (_preview.IsEnglishSource) return;
        if (_settings.WaitForFirstZhBeforePlay) return;
        if (!UserTips.ShouldShow(_settings, UserTips.OfferWaitFirstZh)) return;

        UserTips.Dismiss(_settings, UserTips.OfferWaitFirstZh);
        var result = MessageBox.Show(
            this,
            Loc.Get("Main.Osd.WaitFirstZhOffer"),
            "Transub Player",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (result != MessageBoxResult.Yes) return;

        _settings.WaitForFirstZhBeforePlay = true;
        _settings.PlayImmediatelyOnOpen = false;
        _settings.WatchStrategy = WatchStrategies.WaitForTranslation;
        // First ZH batch (0) — not a full minute of coverage — matches wait-translation product.
        _settings.WaitForZhMinutes = 0;
        _settings.Save();
        SetStatus(Loc.Get("Main.Status.WaitFirstZhEnabled"));
    }

    private void MaybeOfferSubDelayHint()
    {
        if (!UserTips.ShouldShow(_settings, UserTips.SubDelayHint)) return;
        if (_lagSeekStreak < 3) return;
        UserTips.Dismiss(_settings, UserTips.SubDelayHint);
        _preview?.ShowOsd(Loc.Get("Main.Osd.SubDelayHint"), 2200);
        SetStatus(Loc.Get("Main.Status.SubDelayHint"));
    }

    private void NoteSeekWhileLagging()
    {
        if (_preview is null || !_preview.ShowPreviewChrome || _preview.Paused) return;
        var ready = _preview.EffectiveReadyFrontier();
        if (ready <= 0 || _preview.Position - ready < 3) return;

        var now = DateTime.UtcNow;
        if ((now - _lagSeekUtc).TotalSeconds > 12)
            _lagSeekStreak = 0;
        _lagSeekUtc = now;
        _lagSeekStreak++;
        MaybeOfferSubDelayHint();
    }

    /// <summary>After a committed seek past the subtitle frontier: immediate status + OSD + lag bar.</summary>
    private void NotifySeekPastReady(double targetSeconds)
    {
        if (_preview is null || !_preview.ShowPreviewChrome || _preview.Paused) return;
        NoteSeekWhileLagging();

        if (!_preview.IsSeekPastSubtitleReady(targetSeconds, out var ready, out _))
            return;

        _lagBarDismissed = false;
        var now = DateTime.UtcNow;
        var flashOsd = !_lagOsdShown || (now - _lagOsdUtc).TotalSeconds >= 8;
        if (flashOsd)
        {
            _lagOsdShown = true;
            _lagOsdUtc = now;
        }

        if (ready <= 0)
        {
            if (_preview.FirstCueEtaSeconds is int eta)
            {
                if (flashOsd)
                    _preview.ShowOsd(Loc.Format("Main.Osd.SeekNoSubtitleYetEta", eta), 2000);
                SetStatus(Loc.Format("Main.Status.SeekNoSubtitleYet", eta));
            }
            else
            {
                if (flashOsd)
                    _preview.ShowOsd(Loc.Get("Main.Osd.SeekNoSubtitleYet"), 1800);
                SetStatus(Loc.Get("Main.Status.SeekNoSubtitleYetPlain"));
            }

            ShowLagActionBar(0);
            return;
        }

        var readyLabel = MediaTimeFormat.Format(ready);
        if (_preview.EstimateSecondsToCoverage(targetSeconds) is int catchup)
        {
            if (flashOsd)
                _preview.ShowOsd(Loc.Format("Main.Osd.SeekGeneratingEta", catchup), 2000);
            SetStatus(Loc.Format("Main.Status.SeekGeneratingEta", catchup, readyLabel));
        }
        else
        {
            if (flashOsd)
                _preview.ShowOsd(Loc.Get("Main.Osd.SeekGenerating"), 1800);
            SetStatus(Loc.Format("Main.Status.SeekGenerating", readyLabel));
        }

        ShowLagActionBar(ready);
    }

    private void RefreshModeButtons()
    {
        var mode = _preview?.DisplayMode ?? SubtitleDisplayModeUtil.Parse(_settings.SubtitleMode);
        var content = SubtitleDisplayModeUtil.IsContentMode(mode)
            ? mode
            : (_preview?.LastContentMode ?? SubtitleDisplayMode.Zh);

        var pending = (_preview?.ShowingZhPending == true || _preview?.ShowingSourceDueToTranslateOff == true)
                      && content is SubtitleDisplayMode.Zh or SubtitleDisplayMode.Dual;

        ModeZhButton.Tag = content == SubtitleDisplayMode.Zh
            ? (pending ? "pending" : "on")
            : null;
        ModeSrcButton.Tag = content == SubtitleDisplayMode.Source ? "on" : null;
        ModeDualButton.Tag = content == SubtitleDisplayMode.Dual
            ? (pending ? "pending" : "on")
            : null;

        ModeZhButton.ToolTip = _preview?.ModeTip(SubtitleDisplayMode.Zh) ?? TranslateTargetUi.ModeTranslationTip(_settings, _preview?.IsEnglishSource == true);
        ModeDualButton.ToolTip = _preview?.ModeTip(SubtitleDisplayMode.Dual) ?? TranslateTargetUi.ModeDualTip(_settings, _preview?.IsEnglishSource == true);
        ModeSrcButton.ToolTip = _preview?.ModeTip(SubtitleDisplayMode.Source) ?? TranslateTargetUi.ModeSourceTip(_settings, _preview?.IsEnglishSource == true);

        var zhLabel = TranslateTargetUi.ModeTranslationLabel(_settings);
        var dualLabel = TranslateTargetUi.ModeDualLabel(_settings);
        var srcLabel = Loc.Get("Main.Mode.Src");
        // Pending: ellipsis so「暂显原文」is visible on the chip, not only in the tooltip.
        // Prefix 1/2/3 so mode keys stay discoverable on the chip itself.
        ModeZhButton.Content = "1 " + (content == SubtitleDisplayMode.Zh && pending ? zhLabel + "…" : zhLabel);
        ModeSrcButton.Content = "2 " + srcLabel;
        ModeDualButton.Content = "3 " + (content == SubtitleDisplayMode.Dual && pending ? dualLabel + "…" : dualLabel);
        ModeZhMenu.Header = "1  " + zhLabel;
        ModeSrcMenu.Header = "2  " + srcLabel;
        ModeDualMenu.Header = "3  " + dualLabel;

        var hidePreviewChrome = _preview?.ShowPreviewChrome != true;
        // 原文提取路径即显示版式芯片；本地字幕/成片外挂与预设一并隐藏
        var onPreviewPath = HasMedia && _preview is not null && !hidePreviewChrome;

        ModeLayoutBorder.Visibility = onPreviewPath ? Visibility.Visible : Visibility.Collapsed;
        PresetBoxBorder.Visibility = hidePreviewChrome ? Visibility.Collapsed : Visibility.Visible;
        PresetMenu.Visibility = hidePreviewChrome ? Visibility.Collapsed : Visibility.Visible;
        RefreshSubSourceBox();
        RefreshLocalSubSwitchUi();

        var layoutMenus = onPreviewPath ? Visibility.Visible : Visibility.Collapsed;
        ModeZhMenu.Visibility = layoutMenus;
        ModeSrcMenu.Visibility = layoutMenus;
        ModeDualMenu.Visibility = layoutMenus;
        SubLayoutMenuSep.Visibility = layoutMenus;
    }
}
