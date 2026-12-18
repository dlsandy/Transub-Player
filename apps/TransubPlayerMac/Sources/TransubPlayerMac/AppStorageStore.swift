import Foundation

/// Local JSON persistence under Application Support (playlist / favorites / settings).
enum AppStorageStore {
    static var root: URL {
        let url = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/TransubPlayer", isDirectory: true)
        try? FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
        return url
    }

    static func load<T: Decodable>(_ name: String, as type: T.Type) -> T? {
        let url = root.appendingPathComponent(name)
        guard let data = try? Data(contentsOf: url) else { return nil }
        return try? JSONDecoder().decode(T.self, from: data)
    }

    static func save<T: Encodable>(_ value: T, as name: String) {
        let url = root.appendingPathComponent(name)
        guard let data = try? JSONEncoder().encode(value) else { return }
        try? data.write(to: url, options: .atomic)
    }
}

/// Local managed llama-server (Win advanced-llm parity). No external URL settings.
enum ManagedMt {
    static let port = 39281
    static let v1Url = "http://127.0.0.1:\(port)/v1"
}

struct MacPlayerSettings: Codable, Equatable {
    // MARK: Languages / MT
    var sourceLang: String = "auto"
    var translateTarget: String = "zh"
    var translateEnabled: Bool = true
    /// Local MT GGUF id (Win TranslateModelId parity).
    var translateModelId: String = ManagedMtModels.translateGemma4B
    /// Windows `SubtitleMode` (zh / source / dual / off).
    var subtitleMode: String = SubtitleDisplayMode.zh.rawValue

    // MARK: Picture
    var volume: Int = 80
    var enhance: Bool = false
    var contrast: Double = 0
    var brightness: Double = 0
    var saturation: Double = 0
    var gamma: Double = 0
    var hue: Double = 0
    var temperature: Double = 0
    var shadows: Double = 0
    var highlights: Double = 0
    var sharpness: Double = 0
    var lutPath: String = ""
    var lutAutoSidecar: Bool = true
    var sceneToneEnabled: Bool = false
    var sceneTonePreference: String = SceneTonePreference.natural.rawValue
    var sceneToneIntensity: String = SceneToneIntensity.medium.rawValue
    var sceneToneFollow: Bool = true
    var sceneToneAutoOnOpen: Bool = false

    // MARK: Seek / window
    var seekStep: Double = 5
    var seekFine: Double = 1
    var seekLarge: Double = 30
    var alwaysOnTop: Bool = false
    var rememberPosition: Bool = true
    var rememberWindowBounds: Bool = true
    var lockWindowAspectRatio: Bool = false

    // MARK: Subtitle source / open
    /// Win `SubtitleSource` — off / online / local / live (default live).
    var subtitleSource: String = SubtitleSourceKind.live.rawValue
    /// Win `PreferExternalSubtitle` — when Live, prefer same-folder sidecar before ASR.
    var preferExternalSubtitle: Bool = true
    /// Win `FetchSubtitleFromSubtitleCat` — when Live and no sidecar, offer online search first.
    var fetchOnlineSubtitles: Bool = false
    var saveSubtitleBesideVideo: Bool = false
    var autoPlayOnOpen: Bool = true
    var autoStartPreview: Bool = true
    var playImmediatelyOnOpen: Bool = true
    var waitForFirstZhBeforePlay: Bool = false
    var waitForZhMinutes: Double = 1
    /// `watchAlong` | `waitTranslation` — mirrors Win WatchStrategy.
    var watchStrategy: String = WatchStrategy.watchAlong.rawValue

    // MARK: Playback extras (Win Playback tab)
    var autoPlayNext: Bool = true
    var addSameFolderToPlaylist: Bool = false
    var prefetchPlaylistSubtitles: Bool = false
    var autoRestartAsrWhenLagging: Bool = false
    var liveAsrEnabled: Bool = true
    var tenVadEnabled: Bool = true
    var asrTimingPolish: String = "auto"
    var fullscreenQuietOsd: Bool = true
    var hideChromeInFullscreen: Bool = true
    var fullscreenHideDelaySec: Double = 2.8
    var defaultSpeed: Double = 1.0
    /// mpv `hwdec`: auto / no / videotoolbox
    var hwDec: String = "auto"
    /// contain | cover | stretch
    var videoFit: String = "contain"

    // MARK: Recent / screenshot
    var rememberRecentFiles: Bool = true
    var recentFilesMax: Int = 12
    /// Empty → Application Support/screenshots.
    var screenshotDir: String = ""

    // MARK: Subtitle appearance (Win Subtitle tab)
    var textSanitizeEnabled: Bool = true
    var autoLoadFinishedSubtitle: Bool = true
    var subFont: String = "PingFang SC"
    var subFontSize: Double = 52
    var subBorderSize: Double = 2.5
    var subMarginY: Double = 22
    var subBold: Bool = false
    var subDelaySec: Double = 0
    var subVisibleOnStart: Bool = true
    var glossaryPath: String = ""

    // MARK: LAN
    var lanShareEnabled: Bool = false
    var lanSharePassword: String = ""
    var lanSharePort: Int = 8765

    // MARK: Advanced
    /// Empty → ManagedMt.v1Url.
    var translateUrl: String = ""
    var hfEndpoint: String = ""

    // MARK: First-run / associations (Win AppSettings parity)
    /// One-time tip ids the user has dismissed (see `UserTips`).
    var dismissedTips: [String] = []
    /// Extensions registered as default open-with handlers (lowercase, with dot).
    var associatedExtensions: [String] = []

    init() {}

    var colorGrade: ColorGradeParams {
        get {
            ColorGradeParams(
                brightness: Int(brightness.rounded()),
                contrast: Int(contrast.rounded()),
                saturation: Int(saturation.rounded()),
                gamma: Int(gamma.rounded()),
                hue: Int(hue.rounded()),
                temperature: Int(temperature.rounded()),
                shadows: Int(shadows.rounded()),
                highlights: Int(highlights.rounded()),
                sharpness: Int(sharpness.rounded())
            )
        }
        set {
            brightness = Double(newValue.brightness)
            contrast = Double(newValue.contrast)
            saturation = Double(newValue.saturation)
            gamma = Double(newValue.gamma)
            hue = Double(newValue.hue)
            temperature = Double(newValue.temperature)
            shadows = Double(newValue.shadows)
            highlights = Double(newValue.highlights)
            sharpness = Double(newValue.sharpness)
        }
    }

    var sceneTonePref: SceneTonePreference {
        get { SceneTonePreference.parse(sceneTonePreference) }
        set { sceneTonePreference = newValue.rawValue }
    }

    var sceneToneIntensityValue: SceneToneIntensity {
        get { SceneToneIntensity.parse(sceneToneIntensity) }
        set { sceneToneIntensity = newValue.rawValue }
    }

    var subtitleSourceKind: SubtitleSourceKind {
        get { SubtitleSourceKind.parse(subtitleSource) }
        set { subtitleSource = newValue.rawValue }
    }

    var subtitleDisplayMode: SubtitleDisplayMode {
        get { SubtitleDisplayMode(rawValue: subtitleMode) ?? .zh }
        set { subtitleMode = newValue.rawValue }
    }

    var watchStrategyValue: WatchStrategy {
        get { WatchStrategy(rawValue: watchStrategy) ?? .watchAlong }
        set { watchStrategy = newValue.rawValue }
    }

    var resolvedTranslateUrl: String {
        let t = translateUrl.trimmingCharacters(in: .whitespacesAndNewlines)
        return t.isEmpty ? ManagedMt.v1Url : t
    }

    var resolvedScreenshotDirectory: URL {
        let t = screenshotDir.trimmingCharacters(in: .whitespacesAndNewlines)
        if t.isEmpty {
            return FileManager.default.homeDirectoryForCurrentUser
                .appendingPathComponent(
                    "Library/Application Support/TransubPlayer/screenshots",
                    isDirectory: true
                )
        }
        return URL(fileURLWithPath: t, isDirectory: true)
    }

    /// Sync play-immediately / wait-zh from watch strategy (Win Settings parity).
    mutating func applyWatchStrategy(_ strategy: WatchStrategy) {
        watchStrategy = strategy.rawValue
        switch strategy {
        case .watchAlong:
            playImmediatelyOnOpen = true
            waitForFirstZhBeforePlay = false
        case .waitTranslation:
            playImmediatelyOnOpen = false
            waitForFirstZhBeforePlay = true
        }
    }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        func d<T: Decodable>(_ key: CodingKeys, _ fallback: T) throws -> T {
            try c.decodeIfPresent(T.self, forKey: key) ?? fallback
        }
        sourceLang = try d(.sourceLang, "auto")
        translateTarget = try d(.translateTarget, "zh")
        translateEnabled = try d(.translateEnabled, true)
        translateModelId = ManagedMtModels.normalize(try c.decodeIfPresent(String.self, forKey: .translateModelId))
        subtitleMode = try d(.subtitleMode, SubtitleDisplayMode.zh.rawValue)
        volume = try d(.volume, 80)
        enhance = try d(.enhance, false)
        contrast = try d(.contrast, 0)
        brightness = try d(.brightness, 0)
        saturation = try d(.saturation, 0)
        gamma = try d(.gamma, 0)
        hue = try d(.hue, 0)
        temperature = try d(.temperature, 0)
        shadows = try d(.shadows, 0)
        highlights = try d(.highlights, 0)
        sharpness = try d(.sharpness, 0)
        lutPath = try d(.lutPath, "")
        lutAutoSidecar = try d(.lutAutoSidecar, true)
        sceneToneEnabled = try d(.sceneToneEnabled, false)
        sceneTonePreference = try d(.sceneTonePreference, SceneTonePreference.natural.rawValue)
        sceneToneIntensity = try d(.sceneToneIntensity, SceneToneIntensity.medium.rawValue)
        sceneToneFollow = try d(.sceneToneFollow, true)
        sceneToneAutoOnOpen = try d(.sceneToneAutoOnOpen, false)
        seekStep = try d(.seekStep, 5)
        seekFine = try d(.seekFine, 1)
        seekLarge = try d(.seekLarge, 30)
        alwaysOnTop = try d(.alwaysOnTop, false)
        rememberPosition = try d(.rememberPosition, true)
        rememberWindowBounds = try d(.rememberWindowBounds, true)
        lockWindowAspectRatio = try d(.lockWindowAspectRatio, false)
        subtitleSource = SubtitleSourceKind.parse(
            try c.decodeIfPresent(String.self, forKey: .subtitleSource)
        ).rawValue
        preferExternalSubtitle = try d(.preferExternalSubtitle, true)
        fetchOnlineSubtitles = try d(.fetchOnlineSubtitles, false)
        saveSubtitleBesideVideo = try d(.saveSubtitleBesideVideo, false)
        autoPlayOnOpen = try d(.autoPlayOnOpen, true)
        autoStartPreview = try d(.autoStartPreview, true)
        playImmediatelyOnOpen = try d(.playImmediatelyOnOpen, true)
        waitForFirstZhBeforePlay = try d(.waitForFirstZhBeforePlay, false)
        waitForZhMinutes = try d(.waitForZhMinutes, 1)
        watchStrategy = try d(.watchStrategy, WatchStrategy.watchAlong.rawValue)
        autoPlayNext = try d(.autoPlayNext, true)
        addSameFolderToPlaylist = try d(.addSameFolderToPlaylist, false)
        prefetchPlaylistSubtitles = try d(.prefetchPlaylistSubtitles, false)
        autoRestartAsrWhenLagging = try d(.autoRestartAsrWhenLagging, false)
        liveAsrEnabled = try d(.liveAsrEnabled, true)
        tenVadEnabled = try d(.tenVadEnabled, true)
        asrTimingPolish = try d(.asrTimingPolish, "auto")
        fullscreenQuietOsd = try d(.fullscreenQuietOsd, true)
        hideChromeInFullscreen = try d(.hideChromeInFullscreen, true)
        fullscreenHideDelaySec = try d(.fullscreenHideDelaySec, 2.8)
        defaultSpeed = try d(.defaultSpeed, 1.0)
        hwDec = try d(.hwDec, "auto")
        videoFit = try d(.videoFit, "contain")
        rememberRecentFiles = try d(.rememberRecentFiles, true)
        recentFilesMax = try d(.recentFilesMax, 12)
        screenshotDir = try d(.screenshotDir, "")
        textSanitizeEnabled = try d(.textSanitizeEnabled, true)
        autoLoadFinishedSubtitle = try d(.autoLoadFinishedSubtitle, true)
        subFont = try d(.subFont, "PingFang SC")
        subFontSize = try d(.subFontSize, 52)
        subBorderSize = try d(.subBorderSize, 2.5)
        subMarginY = try d(.subMarginY, 22)
        subBold = try d(.subBold, false)
        subDelaySec = try d(.subDelaySec, 0)
        subVisibleOnStart = try d(.subVisibleOnStart, true)
        glossaryPath = try d(.glossaryPath, "")
        lanShareEnabled = try d(.lanShareEnabled, false)
        lanSharePassword = try d(.lanSharePassword, "")
        lanSharePort = try d(.lanSharePort, 8765)
        translateUrl = try d(.translateUrl, "")
        hfEndpoint = try d(.hfEndpoint, "")
        dismissedTips = try d(.dismissedTips, [])
        associatedExtensions = try d(.associatedExtensions, [])
    }

    static func load() -> MacPlayerSettings {
        AppStorageStore.load("mac-settings.json", as: MacPlayerSettings.self) ?? MacPlayerSettings()
    }

    func save() {
        AppStorageStore.save(self, as: "mac-settings.json")
    }
}

enum WatchStrategy: String, CaseIterable, Identifiable {
    case watchAlong
    case waitTranslation

    var id: String { rawValue }

    var label: String {
        switch self {
        case .watchAlong: return "尽快开看（默认）"
        case .waitTranslation: return "等译文再跟"
        }
    }
}

enum VideoFitMode: String, CaseIterable, Identifiable {
    case contain
    case cover
    case stretch

    var id: String { rawValue }

    var label: String {
        switch self {
        case .contain: return "适应（黑边）"
        case .cover: return "裁切填满"
        case .stretch: return "拉伸"
        }
    }
}

enum HwDecMode: String, CaseIterable, Identifiable {
    case auto
    case videotoolbox
    case no

    var id: String { rawValue }

    var label: String {
        switch self {
        case .auto: return "自动"
        case .videotoolbox: return "VideoToolbox"
        case .no: return "关闭（软解）"
        }
    }
}
