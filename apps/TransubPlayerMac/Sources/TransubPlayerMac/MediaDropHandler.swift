import AppKit
import SwiftUI
import UniformTypeIdentifiers

/// Drag-and-drop media onto the player surface.
struct MediaDropHandler: ViewModifier {
    var onDrop: ([String]) -> Void

    func body(content: Content) -> some View {
        content.onDrop(of: [.fileURL], isTargeted: nil) { providers in
            Task { @MainActor in
                var paths: [String] = []
                for provider in providers {
                    if let url = await Self.loadFileURL(provider), Self.isLikelyMedia(url.path) {
                        paths.append(url.path)
                    }
                }
                if !paths.isEmpty { onDrop(paths) }
            }
            return true
        }
    }

    private static func loadFileURL(_ provider: NSItemProvider) async -> URL? {
        await withCheckedContinuation { cont in
            let once = ResumeOnce()
            provider.loadItem(forTypeIdentifier: UTType.fileURL.identifier, options: nil) { item, _ in
                let url: URL?
                if let found = item as? URL {
                    url = found
                } else if let data = item as? Data {
                    url = URL(dataRepresentation: data, relativeTo: nil)
                } else if let str = item as? String {
                    url = URL(fileURLWithPath: str)
                } else {
                    url = nil
                }
                once.resume(cont, returning: url)
            }
        }
    }

    private static func isLikelyMedia(_ path: String) -> Bool {
        let ext = (path as NSString).pathExtension.lowercased()
        let allowed: Set<String> = [
            "mp4", "mkv", "mov", "m4v", "webm", "avi", "flv", "wmv", "ts", "m2ts", "mts",
            "mpeg", "mpg", "m3u8", "mp3", "flac", "aac", "wav", "m4a", "ogg"
        ]
        return allowed.contains(ext)
    }
}

/// NSItemProvider may invoke its completion more than once. A second resume traps.
private final class ResumeOnce: @unchecked Sendable {
    private let lock = NSLock()
    private var resumed = false

    func resume(_ cont: CheckedContinuation<URL?, Never>, returning url: URL?) {
        lock.lock()
        let first = !resumed
        resumed = true
        lock.unlock()
        guard first else { return }
        cont.resume(returning: url)
    }
}

extension View {
    func onMediaDrop(_ onDrop: @escaping ([String]) -> Void) -> some View {
        modifier(MediaDropHandler(onDrop: onDrop))
    }
}
