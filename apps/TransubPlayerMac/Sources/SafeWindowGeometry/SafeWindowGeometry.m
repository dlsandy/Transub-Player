#import "SafeWindowGeometry.h"
#import <AppKit/AppKit.h>
#import <objc/runtime.h>

NSNotificationName const TransubZoomButtonClickedNotification =
    @"TransubZoomButtonClickedNotification";

static void *kTransubGuardedWindowKey = &kTransubGuardedWindowKey;
static BOOL sSwizzled = NO;

static void TransubPostZoom(NSWindow *window) {
    if (window == nil) { return; }
    [[NSNotificationCenter defaultCenter]
        postNotificationName:TransubZoomButtonClickedNotification
                      object:window];
}

static BOOL TransubIsGuarded(NSWindow *window) {
    return window != nil && objc_getAssociatedObject(window, kTransubGuardedWindowKey) != nil;
}

static void TransubMarkGuarded(NSWindow *window) {
    objc_setAssociatedObject(window, kTransubGuardedWindowKey, @YES, OBJC_ASSOCIATION_RETAIN_NONATOMIC);
}

@interface NSWindow (TransubFullscreenGuard)
- (void)transub_toggleFullScreen:(id)sender;
- (void)transub_zoom:(id)sender;
- (void)transub_performZoom:(id)sender;
@end

@implementation NSWindow (TransubFullscreenGuard)

- (void)transub_toggleFullScreen:(id)sender {
    if (TransubIsGuarded(self)) {
        NSLog(@"[Transub] blocked toggleFullScreen — immersive path only");
        TransubPostZoom(self);
        return;
    }
    // Not our window — call original via the swizzled IMP chain.
    [self transub_toggleFullScreen:sender];
}

- (void)transub_zoom:(id)sender {
    if (TransubIsGuarded(self)) {
        NSLog(@"[Transub] blocked zoom: — immersive path only");
        TransubPostZoom(self);
        return;
    }
    [self transub_zoom:sender];
}

- (void)transub_performZoom:(id)sender {
    if (TransubIsGuarded(self)) {
        NSLog(@"[Transub] blocked performZoom: — immersive path only");
        TransubPostZoom(self);
        return;
    }
    [self transub_performZoom:sender];
}

@end

static void TransubSwizzle(SEL original, SEL replacement) {
    Method m1 = class_getInstanceMethod([NSWindow class], original);
    Method m2 = class_getInstanceMethod([NSWindow class], replacement);
    if (m1 == NULL || m2 == NULL) { return; }
    method_exchangeImplementations(m1, m2);
}

static void TransubInstallSwizzlesOnce(void) {
    if (sSwizzled) { return; }
    sSwizzled = YES;
    TransubSwizzle(@selector(toggleFullScreen:), @selector(transub_toggleFullScreen:));
    TransubSwizzle(@selector(zoom:), @selector(transub_zoom:));
    // performZoom: exists on some macOS versions / title-bar double-click paths.
    if ([NSWindow instancesRespondToSelector:@selector(performZoom:)]) {
        TransubSwizzle(@selector(performZoom:), @selector(transub_performZoom:));
    }
}

bool TransubSafeSetWindowFrame(NSWindow *window, NSRect frame) {
    if (window == nil) { return false; }
    // Spaces fullscreen + setFrame / exit transition aborts with embedded OpenGL.
    if (window.styleMask & NSWindowStyleMaskFullScreen) {
        NSLog(@"[Transub] refusing setFrame while Spaces fullscreen");
        return false;
    }
    @try {
        // display:NO — never synchronously redraw OpenGL mid-resize.
        [NSAnimationContext runAnimationGroup:^(NSAnimationContext *ctx) {
            ctx.duration = 0;
            ctx.allowsImplicitAnimation = NO;
            [window setFrame:frame display:NO animate:NO];
        } completionHandler:nil];
        return true;
    } @catch (NSException *ex) {
        NSLog(@"[Transub] setFrame threw %@ — %@", ex.name, ex.reason);
        return false;
    }
}

void TransubDisableSpacesFullscreen(NSWindow *window) {
    if (window == nil) { return; }
    @try {
        TransubInstallSwizzlesOnce();
        TransubMarkGuarded(window);

        NSWindowCollectionBehavior behavior = window.collectionBehavior;
        behavior &= ~NSWindowCollectionBehaviorFullScreenPrimary;
        behavior &= ~NSWindowCollectionBehaviorFullScreenAuxiliary;
        behavior |= NSWindowCollectionBehaviorFullScreenNone;
        window.collectionBehavior = behavior;
        window.frameAutosaveName = @"";

        // Green traffic light: ensure it hits zoom: (our swizzle), not a private Spaces path.
        NSButton *zoomBtn = [window standardWindowButton:NSWindowZoomButton];
        if (zoomBtn != nil) {
            zoomBtn.target = window;
            zoomBtn.action = @selector(zoom:);
        }
    } @catch (NSException *ex) {
        NSLog(@"[Transub] disable Spaces FS threw %@ — %@", ex.name, ex.reason);
    }
}

void TransubClearWindowAspectRatio(NSWindow *window) {
    if (window == nil) { return; }
    @try {
        window.resizeIncrements = NSMakeSize(1.0, 1.0);
        window.aspectRatio = NSZeroSize;
        window.contentAspectRatio = NSZeroSize;
    } @catch (NSException *ex) {
        NSLog(@"[Transub] clear aspect threw %@ — %@", ex.name, ex.reason);
    }
}
