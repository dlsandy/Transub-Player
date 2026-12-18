import Foundation

/// Whisper turbo on disk — same path and size floor as Engine `AsrModelDownloader`.
enum ManagedAsrModels {
    static let turboFileName = "ggml-large-v3-turbo.bin"
    static let minCompleteBytes: Int64 = 1_400_000_000

    static var turboURL: URL {
        SubtitleTrackResolver.defaultDataRoot()
            .appendingPathComponent("models/asr/\(turboFileName)", isDirectory: false)
    }

    static func isTurboInstalled() -> Bool {
        guard let size = (try? FileManager.default.attributesOfItem(atPath: turboURL.path)[.size] as? NSNumber)?.int64Value else {
            return false
        }
        return size >= minCompleteBytes
    }
}
