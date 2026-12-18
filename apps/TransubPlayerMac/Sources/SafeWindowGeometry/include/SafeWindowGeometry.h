#pragma once

#import <AppKit/AppKit.h>
#import <stdbool.h>

NS_ASSUME_NONNULL_BEGIN

/// Posted when the traffic-light zoom (green) button would have run AppKit zoom/fullscreen.
/// `object` is the NSWindow. Swift must handle immersive enter/leave — never AppKit Spaces FS.
FOUNDATION_EXPORT NSNotificationName const TransubZoomButtonClickedNotification;

/// setFrame under @try/@catch with display:NO (safe with embedded OpenGL).
bool TransubSafeSetWindowFrame(NSWindow *window, NSRect frame);

/// Block Spaces fullscreen and reroute green-button zoom to TransubZoomButtonClickedNotification.
void TransubDisableSpacesFullscreen(NSWindow *window);

/// Clear aspect-ratio constraints so immersive enter/exit setFrame cannot fight AppKit.
void TransubClearWindowAspectRatio(NSWindow *window);

NS_ASSUME_NONNULL_END
