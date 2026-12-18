import AppKit
import SwiftUI

/// Right-click menu on the video surface — native NSMenu so nested items open on hover.
/// SwiftUI `.contextMenu` rebuilds when `@Published` playback state ticks and dismisses submenus.
struct PlayerContextMenuModifier: ViewModifier {
    @EnvironmentObject private var session: PlayerSession
    @EnvironmentObject private var mpv: MpvPlayer

    func body(content: Content) -> some View {
        content.overlay {
            PlayerContextMenuCatcher(session: session, mpv: mpv)
        }
    }
}

extension View {
    func playerContextMenu() -> some View {
        modifier(PlayerContextMenuModifier())
    }
}

// MARK: - AppKit catcher (right-click only; left clicks pass through)

private struct PlayerContextMenuCatcher: NSViewRepresentable {
    var session: PlayerSession
    var mpv: MpvPlayer

    func makeNSView(context: Context) -> PlayerContextMenuCatcherView {
        let view = PlayerContextMenuCatcherView()
        view.host.session = session
        view.host.mpv = mpv
        return view
    }

    func updateNSView(_ nsView: PlayerContextMenuCatcherView, context: Context) {
        nsView.host.session = session
        nsView.host.mpv = mpv
    }
}

final class PlayerContextMenuCatcherView: NSView {
    let host = PlayerContextMenuHost()

    override var isFlipped: Bool { true }

    /// Only intercept right-clicks so SwiftUI tap / hover chrome keep working.
    override func hitTest(_ point: NSPoint) -> NSView? {
        guard let event = NSApp.currentEvent else { return nil }
        switch event.type {
        case .rightMouseDown, .rightMouseUp, .rightMouseDragged:
            return super.hitTest(point)
        default:
            return nil
        }
    }

    override func rightMouseDown(with event: NSEvent) {
        let menu = host.makeMenu()
        NSMenu.popUpContextMenu(menu, with: event, for: self)
    }
}

@MainActor
final class PlayerContextMenuHost {
    weak var session: PlayerSession?
    weak var mpv: MpvPlayer?
    private var retainedProxies: [MenuActionProxy] = []

    func makeMenu() -> NSMenu {
        retainedProxies.removeAll(keepingCapacity: true)
        guard let session, let mpv else { return NSMenu() }
        return PlayerContextMenuBuilder.makeMenu(session: session, mpv: mpv) { [weak self] proxy in
            self?.retainedProxies.append(proxy)
        }
    }
}
