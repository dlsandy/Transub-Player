using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using TransubPlayer.Localization;
using TransubPlayer.Services;

namespace TransubPlayer;

public partial class MainWindow
{
    private readonly PlaybackQueue _queue = new();
    private DateTime _openedUtc;
    private bool _advancing;
    private bool _playlistOpen;
    /// <summary>Window width before the side playlist was shown; restored on close.</summary>
    private double _widthBeforePlaylist;
    private int _openGen;
    private CancellationTokenSource? _openCts;
    private string[]? _pendingExternalOpen;

    public void HandleExternalOpen(string[] paths)
    {
        if (paths.Length == 0 || _shutdownStarted || _shutdownComplete) return;
        if (_tray?.IsInTray == true)
            _tray.Restore();
        WindowChromeUtil.ScheduleBringToFront(this);
        if (!IsLoaded || _preview is null)
        {
            _pendingExternalOpen = paths;
            return;
        }

        _ = OpenFilesAsync(paths, appendWithoutPlay: false);
    }

    /// <param name="appendWithoutPlay">
    /// Shift+open/drop: append to the playlist and keep the current item playing.
    /// Default open merges into the existing playlist (does not clear) and plays the first new item.
    /// </param>
    private async Task OpenFilesAsync(IEnumerable<string> incoming, bool appendWithoutPlay)
    {
        if (_shutdownStarted || _shutdownComplete) return;
        var media = BuildOpenQueue(incoming, appendWithoutPlay);
        if (media.Count == 0)
        {
            SetStatus(Loc.Get("Main.Status.NoMedia"));
            return;
        }

        // Shift: append only — do not interrupt current playback.
        if (appendWithoutPlay && _queue.Count > 0)
        {
            var before = _queue.Count;
            _queue.Append(media);
            var added = _queue.Count - before;
            SetStatus(Loc.Format("Main.Status.PlaylistAdded", added, _queue.Count));
            _preview?.ShowOsd(Loc.Format("Main.Osd.PlaylistAdded", added));
            MaybeTipShiftAppend();
            // Do not auto-expand: keep whatever open/closed state the user left.
            RefreshPlaylistUi();
            return;
        }

        // Keep existing playlist entries; open/play the first of the newly requested media.
        if (_queue.Count > 0)
        {
            await MergeAndPlayAsync(media, incoming);
            return;
        }

        _queue.Replace(media);
        if (media.Count > 1
            && _settings.AddSameFolderToPlaylist
            && CountRawPaths(incoming) == 1)
        {
            _preview?.ShowOsd(Loc.Format("Main.Osd.SameFolderAdded", media.Count));
        }
        await PlayQueueCurrentAsync();
    }

    private async Task MergeAndPlayAsync(IReadOnlyList<string> media, IEnumerable<string> incoming)
    {
        var playPath = media[0];
        var before = _queue.Count;
        _queue.Append(media);
        var added = _queue.Count - before;
        var idx = _queue.IndexOf(playPath);
        if (idx >= 0)
            _queue.TryActivate(idx);

        if (added > 0)
        {
            SetStatus(Loc.Format("Main.Status.PlaylistAdded", added, _queue.Count));
            if (_settings.AddSameFolderToPlaylist && CountRawPaths(incoming) == 1 && media.Count > 1)
                _preview?.ShowOsd(Loc.Format("Main.Osd.SameFolderAdded", media.Count));
            else
                _preview?.ShowOsd(Loc.Format("Main.Osd.PlaylistAdded", added));
            MaybeTipShiftAppend();
        }

        await PlayQueueCurrentAsync();
    }

    private void MaybeTipShiftAppend()
    {
        if (!UserTips.ShouldShow(_settings, UserTips.ShiftAppendPlaylist)) return;
        UserTips.Dismiss(_settings, UserTips.ShiftAppendPlaylist);
        _preview?.ShowOsd(Loc.Get("Main.Osd.ShiftAppend"), 2600);
    }

    private IReadOnlyList<string> BuildOpenQueue(IEnumerable<string> incoming, bool appendWithoutPlay)
    {
        var collected = PlaybackQueue.CollectMedia(incoming);
        // Shift-append only adds what was dropped/picked — do not expand same-folder siblings.
        if (appendWithoutPlay || !_settings.AddSameFolderToPlaylist || collected.Count != 1)
            return collected;
        if (CountRawPaths(incoming) > 1)
            return collected;

        var expanded = PlaybackQueue.CollectSameFolderPlaylist(collected[0]);
        return expanded.Count > 1 ? expanded : collected;
    }

    /// <summary>
    /// Update playlist for recent/favorites open: keep existing items, append siblings, activate <paramref name="path"/>.
    /// </summary>
    private void SyncQueueForOpen(string path)
    {
        IReadOnlyList<string> queue;
        if (MediaSourceHelper.IsNonLocalMedia(path))
            queue = [path];
        else
        {
            queue = _settings.AddSameFolderToPlaylist
                ? PlaybackQueue.CollectSameFolderPlaylist(path)
                : PlaybackQueue.CollectMedia([path]);
            if (queue.Count == 0)
                queue = PlaybackQueue.CollectMedia([path]);
        }

        if (_queue.Count == 0)
        {
            _queue.Replace(queue);
            return;
        }

        _queue.Append(queue);
        var idx = _queue.IndexOf(path);
        if (idx < 0 && queue.Count > 0)
            idx = _queue.IndexOf(queue[0]);
        if (idx >= 0)
            _queue.TryActivate(idx);
    }

    private static int CountRawPaths(IEnumerable<string> incoming)
    {
        var n = 0;
        foreach (var raw in incoming)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            n++;
        }
        return n;
    }

    private async Task PlayQueueCurrentAsync()
    {
        var path = _queue.Current;
        if (path is null) return;
        await OpenPathAsync(path, syncQueue: false);
    }

    private async Task OpenPathAsync(string path, bool syncQueue = true)
    {
        if (_shutdownStarted || _shutdownComplete || _preview is null) return;
        WindowChromeUtil.BringToFront(this);
        if (syncQueue)
            SyncQueueForOpen(path);

        var gen = Interlocked.Increment(ref _openGen);
        try { _openCts?.Cancel(); } catch { /* ignore */ }
        _openCts?.Dispose();
        _openCts = new CancellationTokenSource();
        var ct = _openCts.Token;

        DropHint.Visibility = Visibility.Collapsed;
        PlayerHost.Visibility = Visibility.Visible;
        TitleLabel.Text = MediaSourceHelper.DisplayName(path);
        _lagOsdShown = false;
        _lagBarDismissed = false;
        _lagSeekStreak = 0;
        _seeking = false;
        _seekHoldTarget = -1;
        _openedUtc = DateTime.UtcNow;
        RefreshPlaylistUi();
        ShowOpeningOverlay(path);
        SetStatus(StreamMediaResolver.MayNeedResolve(path)
            ? Loc.Get("Main.Status.ResolvingStream")
            : Loc.Get("Main.Status.Opening"));
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        try
        {
            await _preview.OpenMediaAsync(path, ct);
            if (gen != Volatile.Read(ref _openGen)) return;

            RecentFiles.Add(_settings, path);
            _settings.Save();
            RefreshRecentMenu();
            // Prefer persisted settings — VolumeBar may briefly lag behind after mpv spawn.
            _preview.SetVolume(_settings.Volume);
            if (_settings.Speed > 0) _preview.SetSpeed(_settings.Speed);
            if (_queue.Count > 1)
                _preview.ShowOsd($"{_queue.Index + 1}/{_queue.Count}  {MediaSourceHelper.DisplayName(path)}");
            if (!MediaSourceHelper.IsNonLocalMedia(path))
                EnqueueUpcomingPrefetch();
        }
        catch (OperationCanceledException)
        {
            // Superseded open or shutdown — never rethrow from the UI open path.
        }
        catch (MpvMissingException ex)
        {
            if (gen != Volatile.Read(ref _openGen)) return;
            await RestoreEmptyAfterFailedOpenAsync();
            SetStatus(UserFacingErrors.Message(ex));
            await OfferFetchMpvAsync();
        }
        catch (StreamResolveException ex)
        {
            if (gen != Volatile.Read(ref _openGen)) return;
            await RestoreEmptyAfterFailedOpenAsync();
            SetStatus(ex.Message);
            UserFacingErrors.Show(this, ex);
        }
        catch (Exception ex)
        {
            if (gen != Volatile.Read(ref _openGen)) return;
            await RestoreEmptyAfterFailedOpenAsync();
            SetStatus(UserFacingErrors.Message(ex));
            UserFacingErrors.Show(this, ex);
        }
        finally
        {
            if (gen == Volatile.Read(ref _openGen))
                EndOpeningFilePhase();
        }

        if (gen != Volatile.Read(ref _openGen)) return;
        RefreshChrome();
        RefreshPlaybackEnabled();
        RefreshPlaylistUi();
    }

    /// <summary>Failed open left MediaPath set and DropHint hidden — restore the empty canvas.</summary>
    private async Task RestoreEmptyAfterFailedOpenAsync()
    {
        try
        {
            if (_preview is not null && !string.IsNullOrWhiteSpace(_preview.MediaPath))
                await _preview.CloseMediaAsync().ConfigureAwait(true);
        }
        catch
        {
            // Best-effort; still restore chrome below.
        }

        DropHint.Visibility = Visibility.Visible;
        PlayerHost.Visibility = Visibility.Collapsed;
        TitleLabel.Text = Loc.Get("Main.Tagline");
        ResetPlaybackChrome();
        RefreshRecentHint();
        RefreshHealthIndicator();
    }

    private void ResetPlaybackChrome()
    {
        SeekBar.Value = 0;
        SeekBar.Maximum = 1;
        PosLabel.Text = "00:00";
        DurLabel.Text = "00:00";
        SourceFill.Visibility = Visibility.Collapsed;
        ZhFill.Visibility = Visibility.Collapsed;
        SeekArea.ToolTip = Loc.Get(TranslateTargetUi.SubProgressLegendKey(_settings, _preview?.IsEnglishSource == true));
        SeekBar.ToolTip = null;
    }

    private async Task StopMediaAsync()
    {
        if (_preview is null || !HasMedia) return;

        Interlocked.Increment(ref _openGen);
        try { _openCts?.Cancel(); } catch { /* ignore */ }

        HideOpeningOverlay();
        HideFloatingPopups();

        try
        {
            await _preview.CloseMediaAsync();
        }
        catch (Exception ex)
        {
            PlayerLog.Write("停止：" + ex.Message);
        }

        _queue.Clear();
        ShowPlaylist(false);

        DropHint.Visibility = Visibility.Visible;
        PlayerHost.Visibility = Visibility.Collapsed;
        TitleLabel.Text = Loc.Get("Main.Tagline");
        SetStatus(Loc.Get("Main.Status.Ready"));

        _lagOsdShown = false;
        _lagBarDismissed = false;
        _lagSeekStreak = 0;
        _seeking = false;
        _seekHoldTarget = -1;

        ResetPlaybackChrome();
        RefreshChrome();
        RefreshPlaybackEnabled();
        RefreshPlaylistUi();
    }

    private void EnqueueUpcomingPrefetch()
    {
        if (!_settings.PrefetchPlaylistSubtitles || _queue.Count <= 1 || _preview is null) return;
        var upcoming = _queue.Items.Skip(_queue.Index + 1).Take(3).ToList();
        if (upcoming.Count > 0)
            _preview.EnqueuePlaylistPrefetch(upcoming);
    }

    private async void OnMediaEnded()
    {
        if (_shutdownStarted || _shutdownComplete || _advancing) return;
        // Ignore false EOF shortly after open, but allow auto-next for very short clips.
        var dur = _preview?.Duration ?? 0;
        if (dur >= 2.0 && (DateTime.UtcNow - _openedUtc).TotalSeconds < 1.5)
            return;

        _preview?.ClearPlaybackPosition();

        if (_settings.PrefetchPlaylistSubtitles && _queue.Count > 1 && _preview is not null)
        {
            // Auto-next opens the next file live; prefetch starts after that item.
            // Cap like EnqueueUpcomingPrefetch — never dump the entire remainder onto Whisper.
            var start = _settings.AutoPlayNext && _queue.HasNext
                ? _queue.Index + 2
                : _queue.Index + 1;
            if (start < _queue.Count)
            {
                var rest = _queue.Items.Skip(start).Take(3).ToList();
                _preview.EnqueuePlaylistPrefetch(rest);
                if (rest.Count > 0 && !_settings.AutoPlayNext)
                    SetStatus(Loc.Format("Main.Status.PrefetchAfterEnd", rest.Count));
            }
        }

        if (!_settings.AutoPlayNext)
        {
            if (!_settings.PrefetchPlaylistSubtitles || _queue.Count <= 1)
                SetStatus(Loc.Get("Main.Status.PlaybackEnd"));
            return;
        }

        if (!_queue.TryMoveNext())
        {
            SetStatus(Loc.Get("Main.Status.PlaylistEnd"));
            _preview?.ShowOsd(Loc.Get("Main.Osd.PlaylistEnd"));
            RefreshPlaylistUi();
            return;
        }

        _advancing = true;
        try
        {
            _preview?.ShowOsd(Loc.Get("Main.Osd.NextEpisode"));
            await PlayQueueCurrentAsync();
        }
        finally
        {
            _advancing = false;
        }
    }

    private void TogglePlaylist_Click(object sender, RoutedEventArgs e)
        => ShowPlaylist(PlaylistPanel.Visibility != Visibility.Visible);

    /// <summary>Playlist column width in XAML (<c>PlaylistPanel.Width</c>).</summary>
    private const double PlaylistSideWidth = 280;

    private void ShowPlaylist(bool visible)
    {
        var wasOpen = _playlistOpen;
        if (wasOpen == visible)
        {
            RefreshPlaylistUi();
            return;
        }

        _playlistOpen = visible;
        PlaylistPanel.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        PlaylistButton.Tag = visible ? "on" : null;
        PlaylistButton.ToolTip = visible ? Loc.Get("Main.Playlist.ShowTip") : Loc.Get("Main.Playlist.HideTip");
        AdjustWindowForPlaylist(visible);
        RefreshPlaylistUi();
        if (_isFullscreen)
            RevealFullscreenChrome();
    }

    /// <summary>
    /// Grow with the side panel so the video area keeps its size; on close restore the prior width.
    /// Without this, opening steals width from video and closing leaves a wider window.
    /// </summary>
    private void AdjustWindowForPlaylist(bool opening)
    {
        if (_isFullscreen || WindowState == WindowState.Maximized)
        {
            if (!opening)
                _widthBeforePlaylist = 0;
            return;
        }

        if (ActualWidth < 1)
            return;

        var work = SystemParameters.WorkArea;
        if (opening)
        {
            _widthBeforePlaylist = ActualWidth;
            var newW = Math.Clamp(ActualWidth + PlaylistSideWidth, MinWidth, work.Width);
            if (Math.Abs(newW - ActualWidth) < 0.5)
                return;
            Width = newW;
            if (Left + newW > work.Right)
                Left = Math.Max(work.Left, work.Right - newW);
            return;
        }

        var target = _widthBeforePlaylist >= MinWidth
            ? _widthBeforePlaylist
            : Math.Max(MinWidth, ActualWidth - PlaylistSideWidth);
        _widthBeforePlaylist = 0;
        if (Math.Abs(target - ActualWidth) < 0.5)
            return;
        Width = Math.Clamp(target, MinWidth, work.Width);
    }

    private string _playlistReadySig = "";

    private void RefreshPlaylistUi()
    {
        PlaylistButton.Visibility = Visibility.Visible;
        PlaylistButton.IsEnabled = true;

        PlaylistTitle.Text = _queue.Count == 0
            ? Loc.Get("Main.Playlist.Title")
            : Loc.Format("Main.Playlist.TitleCount", _queue.Index + 1, _queue.Count);
        var multi = _queue.Count > 1;
        PlaylistPrevButton.Visibility = multi ? Visibility.Visible : Visibility.Collapsed;
        PlaylistNextButton.Visibility = multi ? Visibility.Visible : Visibility.Collapsed;
        PlaylistPrevButton.IsEnabled = multi && _queue.HasPrev;
        PlaylistNextButton.IsEnabled = multi && _queue.HasNext;

        var rows = new List<PlaylistRow>(_queue.Count);
        var sigParts = new List<string>(_queue.Count);
        var currentGenerating = _preview is not null
                                && _preview.ShowPreviewChrome
                                && !_preview.UsingExistingSub
                                && _settings.AutoStartPreview;
        var currentExternal = _preview?.UsingExistingSub == true;

        for (var i = 0; i < _queue.Count; i++)
        {
            var path = _queue.Items[i];
            var name = MediaSourceHelper.DisplayName(path);
            var isCurrent = i == _queue.Index;
            var display = isCurrent ? $"▶  {name}" : $"    {name}";

            var kind = _preview is null
                ? PlaylistSubReadyKind.None
                : PlaylistSubReady.Resolve(
                    path,
                    isCurrent,
                    currentGenerating && isCurrent,
                    currentExternal && isCurrent,
                    _preview.IsPrefetchRunning,
                    _preview.IsPrefetchQueued,
                    _preview.IsPrefetchFailed);

            // Current live ASR: once marker exists, Resolve already returns Ready.
            if (isCurrent && kind == PlaylistSubReadyKind.Generating && PreviewPaths.HasReadyAsr(path))
                kind = PlaylistSubReadyKind.Ready;

            var badgeKey = PlaylistSubReady.BadgeLocKey(kind);
            var badge = badgeKey is null ? "" : Loc.Get(badgeKey);
            var kindKey = PlaylistSubReady.KindKey(kind);
            sigParts.Add($"{i}:{kindKey}");
            rows.Add(new PlaylistRow(display, badge, kindKey));
        }

        _playlistReadySig = string.Join("|", sigParts) + $"#{_queue.Index}/{_queue.Count}";
        PlaylistBox.ItemsSource = rows;
        if (_queue.Index >= 0 && _queue.Index < rows.Count)
            PlaylistBox.SelectedIndex = _queue.Index;
    }

    /// <summary>Refresh list badges when readiness changes without rebuilding every chrome tick.</summary>
    private void MaybeRefreshPlaylistReadyBadges()
    {
        if (!_playlistOpen || _queue.Count <= 1 || _preview is null) return;

        var sigParts = new List<string>(_queue.Count);
        var currentGenerating = _preview.ShowPreviewChrome
                                && !_preview.UsingExistingSub
                                && _settings.AutoStartPreview;
        var currentExternal = _preview.UsingExistingSub;
        for (var i = 0; i < _queue.Count; i++)
        {
            var path = _queue.Items[i];
            var isCurrent = i == _queue.Index;
            var kind = PlaylistSubReady.Resolve(
                path,
                isCurrent,
                currentGenerating && isCurrent,
                currentExternal && isCurrent,
                _preview.IsPrefetchRunning,
                _preview.IsPrefetchQueued,
                _preview.IsPrefetchFailed);
            if (isCurrent && kind == PlaylistSubReadyKind.Generating && PreviewPaths.HasReadyAsr(path))
                kind = PlaylistSubReadyKind.Ready;
            sigParts.Add($"{i}:{PlaylistSubReady.KindKey(kind)}");
        }

        var sig = string.Join("|", sigParts) + $"#{_queue.Index}/{_queue.Count}";
        if (string.Equals(sig, _playlistReadySig, StringComparison.Ordinal))
            return;
        RefreshPlaylistUi();
    }

    private sealed record PlaylistRow(string Display, string Badge, string Kind);

    private async void PlaylistNext_Click(object sender, RoutedEventArgs e) => await PlaylistSkipAsync(next: true);
    private async void PlaylistPrev_Click(object sender, RoutedEventArgs e) => await PlaylistSkipAsync(next: false);

    private async Task PlaylistSkipAsync(bool next)
    {
        var moved = next ? _queue.TryMoveNext() : _queue.TryMovePrev();
        if (!moved)
        {
            _preview?.ShowOsd(next ? Loc.Get("Main.Osd.PlaylistLast") : Loc.Get("Main.Osd.PlaylistFirst"));
            return;
        }

        RefreshPlaylistUi();
        _preview?.ShowOsd(next ? Loc.Get("Main.Osd.NextEpisode") : Loc.Get("Main.Osd.PrevEpisode"));
        await PlayQueueCurrentAsync();
    }

    private void PlaylistClear_Click(object sender, RoutedEventArgs e)
    {
        var current = _queue.Current;
        _queue.Clear();
        if (!string.IsNullOrWhiteSpace(current))
            _queue.Replace([current]);
        RefreshPlaylistUi();
        SetStatus(Loc.Get("Main.Status.PlaylistCleared"));
    }

    private async void PlaylistBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (PlaylistBox.SelectedIndex < 0) return;
        if (!_queue.TryActivate(PlaylistBox.SelectedIndex)) return;
        await PlayQueueCurrentAsync();
    }

    private async void PlaylistBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete && PlaylistBox.SelectedIndex >= 0)
        {
            var removingCurrent = PlaylistBox.SelectedIndex == _queue.Index;
            _queue.RemoveAt(PlaylistBox.SelectedIndex);
            RefreshPlaylistUi();
            e.Handled = true;
            if (removingCurrent)
            {
                if (_queue.Current is not null)
                    await PlayQueueCurrentAsync();
                else
                    await StopMediaAsync();
            }
        }
        else if (e.Key == Key.Enter && PlaylistBox.SelectedIndex >= 0)
        {
            if (_queue.TryActivate(PlaylistBox.SelectedIndex))
                await PlayQueueCurrentAsync();
            e.Handled = true;
        }
    }

    private void PlaylistPanel_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        => e.Handled = true;
}
