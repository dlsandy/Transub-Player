import Foundation

enum MpvLocator {
    /// Resolve mpv binary: staged next to app → native/mpv → Homebrew → PATH.
    static func find() -> URL? {
        let fm = FileManager.default
        var candidates: [URL] = []

        // Prefer live Homebrew install (absolute dylib paths) for day-to-day Mac builds.
        candidates.append(URL(fileURLWithPath: "/opt/homebrew/bin/mpv"))
        if let pathMp = which("mpv") {
            candidates.append(pathMp)
        }

        let cwd = URL(fileURLWithPath: fm.currentDirectoryPath)
        candidates.append(cwd.appendingPathComponent("mpv"))
        candidates.append(cwd.appendingPathComponent("mpv/mpv"))

        if let aux = Bundle.main.url(forAuxiliaryExecutable: "mpv") {
            candidates.append(aux)
        }
        if let res = Bundle.main.resourceURL {
            candidates.append(res.appendingPathComponent("mpv/mpv"))
            candidates.append(res.appendingPathComponent("mpv"))
        }

        // Repo layout when launched from .build/.../Debug
        var dir = cwd
        for _ in 0..<8 {
            candidates.append(dir.appendingPathComponent("native/mpv/mpv"))
            let parent = dir.deletingLastPathComponent()
            if parent.path == dir.path { break }
            dir = parent
        }

        for url in candidates {
            if fm.isExecutableFile(atPath: url.path) {
                return url
            }
        }
        return nil
    }

    private static func which(_ name: String) -> URL? {
        let proc = Process()
        proc.executableURL = URL(fileURLWithPath: "/usr/bin/which")
        proc.arguments = [name]
        let out = Pipe()
        proc.standardOutput = out
        proc.standardError = Pipe()
        do {
            try proc.run()
            proc.waitUntilExit()
            let data = out.fileHandleForReading.readDataToEndOfFile()
            guard let line = String(data: data, encoding: .utf8)?
                .trimmingCharacters(in: .whitespacesAndNewlines),
                  !line.isEmpty else { return nil }
            return URL(fileURLWithPath: line)
        } catch {
            return nil
        }
    }
}
