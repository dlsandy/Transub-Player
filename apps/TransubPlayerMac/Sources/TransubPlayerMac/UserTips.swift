import Foundation

/// One-time UX tips persisted via `MacPlayerSettings.dismissedTips` (Win `UserTips` parity).
enum UserTips {
    static let setupWizard = "setup-wizard"
    static let startupChecklist = "startup-checklist"

    static func shouldShow(_ settings: MacPlayerSettings, _ id: String) -> Bool {
        let needle = id.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !needle.isEmpty else { return false }
        return !settings.dismissedTips.contains {
            $0.caseInsensitiveCompare(needle) == .orderedSame
        }
    }

    static func dismiss(_ settings: inout MacPlayerSettings, _ id: String, save: Bool = true) {
        let needle = id.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !needle.isEmpty else { return }
        if settings.dismissedTips.contains(where: { $0.caseInsensitiveCompare(needle) == .orderedSame }) {
            return
        }
        settings.dismissedTips.append(needle)
        if save { settings.save() }
    }
}
