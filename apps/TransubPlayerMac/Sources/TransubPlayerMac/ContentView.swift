import SwiftUI

struct ContentView: View {
    @StateObject private var engine = EngineClient()
    @State private var statusText = "Open a video to start · Apple Silicon"

    var body: some View {
        ZStack {
            Color(red: 0.043, green: 0.047, blue: 0.055) // Bg #0B0C0E
                .ignoresSafeArea()

            VStack(spacing: 24) {
                Text("Transub Player")
                    .font(.system(size: 28, weight: .semibold))
                    .foregroundStyle(Color(red: 0.953, green: 0.957, blue: 0.965))

                Text(statusText)
                    .font(.system(size: 14))
                    .foregroundStyle(Color(red: 0.612, green: 0.639, blue: 0.686))
                    .multilineTextAlignment(.center)

                HStack(spacing: 12) {
                    Button("Ping Engine") {
                        Task {
                            let ok = await engine.ping()
                            statusText = ok ? "Engine ready" : "Engine not running — place TransubPlayer.Engine beside the app"
                        }
                    }
                    .buttonStyle(.borderedProminent)

                    Button("Shutdown Engine") {
                        Task { await engine.shutdown() }
                    }
                    .buttonStyle(.bordered)
                }
            }
            .padding(40)
        }
        .frame(minWidth: 720, minHeight: 420)
    }
}
