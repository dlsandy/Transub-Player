using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using TransubPlayer.Localization;

namespace TransubPlayer.Services;

internal sealed class MpvPlayer : IDisposable
{
    private Process? _process;
    private NamedPipeClientStream? _pipe;
    private StreamWriter? _writer;
    private CancellationTokenSource? _readerCts;
    private string _pipeName = "";
    private int _requestId;
    private string? _currentSub;
    private string? _activeLutPath;
    private int _shadows;
    private int _highlights;
    private int _temperature;
    private int _colorSharpness;
    private double _enhanceSharpenBias;
    private string? _appliedHwDec;
    private bool _vfNeedsRebuild = true;
    private string _hwDecPreference = "auto";
    private int _volume = 50;
    private bool _muted;
    private double _speed = 1.0;
    private bool _subVisible = true;
    private int _videoWidth;
    private int _videoHeight;
    private DateTime _lastEventUtc = DateTime.UtcNow;
    private volatile bool _ipcFailed;
    private bool _liveLightIpc;
    private readonly ConcurrentDictionary<int, TaskCompletionSource<bool>> _pendingRequests = new();
    private readonly ConcurrentDictionary<int, TaskCompletionSource<double?>> _pendingDoubles = new();

    private const int IpcWriteTimeoutMs = 2500;
    private const int IpcPingTimeoutMs = 2000;

    public event Action<double>? TimeChanged;
    public event Action<double>? DurationChanged;
    public event Action<bool>? PauseChanged;
    public event Action<int>? VolumeChanged;
    public event Action<bool>? MuteChanged;
    public event Action<double>? SpeedChanged;
    public event Action<bool>? EofReached;
    public event Action<int, int>? VideoSizeChanged;
    public event Action<bool, double>? BufferingChanged;
    public event Action<string>? Log;

    public bool IsRunning => IsProcessAlive(_process);
    public bool IpcFailed => _ipcFailed;
    public int Volume => _volume;
    public bool Muted => _muted;
    public double Speed => _speed;
    public bool SubVisible => _subVisible;
    public bool IsBuffering => _pausedForCache || _demuxerUnderrun;
    public double BufferingPercent => _cacheBufferingPercent;

    private bool _pausedForCache;
    private double _cacheBufferingPercent;
    private bool _demuxerUnderrun;

    public void Start(string mpvPath, IntPtr hwnd, AppSettings? settings = null)
        => StartAsync(mpvPath, hwnd, settings).GetAwaiter().GetResult();

    /// <param name="initialMedia">
    /// When set (Covers Download style), pass URL + HTTP headers on the mpv command line at spawn
    /// instead of idle + IPC loadfile — required for sacdnssedge HLS with Referer.
    /// </param>
    public async Task StartAsync(
        string mpvPath,
        IntPtr hwnd,
        AppSettings? settings = null,
        CancellationToken ct = default,
        string? initialMedia = null,
        IReadOnlyDictionary<string, string>? httpHeaders = null,
        bool autoPlay = true)
    {
        Stop();
        if (hwnd == IntPtr.Zero)
            throw new InvalidOperationException("播放窗口尚未就绪。");

        settings ??= new AppSettings();
        // Keep local volume/speed in sync with settings immediately — do not wait for
        // observe_property, or RefreshChrome may briefly push the UI (and settings) to defaults.
        _volume = Math.Clamp(settings.Volume, 0, 130);
        _muted = settings.Muted;
        _speed = settings.Speed > 0 ? settings.Speed : 1.0;
        _hwDecPreference = NormalizeHwDec(settings.HwDec);
        _pipeName = "transub-player-mpv-" + Guid.NewGuid().ToString("N")[..12];
        var ipc = @"\\.\pipe\" + _pipeName;
        var start = new ProcessStartInfo
        {
            FileName = mpvPath,
            WorkingDirectory = Path.GetDirectoryName(mpvPath) ?? AppContext.BaseDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            // Never redirect stdout without a reader — full pipe buffer stalls mpv (~1–2 min).
            // Covers / standalone: stdout ignored. Keep stderr only for diagnostics.
            RedirectStandardError = true,
            RedirectStandardOutput = false,
        };

        var hasInitial = !string.IsNullOrWhiteSpace(initialMedia);
        var isLiveHls = hasInitial && ReleaseFeatures.LivePlayback.NeedsLiveLightIpc(initialMedia);

        _liveLightIpc = isLiveHls;

        // Live: same argv style as opening mpv.exe directly / Covers embed (URL on command line).
        foreach (var arg in isLiveHls
                     ? BuildLiveEmbedArgs(hwnd, ipc, settings)
                     : BuildStartupArgs(hwnd, ipc, settings, idle: true, liveHls: false))
            start.ArgumentList.Add(arg);

        var d3dAdapter = GpuAdapterProbe.PreferredMpvD3d11Adapter();
        if (!string.IsNullOrWhiteSpace(d3dAdapter))
            Log?.Invoke("mpv d3d11-adapter=" + d3dAdapter + " · " + GpuAdapterProbe.DescribeForLog());

        if (httpHeaders is not null && httpHeaders.Count > 0)
        {
            foreach (var arg in BuildHttpHeaderArgs(httpHeaders))
                start.ArgumentList.Add(arg);
        }

        if (hasInitial && !autoPlay)
            start.ArgumentList.Add("--pause");

        if (hasInitial)
            start.ArgumentList.Add(initialMedia!);

        // Assign _process only after Start() succeeds — HasExited on an unstarted Process
        // throws "No process is associated with this object" (UI timer / IsRunning race).
        var process = new Process { StartInfo = start, EnableRaisingEvents = true };
        process.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data)) Log?.Invoke(e.Data);
        };
        process.Exited += (_, _) => Log?.Invoke("mpv 已退出");
        try
        {
            if (!process.Start())
            {
                process.Dispose();
                throw new InvalidOperationException("无法启动 mpv。");
            }
        }
        catch
        {
            try { process.Dispose(); } catch { /* ignore */ }
            throw;
        }

        _process = process;
        ChildProcessLifetime.Track(_process);
        _process.BeginErrorReadLine();
        try
        {
            await ConnectPipeAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            Stop();
            throw;
        }

        if (isLiveHls)
        {
            // Covers MVP: short command IPC only — never observe_property (event flood stalls demuxer).
            // UI polls time-pos via GetDoubleAsync; pause/volume tracked locally in PreviewController.
        }
        else
        {
            Observe("time-pos", 1);
            Observe("duration", 2);
            Observe("pause", 3);
            Observe("volume", 4);
            Observe("mute", 5);
            Observe("speed", 6);
            Observe("eof-reached", 7);
            Observe("width", 8);
            Observe("height", 9);
            Observe("paused-for-cache", 10);
            Observe("cache-buffering-state", 11);
            Command("set_property", "pause", true);
        }
    }

    public bool LoadFile(
        string mediaPath,
        bool autoPlay = true,
        IReadOnlyDictionary<string, string>? httpHeaders = null,
        string? osdText = null,
        string? subtitlePath = null)
    {
        _currentSub = null;
        _videoWidth = 0;
        _videoHeight = 0;
        ResetBufferingState();
        SetHttpHeaders(httpHeaders);
        if (MediaSourceHelper.IsNonLocalMedia(mediaPath))
            ApplyStreamDemuxerOptions(mediaPath);
        else
            ApplyLocalPlaybackOptions(mediaPath);

        // With --sub-auto=no, attach the chosen sidecar in the same loadfile so it is not
        // lost to a loadfile/sub-add race (symptoms: playlist shows external, screen blank).
        var loadedWithSub = false;
        if (!string.IsNullOrWhiteSpace(subtitlePath) && File.Exists(subtitlePath))
        {
            loadedWithSub = TryCommand(
                "loadfile",
                mediaPath,
                "replace",
                0,
                new Dictionary<string, string> { ["sub-file"] = subtitlePath });
            if (loadedWithSub)
                _currentSub = subtitlePath;
        }

        if (!loadedWithSub && !TryCommand("loadfile", mediaPath, "replace"))
        {
            if (IsProcessExited(_process))
                Log?.Invoke("mpv 在 loadfile 时已退出");
            return false;
        }

        SetPause(!autoPlay);
        ShowOsd(osdText ?? MediaSourceHelper.DisplayName(mediaPath));
        return true;
    }

    /// <summary>Covers Download: --referrer + http-header-fields (Referer + Origin).</summary>
    private static IEnumerable<string> BuildHttpHeaderArgs(IReadOnlyDictionary<string, string> headers)
    {
        var list = new List<string>();
        if (headers.TryGetValue("Referer", out var referer) && !string.IsNullOrWhiteSpace(referer))
        {
            var r = referer.Trim();
            list.Add("--referrer=" + r);
            try
            {
                var origin = new Uri(r).GetLeftPart(UriPartial.Authority);
                list.Add("--http-header-fields=Referer: " + r + "\r\nOrigin: " + origin + "\r\n");
            }
            catch
            {
                list.Add("--http-header-fields=Referer: " + r);
            }
        }

        if (headers.TryGetValue("User-Agent", out var ua) && !string.IsNullOrWhiteSpace(ua))
            list.Add("--user-agent=" + ua.Trim());

        return list;
    }

    /// <summary>Live HLS: Covers Download parity (cache + 60s readahead; no lavf overrides).</summary>
    private void ApplyStreamDemuxerOptions(string mediaPath)
    {
        if (!MediaSourceHelper.IsRemoteUrl(mediaPath) && !MediaSourceHelper.IsScreenCapture(mediaPath))
            return;

        try
        {
            var isHls = ReleaseFeatures.LivePlayback.NeedsLiveLightIpc(mediaPath);            if (isHls)
            {
                SetProperty("cache", "yes");
                SetProperty("demuxer-readahead-secs", 60);
                SetProperty("hr-seek", "no");
                SetProperty("cache-pause", "no");
            }
            else
            {
                SetProperty("demuxer-lavf-o", "reconnect=1,reconnect_streamed=1,reconnect_delay_max=5");
            }
        }
        catch { /* ignore */ }
    }

    /// <summary>
    /// Undo live-stream demuxer tweaks so local files seek normally after a prior stream session.
    /// </summary>
    private void ApplyLocalPlaybackOptions(string mediaPath)
    {
        try
        {
            SetProperty("hr-seek", "default");
            SetProperty("demuxer-readahead-secs", 1);
            SetProperty("cache-pause", "auto");
            SetProperty("demuxer-lavf-o", "");
            SetProperty("demuxer-lavf-analyzeduration", 0);
            SetProperty("demuxer-lavf-probesize", 0);
        }
        catch { /* ignore */ }

        ApplyLocalTsDemuxerOptions(mediaPath);
    }

    /// <summary>
    /// Raw live-record MPEG-TS often needs genpts; PotPlayer is lenient, stock mpv is not.
    /// </summary>
    private void ApplyLocalTsDemuxerOptions(string mediaPath)
    {
        if (MediaSourceHelper.IsRemoteUrl(mediaPath) || MediaSourceHelper.IsScreenCapture(mediaPath))
            return;
        if (!StreamRecord.IsMpegTsPath(mediaPath))
            return;

        try
        {
            SetProperty("demuxer-lavf-o", "fflags=+genpts+igndts+discardcorrupt");
            SetProperty("demuxer-lavf-analyzeduration", 10_000_000);
            SetProperty("demuxer-lavf-probesize", 10_000_000);
        }
        catch { /* ignore */ }
    }

    public void SetHttpHeaders(IReadOnlyDictionary<string, string>? headers)
    {
        if (headers is null || headers.Count == 0)
        {
            SetProperty("http-header-fields", Array.Empty<string>());
            SetProperty("referrer", "");
            return;
        }

        var fields = headers
            .Where(kv => !string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
            .Select(kv => $"{kv.Key}: {kv.Value.Trim()}")
            .ToArray();
        SetProperty("http-header-fields", fields);
        if (headers.TryGetValue("Referer", out var referer) && !string.IsNullOrWhiteSpace(referer))
            SetProperty("referrer", referer.Trim());
    }

    public void SetPause(bool pause) => Command("set_property", "pause", pause);

    public void TogglePause() => Command("cycle", "pause");

    /// <summary>
    /// <c>--keep-open</c> pauses on the last frame. Unpausing alone does not leave EOF;
    /// seek to the start, then resume.
    /// </summary>
    public void ReplayFromStart()
    {
        Command("seek", 0, "absolute");
        SetPause(false);
    }

    public void Seek(double seconds)
        => Command("set_property", "time-pos", seconds);

    public void SeekRelative(double delta) => Command("seek", delta, "relative");

    public void SeekPercent(double percent) => Command("seek", Math.Clamp(percent, 0, 100), "absolute-percent");

    public void StopPlayback() => Command("stop");

    public void FrameStep(bool forward = true)
        => Command(forward ? "frame-step" : "frame-back-step");

    public void SetVolume(int volume)
    {
        _volume = Math.Clamp(volume, 0, 130);
        Command("set_property", "volume", _volume);
        VolumeChanged?.Invoke(_volume);
    }

    public void AdjustVolume(int delta) => SetVolume(_volume + delta);

    public void SetMute(bool mute)
    {
        _muted = mute;
        Command("set_property", "mute", mute);
        MuteChanged?.Invoke(mute);
    }

    public void ToggleMute() => SetMute(!_muted);

    public void SetSpeed(double speed)
    {
        _speed = Math.Clamp(Math.Round(speed, 2), 0.25, 4.0);
        Command("set_property", "speed", _speed);
        SpeedChanged?.Invoke(_speed);
        ShowOsd($"{_speed:0.##}x");
    }

    public void CycleSpeed()
    {
        double[] steps = [0.5, 0.75, 1.0, 1.25, 1.5, 2.0];
        var i = Array.FindIndex(steps, s => Math.Abs(s - _speed) < 0.01);
        SetSpeed(steps[(i + 1) % steps.Length]);
    }

    public void ResetSpeed() => SetSpeed(1.0);

    public void ClearSubtitle()
    {
        Command("sub-remove");
        _currentSub = null;
    }

    /// <param name="reloadIfSame">
    /// When the path is already selected, whether to <c>sub-reload</c>.
    /// Live preview writes often leave the on-screen cue unchanged; callers should pass
    /// <c>false</c> and schedule a deferred reload to avoid flicker.
    /// </param>
    public void SetSubtitle(string? path, bool reloadIfSame = true)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return;
        if (string.Equals(_currentSub, path, StringComparison.OrdinalIgnoreCase))
        {
            if (reloadIfSame)
                ReloadSubtitle();
            return;
        }

        Command("sub-remove");
        if (!TryCommand("sub-add", path, "select"))
        {
            Log?.Invoke("mpv sub-add 失败 · " + Path.GetFileName(path));
            return;
        }

        _currentSub = path;
        // Keep current visibility — display mode / user toggle owns show vs hide.
    }

    public void ReloadSubtitle()
    {
        if (string.IsNullOrWhiteSpace(_currentSub)) return;
        // Prefer re-add over sub-reload: rewritten/growing preview SRTs sometimes leave
        // sub-reload serving the first in-memory parse (only the opening cue on screen).
        var path = _currentSub;
        Command("sub-remove");
        if (!TryCommand("sub-add", path, "select"))
        {
            // Fall back for builds/tracks that reject a quick re-add.
            if (!TryCommand("sub-reload"))
            {
                Log?.Invoke("mpv 字幕重载失败 · " + Path.GetFileName(path));
                _currentSub = null;
                return;
            }
        }

        _currentSub = path;
    }

    public void SetSubVisible(bool visible, bool showOsd = true)
    {
        _subVisible = visible;
        Command("set_property", "sub-visibility", visible ? "yes" : "no");
        if (showOsd)
            ShowOsd(visible ? Loc.Get("Main.Osd.SubVisibleOn") : Loc.Get("Main.Osd.SubVisibleOff"));
    }

    public void ToggleSubVisible() => SetSubVisible(!_subVisible);

    public string? RecordingPath { get; private set; }
    public string? RecordingFinalPath { get; private set; }
    public DateTime? RecordingStartedUtc { get; private set; }

    public bool IsRecording => !string.IsNullOrWhiteSpace(RecordingPath);

    public TimeSpan RecordingElapsed
        => RecordingStartedUtc is { } start
            ? DateTime.UtcNow - start
            : TimeSpan.Zero;

    public async Task StartStreamRecordAsync(string outputPath, CancellationToken ct = default)
    {
        if (!IsRunning)
            throw new InvalidOperationException("mpv 未运行。");
        if (IsRecording)
            throw new InvalidOperationException("已在录制中。");

        var finalPath = StreamRecord.EnsureOutputExtension(outputPath);
        // Always dump to a temp .ts — stream-record raw output is rarely playable until remux/repair.
        var recordPath = StreamRecord.TempTsPath(finalPath);

        var dir = Path.GetDirectoryName(recordPath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        StreamRecord.TryDelete(recordPath);
        StreamRecord.TryDelete(finalPath);

        SetProperty("stream-record", recordPath);
        RecordingPath = recordPath;
        RecordingFinalPath = finalPath;
        RecordingStartedUtc = DateTime.UtcNow;

        for (var i = 0; i < 25; i++)
        {
            ct.ThrowIfCancellationRequested();
            await Task.Delay(200, ct).ConfigureAwait(false);
            if (!IsRunning)
            {
                ClearRecordingState();
                throw new InvalidOperationException("mpv 已退出。");
            }

            if (File.Exists(recordPath) && new FileInfo(recordPath).Length > 1024)
            {
                Log?.Invoke("录制 " + finalPath);
                return;
            }
        }

        await StopStreamRecordCoreAsync().ConfigureAwait(false);
        StreamRecord.TryDelete(recordPath);
        throw new InvalidOperationException("未能开始录制，请确认直播仍在线后重试。");
    }

    public async Task<StreamRecordStopResult> StopStreamRecordAsync(CancellationToken ct = default)
    {
        var recordPath = RecordingPath;
        var finalPath = RecordingFinalPath ?? recordPath;
        if (string.IsNullOrWhiteSpace(recordPath) || string.IsNullOrWhiteSpace(finalPath))
            return new StreamRecordStopResult(false, "", 0, "当前没有在录制。");

        await StopStreamRecordCoreAsync().ConfigureAwait(false);
        await Task.Delay(400, ct).ConfigureAwait(false);

        if (!File.Exists(recordPath))
            return new StreamRecordStopResult(false, finalPath, 0, "录制文件不存在。");

        var size = new FileInfo(recordPath).Length;
        if (size <= 0)
        {
            await StreamRecord.TryDeleteAsync(recordPath).ConfigureAwait(false);
            return new StreamRecordStopResult(false, finalPath, 0, "录制文件为空。");
        }

        var finalized = await StreamRecord.FinalizeAsync(recordPath, finalPath, ct).ConfigureAwait(false);
        if (finalized.Ok)
            Log?.Invoke($"录制已保存 {finalized.Path} ({finalized.SizeBytes} B)");
        // Ensure temp dump is gone even if Finalize already tried (file locks).
        if (!string.Equals(recordPath, finalized.Path, StringComparison.OrdinalIgnoreCase))
            await StreamRecord.TryDeleteAsync(recordPath).ConfigureAwait(false);
        return finalized;
    }

    private async Task StopStreamRecordCoreAsync()
    {
        ClearRecordingState();
        try { SetProperty("stream-record", ""); } catch { /* ignore */ }
        await Task.CompletedTask;
    }

    private void ClearRecordingState()
    {
        RecordingPath = null;
        RecordingFinalPath = null;
        RecordingStartedUtc = null;
    }

    public string? Screenshot(string? directory = null)
    {
        var dir = directory ?? AppPaths.ScreenshotsDir;
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, $"shot-{DateTime.Now:yyyyMMdd-HHmmss-fff}.png");
        Command("screenshot-to-file", file, "video");
        Log?.Invoke("截图 " + file);
        return file;
    }

    public void SetSubDelay(double seconds)
        => SetProperty("sub-delay", Math.Clamp(seconds, -30, 30));

    public void ApplySubtitleSettings(AppSettings settings)
    {
        var font = string.IsNullOrWhiteSpace(settings.SubFont) ? "Microsoft YaHei" : settings.SubFont.Trim();
        var size = Math.Clamp(settings.SubFontSize, 16, 96);
        var border = Math.Clamp(settings.SubBorderSize, 0, 8);
        var margin = Math.Clamp(settings.SubMarginY, 0, 200);
        SetProperty("sub-font", font);
        SetProperty("sub-font-size", size);
        SetProperty("sub-bold", settings.SubBold);
        SetProperty("sub-border-size", border);
        SetProperty("sub-margin-y", margin);
        SetSubDelay(settings.SubDelaySec);
        SetProperty("osd-font", font);
        // Visibility is owned by PreviewController display mode — do not apply SubVisibleOnStart here.
        ReloadSubtitle();
    }

    public void ApplyPlaybackSettings(AppSettings settings)
    {
        _hwDecPreference = NormalizeHwDec(settings.HwDec);
        ApplyHwDec();
        ApplyVideoFit(settings.VideoFit);
        ApplyColorGrade(settings.GetColorGrade());
        ApplyVideoEnhance(settings.GetVideoEnhanceMode());
        SetVolume(Math.Clamp(settings.Volume, 0, 130));
        if (settings.Speed > 0)
            SetSpeed(settings.Speed);
    }

    /// <summary>
    /// Apply general-purpose real-time enhance: scalers / deband / unsharp GLSL + sharpen bias.
    /// Color-grade <c>sharpen</c> is preserved and stacked with the enhance bias.
    /// </summary>
    public void ApplyVideoEnhance(VideoEnhanceMode mode)
    {
        var p = VideoEnhanceProfiles.For(mode);
        _enhanceSharpenBias = p.SharpenBias;
        SetProperty("scale", p.Scale);
        SetProperty("cscale", p.CScale);
        SetProperty("dscale", p.DScale);
        SetProperty("deband", p.Deband);
        SetProperty("deband-iterations", p.DebandIterations);
        SetProperty("deband-threshold", p.DebandThreshold);
        SetProperty("deband-range", p.DebandRange);
        SetProperty("deband-grain", p.DebandGrain);
        SetProperty("sigmoid-upscaling", p.SigmoidUpscaling);
        SetProperty("correct-downscaling", p.CorrectDownscaling);
        SetProperty("linear-downscaling", p.LinearDownscaling);
        SetProperty("scale-antiring", p.ScaleAntiring);
        SetProperty("cscale-antiring", p.CScaleAntiring);
        SetProperty("scale-blur", p.ScaleBlur);
        SetProperty("dither-depth", p.DitherDepth);
        ApplyCombinedSharpen();

        var shaders = VideoEnhanceShaders.ShaderPathsFor(mode)
            .Where(File.Exists)
            .ToArray();
        // Absolute paths — mpv resolves relative to cwd, which is the mpv.exe folder.
        SetProperty("glsl-shaders", shaders);
        Log?.Invoke(
            "画质增强 · " + VideoEnhanceModes.ToSetting(mode)
            + (shaders.Length > 0 ? " · glsl=" + Path.GetFileName(shaders[0]) : " · glsl=off"));
    }

    /// <summary>
    /// mpv equalizer + sharpen; shadows/highlights/temperature go through vf (merged with LUT).
    /// Equalizer/sharpen are cheap property writes; vf/hwdec only rebuild when filter knobs change.
    /// </summary>
    public void ApplyColorGrade(ColorGradeParams parameters)
    {
        parameters.Normalize();
        _colorSharpness = parameters.Sharpness;
        SetProperty("brightness", parameters.Brightness);
        SetProperty("contrast", parameters.Contrast);
        SetProperty("saturation", parameters.Saturation);
        SetProperty("gamma", parameters.Gamma);
        SetProperty("hue", parameters.Hue);
        ApplyCombinedSharpen();

        // Rebuilding vf / flipping hwdec every slider tick stutters playback badly.
        if (!_vfNeedsRebuild
            && _shadows == parameters.Shadows
            && _highlights == parameters.Highlights
            && _temperature == parameters.Temperature)
            return;

        _shadows = parameters.Shadows;
        _highlights = parameters.Highlights;
        _temperature = parameters.Temperature;
        ApplyHwDec();
        RebuildVideoFilters();
    }

    /// <summary>Stack color-grade sharpen with enhance bias; clamp to mpv's useful range.</summary>
    private void ApplyCombinedSharpen()
    {
        var combined = ColorGradeParams.ToMpvSharpen(_colorSharpness) + _enhanceSharpenBias;
        if (combined > 2.5) combined = 2.5;
        if (combined < -2.5) combined = -2.5;
        SetProperty("sharpen", combined);
    }

    /// <summary>
    /// Apply or clear a 3D LUT via mpv <c>lut3d</c> video filter (.cube / .3dl / hald image).
    /// FFmpeg filters need system-memory frames, so hardware decode switches to a
    /// <c>*-copy</c> / <c>auto-copy</c> mode while a LUT or shadows filter is active.
    /// </summary>
    public bool ApplyLut3d(string? lutPath)
    {
        if (string.IsNullOrWhiteSpace(lutPath) || !File.Exists(lutPath))
        {
            _activeLutPath = null;
            ApplyHwDec();
            return RebuildVideoFilters();
        }

        string full;
        try { full = Path.GetFullPath(lutPath); }
        catch
        {
            _activeLutPath = null;
            ApplyHwDec();
            RebuildVideoFilters();
            return false;
        }

        _activeLutPath = full;
        ApplyHwDec();
        var ok = RebuildVideoFilters();
        if (!ok)
            Log?.Invoke("LUT vf 下发失败 · " + full);
        else
            Log?.Invoke("LUT · " + Path.GetFileName(full) + " · hwdec=" + HwDecForFilters(_hwDecPreference));
        return ok;
    }

    private bool NeedsFilterHwDec
        => !string.IsNullOrWhiteSpace(_activeLutPath)
           || _shadows != 0
           || _highlights != 0
           || _temperature != 0;

    private void ApplyHwDec()
    {
        var hw = NeedsFilterHwDec
            ? HwDecForFilters(_hwDecPreference)
            : _hwDecPreference;
        if (string.Equals(_appliedHwDec, hw, StringComparison.Ordinal))
            return;
        _appliedHwDec = hw;
        SetProperty("hwdec", hw);
    }

    /// <summary>
    /// Map preferred hwdec to a copy-back variant so CPU video filters can run.
    /// </summary>
    private static string HwDecForFilters(string preferred) => preferred switch
    {
        "no" => "no",
        "d3d11va" => "d3d11va-copy",
        "dxva2" => "dxva2-copy",
        "nvdec" => "nvdec-copy",
        _ => "auto-copy",
    };

    private bool RebuildVideoFilters()
    {
        var filters = new List<object>();
        if (_shadows != 0 || _highlights != 0)
            filters.Add(BuildLevelsFilter(_shadows, _highlights));
        if (_temperature != 0)
            filters.Add(BuildTemperatureFilter(_temperature));
        if (!string.IsNullOrWhiteSpace(_activeLutPath))
            filters.Add(BuildLutFilter(_activeLutPath));
        var ok = TryCommand("set_property", "vf", filters.ToArray());
        if (ok)
            _vfNeedsRebuild = false;
        return ok;
    }

    private static Dictionary<string, object> BuildLutFilter(string fullPath) => new()
    {
        ["name"] = "lut3d",
        // mpv IPC filter params must be strings (JSON numbers → "unsupported format").
        ["params"] = new Dictionary<string, object>
        {
            ["file"] = fullPath,
            ["interp"] = "tetrahedral",
        },
    };

    /// <summary>
    /// Shadows: positive lifts dark tones; negative crushes.
    /// Highlights: positive lifts brights; negative recovers/crushes.
    /// Uses FFmpeg <c>colorlevels</c>. Param values must be strings for mpv IPC.
    /// </summary>
    private static Dictionary<string, object> BuildLevelsFilter(int shadows, int highlights)
    {
        static string F(double v) => v.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
        static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;

        double rimin = 0, gimin = 0, bimin = 0;
        double rimax = 1, gimax = 1, bimax = 1;
        double romin = 0, gomin = 0, bomin = 0;
        double romax = 1, gomax = 1, bomax = 1;

        if (shadows > 0)
        {
            var t = shadows / 100.0;
            var lift = t * 0.32;
            var white = 1.0 - t * 0.28;
            romin = gomin = bomin = lift;
            rimax = gimax = bimax = white;
        }
        else if (shadows < 0)
        {
            var crush = Math.Abs(shadows) / 100.0 * 0.28;
            rimin = gimin = bimin = crush;
        }

        if (highlights > 0)
        {
            // Lift brights: pull input white inward.
            var t = highlights / 100.0;
            rimax = gimax = bimax = Clamp01(Math.Min(rimax, 1.0 - t * 0.26));
        }
        else if (highlights < 0)
        {
            // Crush / recover: lower output white.
            var t = Math.Abs(highlights) / 100.0;
            romax = gomax = bomax = Clamp01(1.0 - t * 0.34);
        }

        return new Dictionary<string, object>
        {
            ["name"] = "colorlevels",
            ["params"] = new Dictionary<string, object>
            {
                ["rimin"] = F(rimin),
                ["gimin"] = F(gimin),
                ["bimin"] = F(bimin),
                ["rimax"] = F(rimax),
                ["gimax"] = F(gimax),
                ["bimax"] = F(bimax),
                ["romin"] = F(romin),
                ["gomin"] = F(gomin),
                ["bomin"] = F(bomin),
                ["romax"] = F(romax),
                ["gomax"] = F(gomax),
                ["bomax"] = F(bomax),
                ["preserve"] = "lum",
            },
        };
    }

    /// <summary>Warm (+) / cool (−) via FFmpeg <c>colorbalance</c> on shadows/mids/highs.</summary>
    private static Dictionary<string, object> BuildTemperatureFilter(int temperature)
    {
        static string F(double v) => v.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
        var t = Math.Clamp(temperature, -100, 100) / 100.0;
        var shadow = t * 0.16;
        var mid = t * 0.22;
        var high = t * 0.14;
        return new Dictionary<string, object>
        {
            ["name"] = "colorbalance",
            ["params"] = new Dictionary<string, object>
            {
                ["rs"] = F(shadow),
                ["gs"] = "0",
                ["bs"] = F(-shadow),
                ["rm"] = F(mid),
                ["gm"] = "0",
                ["bm"] = F(-mid),
                ["rh"] = F(high),
                ["gh"] = "0",
                ["bh"] = F(-high),
            },
        };
    }

    /// <summary>
    /// Live embed argv — mirror standalone <c>mpv --referrer=… URL</c> + Covers embed essentials only.
    /// No idle / network-timeout / log-file / lavf-o (those diverge from plain mpv and caused stalls).
    /// </summary>
    private static IEnumerable<string> BuildLiveEmbedArgs(IntPtr hwnd, string ipc, AppSettings settings)
    {
        // Exact Covers Download electron/mpv-launch.js buildMpvArgs (minus video-margin for HTML chrome).
        var hw = ResolveStartupHwDec(settings);
        if (hw == "auto")
            hw = "d3d11va-auto";

        yield return "--no-terminal";
        yield return "--force-window=immediate";
        yield return "--keep-open=yes";
        yield return "--osc=no";
        yield return "--osd-bar=no";
        yield return "--input-default-bindings=no";
        yield return "--input-vo-keyboard=no";
        yield return "--border=no";
        yield return "--title=";
        yield return "--cache=yes";
        yield return "--demuxer-readahead-secs=60";
        yield return "--hr-seek=no";
        yield return "--vo=gpu";
        yield return "--gpu-context=d3d11";
        foreach (var pin in DiscreteD3d11AdapterArgs())
            yield return pin;
        yield return $"--hwdec={hw}";
        yield return $"--wid={hwnd.ToInt64()}";
        yield return $"--input-ipc-server={ipc}";
        yield return "--volume-max=130";
        yield return $"--volume={Math.Clamp(settings.Volume, 0, 130)}";
        if (settings.Muted)
            yield return "--mute=yes";
    }

    private static IEnumerable<string> BuildStartupArgs(
        IntPtr hwnd,
        string ipc,
        AppSettings settings,
        bool idle = true,
        bool liveHls = false)
    {
        var font = string.IsNullOrWhiteSpace(settings.SubFont) ? "Microsoft YaHei" : settings.SubFont.Trim();
        var size = Math.Clamp(settings.SubFontSize, 16, 96);
        var border = Math.Clamp(settings.SubBorderSize, 0, 8);
        var margin = Math.Clamp(settings.SubMarginY, 0, 200);
        var hw = ResolveStartupHwDec(settings);
        yield return $"--wid={hwnd.ToInt64()}";
        yield return "--no-border";
        yield return "--no-osc";
        yield return "--no-input-default-bindings";
        yield return "--input-vo-keyboard=no";
        yield return "--keep-open=yes";
        if (idle)
            yield return "--idle=yes";
        yield return "--force-window=immediate";
        yield return "--cache=yes";
        yield return $"--hwdec={hw}";
        yield return "--vo=gpu";
        yield return "--gpu-context=d3d11";
        foreach (var pin in DiscreteD3d11AdapterArgs())
            yield return pin;
        yield return "--ytdl=no";
        yield return "--volume-max=130";
        yield return $"--volume={Math.Clamp(settings.Volume, 0, 130)}";
        if (settings.Muted)
            yield return "--mute=yes";
        yield return "--sub-auto=no";
        yield return "--sub-codepage=utf-8";
        yield return $"--sub-font={font}";
        yield return $"--sub-font-size={size}";
        yield return settings.SubBold ? "--sub-bold=yes" : "--sub-bold=no";
        yield return $"--sub-border-size={border}";
        yield return $"--sub-margin-y={margin}";
        yield return $"--sub-delay={settings.SubDelaySec}";
        yield return "--sub-color=1/1/1/1";
        yield return $"--osd-font={font}";
        yield return "--osd-font-size=32";
        yield return "--osd-level=1";
        yield return "--msg-level=all=warn";
        yield return "--network-timeout=15";
        yield return $"--input-ipc-server={ipc}";
        foreach (var fitArg in VideoFitArgs(settings.VideoFit))
            yield return fitArg;
    }

    private void ApplyVideoFit(string? fit)
    {
        switch ((fit ?? "window").Trim().ToLowerInvariant())
        {
            case "cover":
                SetProperty("keepaspect", true);
                SetProperty("panscan", 1.0);
                break;
            case "stretch":
                SetProperty("keepaspect", false);
                SetProperty("panscan", 0.0);
                break;
            default:
                // window / contain：画面保持比例；window 另由主窗口按视频尺寸调整
                SetProperty("keepaspect", true);
                SetProperty("panscan", 0.0);
                break;
        }
    }

    private static IEnumerable<string> VideoFitArgs(string? fit)
    {
        switch ((fit ?? "window").Trim().ToLowerInvariant())
        {
            case "cover":
                yield return "--keepaspect=yes";
                yield return "--panscan=1.0";
                break;
            case "stretch":
                yield return "--keepaspect=no";
                yield return "--panscan=0";
                break;
            default:
                yield return "--keepaspect=yes";
                yield return "--panscan=0";
                break;
        }
    }

    /// <summary>
    /// On hybrid Intel+discrete laptops, Windows often binds mpv's D3D11 device to the iGPU.
    /// Pin rendering (and D3D11VA) to the discrete adapter so it does not share igfx with QSV encode.
    /// </summary>
    private static IEnumerable<string> DiscreteD3d11AdapterArgs()
    {
        var name = GpuAdapterProbe.PreferredMpvD3d11Adapter();
        if (string.IsNullOrWhiteSpace(name))
            yield break;
        yield return "--d3d11-adapter=" + name;
    }

    private static string NormalizeHwDec(string? raw)
    {
        var key = (raw ?? "auto").Trim().ToLowerInvariant();
        return key switch
        {
            "no" or "off" or "关闭" => "no",
            "d3d11va" => "d3d11va",
            "dxva2" => "dxva2",
            "nvdec" or "cuda" => "nvdec",
            _ => "auto",
        };
    }

    private static string ResolveStartupHwDec(AppSettings settings)
    {
        var hw = NormalizeHwDec(settings.HwDec);
        var needsCopy = settings.GetColorGrade().NeedsVideoFilter;
        try
        {
            if (!string.IsNullOrWhiteSpace(settings.LutPath) && File.Exists(settings.LutPath))
                needsCopy = true;
        }
        catch
        {
            // ignore bad path
        }

        return needsCopy ? HwDecForFilters(hw) : hw;
    }

    private void SetProperty(string name, object value)
        => TryCommand("set_property", name, value);

    public void ShowOsd(string text, int durationMs = 1200)
        => TryCommand("show-text", text, durationMs);

    /// <summary>Low-rate property read (live mode polls time-pos instead of observe_property).</summary>
    public async Task<double?> GetDoubleAsync(string property, int timeoutMs = 900)
    {
        if (_writer is null || IsProcessExited(_process))
            return null;

        var id = Interlocked.Increment(ref _requestId);
        var tcs = new TaskCompletionSource<double?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingDoubles[id] = tcs;
        var payload = JsonSerializer.Serialize(new
        {
            command = new object[] { "get_property", property },
            request_id = id,
        });

        try
        {
            if (!TryWritePayload(payload))
            {
                _pendingDoubles.TryRemove(id, out _);
                return null;
            }

            using var cts = new CancellationTokenSource(timeoutMs);
            await using var reg = cts.Token.Register(() => tcs.TrySetResult(null));
            return await tcs.Task.ConfigureAwait(false);
        }
        catch
        {
            _pendingDoubles.TryRemove(id, out _);
            return null;
        }
    }

    public bool LiveLightIpc => _liveLightIpc;

    /// <summary>Ping mpv IPC; kill the process if it does not answer.</summary>
    public async Task<bool> EnsureResponsiveAsync()
    {
        if (_process is null || IsProcessExited(_process))
        {
            CleanupAfterProcessExit();
            _ipcFailed = false;
            return false;
        }

        if (_ipcFailed)
        {
            Log?.Invoke("mpv IPC 故障，强制结束进程");
            HardStop();
            return false;
        }

        if (await TryPingAsync().ConfigureAwait(false))
            return true;

        Log?.Invoke("mpv 无响应，强制结束进程");
        HardStop();
        return false;
    }

    /// <summary>Kill a hung-but-alive mpv so the next <see cref="StartAsync"/> can succeed.</summary>
    public void RecoverIfUnresponsive()
    {
        if (_process is null && _writer is null)
            return;

        if (IsProcessExited(_process))
        {
            CleanupAfterProcessExit();
            _ipcFailed = false;
            return;
        }

        if (!_ipcFailed)
            return;

        Log?.Invoke("mpv 无响应，正在重启播放组件");
        HardStop();
    }

    public void Dispose() => Stop();

    public void Stop()
    {
        TryCommand("set_property", "stream-record", "");
        ClearRecordingState();
        if (!_ipcFailed)
            TryCommand("quit");
        if (!_ipcFailed)
        {
            try
            {
                var proc = _process;
                if (IsProcessAlive(proc))
                    proc!.WaitForExit(ChildProcessLifetime.MpvQuitWaitMs);
            }
            catch { /* ignore */ }
        }

        HardStop();
    }

    private void HardStop()
    {
        FailAllPending();
        ForceTerminateProcess();
        CleanupAfterProcessExit();
        _ipcFailed = false;
    }

    private void FailAllPending()
    {
        foreach (var id in _pendingRequests.Keys)
        {
            if (_pendingRequests.TryRemove(id, out var tcs))
                tcs.TrySetResult(false);
        }

        foreach (var id in _pendingDoubles.Keys)
        {
            if (_pendingDoubles.TryRemove(id, out var tcs))
                tcs.TrySetResult(null);
        }
    }

    private async Task<bool> TryPingAsync()
    {
        if (_writer is null || IsProcessExited(_process))
            return false;

        var id = Interlocked.Increment(ref _requestId);
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingRequests[id] = tcs;
        var payload = JsonSerializer.Serialize(new
        {
            command = new object[] { "get_property", "idle-active" },
            request_id = id,
        });

        try
        {
            if (!TryWritePayload(payload))
            {
                _pendingRequests.TryRemove(id, out _);
                return false;
            }

            using var cts = new CancellationTokenSource(IpcPingTimeoutMs);
            await using var reg = cts.Token.Register(() => tcs.TrySetResult(false));
            return await tcs.Task.ConfigureAwait(false);
        }
        catch
        {
            _pendingRequests.TryRemove(id, out _);
            return false;
        }
    }

    private void ForceTerminateProcess()
    {
        try
        {
            if (IsProcessAlive(_process))
                ChildProcessLifetime.Stop(ref _process, waitMs: 2000);
        }
        catch { /* ignore */ }
        _process = null;
    }

    private void CleanupAfterProcessExit()
    {
        _appliedHwDec = null;
        _vfNeedsRebuild = true;
        _readerCts?.Cancel();
        try { _writer?.Dispose(); } catch { /* ignore */ }
        try { _pipe?.Dispose(); } catch { /* ignore */ }
        _writer = null;
        _pipe = null;
        _readerCts?.Dispose();
        _readerCts = null;
        _currentSub = null;
    }

    private async Task ConnectPipeAsync(CancellationToken ct)
    {
        var deadline = DateTime.UtcNow.AddSeconds(8);
        Exception? last = null;
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var pipe = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                await pipe.ConnectAsync(400, ct).ConfigureAwait(false);
                pipe.ReadMode = PipeTransmissionMode.Byte;
                _pipe = pipe;
                _writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, leaveOpen: true)
                {
                    AutoFlush = true,
                    NewLine = "\n",
                };
                _readerCts = new CancellationTokenSource();
                _ = Task.Run(() => ReadLoop(_readerCts.Token));
                return;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                last = ex;
                await Task.Delay(80, ct).ConfigureAwait(false);
            }
        }

        throw new TimeoutException("无法连接 mpv IPC：" + last?.Message);
    }

    private void Observe(string name, int id) => Command("observe_property", id, name);

    private void Command(params object[] args) => TryCommand(args);

    private bool TryCommand(params object[] args)
    {
        if (_writer is null) return false;
        var id = Interlocked.Increment(ref _requestId);
        var payload = JsonSerializer.Serialize(new { command = args, request_id = id });
        return TryWritePayload(payload);
    }

    private bool TryWritePayload(string payload)
    {
        if (_writer is null) return false;
        var writer = _writer;
        if (!Monitor.TryEnter(writer, IpcWriteTimeoutMs))
        {
            Log?.Invoke("mpv IPC 写入超时");
            _ipcFailed = true;
            return false;
        }

        try
        {
            writer.WriteLine(payload);
            return true;
        }
        catch (Exception ex)
        {
            Log?.Invoke("mpv IPC: " + ex.Message);
            _ipcFailed = true;
            return false;
        }
        finally
        {
            Monitor.Exit(writer);
        }
    }

    private async Task ReadLoop(CancellationToken ct)
    {
        if (_pipe is null) return;
        using var reader = new StreamReader(_pipe, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, 4096, leaveOpen: true);
        while (!ct.IsCancellationRequested)
        {
            string? line;
            try { line = await reader.ReadLineAsync(ct).ConfigureAwait(false); }
            catch { break; }
            if (line is null) break;
            if (string.IsNullOrWhiteSpace(line)) continue;
            try { HandleLine(line); }
            catch { /* ignore malformed */ }
        }
    }

    private void HandleLine(string line)
    {
        _lastEventUtc = DateTime.UtcNow;
        using var doc = JsonDocument.Parse(line);
        var root = doc.RootElement;

        if (root.TryGetProperty("request_id", out var ridEl) && ridEl.TryGetInt32(out var reqId))
        {
            var ok = root.TryGetProperty("error", out var err) && err.GetString() == "success";
            if (_pendingDoubles.TryRemove(reqId, out var doubleTcs))
            {
                double? value = null;
                if (ok && root.TryGetProperty("data", out var dataEl) && dataEl.ValueKind == JsonValueKind.Number)
                    value = dataEl.GetDouble();
                doubleTcs.TrySetResult(value);
            }

            if (_pendingRequests.TryRemove(reqId, out var tcs))
                tcs.TrySetResult(ok);

            if (!root.TryGetProperty("event", out _))
                return;
        }

        if (!root.TryGetProperty("event", out var ev)) return;
        if (ev.GetString() != "property-change") return;
        if (!root.TryGetProperty("name", out var nameEl)) return;
        var name = nameEl.GetString();
        if (!root.TryGetProperty("data", out var data)) return;
        switch (name)
        {
            case "time-pos" when data.ValueKind == JsonValueKind.Number:
                TimeChanged?.Invoke(data.GetDouble());
                break;
            case "duration" when data.ValueKind == JsonValueKind.Number:
                DurationChanged?.Invoke(data.GetDouble());
                break;
            case "pause":
                PauseChanged?.Invoke(IsTruthy(data));
                break;
            case "volume" when data.ValueKind == JsonValueKind.Number:
                _volume = (int)Math.Round(data.GetDouble());
                VolumeChanged?.Invoke(_volume);
                break;
            case "mute":
                _muted = IsTruthy(data);
                MuteChanged?.Invoke(_muted);
                break;
            case "speed" when data.ValueKind == JsonValueKind.Number:
                _speed = data.GetDouble();
                SpeedChanged?.Invoke(_speed);
                break;
            case "eof-reached":
                EofReached?.Invoke(IsTruthy(data));
                break;
            case "width" when data.ValueKind == JsonValueKind.Number:
                UpdateVideoSize((int)Math.Round(data.GetDouble()), _videoHeight);
                break;
            case "height" when data.ValueKind == JsonValueKind.Number:
                UpdateVideoSize(_videoWidth, (int)Math.Round(data.GetDouble()));
                break;
            case "paused-for-cache":
                _pausedForCache = IsTruthy(data);
                NotifyBufferingChanged();
                break;
            case "cache-buffering-state" when data.ValueKind == JsonValueKind.Number:
                _cacheBufferingPercent = data.GetDouble();
                if (IsBuffering)
                    NotifyBufferingChanged();
                break;
            case "demuxer-cache-state" when data.ValueKind == JsonValueKind.Object:
                _demuxerUnderrun = data.TryGetProperty("underrun", out var underrun) && IsTruthy(underrun);
                NotifyBufferingChanged();
                break;
        }
    }

    private void ResetBufferingState()
    {
        _pausedForCache = false;
        _cacheBufferingPercent = 0;
        _demuxerUnderrun = false;
    }

    private void NotifyBufferingChanged()
        => BufferingChanged?.Invoke(IsBuffering, _cacheBufferingPercent);

    private void UpdateVideoSize(int width, int height)
    {
        width = Math.Max(0, width);
        height = Math.Max(0, height);
        if (width == _videoWidth && height == _videoHeight) return;
        _videoWidth = width;
        _videoHeight = height;
        if (width > 0 && height > 0)
            VideoSizeChanged?.Invoke(width, height);
    }

    private static bool IsTruthy(JsonElement data)
        => data.ValueKind == JsonValueKind.True
           || (data.ValueKind == JsonValueKind.String && data.GetString() is "true" or "yes" or "1");

    /// <summary>
    /// <see cref="Process.HasExited"/> throws when the process was never started or the handle was closed.
    /// </summary>
    private static bool IsProcessAlive(Process? process)
    {
        if (process is null) return false;
        try { return !process.HasExited; }
        catch (InvalidOperationException) { return false; }
    }

    private static bool IsProcessExited(Process? process)
    {
        if (process is null) return true;
        try { return process.HasExited; }
        catch (InvalidOperationException) { return true; }
    }
}
