import AppKit

/// Menu-bar tray: show window / quit (Windows tray parity, simplified).
final class TrayController: NSObject {
    private var item: NSStatusItem?
    private var showHandler: (() -> Void)?
    private var quitHandler: (() -> Void)?

    func install(show: @escaping () -> Void, quit: @escaping () -> Void) {
        showHandler = show
        quitHandler = quit
        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        if let icon = BrandAssets.trayIcon {
            icon.size = NSSize(width: 18, height: 18)
            item.button?.image = icon
            item.button?.imagePosition = .imageOnly
        } else {
            item.button?.title = "TP"
        }
        item.button?.toolTip = "Transub Player"
        let menu = NSMenu()
        let showItem = menu.addItem(withTitle: "Show", action: #selector(onShow), keyEquivalent: "")
        showItem.target = self
        menu.addItem(NSMenuItem.separator())
        let quitItem = menu.addItem(withTitle: "Quit", action: #selector(onQuit), keyEquivalent: "q")
        quitItem.target = self
        item.menu = menu
        self.item = item
    }

    @objc private func onShow() { showHandler?() }
    @objc private func onQuit() { quitHandler?() }

    func uninstall() {
        if let item { NSStatusBar.system.removeStatusItem(item) }
        self.item = nil
    }
}
