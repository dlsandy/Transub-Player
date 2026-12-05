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
            provider.loadItem(forTypeIdentifier: UTType.fileURL.identifier, options: nil) { item, _ in
                if let url = item as? URL {
                    cont.resume(returning: url)
                    return
                }
                if let data = item as? Data,
                   let url = URL(dataRepresentation: data, relativeTo: nil) {
                    cont.resume(returning: url)
                    return
                }
                if let str = item as? String {
                    cont.resume(returning: URL(fileURLWithPath: str))
                    return
                }
                cont.resume(returning: nil)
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

extension View {
    func onMediaDrop(_ onDrop: @escaping ([String]) -> Void) -> some View {
        modifier(MediaDropHandler(onDrop: onDrop))
    }
}
