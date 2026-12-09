namespace TransubPlayer.Services;

/// <summary>
/// Scene tone: grade from current picture, optionally follow playback when look changes.
/// </summary>
internal sealed class SceneToneController : IDisposable
{
    private const double SeekJumpSec = 7.0;
    private const double MinResampleIntervalSec = 10.0;
    private const int FollowDebounceMs = 380;
    private const int OpenCaptureDelayMs = 450;

    private readonly AppSettings _settings;
    private readonly Action<string> _log;
    private readonly Func<bool> _isAlive;
    private readonly Func<string, bool> _tryCaptureFrame;
    private readonly Func<double> _getPosition;
    private readonly Func<bool> _isPaused;
    private readonly Func<bool> _followPaused;
    /// <summary>True briefly after user seek — skip live capture (blocks libmpv seek lock).</summary>
    private readonly Func<bool> _isSeekQuiet;
    private readonly Action<ColorGradeParams, string?, SceneTonePreference, bool, int> _apply;
    private readonly Action<SceneToneUiState> _status;
    private readonly object _gate = new();

    private CancellationTokenSource? _sessionCts;
    private CancellationTokenSource? _followDebounce;
    private string? _lastKey;
    private string? _mediaPath;
    private int _mediaGen;
    private int _runId;
    private int _disposed;
    private bool _followArmed;
    private bool _openInFlight;

    private SceneToneMetrics? _lastMetrics;
    private ColorGradeParams? _lastGrade;
    private string? _lastLutId;
    private double _lastSamplePos = -1;
    private DateTime _lastSampleUtc = DateTime.MinValue;
    private SceneToneUiPhase _phase = SceneToneUiPhase.Off;
    private string? _sceneTag;

    public SceneToneController(
        AppSettings settings,
        Action<string> log,
        Func<bool> isAlive,
        Func<string, bool> tryCaptureFrame,
        Func<double> getPosition,
        Func<bool> isPaused,
        Func<bool> followPaused,
        Func<bool> isSeekQuiet,
        Action<ColorGradeParams, string?, SceneTonePreference, bool, int> apply,
        Action<SceneToneUiState> status)
    {
        _settings = settings;
        _log = log;
        _isAlive = isAlive;
        _tryCaptureFrame = tryCaptureFrame;
        _getPosition = getPosition;
        _isPaused = isPaused;
        _followPaused = followPaused;
        _isSeekQuiet = isSeekQuiet;
        _apply = apply;
        _status = status;
    }

    public void Request(
        string? mediaPath,
        int mediaGeneration,
        CancellationToken lifetime,
        double durationHintSec = 0)
    {
        if (_disposed != 0 || !_settings.SceneToneEnabled)
            return;

        var preference = _settings.GetSceneTonePreference();
        var intensity = _settings.GetSceneToneIntensity();
        var key = $"{mediaPath ?? ""}|{SceneToneModes.ToSetting(preference)}|{SceneToneIntensities.ToSetting(intensity)}|{mediaGeneration}";

        CancellationToken sessionToken;
        int runId;
        lock (_gate)
        {
            if (string.Equals(_lastKey, key, StringComparison.Ordinal))
                return;

            CancelSessionLocked();
            _lastKey = key;
            _mediaPath = mediaPath;
            _mediaGen = mediaGeneration;
            // Arm follow only after the open sample finishes — avoids overlapping ffmpeg grabs.
            _followArmed = false;
            _openInFlight = true;
            _lastMetrics = null;
            _lastGrade = null;
            _lastLutId = null;
            _lastSamplePos = -1;
            _lastSampleUtc = DateTime.UtcNow;
            runId = ++_runId;
            _sessionCts = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
            sessionToken = _sessionCts.Token;
            _phase = SceneToneUiPhase.Analyzing;
            _sceneTag = null;
        }

        PublishStatus();
        _ = RunOpenAsync(mediaPath, preference, mediaGeneration, runId, durationHintSec, sessionToken);
    }

    public void RequestNow(
        string? mediaPath,
        int mediaGeneration,
        CancellationToken lifetime,
        double durationHintSec = 0)
    {
        lock (_gate)
            _lastKey = null;
        Request(mediaPath, mediaGeneration, lifetime, durationHintSec);
    }

    public void OnPlaybackClock(double position, bool paused, int mediaGeneration)
    {
        if (_disposed != 0 || paused || !_settings.SceneToneEnabled)
            return;
        if (!_settings.SceneToneFollow || _followPaused())
            return;
        // User scrubbing the seek bar: never start a live screenshot (holds libmpv lock).
        if (_isSeekQuiet())
            return;

        CancellationTokenSource owned;
        CancellationToken ct;
        int runId;
        lock (_gate)
        {
            if (!_followArmed || _openInFlight || mediaGeneration != _mediaGen || _sessionCts is null)
                return;

            var now = DateTime.UtcNow;
            var seekJump = _lastSamplePos >= 0 && Math.Abs(position - _lastSamplePos) >= SeekJumpSec;
            var intervalDue = (now - _lastSampleUtc).TotalSeconds >= MinResampleIntervalSec
                              && (_lastSamplePos < 0 || Math.Abs(position - _lastSamplePos) >= 2.5);
            if (!seekJump && !intervalDue)
                return;

            // One follow at a time. ~100ms clock ticks used to cancel the 380ms debounce forever.
            if (_followDebounce is not null)
            {
                if (!seekJump)
                    return;
                try { _followDebounce.Cancel(); } catch { /* ignore */ }
                _followDebounce.Dispose();
                _followDebounce = null;
            }

            owned = CancellationTokenSource.CreateLinkedTokenSource(_sessionCts.Token);
            _followDebounce = owned;
            ct = owned.Token;
            runId = _runId;
        }

        _ = RunFollowAsync(position, mediaGeneration, runId, ct, owned);
    }

    public void NotifyUiRefresh() => PublishStatus();

    /// <summary>Abort in-flight open/follow samples (manual edit) without clearing the media key.</summary>
    public void AbortInFlight()
    {
        lock (_gate)
        {
            CancelSessionLocked();
            _runId++;
            _openInFlight = false;
            _followArmed = false;
            if (_phase is SceneToneUiPhase.Analyzing or SceneToneUiPhase.Following)
                _phase = SceneToneUiPhase.Paused;
        }

        PublishStatus();
    }

    public void Cancel()
    {
        lock (_gate)
        {
            CancelSessionLocked();
            _lastKey = null;
            _followArmed = false;
            _openInFlight = false;
            _runId++;
            _phase = SceneToneUiPhase.Off;
            _sceneTag = null;
        }

        PublishStatus();
    }

    private void CancelSessionLocked()
    {
        try { _followDebounce?.Cancel(); } catch { /* ignore */ }
        _followDebounce?.Dispose();
        _followDebounce = null;
        try { _sessionCts?.Cancel(); } catch { /* ignore */ }
        _sessionCts?.Dispose();
        _sessionCts = null;
    }

    private async Task RunOpenAsync(
        string? mediaPath,
        SceneTonePreference preference,
        int mediaGeneration,
        int runId,
        double durationHintSec,
        CancellationToken ct)
    {
        try
        {
            try { await Task.Delay(OpenCaptureDelayMs, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }

            // File sample first; live screenshot only if local sample fails (streams / no ffmpeg).
            var metrics = await CaptureMetricsAsync(mediaPath, durationHintSec, preferLive: true, ct)
                .ConfigureAwait(false);

            ct.ThrowIfCancellationRequested();
            if (!IsRunCurrent(runId) || _disposed != 0 || !_isAlive() || !_settings.SceneToneEnabled)
                return;

            preference = _settings.GetSceneTonePreference();
            ApplyMapped(preference, metrics, announce: true, position: SafePosition(), runId, mediaGeneration, following: false);
        }
        catch (OperationCanceledException) { /* expected */ }
        catch (ObjectDisposedException) { /* expected */ }
        catch (Exception ex)
        {
            _log("场景影调失败 · " + ex.Message);
            if (!IsRunCurrent(runId) || _disposed != 0 || !_isAlive() || !_settings.SceneToneEnabled)
                return;
            try
            {
                ApplyMapped(preference, metrics: null, announce: true, position: SafePosition(), runId, mediaGeneration, following: false);
            }
            catch (Exception ex2)
            {
                _log("场景影调基线失败 · " + ex2.Message);
            }
        }
        finally
        {
            lock (_gate)
            {
                if (runId == _runId)
                {
                    _openInFlight = false;
                    if (_settings.SceneToneEnabled && _settings.SceneToneFollow && _sessionCts is not null)
                        _followArmed = true;
                }
            }
        }
    }

    private async Task RunFollowAsync(
        double position,
        int mediaGeneration,
        int runId,
        CancellationToken ct,
        CancellationTokenSource ownedCts)
    {
        try
        {
            await Task.Delay(FollowDebounceMs, ct).ConfigureAwait(false);
            if (!IsRunCurrent(runId) || _disposed != 0 || !_isAlive() || !_settings.SceneToneEnabled)
                return;
            if (_isPaused() || !_settings.SceneToneFollow || _followPaused())
                return;
            if (_isSeekQuiet())
                return;

            string? mediaPath;
            lock (_gate)
            {
                if (!_followArmed || mediaGeneration != _mediaGen)
                    return;
                mediaPath = _mediaPath;
            }

            // Still quiet after debounce (long scrub): skip this follow tick entirely.
            if (_isSeekQuiet())
                return;

            // Prefer ffmpeg file samples — live screenshot-to-file holds the playback libmpv lock.
            var metrics = await CaptureMetricsAsync(mediaPath, durationHintSec: 0, preferLive: false, ct)
                .ConfigureAwait(false);
            if (ct.IsCancellationRequested)
                return;
            if (metrics is null)
            {
                // Stamp the clock so a failed grab (streams / missing ffmpeg) does not spin forever.
                lock (_gate)
                {
                    _lastSamplePos = position;
                    _lastSampleUtc = DateTime.UtcNow;
                }
                return;
            }

            if (!IsRunCurrent(runId) || !_settings.SceneToneEnabled)
                return;

            SceneToneMetrics? previous;
            lock (_gate)
                previous = _lastMetrics;

            if (!SceneToneMapper.MetricsChangedEnough(previous, metrics))
            {
                lock (_gate)
                {
                    _lastSamplePos = position;
                    _lastSampleUtc = DateTime.UtcNow;
                }
                return;
            }

            var preference = _settings.GetSceneTonePreference();
            ApplyMapped(preference, metrics, announce: false, position, runId, mediaGeneration, following: true);
        }
        catch (OperationCanceledException) { /* expected */ }
        catch (ObjectDisposedException) { /* expected */ }
        catch (Exception ex)
        {
            _log("场景影调随景失败 · " + ex.Message);
            lock (_gate)
            {
                _lastSamplePos = position;
                _lastSampleUtc = DateTime.UtcNow;
            }
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_followDebounce, ownedCts))
                {
                    try { ownedCts.Dispose(); } catch { /* ignore */ }
                    _followDebounce = null;
                }
            }
        }
    }

    private async Task<SceneToneMetrics?> CaptureMetricsAsync(
        string? mediaPath,
        double durationHintSec,
        bool preferLive,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(mediaPath)
            && !MediaSourceHelper.IsNonLocalMedia(mediaPath)
            && File.Exists(mediaPath))
        {
            var fromFile = await SceneToneSampler.SampleAsync(mediaPath, ct, durationHintSec)
                .ConfigureAwait(false);
            if (fromFile is not null)
                return fromFile;
        }

        // Streams / missing ffmpeg: optional live frame from the playback core (can hitch).
        if (!preferLive || ct.IsCancellationRequested || _isSeekQuiet())
            return null;

        var dir = Path.Combine(AppPaths.CacheDir, "scene-tone");
        Directory.CreateDirectory(dir);
        var livePath = Path.Combine(dir, $"live-{Environment.ProcessId}.jpg");
        try
        {
            if (ct.IsCancellationRequested)
                return null;
            if (_tryCaptureFrame(livePath))
                return SceneToneSampler.AnalyzeImageFile(livePath);
        }
        finally
        {
            try { if (File.Exists(livePath)) File.Delete(livePath); } catch { /* ignore */ }
        }

        return null;
    }

    private void ApplyMapped(
        SceneTonePreference preference,
        SceneToneMetrics? metrics,
        bool announce,
        double position,
        int runId,
        int mediaGeneration,
        bool following)
    {
        if (!IsRunCurrent(runId) || !_settings.SceneToneEnabled || _disposed != 0 || !_isAlive())
            return;
        // Manual edit paused follow — drop late samples so they do not overwrite the slider.
        if (_followPaused())
            return;

        var intensity = _settings.GetSceneToneIntensity();
        var mapped = SceneToneMapper.Map(preference, metrics, intensity);
        ColorGradeParams? previousGrade;
        string? previousLutId;
        lock (_gate)
        {
            previousGrade = _lastGrade;
            previousLutId = _lastLutId;
        }

        var lutChanged = !string.Equals(previousLutId ?? "", mapped.LutId ?? "", StringComparison.Ordinal);
        if (!announce && !lutChanged && !SceneToneMapper.GradeChangedEnough(previousGrade, mapped.Grade))
        {
            lock (_gate)
            {
                _lastMetrics = metrics ?? _lastMetrics;
                _lastSamplePos = position;
                _lastSampleUtc = DateTime.UtcNow;
            }
            return;
        }

        var lutPath = string.IsNullOrWhiteSpace(mapped.LutId)
            ? null
            : LutPresets.PathForId(mapped.LutId);

        var tag = metrics is null ? null : SceneToneMapper.DescribeScene(metrics);
        if (metrics is null)
        {
            _log("场景影调 · 基线 · " + SceneToneModes.ToSetting(preference));
            lock (_gate)
            {
                _phase = SceneToneUiPhase.BaselineOnly;
                _sceneTag = null;
            }
        }
        else
        {
            _log(following
                ? $"场景影调 · 随景 · {tag} · L={metrics.MedianL:0.#}"
                : $"场景影调 · {tag} · {SceneToneModes.ToSetting(preference)} · L={metrics.MedianL:0.#}");
            lock (_gate)
            {
                _phase = following ? SceneToneUiPhase.Following : SceneToneUiPhase.Active;
                _sceneTag = tag;
            }
        }

        if (!IsRunCurrent(runId) || !_settings.SceneToneEnabled || _followPaused())
            return;

        _apply(mapped.Grade, lutPath, preference, announce, mediaGeneration);
        PublishStatus();

        lock (_gate)
        {
            // Only commit applied state when this run is still current.
            if (runId != _runId) return;
            _lastMetrics = metrics;
            _lastGrade = mapped.Grade.Clone();
            _lastLutId = mapped.LutId;
            _lastSamplePos = position;
            _lastSampleUtc = DateTime.UtcNow;
        }
    }

    private void PublishStatus()
    {
        SceneToneUiState state;
        lock (_gate)
        {
            var phase = !_settings.SceneToneEnabled
                ? SceneToneUiPhase.Off
                : _followPaused()
                    ? SceneToneUiPhase.Paused
                    : _phase;
            state = new SceneToneUiState(
                phase,
                _sceneTag,
                _settings.GetSceneTonePreference(),
                _settings.GetSceneToneIntensity(),
                _settings.SceneToneFollow,
                _followPaused());
        }

        try { _status(state); } catch { /* UI */ }
    }

    private double SafePosition()
    {
        try { return _getPosition(); }
        catch { return 0; }
    }

    private bool IsRunCurrent(int runId)
    {
        lock (_gate)
            return runId == _runId;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        Cancel();
    }
}
