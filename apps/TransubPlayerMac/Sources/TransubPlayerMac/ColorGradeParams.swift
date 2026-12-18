import Foundation

/// mpv video equalizer knobs (−100…100, 0 = neutral). Mirrors Win `ColorGradeParams`.
struct ColorGradeParams: Equatable, Codable {
    static let minValue = -100
    static let maxValue = 100

    var brightness: Int = 0
    var contrast: Int = 0
    var saturation: Int = 0
    var gamma: Int = 0
    var hue: Int = 0
    /// Warm ↔ cool (−100…100). Applied via vf colorbalance.
    var temperature: Int = 0
    /// Lift / crush dark tones. Applied via vf colorlevels.
    var shadows: Int = 0
    /// Lift / crush bright tones. Applied via vf colorlevels.
    var highlights: Int = 0
    /// mpv `sharpen` (−100…100 → blur…sharpen).
    var sharpness: Int = 0

    var isDefault: Bool {
        brightness == 0 && contrast == 0 && saturation == 0 && gamma == 0 && hue == 0
            && temperature == 0 && shadows == 0 && highlights == 0 && sharpness == 0
    }

    var needsVideoFilter: Bool {
        temperature != 0 || shadows != 0 || highlights != 0
    }

    mutating func normalize() {
        brightness = Self.clamp(brightness)
        contrast = Self.clamp(contrast)
        saturation = Self.clamp(saturation)
        gamma = Self.clamp(gamma)
        hue = Self.clamp(hue)
        temperature = Self.clamp(temperature)
        shadows = Self.clamp(shadows)
        highlights = Self.clamp(highlights)
        sharpness = Self.clamp(sharpness)
    }

    mutating func reset() {
        brightness = 0
        contrast = 0
        saturation = 0
        gamma = 0
        hue = 0
        temperature = 0
        shadows = 0
        highlights = 0
        sharpness = 0
    }

    func clone() -> ColorGradeParams { self }

    static func clamp(_ v: Int) -> Int {
        Swift.min(maxValue, Swift.max(minValue, v))
    }

    /// Map UI sharpness (−100…100) to mpv `sharpen` (−2.5…2.5).
    static func toMpvSharpen(_ sharpness: Int) -> Double {
        Double(clamp(sharpness)) / 100.0 * 2.5
    }
}
