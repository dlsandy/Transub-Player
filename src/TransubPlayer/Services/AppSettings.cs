using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using TransubPlayer.Localization;

namespace TransubPlayer.Services;

public sealed class AppSettings
{
    /// <summary>Optional Transub install folder for reusing MT / glossary / lexicons (not required).</summary>
    public string TransubInstallPath { get; set; } = "";
    /// <summary>Whisper.cpp backend: auto (Vulkan→CPU) | cpu | vulkan.</summary>
    public string AsrBackend { get; set; } = AsrBackends.Auto;
    /// <summary>
    /// Whisper Vulkan GPU: <c>auto</c> (NVIDIA/AMD over Intel) or a Vulkan physical-device index
    /// (see settings picker when multiple GPUs are present). Sticky until process restart.
    /// </summary>
    public string AsrGpuDevice { get; set; } = AsrGpuDevices.Auto;
    /// <summary>ASR models root (contains <c>asr/</c>). Empty = <c>data/models</c>.</summary>
    public string ModelsPath { get; set; } = "";
    /// <summary>
    /// Translation runtime + GGUF root (contains <c>runtime/</c> and <c>models/</c>).
    /// Empty = <c>data/advanced-llm</c>.
    /// </summary>
    public string AdvancedLlmPath { get; set; } = "";
    public string HfEndpoint { get; set; } = HfEndpoints.Default();
    /// <summary>ASR preference: <c>auto</c> (default → turbo) | <c>whisper-large-v3-turbo</c>.</summary>
    public string AsrModel { get; set; } = ModelPicker.Auto;
    /// <summary>Legacy JSON only — superseded by <see cref="SourceLanguage"/>.</summary>
    public string Language { get; set; } = "auto";
    /// <summary>UI language: auto (OS) | zh-Hans | zh-Hant | en | es | pt-BR | ja | ko | ru | … See <c>Localization.UiLanguages</c>.</summary>
    public string UiLanguage { get; set; } = "auto";
    /// <summary>Legacy JSON only — superseded by <see cref="SourceLanguage"/>; kept so old settings round-trip.</summary>
    public string PresetId { get; set; } = "auto-speed";
    /// <summary>ASR source language: auto | ja | ko | en | es | zh. Filename may guess when auto.</summary>
    public string SourceLanguage { get; set; } = SourceLanguages.Auto;
    /// <summary>Legacy JSON only — always normalized to turbo tier (<see cref="AsrQualities.Better"/>).</summary>
    public string AsrQuality { get; set; } = AsrQualities.Better;
    /// <summary>zh | src | dual — default zh so users see translation first.</summary>
    public string SubtitleMode { get; set; } = "zh";
    /// <summary>Incremental preview MT via local translation model. Default on; falls back to source if llama-server is down.</summary>
    public bool TranslateEnabled { get; set; } = true;
    /// <summary>Preview translation language: zh (default) | zh-Hant | en | es | pt-BR | ja | ko | ru.</summary>
    public string TranslateTarget { get; set; } = TranslateTargets.Zh;
    /// <summary>
    /// Local MT GGUF preference: <c>translategemma-4b-q4</c> (default) or <c>murasaki-4b-iq4xs</c>.
    /// </summary>
    public string TranslateModelId { get; set; } = TranslateModels.TranslateGemma4B;
    public string TranslateUrl { get; set; } = "http://127.0.0.1:39281";
    public bool AutoStartPreview { get; set; } = true;
    /// <summary>Pause after open until translated subtitle frontier covers WaitForZhMinutes.</summary>
    public bool WaitForFirstZhBeforePlay { get; set; }
    /// <summary>
    /// When true (default), skip the open-path wait and play immediately
    /// (source may show while MT catches up near the playhead).
    /// </summary>
    public bool PlayImmediatelyOnOpen { get; set; } = true;
    /// <summary>
    /// When playhead stays far ahead of the ASR frontier, automatically re-recognize from the playhead.
    /// </summary>
    public bool AutoRestartAsrWhenLagging { get; set; } = true;
    /// <summary>
    /// Watch preset: <c>watch_along</c> (default) or <c>wait_translation</c>.
    /// Applied onto PlayImmediately / WaitForFirstZh when saved from settings.
    /// </summary>
    public string WatchStrategy { get; set; } = "watch_along";
    /// <summary>Enable rolling-window ASR for true live / open-ended streams (2.0).</summary>
    public bool LiveAsrEnabled { get; set; } = true;
    /// <summary>
    /// Skip near-silent ASR windows via TEN VAD (<c>ten_vad.dll</c>).
    /// First-run default comes from <see cref="TenVadDefaults.RecommendEnabled"/>.
    /// </summary>
    public bool TenVadEnabled { get; set; } = true;
    /// <summary>
    /// Post-ASR PCM timing polish: energy edge tighten + valley sentence split.
    /// <c>off</c> | <c>auto</c> (default) | <c>on</c>. No ForcedAligner / heavy models.
    /// </summary>
    public string AsrTimingPolish { get; set; } = "auto";
    /// <summary>When Transub writes a finished sidecar, load it without prompting (default off).</summary>
    public bool AutoLoadFinishedSubtitle { get; set; }
    /// <summary>Minutes of translated subtitle timeline required before auto-play (0 = first ZH batch).</summary>
    public double WaitForZhMinutes { get; set; }
    /// <summary>When a sidecar SRT/ASS exists, load it instead of starting preview ASR.</summary>
    public bool PreferExternalSubtitle { get; set; } = true;
    /// <summary>After ASR finishes, also write source / translated .srt next to the video (default on).</summary>
    public bool SaveSubtitleBesideVideo { get; set; } = true;
    /// <summary>When no local subtitle exists, search subtitlecat.com and let the user pick a download.</summary>
    public bool FetchSubtitleFromSubtitleCat { get; set; }
    /// <summary>
    /// Apply Transub-style preview cleaning: JA ASR domain lexicon, name-loop strip,
    /// soft-voice hallucination collapse, light post-MT sanitize, and optional glossary unify. Default on.
    /// </summary>
    public bool TextSanitizeEnabled { get; set; } = true;
    /// <summary>Optional glossary JSON (Transub editor format). Empty = auto-detect data/glossary.json or Transub install.</summary>
    public string GlossaryPath { get; set; } = "";
    public int Volume { get; set; } = 50;
    /// <summary>Transport mute. Kept across files and restarts; volume nudges clear it.</summary>
    public bool Muted { get; set; }
    public double Speed { get; set; } = 1.0;
    public bool AlwaysOnTop { get; set; }
    /// <summary>When true, live window resize keeps video-area aspect (or current window aspect if no video).</summary>
    public bool LockWindowAspectRatio { get; set; }

    // —— 常规（PotPlayer 风格）——
    public bool RememberWindowBounds { get; set; } = true;
    /// <summary>null = never saved; avoids NaN which System.Text.Json cannot write by default.</summary>
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double WindowWidth { get; set; } = 1180;
    public double WindowHeight { get; set; } = 720;
    public bool HideChromeInFullscreen { get; set; } = true;
    public double FullscreenHideDelaySec { get; set; } = 3;
    public string ScreenshotDir { get; set; } = "";
    /// <summary>Last folder chosen for stream recording. Empty = default under app data.</summary>
    public string StreamRecordDir { get; set; } = "";
    /// <summary>When false, newly opened files are not added to <see cref="RecentFiles"/>.</summary>
    public bool RememberRecentFiles { get; set; } = true;
    public int RecentFilesMax { get; set; } = 12;
    public List<string> RecentFiles { get; set; } = [];
    /// <summary>Saved live / stream source URLs (page or stream address, not ephemeral HLS).</summary>
    public List<LiveFavoriteEntry> LiveFavorites { get; set; } = [];
    /// <summary>One-time tip ids the user has dismissed (see <c>UserTips</c>).</summary>
    public List<string> DismissedTips { get; set; } = [];
    /// <summary>In fullscreen, space out lag OSD / action bar so they interrupt less.</summary>
    public bool FullscreenQuietOsd { get; set; } = true;
    /// <summary>Extensions registered as default open-with handlers (lowercase, with dot).</summary>
    public List<string> AssociatedExtensions { get; set; } = [];

    // —— 播放 ——
    public bool AutoPlayOnOpen { get; set; } = true;
    public bool AutoPlayNext { get; set; } = true;
    /// <summary>After current media ends, pre-generate ASR/MT for remaining playlist items (default on).</summary>
    public bool PrefetchPlaylistSubtitles { get; set; } = true;
    /// <summary>When opening a single media file, queue other video/audio files in the same folder.</summary>
    public bool AddSameFolderToPlaylist { get; set; } = true;
    public bool RememberPlaybackPosition { get; set; } = true;
    public int SeekStepSeconds { get; set; } = 5;
    public int SeekStepFineSeconds { get; set; } = 1;
    public int SeekStepLargeSeconds { get; set; } = 30;
    /// <summary>auto | no | d3d11va | dxva2 | nvdec</summary>
    public string HwDec { get; set; } = "auto";
    /// <summary>window | contain | cover | stretch — default window：打开后按视频比例调整窗口</summary>
    public string VideoFit { get; set; } = "window";
    /// <summary>off | light | enhance — real-time picture enhance (mpv scalers/deband). Default off.</summary>
    public string VideoEnhance { get; set; } = VideoEnhanceModes.Off;
    /// <summary>
    /// Request NVIDIA RTX Video Super Resolution via mpv <c>d3d11vpp</c>.
    /// Needs RTX GPU, driver toggle, zero-copy D3D11VA, and actual upscaling. Default off.
    /// </summary>
    public bool RtxVsrEnabled { get; set; }
    /// <summary>Absolute path to active LUT (.cube/.3dl/.hald). Empty = off (unless sidecar auto-applies).</summary>
    public string LutPath { get; set; } = "";
    /// <summary>LUT mix strength 0–100 (100 = full LUT). Default 100.</summary>
    public int LutStrength { get; set; } = 100;
    /// <summary>When true, same-stem .cube/.3dl/.hald next to the video overrides the global LUT.</summary>
    public bool LutAutoSidecar { get; set; } = true;
    /// <summary>mpv brightness (−100…100).</summary>
    public int ColorBrightness { get; set; }
    /// <summary>mpv contrast (−100…100).</summary>
    public int ColorContrast { get; set; }
    /// <summary>mpv saturation (−100…100).</summary>
    public int ColorSaturation { get; set; }
    /// <summary>mpv gamma (−100…100).</summary>
    public int ColorGamma { get; set; }
    /// <summary>mpv hue (−100…100).</summary>
    public int ColorHue { get; set; }
    /// <summary>Warm ↔ cool (−100…100).</summary>
    public int ColorTemperature { get; set; }
    /// <summary>Shadow lift/crush (−100…100).</summary>
    public int ColorShadows { get; set; }
    /// <summary>Highlight lift/crush (−100…100).</summary>
    public int ColorHighlights { get; set; }
    /// <summary>Sharpen / soft (−100…100).</summary>
    public int ColorSharpness { get; set; }
    /// <summary>Scene tone master switch. Default off.</summary>
    public bool SceneToneEnabled { get; set; }
    /// <summary>
    /// When true, enable scene tone on each player launch / media open.
    /// When false (default), launch resets tone-related picture settings.
    /// </summary>
    public bool SceneToneAutoOnOpen { get; set; }
    /// <summary>When true, re-grade on seek / lighting changes during playback.</summary>
    public bool SceneToneFollow { get; set; } = true;
    /// <summary>natural | vivid | cinematic | film | atmosphere | era_refresh</summary>
    public string SceneTonePreference { get; set; } = SceneToneModes.Natural;
    /// <summary>weak | medium | strong</summary>
    public string SceneToneIntensity { get; set; } = SceneToneIntensities.Medium;

    public ColorGradeParams GetColorGrade()
    {
        var p = new ColorGradeParams
        {
            Brightness = ColorBrightness,
            Contrast = ColorContrast,
            Saturation = ColorSaturation,
            Gamma = ColorGamma,
            Hue = ColorHue,
            Temperature = ColorTemperature,
            Shadows = ColorShadows,
            Highlights = ColorHighlights,
            Sharpness = ColorSharpness,
        };
        p.Normalize();
        return p;
    }

    public void SetColorGrade(ColorGradeParams p, bool saveSoon = true)
    {
        p.Normalize();
        ColorBrightness = p.Brightness;
        ColorContrast = p.Contrast;
        ColorSaturation = p.Saturation;
        ColorGamma = p.Gamma;
        ColorHue = p.Hue;
        ColorTemperature = p.Temperature;
        ColorShadows = p.Shadows;
        ColorHighlights = p.Highlights;
        ColorSharpness = p.Sharpness;
        if (saveSoon)
            SaveSoon();
    }

    public VideoEnhanceMode GetVideoEnhanceMode()
        => VideoEnhanceModes.Parse(VideoEnhance);

    public void SetVideoEnhanceMode(VideoEnhanceMode mode, bool saveSoon = true)
    {
        VideoEnhance = VideoEnhanceModes.ToSetting(mode);
        if (saveSoon)
            SaveSoon();
    }

    public SceneTonePreference GetSceneTonePreference()
        => SceneToneModes.Parse(SceneTonePreference);

    public SceneToneIntensity GetSceneToneIntensity()
        => SceneToneIntensities.Parse(SceneToneIntensity);

    public void SetSceneToneEnabled(bool enabled, bool saveSoon = true)
    {
        SceneToneEnabled = enabled;
        if (saveSoon)
            SaveSoon();
    }

    public void SetSceneToneAutoOnOpen(bool autoOnOpen, bool saveSoon = true)
    {
        SceneToneAutoOnOpen = autoOnOpen;
        if (saveSoon)
            SaveSoon();
    }

    public void SetSceneToneFollow(bool follow, bool saveSoon = true)
    {
        SceneToneFollow = follow;
        if (saveSoon)
            SaveSoon();
    }

    /// <summary>
    /// Apply launch policy for scene tone / color grade / LUT.
    /// Auto-on → ensure enabled; otherwise wipe picture tone back to defaults.
    /// </summary>
    public void ApplySceneToneStartupPolicy()
    {
        if (SceneToneAutoOnOpen)
        {
            if (SceneToneEnabled)
                return;
            SceneToneEnabled = true;
            SaveSoon();
            return;
        }

        var gradeDefault = GetColorGrade().IsDefault;
        var alreadyClean = !SceneToneEnabled
            && gradeDefault
            && string.IsNullOrWhiteSpace(LutPath)
            && LutStrength == 100;
        if (alreadyClean)
            return;

        SceneToneEnabled = false;
        LutPath = "";
        LutStrength = 100;
        SetColorGrade(new ColorGradeParams(), saveSoon: false);
        SaveSoon();
    }

    public int GetLutStrength() => Math.Clamp(LutStrength, 0, 100);

    public void SetLutStrength(int strength, bool saveSoon = true)
    {
        LutStrength = Math.Clamp(strength, 0, 100);
        if (saveSoon)
            SaveSoon();
    }

    public void SetSceneTonePreference(SceneTonePreference preference, bool saveSoon = true)
    {
        SceneTonePreference = SceneToneModes.ToSetting(preference);
        if (saveSoon)
            SaveSoon();
    }

    public void SetSceneToneIntensity(SceneToneIntensity intensity, bool saveSoon = true)
    {
        SceneToneIntensity = SceneToneIntensities.ToSetting(intensity);
        if (saveSoon)
            SaveSoon();
    }

    // —— 字幕渲染（mpv）——
    public string SubFont { get; set; } = "Microsoft YaHei";
    public int SubFontSize { get; set; } = 42;
    public bool SubBold { get; set; } = true;
    public int SubBorderSize { get; set; } = 2;
    public int SubMarginY { get; set; } = 36;
    /// <summary>Positive = subtitles appear later (mpv sub-delay).</summary>
    public double SubDelaySec { get; set; }
    /// <summary>Kept in sync with <see cref="SubtitleMode"/> ≠ off. Visibility is owned by display mode.</summary>
    public bool SubVisibleOnStart { get; set; } = true;
    /// <summary>Control-bar subtitle source: off | online | local | live. Default live = auto preview path.</summary>
    public string SubtitleSource { get; set; } = "live";

    /// <summary>Update mirror: auto (region) | github | gitcode.</summary>
    public string UpdateSource { get; set; } = AppUpdateEndpoints.Auto;
    /// <summary>When true, quietly check for a newer build on startup (throttled by <see cref="UpdateCheckFrequency"/>). Default on.</summary>
    public bool CheckUpdatesOnStartup { get; set; } = true;
    /// <summary>Startup check cadence: daily | weekly | monthly. Default weekly.</summary>
    public string UpdateCheckFrequency { get; set; } = UpdateCheckFrequencies.Weekly;
    /// <summary>ISO-8601 UTC of last successful or attempted update check.</summary>
    public string LastUpdateCheckUtc { get; set; } = "";

    // —— 局域网扫码（手机浏览器选片；字幕仍由本机 ASR/MT 生成）——
    /// <summary>When true, Player listens on LAN so phones can browse whitelisted folders.</summary>
    public bool LanShareEnabled { get; set; }
    /// <summary>HTTP port for LAN share (bound to LAN IPv4 + loopback).</summary>
    public int LanSharePort { get; set; } = 8765;
    /// <summary>Folders phones may list / stream. Empty = feature starts but library is empty.</summary>
    public List<string> LanShareRoots { get; set; } = [];
    /// <summary>Invite token for QR when no password is set. Empty = generated on first enable.</summary>
    public string LanShareToken { get; set; } = "";
    /// <summary>Optional access password. When set, the phone must enter it (QR does not embed the password).</summary>
    public string LanSharePassword { get; set; } = "";

    public string ResolveScreenshotDir()
    {
        if (!string.IsNullOrWhiteSpace(ScreenshotDir))
        {
            try
            {
                Directory.CreateDirectory(ScreenshotDir);
                return ScreenshotDir;
            }
            catch
            {
                // fall through
            }
        }

        var dir = AppPaths.ScreenshotsDir;
        Directory.CreateDirectory(dir);
        return dir;
    }

    public string ResolveStreamRecordDir()
    {
        if (!string.IsNullOrWhiteSpace(StreamRecordDir))
        {
            try
            {
                Directory.CreateDirectory(StreamRecordDir);
                return StreamRecordDir;
            }
            catch
            {
                // fall through
            }
        }

        var dir = AppPaths.RecordingsDir;
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>Remember the folder from a successful Save dialog; no-op if path is empty/invalid.</summary>
    public void RememberStreamRecordPath(string? outputPath)
    {
        if (string.IsNullOrWhiteSpace(outputPath)) return;
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
            if (string.IsNullOrWhiteSpace(dir)) return;
            Directory.CreateDirectory(dir);
            if (string.Equals(StreamRecordDir, dir, StringComparison.OrdinalIgnoreCase)) return;
            StreamRecordDir = dir;
            SaveSoon();
        }
        catch
        {
            // ignore unusable paths
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static AppSettings? _session;

    public static AppSettings Load()
    {
        if (_session is not null)
            return _session;

        _session = LoadFromDisk();
        _session.ApplySceneToneStartupPolicy();
        return _session;
    }

    private static AppSettings LoadFromDisk()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsPath))
            {
                var json = File.ReadAllText(AppPaths.SettingsPath);
                var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
                var hadTenVadKey = json.Contains("\"tenVadEnabled\"", StringComparison.Ordinal);
                MigrateLegacy(json, settings);
                if (!hadTenVadKey)
                {
                    try { settings.WriteToDisk(); }
                    catch { /* first persist of hardware default */ }
                }

                return settings;
            }
        }
        catch
        {
            // keep defaults
        }

        var fresh = FreshDefaults();
        try { fresh.WriteToDisk(); }
        catch { /* ignore */ }
        return fresh;
    }

    /// <summary>First-run defaults: UI follows OS; HF mirror follows region; MT target follows UI.</summary>
    private static AppSettings FreshDefaults()
    {
        var settings = new AppSettings
        {
            UiLanguage = UiLanguages.Auto,
            HfEndpoint = HfEndpoints.Default(),
            TenVadEnabled = TenVadDefaults.RecommendEnabled(),
        };
        settings.TranslateTarget = TranslateTargets.FromUiLanguage(settings.UiLanguage);
        try { PlayerLog.WriteEngine(TenVadDefaults.DescribeForLog()); }
        catch { /* ignore */ }
        return settings;
    }

    /// <summary>Deep copy via JSON — used so Settings can edit a draft without mutating live state on Cancel.</summary>
    public AppSettings Clone()
    {
        var json = JsonSerializer.Serialize(this, JsonOptions);
        return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
    }

    /// <summary>Replace all persisted fields from <paramref name="src"/> (keeps this instance identity).</summary>
    public void CopyFrom(AppSettings src)
    {
        if (src is null || ReferenceEquals(src, this)) return;
        var json = JsonSerializer.Serialize(src, JsonOptions);
        var copy = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
        if (copy is null) return;

        TransubInstallPath = copy.TransubInstallPath;
        ModelsPath = copy.ModelsPath;
        AdvancedLlmPath = copy.AdvancedLlmPath;
        AsrBackend = AsrBackends.Normalize(copy.AsrBackend);
        AsrGpuDevice = AsrGpuDevices.Normalize(copy.AsrGpuDevice);
        HfEndpoint = copy.HfEndpoint;
        AsrModel = ModelPicker.Normalize(copy.AsrModel);
        Language = copy.Language;
        UiLanguage = copy.UiLanguage;
        PresetId = copy.PresetId;
        SourceLanguage = copy.SourceLanguage;
        AsrQuality = AsrQualities.Normalize(copy.AsrQuality);
        SubtitleMode = copy.SubtitleMode;
        TranslateEnabled = copy.TranslateEnabled;
        TranslateModelId = copy.TranslateModelId;
        TranslateTarget = copy.TranslateTarget;
        TranslateUrl = copy.TranslateUrl;
        AutoStartPreview = copy.AutoStartPreview;
        WaitForFirstZhBeforePlay = copy.WaitForFirstZhBeforePlay;
        PlayImmediatelyOnOpen = copy.PlayImmediatelyOnOpen;
        AutoRestartAsrWhenLagging = copy.AutoRestartAsrWhenLagging;
        WatchStrategy = string.IsNullOrWhiteSpace(copy.WatchStrategy) ? "watch_along" : copy.WatchStrategy;
        LiveAsrEnabled = copy.LiveAsrEnabled;
        TenVadEnabled = copy.TenVadEnabled;
        AsrTimingPolish = NormalizeAsrTimingPolish(copy.AsrTimingPolish);
        AutoLoadFinishedSubtitle = copy.AutoLoadFinishedSubtitle;
        WaitForZhMinutes = copy.WaitForZhMinutes;
        PreferExternalSubtitle = copy.PreferExternalSubtitle;
        SaveSubtitleBesideVideo = copy.SaveSubtitleBesideVideo;
        FetchSubtitleFromSubtitleCat = copy.FetchSubtitleFromSubtitleCat;
        TextSanitizeEnabled = copy.TextSanitizeEnabled;
        GlossaryPath = copy.GlossaryPath;
        Volume = copy.Volume;
        Muted = copy.Muted;
        Speed = copy.Speed;
        AlwaysOnTop = copy.AlwaysOnTop;
        LockWindowAspectRatio = copy.LockWindowAspectRatio;
        RememberWindowBounds = copy.RememberWindowBounds;
        WindowLeft = copy.WindowLeft;
        WindowTop = copy.WindowTop;
        WindowWidth = copy.WindowWidth;
        WindowHeight = copy.WindowHeight;
        HideChromeInFullscreen = copy.HideChromeInFullscreen;
        FullscreenHideDelaySec = copy.FullscreenHideDelaySec;
        ScreenshotDir = copy.ScreenshotDir;
        StreamRecordDir = copy.StreamRecordDir;
        RememberRecentFiles = copy.RememberRecentFiles;
        RecentFilesMax = copy.RecentFilesMax;
        RecentFiles = copy.RecentFiles;
        LiveFavorites = copy.LiveFavorites;
        DismissedTips = copy.DismissedTips;
        FullscreenQuietOsd = copy.FullscreenQuietOsd;
        AssociatedExtensions = copy.AssociatedExtensions;
        AutoPlayOnOpen = copy.AutoPlayOnOpen;
        AutoPlayNext = copy.AutoPlayNext;
        PrefetchPlaylistSubtitles = copy.PrefetchPlaylistSubtitles;
        AddSameFolderToPlaylist = copy.AddSameFolderToPlaylist;
        RememberPlaybackPosition = copy.RememberPlaybackPosition;
        SeekStepSeconds = copy.SeekStepSeconds;
        SeekStepFineSeconds = copy.SeekStepFineSeconds;
        SeekStepLargeSeconds = copy.SeekStepLargeSeconds;
        HwDec = copy.HwDec;
        VideoFit = copy.VideoFit;
        VideoEnhance = VideoEnhanceModes.ToSetting(VideoEnhanceModes.Parse(copy.VideoEnhance));
        RtxVsrEnabled = copy.RtxVsrEnabled;
        LutPath = copy.LutPath ?? "";
        LutStrength = Math.Clamp(copy.LutStrength, 0, 100);
        LutAutoSidecar = copy.LutAutoSidecar;
        ColorBrightness = ColorGradeParams.Clamp(copy.ColorBrightness);
        ColorContrast = ColorGradeParams.Clamp(copy.ColorContrast);
        ColorSaturation = ColorGradeParams.Clamp(copy.ColorSaturation);
        ColorGamma = ColorGradeParams.Clamp(copy.ColorGamma);
        ColorHue = ColorGradeParams.Clamp(copy.ColorHue);
        ColorTemperature = ColorGradeParams.Clamp(copy.ColorTemperature);
        ColorShadows = ColorGradeParams.Clamp(copy.ColorShadows);
        ColorHighlights = ColorGradeParams.Clamp(copy.ColorHighlights);
        ColorSharpness = ColorGradeParams.Clamp(copy.ColorSharpness);
        SceneToneEnabled = copy.SceneToneEnabled;
        SceneToneAutoOnOpen = copy.SceneToneAutoOnOpen;
        SceneToneFollow = copy.SceneToneFollow;
        SceneTonePreference = SceneToneModes.ToSetting(SceneToneModes.Parse(copy.SceneTonePreference));
        SceneToneIntensity = SceneToneIntensities.ToSetting(SceneToneIntensities.Parse(copy.SceneToneIntensity));
        SubFont = copy.SubFont;
        SubFontSize = copy.SubFontSize;
        SubBold = copy.SubBold;
        SubBorderSize = copy.SubBorderSize;
        SubMarginY = copy.SubMarginY;
        SubDelaySec = copy.SubDelaySec;
        SubVisibleOnStart = copy.SubVisibleOnStart;
        SubtitleSource = copy.SubtitleSource;
        UpdateSource = AppUpdateEndpoints.Normalize(copy.UpdateSource);
        CheckUpdatesOnStartup = copy.CheckUpdatesOnStartup;
        UpdateCheckFrequency = UpdateCheckFrequencies.Normalize(copy.UpdateCheckFrequency);
        LastUpdateCheckUtc = copy.LastUpdateCheckUtc;
        LanShareEnabled = copy.LanShareEnabled;
        LanSharePort = copy.LanSharePort is > 0 and < 65536 ? copy.LanSharePort : 8765;
        LanShareRoots = copy.LanShareRoots ?? [];
        LanShareToken = copy.LanShareToken ?? "";
        LanSharePassword = copy.LanSharePassword ?? "";
    }

    /// <summary>Map old <c>sakuraEnabled</c> / <c>sakuraUrl</c> when new keys are absent.</summary>
    private static void MigrateLegacy(string json, AppSettings settings)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("translateEnabled", out _)
                && root.TryGetProperty("sakuraEnabled", out var legacyEnabled)
                && legacyEnabled.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                settings.TranslateEnabled = legacyEnabled.GetBoolean();
            }

            if (!root.TryGetProperty("translateUrl", out _)
                && root.TryGetProperty("sakuraUrl", out var legacyUrl)
                && legacyUrl.ValueKind == JsonValueKind.String)
            {
                var url = legacyUrl.GetString();
                if (!string.IsNullOrWhiteSpace(url))
                    settings.TranslateUrl = url;
            }

            if (!root.TryGetProperty("addSameFolderToPlaylist", out _))
                settings.AddSameFolderToPlaylist = true;

            // Older builds defaulted this off. Opt in once for installs that never chose explicitly,
            // or that still have the inherited false and never ran a check (#16).
            if (!root.TryGetProperty("checkUpdatesOnStartup", out _))
                settings.CheckUpdatesOnStartup = true;
            else if (!settings.CheckUpdatesOnStartup
                     && string.IsNullOrWhiteSpace(settings.LastUpdateCheckUtc))
            {
                settings.DismissedTips ??= [];
                if (settings.DismissedTips.All(t =>
                        !string.Equals(t, "update-startup-optin-16", StringComparison.OrdinalIgnoreCase)))
                {
                    settings.CheckUpdatesOnStartup = true;
                    settings.DismissedTips.Add("update-startup-optin-16");
                }
            }

            if (!root.TryGetProperty("sourceLanguage", out _)
                && root.TryGetProperty("presetId", out var presetEl)
                && presetEl.ValueKind == JsonValueKind.String)
            {
                settings.SourceLanguage = SourceLanguageFromPresetId(presetEl.GetString());
            }

            settings.SourceLanguage = SourceLanguages.Normalize(settings.SourceLanguage);
            settings.AsrQuality = AsrQualities.Normalize(settings.AsrQuality);
            settings.AsrModel = ModelPicker.Normalize(settings.AsrModel);
            settings.AsrBackend = AsrBackends.Normalize(settings.AsrBackend);
            settings.AsrGpuDevice = AsrGpuDevices.Normalize(settings.AsrGpuDevice);
            settings.AsrTimingPolish = NormalizeAsrTimingPolish(settings.AsrTimingPolish);
            settings.TranslateModelId = TranslateModels.Normalize(settings.TranslateModelId);
            settings.UpdateSource = AppUpdateEndpoints.Normalize(settings.UpdateSource);
            settings.UpdateCheckFrequency = UpdateCheckFrequencies.Normalize(settings.UpdateCheckFrequency);
            if (!root.TryGetProperty("translateTarget", out _))
                settings.TranslateTarget = TranslateTargets.FromUiLanguage(settings.UiLanguage);
            else
                settings.TranslateTarget = TranslateTargets.Normalize(settings.TranslateTarget);

            if (!root.TryGetProperty("transubInstallPath", out _))
            {
                if (root.TryGetProperty("engineInstallPath", out var legacyInstall)
                    && legacyInstall.ValueKind == JsonValueKind.String)
                {
                    var path = legacyInstall.GetString();
                    if (!string.IsNullOrWhiteSpace(path))
                        settings.TransubInstallPath = path;
                }
            }

            // Existing installs without the key: pick once from local hardware.
            if (!root.TryGetProperty("tenVadEnabled", out _))
            {
                settings.TenVadEnabled = TenVadDefaults.RecommendEnabled();
                try { PlayerLog.WriteEngine(TenVadDefaults.DescribeForLog() + " (migrate)"); }
                catch { /* ignore */ }
            }
        }
        catch
        {
            // ignore
        }
    }

    internal static string NormalizeAsrTimingPolish(string? value)
    {
        var s = (value ?? "auto").Trim().ToLowerInvariant();
        if (s is "false" or "0" or "off" or "no" or "none") return "off";
        if (s is "true" or "1" or "on" or "always") return "on";
        return "auto";
    }

    private static string SourceLanguageFromPresetId(string? presetId)
    {
        var id = (presetId ?? "").Trim().ToLowerInvariant();
        if (id.StartsWith("ja-", StringComparison.Ordinal) || id is "game-gal")
            return SourceLanguages.Ja;
        if (id.StartsWith("k-", StringComparison.Ordinal))
            return SourceLanguages.Ko;
        if (id.StartsWith("en-", StringComparison.Ordinal))
            return SourceLanguages.En;
        if (id.StartsWith("zh-", StringComparison.Ordinal))
            return SourceLanguages.Zh;
        return SourceLanguages.Auto;
    }

    private static readonly object DebounceGate = new();
    private static readonly object WriteGate = new();
    private static Timer? _debounceTimer;
    private static AppSettings? _debounceTarget;

    public void Save()
    {
        lock (DebounceGate)
        {
            _debounceTimer?.Change(Timeout.Infinite, Timeout.Infinite);
            _debounceTarget = null;
        }

        WriteToDisk();
    }

    /// <summary>Coalesce rapid volume/speed/mode writes (hot playback paths).</summary>
    public void SaveSoon(int delayMs = 500)
    {
        delayMs = Math.Clamp(delayMs, 100, 5000);
        lock (DebounceGate)
        {
            _debounceTarget = this;
            _debounceTimer ??= new Timer(static _ =>
            {
                AppSettings? target;
                lock (DebounceGate)
                {
                    target = _debounceTarget;
                    _debounceTarget = null;
                }

                try { target?.WriteToDisk(); }
                catch { /* ignore */ }
            });
            _debounceTimer.Change(delayMs, Timeout.Infinite);
        }
    }

    private void WriteToDisk()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(AppPaths.SettingsPath)!);
        var path = AppPaths.SettingsPath;
        var json = JsonSerializer.Serialize(this, JsonOptions);
        var tmp = path + ".tmp";
        lock (WriteGate)
        {
            File.WriteAllText(tmp, json);
            File.Move(tmp, path, overwrite: true);
        }
    }
}
