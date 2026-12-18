import AppKit
import CoreServices
import Foundation
import UniformTypeIdentifiers

struct FileAssociationApplyResult {
    var succeeded: Int
    var failed: Int
    var lastError: String?
}

/// Sets this .app as the default opener for common playback UTTypes (Win association parity).
enum FileAssociationService {
    static func apply(_ extensions: [String], associate: Bool) -> FileAssociationApplyResult {
        guard associate else {
            return FileAssociationApplyResult(succeeded: 0, failed: 0, lastError: nil)
        }

        let appURL = Bundle.main.bundleURL
        guard appURL.pathExtension.lowercased() == "app" else {
            return FileAssociationApplyResult(
                succeeded: 0,
                failed: max(1, extensions.count),
                lastError: "仅打包的 TransubPlayer.app 可设置为默认打开方式（开发态二进制无效）。"
            )
        }

        guard let bundleId = Bundle.main.bundleIdentifier, !bundleId.isEmpty else {
            return FileAssociationApplyResult(
                succeeded: 0,
                failed: max(1, extensions.count),
                lastError: "缺少 Bundle Identifier，无法注册文件关联。"
            )
        }

        var ok = 0
        var failed = 0
        var lastError: String?
        var seen = Set<String>()

        for raw in extensions {
            let ext = MediaFileTypes.normalizeExtension(raw)
            guard !ext.isEmpty else { continue }
            let bare = String(ext.dropFirst())
            guard seen.insert(bare).inserted else { continue }
            guard let uti = UTType(filenameExtension: bare) else {
                failed += 1
                lastError = "无法识别扩展名 \(ext)"
                continue
            }

            let status = LSSetDefaultRoleHandlerForContentType(
                uti.identifier as CFString,
                .all,
                bundleId as CFString
            )
            if status == noErr {
                ok += 1
            } else {
                failed += 1
                lastError = "关联 \(ext) 失败（OSStatus \(status)）"
            }
        }

        return FileAssociationApplyResult(succeeded: ok, failed: failed, lastError: lastError)
    }
}
