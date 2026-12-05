import AppKit
import CMpv
import OpenGL.GL

private func mpvGetProcAddress(
    _ ctx: UnsafeMutableRawPointer?,
    _ name: UnsafePointer<CChar>?
) -> UnsafeMutableRawPointer? {
    guard let name else { return nil }
    let symbolName = String(cString: name) as CFString
    return CFBundleGetFunctionPointerForName(
        CFBundleGetBundleWithIdentifier("com.apple.opengl" as CFString),
        symbolName
    )
}

/// OpenGL surface that renders libmpv frames into the SwiftUI host (in-process embed).
final class MpvOpenGLView: NSOpenGLView {
    private var render: OpaquePointer?
    private weak var core: LibmpvCore?

    var onGLReady: ((MpvOpenGLView) -> Void)?

    static func create() -> MpvOpenGLView {
        let attrs: [NSOpenGLPixelFormatAttribute] = [
            UInt32(NSOpenGLPFADoubleBuffer),
            UInt32(NSOpenGLPFAOpenGLProfile),
            UInt32(NSOpenGLProfileVersion3_2Core),
            UInt32(NSOpenGLPFAAccelerated),
            UInt32(NSOpenGLPFAColorSize), 24,
            UInt32(NSOpenGLPFAAlphaSize), 8,
            0
        ]
        let format = NSOpenGLPixelFormat(attributes: attrs)
        let view = MpvOpenGLView(frame: .zero, pixelFormat: format)!
        view.wantsBestResolutionOpenGLSurface = true
        view.autoresizingMask = [.width, .height]
        return view
    }

    deinit {
        destroyRender()
    }

    override func prepareOpenGL() {
        super.prepareOpenGL()
        openGLContext?.makeCurrentContext()
        var swap: GLint = 1
        openGLContext?.setValues(&swap, for: .swapInterval)
        onGLReady?(self)
    }

    override func reshape() {
        super.reshape()
        needsDisplay = true
    }

    override func draw(_ dirtyRect: NSRect) {
        guard let context = openGLContext else { return }
        context.makeCurrentContext()
        guard let render else {
            glClearColor(0, 0, 0, 1)
            glClear(GLbitfield(GL_COLOR_BUFFER_BIT))
            context.flushBuffer()
            return
        }

        let bounds = convertToBacking(self.bounds)
        var fbo = mpv_opengl_fbo(
            fbo: 0,
            w: Int32(max(1, bounds.width.rounded())),
            h: Int32(max(1, bounds.height.rounded())),
            internal_format: 0
        )
        var flip: Int32 = 1
        withUnsafeMutablePointer(to: &fbo) { fboPtr in
            withUnsafeMutablePointer(to: &flip) { flipPtr in
                var params: [mpv_render_param] = [
                    mpv_render_param(type: MPV_RENDER_PARAM_OPENGL_FBO, data: fboPtr),
                    mpv_render_param(type: MPV_RENDER_PARAM_FLIP_Y, data: flipPtr),
                    mpv_render_param(type: MPV_RENDER_PARAM_INVALID, data: nil)
                ]
                mpv_render_context_render(render, &params)
            }
        }
        context.flushBuffer()
    }

    func attach(core: LibmpvCore) throws {
        destroyRender()
        self.core = core
        guard let handle = core.rawHandle else {
            throw MpvError.startFailed("libmpv handle missing")
        }
        openGLContext?.makeCurrentContext()

        var initParams = mpv_opengl_init_params(
            get_proc_address: mpvGetProcAddress,
            get_proc_address_ctx: nil
        )
        let api = strdup(MPV_RENDER_API_TYPE_OPENGL)
        defer { free(api) }
        var advanced: Int32 = 0
        var ctx: OpaquePointer?
        let err: Int32 = withUnsafeMutablePointer(to: &initParams) { initPtr in
            withUnsafeMutablePointer(to: &advanced) { advPtr in
                var params: [mpv_render_param] = [
                    mpv_render_param(type: MPV_RENDER_PARAM_API_TYPE, data: api),
                    mpv_render_param(type: MPV_RENDER_PARAM_OPENGL_INIT_PARAMS, data: initPtr),
                    mpv_render_param(type: MPV_RENDER_PARAM_ADVANCED_CONTROL, data: advPtr),
                    mpv_render_param(type: MPV_RENDER_PARAM_INVALID, data: nil)
                ]
                return mpv_render_context_create(&ctx, handle, &params)
            }
        }
        if err < 0 {
            throw MpvError.startFailed("render create: \(String(cString: mpv_error_string(err)))")
        }
        render = ctx

        mpv_render_context_set_update_callback(ctx, { ptr in
            guard let ptr else { return }
            let view = Unmanaged<MpvOpenGLView>.fromOpaque(ptr).takeUnretainedValue()
            DispatchQueue.main.async { view.needsDisplay = true }
        }, Unmanaged.passUnretained(self).toOpaque())
        needsDisplay = true
    }

    func destroyRender() {
        if let render {
            mpv_render_context_set_update_callback(render, nil, nil)
            mpv_render_context_free(render)
        }
        render = nil
        core = nil
    }
}
