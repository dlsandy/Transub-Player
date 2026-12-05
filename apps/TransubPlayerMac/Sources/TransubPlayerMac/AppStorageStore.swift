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

struct MacPlayerSettings: Codable, Equatable {
    var sourceLang: String = "auto"
    var translateTarget: String = "zh"
    var translateEnabled: Bool = true
    var llmBaseUrl: String = "http://127.0.0.1:8080/v1"
    var volume: Int = 80
    var enhance: Bool = false
    var contrast: Double = 0
    var brightness: Double = 0
    var saturation: Double = 0
    var lutPath: String = ""
    /// Arrow seek step (seconds).
    var seekStep: Double = 5
    var seekFine: Double = 1
    var seekLarge: Double = 30
    var alwaysOnTop: Bool = false
    var rememberPosition: Bool = true
    /// Windows `PlayImmediatelyOnOpen` — play while ASR catches up (default).
    var playImmediatelyOnOpen: Bool = true
    /// Windows `WaitForFirstZhBeforePlay` — pause until translation frontier is ready.
    var waitForFirstZhBeforePlay: Bool = false
    /// Minutes of translated coverage required before auto-play (0 = first batch).
    var waitForZhMinutes: Double = 1

    static func load() -> MacPlayerSettings {
        var s = AppStorageStore.load("mac-settings.json", as: MacPlayerSettings.self) ?? MacPlayerSettings()
        if let env = ProcessInfo.processInfo.environment["TRANSUB_PRO_LLM_BASE_URL"], !env.isEmpty,
           s.llmBaseUrl == "http://127.0.0.1:8080/v1" {
            s.llmBaseUrl = env
        }
        return s
    }

    func save() {
        AppStorageStore.save(self, as: "mac-settings.json")
    }
}
