import SwiftUI

/// Dark-cinema tokens — aligned with docs/ui-2.0-visual-language.md (Mac Assets, not shared XAML).
/// Mac chrome uses SF Pro + SF Symbols; bars sit on ultraThinMaterial over these colors.
enum CinemaTheme {
    static let bg = Color(red: 0.043, green: 0.047, blue: 0.055) // #0B0C0E
    static let surface = Color(red: 0.086, green: 0.094, blue: 0.110) // #16181C
    static let surfaceRaised = Color(red: 0.118, green: 0.129, blue: 0.149) // #1E2126
    static let line = Color(red: 0.165, green: 0.180, blue: 0.212) // #2A2E36
    static let text = Color(red: 0.953, green: 0.957, blue: 0.965) // #F3F4F6
    static let muted = Color(red: 0.612, green: 0.639, blue: 0.686) // #9CA3AF
    static let accent = Color(red: 0.973, green: 0.714, blue: 0.176) // #F8B62D
    static let success = Color(red: 0.204, green: 0.827, blue: 0.600) // #34D399
    static let warn = Color(red: 0.984, green: 0.749, blue: 0.141) // #FBBF24
    static let danger = Color(red: 0.973, green: 0.443, blue: 0.443) // #F87171
}
