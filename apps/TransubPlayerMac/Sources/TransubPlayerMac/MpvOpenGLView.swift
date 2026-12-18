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
///
/// With `MPV_RENDER_PARAM_ADVANCED_CONTROL`, this thread (AppKit main) is the render
/// thread: after every update callback we must `mpv_render_context_update`, and after
/// every `render` we must `report_swap` — or the core waits forever.
final class MpvOpenGLView: NSOpenGLView {
    private var render: OpaquePointer?
    private weak var core: LibmpvCore?
    private let redrawLock = NSLock()
    private var redrawQueued = false
    /// Skip visible draws during brief geometry changes — still update + report_swap.
    private var renderingSuspended = false
    /// Keeps `self` alive while mpv may invoke the update callback from its render thread.
    private var callbackKeepAlive: Unmanaged<MpvOpenGLView>?
    /// Drives `draw` even when AppKit stops dirtying the view (paused / missed update cb).
    /// Without this, VO sits in `flip_page` and pause/commands appear to hang the app.
    private var renderPump: Timer?

    var renderPumpRunning: Bool { renderPump != nil }

    var onGLReady: ((MpvOpenGLView) -> Void)?

    /// True while window geometry is changing — skip visible pixels, still feed VO.
    var geometryGateActive: Bool {
        PlayerFullscreen.isGeometryTransitioning || renderingSuspended || isHidden
    }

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
            ?? NSOpenGLPixelFormat(attributes: [
                UInt32(NSOpenGLPFADoubleBuffer),
                UInt32(NSOpenGLPFAAccelerated),
                UInt32(NSOpenGLPFAColorSize), 24,
                UInt32(NSOpenGLPFAAlphaSize), 8,
                0
            ])
        let view = MpvOpenGLView(frame: .zero, pixelFormat: format) ?? MpvOpenGLView(frame: .zero)
        view.wantsBestResolutionOpenGLSurface = true
        view.autoresizingMask = [.width, .height]
        return view
    }

    deinit {
        stopRenderPump()
        if let render {
            mpv_render_context_set_update_callback(render, nil, nil)
            mpv_render_context_free(render)
        }
        callbackKeepAlive?.release()
        callbackKeepAlive = nil
    }

    func startRenderPump() {
        stopRenderPump()
        // Keep VO fed even while hidden/suspended. A stopped pump during fullscreen exit
        // left flip_page blocked and the command queue (pause etc.) looked frozen.
        // Hidden NSOpenGLView often skips draw(_:) — call feedRenderGate directly.
        let timer = Timer(timeInterval: 1.0 / 30.0, repeats: true) { [weak self] _ in
            guard let self, self.render != nil else { return }
            if self.geometryGateActive {
                self.feedRenderGate()
                return
            }
            self.needsDisplay = true
        }
        RunLoop.main.add(timer, forMode: .common)
        renderPump = timer
    }

    func stopRenderPump() {
        renderPump?.invalidate()
        renderPump = nil
    }

    override func prepareOpenGL() {
        super.prepareOpenGL()
        openGLContext?.makeCurrentContext()
        var swap: GLint = 0
        openGLContext?.setValues(&swap, for: .swapInterval)
        onGLReady?(self)
    }

    override func reshape() {
        super.reshape()
        needsDisplay = true
    }

    func suspendRendering() {
        renderingSuspended = true
        redrawLock.lock()
        redrawQueued = false
        redrawLock.unlock()
        // Unblock VO immediately — do not wait for the next timer tick.
        feedRenderGate()
    }

    func resumeRendering() {
        renderingSuspended = false
        needsDisplay = true
    }

    /// Advance mpv's render gate without drawing pixels (unblocks `flip_page`).
    func feedRenderGate() {
        guard let context = openGLContext, let render else { return }
        context.makeCurrentContext()
        _ = mpv_render_context_update(render)
        skipRenderAndReportSwap(render)
        glClearColor(0, 0, 0, 1)
        glClear(GLbitfield(GL_COLOR_BUFFER_BIT))
        context.flushBuffer()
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

        // Geometry / hide / suspend: never skip report_swap — VO waits in flip_page otherwise,
        // then the libmpv command queue stalls and the app looks frozen after leaving fullscreen.
        if geometryGateActive {
            _ = mpv_render_context_update(render)
            skipRenderAndReportSwap(render)
            glClearColor(0, 0, 0, 1)
            glClear(GLbitfield(GL_COLOR_BUFFER_BIT))
            context.flushBuffer()
            return
        }

        let bounds = convertToBacking(self.bounds)
        let w = Int32(max(1, bounds.width.rounded()))
        let h = Int32(max(1, bounds.height.rounded()))
        if w < 2 || h < 2 {
            skipRenderAndReportSwap(render)
            needsDisplay = true
            return
        }

        var fbo = mpv_opengl_fbo(
            fbo: 0,
            w: w,
            h: h,
            internal_format: 0
        )
        var flip: Int32 = 1
        var blockForTarget: Int32 = 0
        withUnsafeMutablePointer(to: &fbo) { fboPtr in
            withUnsafeMutablePointer(to: &flip) { flipPtr in
                withUnsafeMutablePointer(to: &blockForTarget) { blockPtr in
                    var params: [mpv_render_param] = [
                        mpv_render_param(type: MPV_RENDER_PARAM_OPENGL_FBO, data: fboPtr),
                        mpv_render_param(type: MPV_RENDER_PARAM_FLIP_Y, data: flipPtr),
                        mpv_render_param(type: MPV_RENDER_PARAM_BLOCK_FOR_TARGET_TIME, data: blockPtr),
                        mpv_render_param(type: MPV_RENDER_PARAM_INVALID, data: nil)
                    ]
                    mpv_render_context_render(render, &params)
                }
            }
        }
        context.flushBuffer()
        // Harmless without advanced control; required if it is re-enabled later.
        mpv_render_context_report_swap(render)
    }

    private func skipRenderAndReportSwap(_ render: OpaquePointer) {
        var skip: Int32 = 1
        withUnsafeMutablePointer(to: &skip) { skipPtr in
            var params: [mpv_render_param] = [
                mpv_render_param(type: MPV_RENDER_PARAM_SKIP_RENDERING, data: skipPtr),
                mpv_render_param(type: MPV_RENDER_PARAM_INVALID, data: nil)
            ]
            mpv_render_context_render(render, &params)
        }
        mpv_render_context_report_swap(render)
    }

    func attach(core: LibmpvCore) throws {
        destroyRender()
        renderingSuspended = false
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
        // ADVANCED_CONTROL is unsafe when the render thread is AppKit main: pause /
        // sub-reload wait for report_swap while main can be blocked in drainEvents.
        // Windows uses a dedicated D3D11 thread; Mac must stay on the simple path.
        var ctx: OpaquePointer?
        let err: Int32 = withUnsafeMutablePointer(to: &initParams) { initPtr in
            var params: [mpv_render_param] = [
                mpv_render_param(type: MPV_RENDER_PARAM_API_TYPE, data: api),
                mpv_render_param(type: MPV_RENDER_PARAM_OPENGL_INIT_PARAMS, data: initPtr),
                mpv_render_param(type: MPV_RENDER_PARAM_INVALID, data: nil)
            ]
            return mpv_render_context_create(&ctx, handle, &params)
        }
        if err < 0 {
            throw MpvError.startFailed("render create: \(String(cString: mpv_error_string(err)))")
        }
        render = ctx

        let retained = Unmanaged.passRetained(self)
        callbackKeepAlive = retained
        mpv_render_context_set_update_callback(ctx, { ptr in
            guard let ptr else { return }
            let view = Unmanaged<MpvOpenGLView>.fromOpaque(ptr).takeUnretainedValue()
            view.scheduleRedraw()
        }, retained.toOpaque())
        startRenderPump()
        needsDisplay = true
    }

    fileprivate func scheduleRedraw() {
        redrawLock.lock()
        let already = redrawQueued
        redrawQueued = true
        redrawLock.unlock()
        if already { return }
        DispatchQueue.main.async { [weak self] in
            self?.applyRenderUpdate()
        }
    }

    private func applyRenderUpdate() {
        redrawLock.lock()
        redrawQueued = false
        redrawLock.unlock()
        guard let render else { return }
        // Always consume the update callback — even while suspended.
        let flags = mpv_render_context_update(render)
        if geometryGateActive {
            // Hidden views may not draw — unblock VO here.
            skipRenderAndReportSwap(render)
            return
        }
        if flags & UInt64(MPV_RENDER_UPDATE_FRAME.rawValue) != 0 {
            needsDisplay = true
        }
    }

    func destroyRender() {
        let tearDown = { [self] in
            stopRenderPump()
            renderingSuspended = true
            openGLContext?.makeCurrentContext()
            if let render {
                mpv_render_context_set_update_callback(render, nil, nil)
                mpv_render_context_free(render)
            }
            self.render = nil
            self.core = nil
            if let keep = callbackKeepAlive {
                keep.release()
                callbackKeepAlive = nil
            }
            redrawLock.lock()
            redrawQueued = false
            redrawLock.unlock()
        }
        if Thread.isMainThread {
            tearDown()
        } else {
            DispatchQueue.main.async(execute: tearDown)
        }
    }
}
