import SwiftUI

/// Compact SF Symbol control used in player chrome — fixed hit target so rows stay even.
struct ChromeIconButton: View {
    enum Role {
        case regular
        case primary
    }

    let systemName: String
    var help: String = ""
    var role: Role = .regular
    var isOn: Bool = false
    var isDanger: Bool = false
    var disabled: Bool = false
    let action: () -> Void

    static let hitSize: CGFloat = 30

    var body: some View {
        Button(action: action) {
            Image(systemName: systemName)
                .font(.system(size: symbolSize, weight: .semibold))
                .symbolRenderingMode(.hierarchical)
                .foregroundStyle(foreground)
                .frame(width: Self.hitSize, height: Self.hitSize)
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .disabled(disabled)
        .opacity(disabled ? 0.35 : 1)
        .help(help)
        .accessibilityLabel(help.isEmpty ? systemName : help)
    }

    private var symbolSize: CGFloat {
        role == .primary ? 16 : 14
    }

    private var foreground: Color {
        if isDanger { return CinemaTheme.danger }
        if isOn { return CinemaTheme.accent }
        return CinemaTheme.text.opacity(0.92)
    }
}
