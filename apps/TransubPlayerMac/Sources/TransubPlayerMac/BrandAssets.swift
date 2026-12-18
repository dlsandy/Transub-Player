import AppKit

/// Brand images shipped in the SPM resource bundle / .app Resources.
enum BrandAssets {
    static var appIcon: NSImage? {
        image(named: "AppIcon", extensions: ["icns", "png"])
    }

    static var trayIcon: NSImage? {
        if let img = image(named: "TrayIcon", extensions: ["png"]) {
            img.isTemplate = false
            return img
        }
        return appIcon
    }

    /// Same asset as Windows idle canvas (`Assets/brand-wordmark.png`).
    static var brandWordmark: NSImage? {
        image(named: "brand-wordmark", extensions: ["png"])
    }

    static func applyDockIcon() {
        guard let icon = appIcon else { return }
        NSApplication.shared.applicationIconImage = icon
    }

    private static func image(named name: String, extensions: [String]) -> NSImage? {
        for ext in extensions {
            for bundle in candidateBundles {
                if let url = bundle.url(forResource: name, withExtension: ext),
                   let img = NSImage(contentsOf: url) {
                    return img
                }
            }
            if let root = Bundle.main.resourceURL {
                let url = root.appendingPathComponent("\(name).\(ext)")
                if let img = NSImage(contentsOf: url) { return img }
            }
            if let exe = Bundle.main.executableURL?.deletingLastPathComponent() {
                let url = exe.appendingPathComponent("\(name).\(ext)")
                if let img = NSImage(contentsOf: url) { return img }
            }
        }
        return nil
    }

    private static var candidateBundles: [Bundle] {
        var list: [Bundle] = [.main]
        #if SWIFT_PACKAGE
        list.insert(Bundle.module, at: 0)
        #endif
        return list
    }
}
