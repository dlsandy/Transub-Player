using System.Windows.Threading;
using TransubPlayer.Core.Libmpv;
using TransubPlayer.Localization;
using TransubPlayer.Services.Libmpv;

namespace TransubPlayer.Services;

/// <summary>In-process libmpv playback (D3D11 render). Keeps the PreviewController-facing API.</summary>
internal sealed class MpvPlayer : IDisposable
{
    private LibmpvCore? _core;
    private MpvD3d11Renderer? _renderer;
    private string? _dllPath;
    private string? _currentSub;
    private string? _activeLutPath;
    private int _lutStrength = 100;
    private int _shadows;
    private int _highlights;
    private int _temperature;
    private int _colorSharpness;
    private double _enhanceSharpenBias;
    private VideoEnhanceMode _enhanceMode = VideoEnhanceMode.Off;
    private VideoEnhanceContentKind _enhanceContent = VideoEnhanceContentKind.General;
    private bool? _enhanceUpscalingApplied;
    /// <summary>Fingerprint of last applied enhance bag — skip redundant mpv property storms.</summary>
    private string? _enhanceAppliedKey;
    private bool _enhanceShadersActive;
    private bool _rtxVsrWanted;
    /// <summary>Last VSR decision key — avoid log / vf spam on resize storms.</summary>
    private string? _rtxVsrAppliedKey;
    private int _adaptRtxVsrQueued;
    private int _adaptRtxVsrAfterSeekQueued;
    private int _panelWidth;
    private int _panelHeight;
    private int _adaptEnhanceQueued;
    private int _adaptEnhanceAfterSeekQueued;
    private long _seekQuietUntilTicks;
    private string? _appliedHwDec;
    private bool _vfNeedsRebuild = true;
    private string _hwDecPreference = "auto";
    private int _volume = 50;
    private bool _muted;
    private double _speed = 1.0;
    private bool _subVisible = true;
    private int _videoWidth;
    private int _videoHeight;
    private bool _liveLightIpc;
    private bool _pausedForCache;
    private double _cacheBufferingPercent;
    private bool _demuxerUnderrun;
    private Dispatcher? _dispatcher;
    private double _lastEmittedTime = double.NaN;
    private long _lastTimeEmitTicks;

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

    public bool IsRunning => _core?.IsAlive == true;
    /// <summary>Compat: formerly IPC pipe failure; now true when core is unexpectedly gone.</summary>
    public bool IpcFailed => _core is not null && !_core.IsAlive;
    public int Volume => _volume;
    public bool Muted => _muted;
    public double Speed => _speed;
    public bool SubVisible => _subVisible;
    public bool IsBuffering => _pausedForCache || _demuxerUnderrun;
    public double BufferingPercent => _cacheBufferingPercent;
    public bool LiveLightIpc => _liveLightIpc;

    public void Start(string mpvPath, IntPtr hwnd, AppSettings? settings = null)
        => StartAsync(mpvPath, hwnd, settings).GetAwaiter().GetResult();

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
        _volume = Math.Clamp(settings.Volume, 0, 130);
        _muted = settings.Muted;
        _speed = settings.Speed > 0 ? settings.Speed : 1.0;
        _hwDecPreference = NormalizeHwDec(settings.HwDec);
        _rtxVsrWanted = settings.RtxVsrEnabled;
        _rtxVsrAppliedKey = null;
        _dllPath = mpvPath;
        _dispatcher = Dispatcher.CurrentDispatcher;

        var hasInitial = !string.IsNullOrWhiteSpace(initialMedia);
        var isLiveHls = hasInitial && ReleaseFeatures.LivePlayback.NeedsLiveLightIpc(initialMedia);
        _liveLightIpc = isLiveHls;

        var d3dAdapter = GpuAdapterProbe.PreferredMpvD3d11Adapter();
        if (!string.IsNullOrWhiteSpace(d3dAdapter))
            Log?.Invoke("mpv d3d11-adapter=" + d3dAdapter + " · " + GpuAdapterProbe.DescribeForLog());

        var core = new LibmpvCore();
        core.OnProperty = OnCoreProperty;
        // Prefer eof-reached property (below) over END_FILE — avoids double EofReached fires.
        core.OnShutdown = () => Log?.Invoke("libmpv shutdown");
        core.OnWakeup = () => ScheduleDrain(core);

        MpvD3d11Renderer? renderer = null;
        try
        {
            core.Create(mpvPath, forRender: true);
            ApplyStartupOptions(core, settings, isLiveHls);
            if (httpHeaders is not null && httpHeaders.Count > 0)
                ApplyHttpHeaderOptions(core, httpHeaders);

            core.Initialize();
            // Custom headers need change-list after initialize (CLI -append is not a client option).
            if (httpHeaders is not null && httpHeaders.Count > 0)
                ApplyHttpHeadersAfterInit(core, httpHeaders);

            renderer = new MpvD3d11Renderer();
            renderer.Attach(core, hwnd, _dispatcher!);
        }
        catch
        {
            renderer?.Dispose();
            core.Dispose();
            throw;
        }

        _core = core;
        _renderer = renderer;
        var panel = renderer.PanelSize;
        _panelWidth = panel.Width;
        _panelHeight = panel.Height;
        renderer.PanelSizeChanged += OnPanelSizeChanged;
        Log?.Invoke("libmpv · " + (LibMpvNative.LibraryPath ?? mpvPath));

        if (!isLiveHls)
        {
            core.Observe("time-pos", 1, LibMpvNative.MpvFormatDouble);
            core.Observe("duration", 2, LibMpvNative.MpvFormatDouble);
            core.Observe("pause", 3, LibMpvNative.MpvFormatFlag);
            core.Observe("volume", 4, LibMpvNative.MpvFormatDouble);
            core.Observe("mute", 5, LibMpvNative.MpvFormatFlag);
            core.Observe("speed", 6, LibMpvNative.MpvFormatDouble);
            core.Observe("eof-reached", 7, LibMpvNative.MpvFormatFlag);
            core.Observe("width", 8, LibMpvNative.MpvFormatInt64);
            core.Observe("height", 9, LibMpvNative.MpvFormatInt64);
            core.Observe("paused-for-cache", 10, LibMpvNative.MpvFormatFlag);
            core.Observe("cache-buffering-state", 11, LibMpvNative.MpvFormatDouble);
            core.SetProperty("pause", true);
        }

        // Prime the event queue so initial duration/size are not stuck waiting for a later wakeup.
        ScheduleDrain(core);

        if (hasInitial)
        {
            if (!LoadFile(initialMedia!, autoPlay, httpHeaders))
            {
                Stop();
                throw new InvalidOperationException("无法加载媒体。");
            }
        }

        await Task.CompletedTask.ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
    }

    public bool LoadFile(
        string mediaPath,
        bool autoPlay = true,
        IReadOnlyDictionary<string, string>? httpHeaders = null,
        string? osdText = null,
        string? subtitlePath = null)
    {
        if (_core is null || !_core.IsAlive)
            return false;

        _currentSub = null;
        _videoWidth = 0;
        _videoHeight = 0;
        ResetBufferingState();
        SetHttpHeaders(httpHeaders);
        if (MediaSourceHelper.IsNonLocalMedia(mediaPath))
            ApplyStreamDemuxerOptions(mediaPath);
        else
            ApplyLocalPlaybackOptions(mediaPath);

        var loadedWithSub = false;
        if (!string.IsNullOrWhiteSpace(subtitlePath) && File.Exists(subtitlePath))
        {
            // Current libmpv: loadfile <url> [<flags> [<options>]] — no playlist-index slot.
            var subOpt = "sub-file=\"" + subtitlePath.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
            loadedWithSub = _core.TryCommand("loadfile", mediaPath, "replace", subOpt);
            if (loadedWithSub)
                _currentSub = subtitlePath;
        }

        if (!loadedWithSub && !_core.TryCommand("loadfile", mediaPath, "replace"))
        {
            Log?.Invoke("libmpv loadfile 失败");
            return false;
        }

        SetPause(!autoPlay);
        ShowOsd(osdText ?? MediaSourceHelper.DisplayName(mediaPath));
        return true;
    }

    public void SetHttpHeaders(IReadOnlyDictionary<string, string>? headers)
    {
        if (_core is null) return;
        if (headers is null || headers.Count == 0)
        {
            _core.TryCommand("change-list", "http-header-fields", "clr");
            _core.SetProperty("referrer", "");
            return;
        }

        if (headers.TryGetValue("Referer", out var referer) && !string.IsNullOrWhiteSpace(referer))
            _core.SetProperty("referrer", referer.Trim());
        if (headers.TryGetValue("User-Agent", out var ua) && !string.IsNullOrWhiteSpace(ua))
            _core.SetProperty("user-agent", ua.Trim());

        _core.TryCommand("change-list", "http-header-fields", "clr");
        foreach (var kv in headers)
        {
            if (string.IsNullOrWhiteSpace(kv.Key) || string.IsNullOrWhiteSpace(kv.Value))
                continue;
            _core.TryCommand("change-list", "http-header-fields", "append", $"{kv.Key}: {kv.Value.Trim()}");
        }
    }

    public void SetPause(bool pause) => _core?.SetProperty("pause", pause);

    public void TogglePause() => _core?.Command("cycle", "pause");

    public void ReplayFromStart()
    {
        _core?.Command("seek", "0", "absolute");
        SetPause(false);
    }

    public void Seek(double seconds)
        => _core?.SetProperty("time-pos", seconds);

    public void SeekRelative(double delta)
        => _core?.Command("seek", delta.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture), "relative");

    public void SeekPercent(double percent)
        => _core?.Command("seek", Math.Clamp(percent, 0, 100).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture), "absolute-percent");

    public void StopPlayback() => _core?.Command("stop");

    public void FrameStep(bool forward = true)
        => _core?.Command(forward ? "frame-step" : "frame-back-step");

    public void SetVolume(int volume)
    {
        _volume = Math.Clamp(volume, 0, 130);
        _core?.SetProperty("volume", (double)_volume);
        VolumeChanged?.Invoke(_volume);
    }

    public void AdjustVolume(int delta) => SetVolume(_volume + delta);

    public void SetMute(bool mute)
    {
        _muted = mute;
        _core?.SetProperty("mute", mute);
        MuteChanged?.Invoke(_muted);
    }

    public void ToggleMute() => SetMute(!_muted);

    public void SetSpeed(double speed)
    {
        _speed = speed <= 0 ? 1.0 : Math.Clamp(speed, 0.25, 4.0);
        _core?.SetProperty("speed", _speed);
        SpeedChanged?.Invoke(_speed);
    }

    public void CycleSpeed()
    {
        var steps = new[] { 0.5, 0.75, 1.0, 1.25, 1.5, 2.0 };
        var i = Array.FindIndex(steps, s => Math.Abs(s - _speed) < 0.01);
        SetSpeed(steps[(i + 1) % steps.Length]);
    }

    public void ResetSpeed() => SetSpeed(1.0);

    public void ClearSubtitle()
    {
        _core?.Command("sub-remove");
        _currentSub = null;
    }

    public void SetSubtitle(string? path, bool reloadIfSame = true)
    {
        if (_core is null) return;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return;
        if (string.Equals(_currentSub, path, StringComparison.OrdinalIgnoreCase))
        {
            if (reloadIfSame)
                ReloadSubtitle();
            return;
        }

        _core.Command("sub-remove");
        if (!_core.TryCommand("sub-add", path, "select"))
        {
            Log?.Invoke("mpv sub-add 失败 · " + Path.GetFileName(path));
            return;
        }

        _currentSub = path;
    }

    public void ReloadSubtitle()
    {
        if (_core is null || string.IsNullOrWhiteSpace(_currentSub)) return;
        var path = _currentSub;
        // Prefer in-place reload — remove+add briefly stalls the VO and reads as a hitch
        // when ASR/MT flushes rewrite display.srt every few seconds.
        if (_core.TryCommand("sub-reload"))
            return;

        _core.Command("sub-remove");
        if (!_core.TryCommand("sub-add", path, "select"))
        {
            Log?.Invoke("mpv 字幕重载失败 · " + Path.GetFileName(path));
            _currentSub = null;
            return;
        }

        _currentSub = path;
    }

    public void SetSubVisible(bool visible, bool showOsd = true)
    {
        _subVisible = visible;
        _core?.SetProperty("sub-visibility", visible ? "yes" : "no");
        if (showOsd)
            ShowOsd(visible ? Loc.Get("Main.Osd.SubVisibleOn") : Loc.Get("Main.Osd.SubVisibleOff"));
    }

    public void ToggleSubVisible() => SetSubVisible(!_subVisible);

    public string? RecordingPath { get; private set; }
    public string? RecordingFinalPath { get; private set; }
    public DateTime? RecordingStartedUtc { get; private set; }
    public bool IsRecording => !string.IsNullOrWhiteSpace(RecordingPath);

    public TimeSpan RecordingElapsed
        => RecordingStartedUtc is { } start ? DateTime.UtcNow - start : TimeSpan.Zero;

    public async Task StartStreamRecordAsync(string outputPath, CancellationToken ct = default)
    {
        if (!IsRunning)
            throw new InvalidOperationException("mpv 未运行。");
        if (IsRecording)
            throw new InvalidOperationException("已在录制中。");

        var finalPath = StreamRecord.EnsureOutputExtension(outputPath);
        var recordPath = StreamRecord.TempTsPath(finalPath);
        var dir = Path.GetDirectoryName(recordPath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        StreamRecord.TryDelete(recordPath);
        StreamRecord.TryDelete(finalPath);

        _core!.SetProperty("stream-record", recordPath);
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
        if (!string.Equals(recordPath, finalized.Path, StringComparison.OrdinalIgnoreCase))
            await StreamRecord.TryDeleteAsync(recordPath).ConfigureAwait(false);
        return finalized;
    }

    private async Task StopStreamRecordCoreAsync()
    {
        ClearRecordingState();
        try { _core?.SetProperty("stream-record", ""); } catch { /* ignore */ }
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
        _core?.Command("screenshot-to-file", file, "video");
        Log?.Invoke("截图 " + file);
        return file;
    }

    /// <summary>
    /// Quiet video-plane capture for scene-tone analysis (no user log line).
    /// Returns false when mpv is not ready or the file was not written.
    /// </summary>
    public bool TryCaptureVideoFrame(string filePath)
    {
        if (_core is null || string.IsNullOrWhiteSpace(filePath))
            return false;
        try
        {
            var dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);
            try { if (File.Exists(filePath)) File.Delete(filePath); } catch { /* ignore */ }
            // TryCommand: never throw into scene-tone; still synchronous on the libmpv lock.
            if (!_core.TryCommand("screenshot-to-file", filePath, "video"))
                return false;
            return File.Exists(filePath) && new FileInfo(filePath).Length > 64;
        }
        catch
        {
            return false;
        }
    }

    public void SetSubDelay(double seconds)
        => _core?.SetProperty("sub-delay", Math.Clamp(seconds, -30, 30));

    public void ApplySubtitleSettings(AppSettings settings)
    {
        if (_core is null) return;
        var font = string.IsNullOrWhiteSpace(settings.SubFont) ? "Microsoft YaHei" : settings.SubFont.Trim();
        var size = Math.Clamp(settings.SubFontSize, 16, 96);
        var border = Math.Clamp(settings.SubBorderSize, 0, 8);
        var margin = Math.Clamp(settings.SubMarginY, 0, 200);
        _core.SetProperty("sub-font", font);
        _core.SetProperty("sub-font-size", size);
        _core.SetProperty("sub-bold", settings.SubBold);
        _core.SetProperty("sub-border-size", border);
        _core.SetProperty("sub-margin-y", margin);
        SetSubDelay(settings.SubDelaySec);
        _core.SetProperty("osd-font", font);
        ReloadSubtitle();
    }

    public void ApplyPlaybackSettings(AppSettings settings)
    {
        _hwDecPreference = NormalizeHwDec(settings.HwDec);
        _rtxVsrWanted = settings.RtxVsrEnabled;
        _lutStrength = settings.GetLutStrength();
        ApplyHwDec();
        ApplyVideoFit(settings.VideoFit);
        ApplyColorGrade(settings.GetColorGrade());
        ApplyVideoEnhance(settings.GetVideoEnhanceMode());
        // Final pass: VSR may override lavfi vf / hwdec after enhance rebuild.
        RefreshRtxVsr(forceLog: true);
        SetVolume(Math.Clamp(settings.Volume, 0, 130));
        if (settings.Speed > 0)
            SetSpeed(settings.Speed);
    }

    /// <summary>Enable/disable RTX VSR request (driver still controls quality).</summary>
    public void ApplyRtxVsr(bool enabled, bool forceLog = false)
    {
        _rtxVsrWanted = enabled;
        RefreshRtxVsr(forceLog);
    }

    private void RefreshRtxVsr(bool forceLog)
    {
        if (_core is null) return;
        var decision = EvaluateRtxVsr();
        var key = RtxVsrPlanner.DecisionKey(decision);
        // Resize storms: skip vf/hwdec poke when scale / skip reason unchanged.
        if (!forceLog
            && !_vfNeedsRebuild
            && string.Equals(_rtxVsrAppliedKey, key, StringComparison.Ordinal))
            return;

        ApplyHwDec();
        var ok = RebuildVideoFilters(forceRtxLog: forceLog);
        if (!ok)
            Log?.Invoke("RTX VSR · vf 下发失败");
    }

    public void SetVideoEnhanceContent(VideoEnhanceContentKind content)
    {
        if (content == _enhanceContent)
            return;
        _enhanceContent = content;
        if (_enhanceMode != VideoEnhanceMode.Off)
            ApplyVideoEnhance(_enhanceMode, content);
    }

    public void ApplyVideoEnhance(
        VideoEnhanceMode mode,
        VideoEnhanceContentKind? content = null)
    {
        if (_core is null) return;
        if (content is { } c)
            _enhanceContent = c;
        _enhanceMode = mode;

        // Off ignores display scale — avoid chrome show/hide flipping the key and re-poking mpv.
        var upscaling = mode != VideoEnhanceMode.Off && ResolveUpscaling(preferCurrent: true);
        var key = mode == VideoEnhanceMode.Off
            ? "off"
            : $"{VideoEnhanceModes.ToSetting(mode)}|{_enhanceContent}|{(upscaling ? "u" : "n")}";
        if (string.Equals(_enhanceAppliedKey, key, StringComparison.Ordinal))
        {
            _enhanceUpscalingApplied = upscaling;
            return;
        }

        _enhanceUpscalingApplied = upscaling;
        var p = VideoEnhanceProfiles.For(mode, _enhanceContent, upscaling);
        _enhanceSharpenBias = p.SharpenBias;

        // Best-effort VO-side knobs (may be no-ops under vo=libmpv D3D11 render).
        TrySetEnhanceVoProps(p);
        ApplyCombinedSharpen();
        TrySetEnhanceGlsl(mode);

        // Visible path: lavfi unsharp/gradfun on the vf chain (same pipeline as LUT).
        _vfNeedsRebuild = true;
        ApplyHwDec();
        var vfOk = RebuildVideoFilters();

        _enhanceAppliedKey = key;
        Log?.Invoke(
            "画质增强 · " + VideoEnhanceModes.ToSetting(mode)
            + (mode == VideoEnhanceMode.Off
                ? ""
                : " · " + _enhanceContent.ToString().ToLowerInvariant()
                  + (upscaling ? " · upscale" : " · 1:1")
                  + (_enhanceShadersActive ? " · glsl=on" : " · glsl=off")
                  + (vfOk ? " · vf=ok" : " · vf=fail")));
    }

    private void TrySetEnhanceVoProps(VideoEnhanceProfiles.Profile p)
    {
        if (_core is null) return;
        try
        {
            _core.SetProperty("scale", p.Scale);
            _core.SetProperty("cscale", p.CScale);
            _core.SetProperty("dscale", p.DScale);
            _core.SetProperty("deband", p.Deband ? "yes" : "no");
            _core.SetProperty("deband-iterations", p.DebandIterations);
            _core.SetProperty("deband-threshold", p.DebandThreshold);
            _core.SetProperty("deband-range", p.DebandRange);
            _core.SetProperty("deband-grain", p.DebandGrain);
            _core.SetProperty("sigmoid-upscaling", p.SigmoidUpscaling ? "yes" : "no");
            _core.SetProperty("correct-downscaling", p.CorrectDownscaling ? "yes" : "no");
            _core.SetProperty("linear-downscaling", p.LinearDownscaling ? "yes" : "no");
            _core.SetProperty("scale-antiring", p.ScaleAntiring);
            _core.SetProperty("cscale-antiring", p.CScaleAntiring);
            _core.SetProperty("scale-blur", p.ScaleBlur);
            _core.SetProperty("dither-depth", p.DitherDepth);
        }
        catch
        {
            // VO props are optional under libmpv render.
        }
    }

    private void TrySetEnhanceGlsl(VideoEnhanceMode mode)
    {
        if (_core is null) return;
        var shaders = VideoEnhanceShaders.ShaderPathsFor(mode, _enhanceContent)
            .Select(p => Path.GetFullPath(p).Replace('\\', '/'))
            .Where(File.Exists)
            .ToArray();
        if (shaders.Length == 0)
        {
            if (_enhanceShadersActive)
            {
                _core.TryCommand("change-list", "glsl-shaders", "clr");
                _enhanceShadersActive = false;
            }
            return;
        }

        var args = new List<string> { "change-list", "glsl-shaders", "set" };
        args.AddRange(shaders);
        if (_core.TryCommand(args.ToArray()))
            _enhanceShadersActive = true;
        else
        {
            _enhanceShadersActive = false;
            Log?.Invoke("画质增强 · glsl 下发失败（已用 vf 锐化/去带兜底）");
        }
    }

    /// <summary>
    /// Whether the panel is larger than the source. Uses hysteresis so chrome
    /// show/hide on the seek bar does not flip ewa ↔ native every click.
    /// </summary>
    private bool ResolveUpscaling(bool preferCurrent)
    {
        if (_videoWidth <= 0 || _videoHeight <= 0)
            return preferCurrent ? (_enhanceUpscalingApplied ?? true) : true;
        var pw = _panelWidth > 0 ? _panelWidth : _renderer?.PanelSize.Width ?? 0;
        var ph = _panelHeight > 0 ? _panelHeight : _renderer?.PanelSize.Height ?? 0;
        if (pw <= 0 || ph <= 0)
            return preferCurrent ? (_enhanceUpscalingApplied ?? true) : true;

        var ratioW = pw / (double)_videoWidth;
        var ratioH = ph / (double)_videoHeight;
        var maxRatio = Math.Max(ratioW, ratioH);

        // Enter upscale above 1.12×; leave below 1.02×. Dead zone stops chrome flicker.
        if (_enhanceUpscalingApplied == true)
            return maxRatio >= 1.02;
        if (_enhanceUpscalingApplied == false)
            return maxRatio > 1.12;
        return maxRatio > 1.08;
    }

    private void OnPanelSizeChanged(int w, int h)
    {
        _panelWidth = w;
        _panelHeight = h;
        ScheduleAdaptEnhanceScalers();
        ScheduleAdaptRtxVsr();
    }

    private void MaybeAdaptEnhanceAfterVideoSize()
    {
        ScheduleAdaptEnhanceScalers();
        ScheduleAdaptRtxVsr();
    }

    private void ScheduleAdaptRtxVsr()
    {
        if (!_rtxVsrWanted)
            return;
        if (IsSeekQuiet)
        {
            _ = AdaptRtxVsrWhenSeekQuietEndsAsync();
            return;
        }
        if (Interlocked.Exchange(ref _adaptRtxVsrQueued, 1) == 1)
            return;

        var dispatcher = _dispatcher;
        if (dispatcher is null)
        {
            Interlocked.Exchange(ref _adaptRtxVsrQueued, 0);
            try { RefreshRtxVsr(forceLog: false); }
            catch { /* closing */ }
            return;
        }

        try
        {
            dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                Interlocked.Exchange(ref _adaptRtxVsrQueued, 0);
                try
                {
                    if (!_rtxVsrWanted) return;
                    if (IsSeekQuiet)
                    {
                        _ = AdaptRtxVsrWhenSeekQuietEndsAsync();
                        return;
                    }
                    RefreshRtxVsr(forceLog: false);
                }
                catch { /* closing */ }
            });
        }
        catch
        {
            Interlocked.Exchange(ref _adaptRtxVsrQueued, 0);
        }
    }

    private async Task AdaptRtxVsrWhenSeekQuietEndsAsync()
    {
        if (Interlocked.CompareExchange(ref _adaptRtxVsrAfterSeekQueued, 1, 0) != 0)
            return;
        try
        {
            while (IsSeekQuiet)
            {
                var ms = (int)Math.Clamp(
                    TimeSpan.FromTicks(Interlocked.Read(ref _seekQuietUntilTicks) - DateTime.UtcNow.Ticks)
                        .TotalMilliseconds + 40,
                    40,
                    600);
                await Task.Delay(ms).ConfigureAwait(false);
            }

            ScheduleAdaptRtxVsr();
        }
        catch
        {
            // closing / disposed
        }
        finally
        {
            Interlocked.Exchange(ref _adaptRtxVsrAfterSeekQueued, 0);
        }
    }

    /// <summary>Defer enhance scaler adapts while the user is scrubbing (avoids mpv lock fights).</summary>
    public void NoteSeekQuiet(int milliseconds = 1200)
    {
        var until = DateTime.UtcNow.AddMilliseconds(milliseconds).Ticks;
        while (true)
        {
            var cur = Interlocked.Read(ref _seekQuietUntilTicks);
            if (until <= cur) return;
            if (Interlocked.CompareExchange(ref _seekQuietUntilTicks, until, cur) == cur)
                return;
        }
    }

    private bool IsSeekQuiet
        => DateTime.UtcNow.Ticks < Interlocked.Read(ref _seekQuietUntilTicks);

    private void ScheduleAdaptEnhanceScalers()
    {
        if (_enhanceMode == VideoEnhanceMode.Off)
            return;
        if (IsSeekQuiet)
        {
            // Size often arrives during seek-quiet; retry once the quiet window ends.
            _ = AdaptEnhanceWhenSeekQuietEndsAsync();
            return;
        }
        if (_enhanceUpscalingApplied == ResolveUpscaling(preferCurrent: true))
            return;
        // Coalesce resize storms (chrome / FitWindow) into one Background apply.
        if (Interlocked.Exchange(ref _adaptEnhanceQueued, 1) == 1)
            return;

        var dispatcher = _dispatcher;
        if (dispatcher is null)
        {
            Interlocked.Exchange(ref _adaptEnhanceQueued, 0);
            try { ApplyVideoEnhance(_enhanceMode); }
            catch { /* closing */ }
            return;
        }

        try
        {
            dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                Interlocked.Exchange(ref _adaptEnhanceQueued, 0);
                try
                {
                    if (_enhanceMode == VideoEnhanceMode.Off) return;
                    if (IsSeekQuiet)
                    {
                        _ = AdaptEnhanceWhenSeekQuietEndsAsync();
                        return;
                    }
                    if (_enhanceUpscalingApplied == ResolveUpscaling(preferCurrent: true)) return;
                    ApplyVideoEnhance(_enhanceMode);
                }
                catch { /* closing */ }
            });
        }
        catch
        {
            Interlocked.Exchange(ref _adaptEnhanceQueued, 0);
        }
    }

    private async Task AdaptEnhanceWhenSeekQuietEndsAsync()
    {
        if (Interlocked.CompareExchange(ref _adaptEnhanceAfterSeekQueued, 1, 0) != 0)
            return;
        try
        {
            while (IsSeekQuiet)
            {
                var ms = (int)Math.Clamp(
                    TimeSpan.FromTicks(Interlocked.Read(ref _seekQuietUntilTicks) - DateTime.UtcNow.Ticks)
                        .TotalMilliseconds + 40,
                    40,
                    600);
                await Task.Delay(ms).ConfigureAwait(false);
            }

            ScheduleAdaptEnhanceScalers();
        }
        catch
        {
            // closing / disposed
        }
        finally
        {
            Interlocked.Exchange(ref _adaptEnhanceAfterSeekQueued, 0);
        }
    }

    public void ApplyColorGrade(ColorGradeParams parameters)
    {
        if (_core is null) return;
        parameters.Normalize();
        _colorSharpness = parameters.Sharpness;
        _core.SetProperty("brightness", parameters.Brightness);
        _core.SetProperty("contrast", parameters.Contrast);
        _core.SetProperty("saturation", parameters.Saturation);
        _core.SetProperty("gamma", parameters.Gamma);
        _core.SetProperty("hue", parameters.Hue);
        ApplyCombinedSharpen();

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

    public bool ApplyLut3d(string? lutPath, int? strength = null)
    {
        if (strength is int s)
            _lutStrength = Math.Clamp(s, 0, 100);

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
        _vfNeedsRebuild = true;
        ApplyHwDec();
        var applyPath = LutStrengthCube.Resolve(full, _lutStrength);
        var ok = RebuildVideoFilters();
        if (!ok)
            Log?.Invoke("LUT vf 下发失败 · " + full);
        else if (applyPath is null)
            Log?.Invoke("LUT · " + Path.GetFileName(full) + " · strength=0 (bypassed)");
        else
            Log?.Invoke(
                "LUT · " + Path.GetFileName(full)
                + " · strength=" + _lutStrength
                + " · hwdec=" + (_appliedHwDec ?? HwDecForFilters(_hwDecPreference))
                + " · " + MpvVideoFilters.BuildLut3d(applyPath));
        return ok;
    }

    public void SetLutStrength(int strength)
    {
        strength = Math.Clamp(strength, 0, 100);
        if (_lutStrength == strength)
            return;
        _lutStrength = strength;
        _vfNeedsRebuild = true;
        ApplyHwDec();
        RebuildVideoFilters();
        if (!string.IsNullOrWhiteSpace(_activeLutPath))
            Log?.Invoke("LUT 强度 · " + _lutStrength);
    }

    public void ShowOsd(string text, int durationMs = 1200)
        => _core?.TryCommand("show-text", text, durationMs.ToString());

    public async Task<double?> GetDoubleAsync(string property, int timeoutMs = 900)
    {
        var core = _core;
        if (core is null) return null;
        var budget = Math.Clamp(timeoutMs, 50, 10_000);
        using var cts = new CancellationTokenSource(budget);
        try
        {
            // Off UI thread so a contended libmpv lock cannot freeze the seek bar / chrome.
            return await Task.Run(() =>
            {
                cts.Token.ThrowIfCancellationRequested();
                return core.GetDouble(property);
            }, cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Log?.Invoke("libmpv get " + property + " timeout");
            return null;
        }
    }

    public Task<bool> EnsureResponsiveAsync()
        => Task.FromResult(IsRunning);

    public void RecoverIfUnresponsive()
    {
        if (IsRunning) return;
        Log?.Invoke("libmpv 无响应，已停止（下次打开将重建）");
        Stop();
    }

    public void Dispose() => Stop();

    public void Stop()
    {
        try { _core?.SetProperty("stream-record", ""); } catch { /* ignore */ }
        ClearRecordingState();

        // Tear down render context before terminate_destroy (libmpv requires this order).
        var renderer = _renderer;
        _renderer = null;
        if (renderer is not null)
        {
            try { renderer.PanelSizeChanged -= OnPanelSizeChanged; } catch { /* ignore */ }
            renderer.Dispose();
        }

        var core = _core;
        _core = null;
        core?.Dispose();

        _liveLightIpc = false;
        _currentSub = null;
        _dispatcher = null;
        _lastEmittedTime = double.NaN;
        _lastTimeEmitTicks = 0;
        _enhanceUpscalingApplied = null;
        _enhanceAppliedKey = null;
        _enhanceShadersActive = false;
        _panelWidth = _panelHeight = 0;
        Interlocked.Exchange(ref _adaptEnhanceQueued, 0);
        Interlocked.Exchange(ref _adaptEnhanceAfterSeekQueued, 0);
        ResetBufferingState();
    }

    private void ApplyStartupOptions(LibmpvCore core, AppSettings settings, bool liveHls)
    {
        var font = string.IsNullOrWhiteSpace(settings.SubFont) ? "Microsoft YaHei" : settings.SubFont.Trim();
        var size = Math.Clamp(settings.SubFontSize, 16, 96);
        var border = Math.Clamp(settings.SubBorderSize, 0, 8);
        var margin = Math.Clamp(settings.SubMarginY, 0, 200);
        var hw = ResolveStartupHwDec(settings);

        if (liveHls)
        {
            if (hw == "auto") hw = "d3d11va-auto";
            core.SetOption("cache", "yes");
            core.SetOption("demuxer-readahead-secs", "60");
            core.SetOption("hr-seek", "no");
            core.SetOption("cache-pause", "no");
        }
        else
        {
            core.SetOption("cache", "yes");
            core.SetOption("network-timeout", "15");
            core.SetOption("sub-auto", "no");
            core.SetOption("sub-codepage", "utf-8");
            core.SetOption("sub-font", font);
            core.SetOption("sub-font-size", size.ToString());
            core.SetOption("sub-bold", settings.SubBold ? "yes" : "no");
            core.SetOption("sub-border-size", border.ToString());
            core.SetOption("sub-margin-y", margin.ToString());
            core.SetOption("sub-delay", settings.SubDelaySec.ToString(System.Globalization.CultureInfo.InvariantCulture));
            core.SetOption("sub-color", "1.0/1.0/1.0/1.0");
            core.SetOption("osd-font", font);
            core.SetOption("osd-font-size", "32");
            core.SetOption("osd-level", "1");
            ApplyVideoFitOptions(core, settings.VideoFit);
        }

        core.SetOption("hwdec", hw);
        core.SetOption("volume", _volume.ToString());
        if (_muted) core.SetOption("mute", "yes");

        var adapter = GpuAdapterProbe.PreferredMpvD3d11Adapter();
        if (!string.IsNullOrWhiteSpace(adapter))
            core.SetOption("d3d11-adapter", adapter);
    }

    private static void ApplyHttpHeaderOptions(LibmpvCore core, IReadOnlyDictionary<string, string> headers)
    {
        if (headers.TryGetValue("Referer", out var referer) && !string.IsNullOrWhiteSpace(referer))
            core.SetOption("referrer", referer.Trim());
        if (headers.TryGetValue("User-Agent", out var ua) && !string.IsNullOrWhiteSpace(ua))
            core.SetOption("user-agent", ua.Trim());
        // Cookie / Origin / etc. → ApplyHttpHeadersAfterInit via change-list (not CLI -append).
    }

    private static void ApplyHttpHeadersAfterInit(LibmpvCore core, IReadOnlyDictionary<string, string> headers)
    {
        core.TryCommand("change-list", "http-header-fields", "clr");
        foreach (var kv in headers)
        {
            if (string.IsNullOrWhiteSpace(kv.Key) || string.IsNullOrWhiteSpace(kv.Value))
                continue;
            core.TryCommand("change-list", "http-header-fields", "append", $"{kv.Key}: {kv.Value.Trim()}");
        }
    }

    private void ApplyStreamDemuxerOptions(string mediaPath)
    {
        if (_core is null) return;
        if (!MediaSourceHelper.IsRemoteUrl(mediaPath) && !MediaSourceHelper.IsScreenCapture(mediaPath))
            return;

        try
        {
            if (ReleaseFeatures.LivePlayback.NeedsLiveLightIpc(mediaPath))
            {
                _core.SetProperty("cache", "yes");
                _core.SetProperty("demuxer-readahead-secs", 60);
                _core.SetProperty("hr-seek", "no");
                _core.SetProperty("cache-pause", "no");
            }
            else
            {
                _core.SetProperty("demuxer-lavf-o", "reconnect=1,reconnect_streamed=1,reconnect_delay_max=5");
            }
        }
        catch { /* ignore */ }
    }

    private void ApplyLocalPlaybackOptions(string mediaPath)
    {
        if (_core is null) return;
        try
        {
            _core.SetProperty("hr-seek", "default");
            // Keep a few seconds of readahead — scene-tone / ASR also read the same file.
            _core.SetProperty("demuxer-readahead-secs", 5);
            _core.SetProperty("cache-pause", "auto");
            _core.SetProperty("demuxer-lavf-o", "");
            _core.SetProperty("demuxer-lavf-analyzeduration", 0);
            _core.SetProperty("demuxer-lavf-probesize", 0);
        }
        catch { /* ignore */ }

        if (MediaSourceHelper.IsRemoteUrl(mediaPath) || MediaSourceHelper.IsScreenCapture(mediaPath))
            return;
        if (!StreamRecord.IsMpegTsPath(mediaPath))
            return;

        try
        {
            _core.SetProperty("demuxer-lavf-o", "fflags=+genpts+igndts+discardcorrupt");
            _core.SetProperty("demuxer-lavf-analyzeduration", 10_000_000);
            _core.SetProperty("demuxer-lavf-probesize", 10_000_000);
        }
        catch { /* ignore */ }
    }

    private void ApplyVideoFit(string? fit)
    {
        if (_core is null) return;
        switch ((fit ?? "window").Trim().ToLowerInvariant())
        {
            case "cover":
                _core.SetProperty("keepaspect", true);
                _core.SetProperty("panscan", 1.0);
                break;
            case "stretch":
                _core.SetProperty("keepaspect", false);
                _core.SetProperty("panscan", 0.0);
                break;
            default:
                _core.SetProperty("keepaspect", true);
                _core.SetProperty("panscan", 0.0);
                break;
        }
    }

    private static void ApplyVideoFitOptions(LibmpvCore core, string? fit)
    {
        switch ((fit ?? "window").Trim().ToLowerInvariant())
        {
            case "cover":
                core.SetOption("keepaspect", "yes");
                core.SetOption("panscan", "1.0");
                break;
            case "stretch":
                core.SetOption("keepaspect", "no");
                core.SetOption("panscan", "0");
                break;
            default:
                core.SetOption("keepaspect", "yes");
                core.SetOption("panscan", "0");
                break;
        }
    }

    private void ApplyCombinedSharpen()
    {
        if (_core is null) return;
        var combined = ColorGradeParams.ToMpvSharpen(_colorSharpness) + _enhanceSharpenBias;
        if (combined > 2.5) combined = 2.5;
        if (combined < -2.5) combined = -2.5;
        _core.SetProperty("sharpen", combined);
    }

    private bool NeedsFilterHwDec
        => !PreferRtxVsrZeroCopy
           && ((!string.IsNullOrWhiteSpace(_activeLutPath) && _lutStrength > 0)
               || _shadows != 0
               || _highlights != 0
               || _temperature != 0
               || _enhanceMode != VideoEnhanceMode.Off);

    private bool PreferRtxVsrZeroCopy
        => RtxVsrPlanner.PreferZeroCopy(EvaluateRtxVsr());

    private RtxVsrPlanner.Decision EvaluateRtxVsr()
    {
        var pw = _panelWidth > 0 ? _panelWidth : _renderer?.PanelSize.Width ?? 0;
        var ph = _panelHeight > 0 ? _panelHeight : _renderer?.PanelSize.Height ?? 0;
        return RtxVsrPlanner.Evaluate(
            _rtxVsrWanted,
            _hwDecPreference,
            _videoWidth,
            _videoHeight,
            pw,
            ph);
    }

    /// <summary>Current VSR plan for OSD / status (does not apply filters).</summary>
    public string DescribeRtxVsrStatus()
    {
        var d = EvaluateRtxVsr();
        if (d.Active)
            return Loc.Get("RtxVsr.Osd.On");

        return d.Skip switch
        {
            RtxVsrPlanner.SkipReason.Disabled => Loc.Get("RtxVsr.Osd.Off"),
            RtxVsrPlanner.SkipReason.NoNvidia => Loc.Get("RtxVsr.Osd.NoNvidia"),
            RtxVsrPlanner.SkipReason.RemoteSession => Loc.Get("RtxVsr.Osd.Remote"),
            RtxVsrPlanner.SkipReason.SoftDecode => Loc.Get("RtxVsr.Osd.SoftDecode"),
            RtxVsrPlanner.SkipReason.WaitingSize => Loc.Get("RtxVsr.Osd.WaitingSize"),
            RtxVsrPlanner.SkipReason.NoUpscale => Loc.Get("RtxVsr.Osd.NoUpscale"),
            _ => Loc.Get("RtxVsr.Osd.OnIdle"),
        };
    }

    private void ApplyHwDec()
    {
        if (_core is null) return;
        string hw;
        if (PreferRtxVsrZeroCopy)
            hw = HwDecForRtxVsr(_hwDecPreference);
        else if (NeedsFilterHwDec)
            hw = HwDecForFilters(_hwDecPreference);
        else
            hw = _hwDecPreference;
        if (string.Equals(_appliedHwDec, hw, StringComparison.Ordinal))
            return;
        _appliedHwDec = hw;
        _core.SetProperty("hwdec", hw);
    }

    private static string HwDecForFilters(string preferred) => preferred switch
    {
        "no" => "no",
        "d3d11va" => "d3d11va-copy",
        "dxva2" => "dxva2-copy",
        "nvdec" => "nvdec-copy",
        _ => "auto-copy",
    };

    /// <summary>VSR needs zero-copy D3D11VA frames — not nvdec-copy / auto-copy.</summary>
    private static string HwDecForRtxVsr(string preferred)
        => string.Equals(preferred, "no", StringComparison.OrdinalIgnoreCase) ? "no" : "d3d11va";

    private bool RebuildVideoFilters(bool forceRtxLog = false)
    {
        if (_core is null) return false;

        var decision = EvaluateRtxVsr();
        string chain;
        if (RtxVsrPlanner.PreferZeroCopy(decision))
        {
            // Hold zero-copy: only attach d3d11vpp when actively upscaling; skip lavfi.
            chain = decision.Active ? RtxVsrPlanner.BuildFilter(decision.Scale) : "";
        }
        else
        {
            var lutApply = LutStrengthCube.Resolve(_activeLutPath, _lutStrength);
            chain = MpvVideoFilters.BuildChain(
                _shadows,
                _highlights,
                _temperature,
                lutApply,
                _enhanceMode,
                _enhanceContent);
        }

        // Empty chain: prefer explicit clear — some libmpv builds ignore setting vf="".
        var ok = string.IsNullOrEmpty(chain)
            ? _core.TryCommand("vf", "clr") || _core.TrySetProperty("vf", "")
            : _core.TrySetProperty("vf", chain);
        if (ok)
            _vfNeedsRebuild = false;
        else
            Log?.Invoke("vf 下发失败 · " + (string.IsNullOrEmpty(chain) ? "(clear)" : chain));

        LogRtxVsrDecision(decision, forceRtxLog);
        return ok;
    }

    private void LogRtxVsrDecision(RtxVsrPlanner.Decision decision, bool forceLog)
    {
        var key = RtxVsrPlanner.DecisionKey(decision);
        if (!forceLog && string.Equals(_rtxVsrAppliedKey, key, StringComparison.Ordinal))
            return;
        var was = _rtxVsrAppliedKey;
        _rtxVsrAppliedKey = key;

        if (decision.Active)
        {
            var hwNow = _core?.GetString("hwdec-current") ?? _appliedHwDec ?? "?";
            var vfNow = _core?.GetString("vf") ?? "";
            var pix = _core?.GetString("video-params/hw-pixelformat")
                      ?? _core?.GetString("video-params/pixelformat")
                      ?? "?";
            Log?.Invoke(
                "RTX VSR · "
                + decision.Scale.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)
                + "x · requested · hwdec-current=" + hwNow
                + " · pix=" + pix
                + " · vf=" + (string.IsNullOrWhiteSpace(vfNow) ? "(empty)" : vfNow)
                + " · check NVIDIA App Super Resolution indicator");
            if (hwNow.Contains("copy", StringComparison.OrdinalIgnoreCase)
                || string.Equals(hwNow, "no", StringComparison.OrdinalIgnoreCase))
            {
                Log?.Invoke(
                    "RTX VSR · warn · hwdec-current is not zero-copy d3d11va — driver VSR usually stays inactive");
            }
            if (vfNow.IndexOf("d3d11vpp", StringComparison.OrdinalIgnoreCase) < 0)
            {
                Log?.Invoke("RTX VSR · warn · vf property does not contain d3d11vpp (filter may have failed)");
            }
            return;
        }

        if (_rtxVsrWanted)
        {
            Log?.Invoke(
                "RTX VSR · skipped · " + RtxVsrPlanner.FormatSkip(decision.Skip)
                + " · " + _videoWidth + "x" + _videoHeight
                + " → panel "
                + (_panelWidth > 0 ? _panelWidth : _renderer?.PanelSize.Width ?? 0)
                + "x"
                + (_panelHeight > 0 ? _panelHeight : _renderer?.PanelSize.Height ?? 0));
            return;
        }

        // Only announce off when we previously had a non-off key (or settings force).
        if (forceLog || (was is not null && !was.StartsWith("skip:off", StringComparison.Ordinal)))
            Log?.Invoke("RTX VSR · off");
    }

    internal static string NormalizeHwDec(string? raw)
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
        // Optimistic zero-copy when VSR is requested — filter attaches after video size is known.
        if (settings.RtxVsrEnabled
            && RtxVsrPlanner.IsGpuEligible()
            && RtxVsrPlanner.IsHwDecEligible(hw)
            && !RtxVsrPlanner.IsRemoteSession())
            return HwDecForRtxVsr(hw);

        var needsCopy = settings.GetColorGrade().NeedsVideoFilter
                        || settings.GetVideoEnhanceMode() != VideoEnhanceMode.Off;
        try
        {
            if (!string.IsNullOrWhiteSpace(settings.LutPath) && File.Exists(settings.LutPath))
                needsCopy = true;
        }
        catch { /* ignore */ }

        return needsCopy ? HwDecForFilters(hw) : hw;
    }

    private void OnCoreProperty(string name, LibmpvValue value)
    {
        switch (name)
        {
            case "time-pos" when value.Type == LibmpvValue.Kind.Double:
                EmitTimeThrottled(value.DoubleValue);
                break;
            case "duration" when value.Type == LibmpvValue.Kind.Double:
                DurationChanged?.Invoke(value.DoubleValue);
                break;
            case "pause" when value.Type == LibmpvValue.Kind.Bool:
                PauseChanged?.Invoke(value.BoolValue);
                break;
            case "volume" when value.Type == LibmpvValue.Kind.Double:
                _volume = (int)Math.Round(value.DoubleValue);
                VolumeChanged?.Invoke(_volume);
                break;
            case "mute" when value.Type == LibmpvValue.Kind.Bool:
                _muted = value.BoolValue;
                MuteChanged?.Invoke(_muted);
                break;
            case "speed" when value.Type == LibmpvValue.Kind.Double:
                _speed = value.DoubleValue;
                SpeedChanged?.Invoke(_speed);
                break;
            case "eof-reached" when value.Type == LibmpvValue.Kind.Bool:
                EofReached?.Invoke(value.BoolValue);
                break;
            case "width" when value.Type == LibmpvValue.Kind.Double:
            {
                var w = (int)value.DoubleValue;
                if (w == _videoWidth) break;
                _videoWidth = w;
                if (_videoWidth > 0 && _videoHeight > 0)
                {
                    VideoSizeChanged?.Invoke(_videoWidth, _videoHeight);
                    MaybeAdaptEnhanceAfterVideoSize();
                }
                break;
            }
            case "height" when value.Type == LibmpvValue.Kind.Double:
            {
                var h = (int)value.DoubleValue;
                if (h == _videoHeight) break;
                _videoHeight = h;
                if (_videoWidth > 0 && _videoHeight > 0)
                {
                    VideoSizeChanged?.Invoke(_videoWidth, _videoHeight);
                    MaybeAdaptEnhanceAfterVideoSize();
                }
                break;
            }
            case "paused-for-cache" when value.Type == LibmpvValue.Kind.Bool:
                _pausedForCache = value.BoolValue;
                BufferingChanged?.Invoke(IsBuffering, _cacheBufferingPercent);
                break;
            case "cache-buffering-state" when value.Type == LibmpvValue.Kind.Double:
                _cacheBufferingPercent = value.DoubleValue;
                BufferingChanged?.Invoke(IsBuffering, _cacheBufferingPercent);
                break;
        }
    }

    private void ResetBufferingState()
    {
        _pausedForCache = false;
        _cacheBufferingPercent = 0;
        _demuxerUnderrun = false;
    }

    private void ScheduleDrain(LibmpvCore core)
    {
        // Per-core coalesce — a shared player flag races Stop/Start and can drop the new session's drain.
        if (!core.TryScheduleDrain()) return;
        var dispatcher = _dispatcher;
        if (dispatcher is null)
        {
            // Never drain on the mpv wakeup thread — Dispose can destroy the handle concurrently.
            return;
        }

        try
        {
            // Normal beats Background so seek-bar property updates are not starved by chrome work.
            dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
            {
                try { core.DrainEvents(); }
                catch { /* closing */ }
            });
        }
        catch
        {
            // Drop — next wakeup can re-schedule. Do not DrainEvents here.
        }
    }

    /// <summary>Limit seek-bar churn to ~10 Hz unless the jump is large (seek).</summary>
    private void EmitTimeThrottled(double seconds)
    {
        var now = Environment.TickCount64;
        var jumped = !double.IsFinite(_lastEmittedTime) || Math.Abs(seconds - _lastEmittedTime) >= 0.75;
        if (!jumped && now - _lastTimeEmitTicks < 100)
            return;
        _lastTimeEmitTicks = now;
        _lastEmittedTime = seconds;
        TimeChanged?.Invoke(seconds);
    }
}
