import AppKit
import SwiftUI

/// SwiftUI host for in-process libmpv OpenGL rendering.
struct MpvVideoView: NSViewRepresentable {
    var onGLReady: (MpvOpenGLView) -> Void

    func makeNSView(context: Context) -> MpvOpenGLView {
        let view = MpvOpenGLView.create()
        view.onGLReady = onGLReady
        return view
    }

    func updateNSView(_ nsView: MpvOpenGLView, context: Context) {
        nsView.onGLReady = onGLReady
    }
}
