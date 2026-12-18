import SwiftUI

/// Win SubtitleCat picker — search results list with Skip / Use.
struct OnlineSubtitlePickerSheet: View {
    @EnvironmentObject private var session: PlayerSession
    @Environment(\.dismiss) private var dismiss

    let mediaPath: String
    let onPicked: (OnlineSubtitleResult?) -> Void

    @State private var results: [OnlineSubtitleResult] = []
    @State private var selected: OnlineSubtitleResult?
    @State private var note: String?
    @State private var status = "正在搜索…"
    @State private var busy = true
    @State private var provider: OnlineSubtitleProvider = .subtitleCat
    @State private var queryText = ""

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("在线字幕")
                .font(.headline)
            Text(queryText.isEmpty ? " " : "关键词：\(queryText)")
                .font(.caption)
                .foregroundStyle(.secondary)
                .lineLimit(2)

            Picker("来源", selection: $provider) {
                ForEach(OnlineSubtitleProvider.allCases) { p in
                    Text(p.label).tag(p)
                }
            }
            .pickerStyle(.segmented)
            .disabled(busy)
            .onChange(of: provider) { _, _ in
                Task { await search(providerOnly: true) }
            }

            if busy {
                ProgressView(status)
                    .frame(maxWidth: .infinity, alignment: .leading)
            } else if let note, !note.isEmpty {
                Text(note)
                    .font(.caption)
                    .foregroundStyle(.orange)
            }

            List(selection: Binding(
                get: { selected?.id },
                set: { id in selected = results.first { $0.id == id } }
            )) {
                ForEach(results) { row in
                    VStack(alignment: .leading, spacing: 2) {
                        Text(row.title)
                            .lineLimit(2)
                        HStack(spacing: 8) {
                            Text(row.source)
                            if row.downloads > 0 {
                                Text("↓\(row.downloads)")
                            }
                            if !row.size.isEmpty {
                                Text(row.size)
                            }
                        }
                        .font(.caption2)
                        .foregroundStyle(.secondary)
                    }
                    .tag(row.id)
                    .contentShape(Rectangle())
                    .onTapGesture { selected = row }
                    .onTapGesture(count: 2) {
                        selected = row
                        confirm()
                    }
                }
            }
            .frame(minHeight: 280)
            .disabled(busy)

            HStack {
                Button("跳过") {
                    onPicked(nil)
                    dismiss()
                }
                .keyboardShortcut(.cancelAction)
                Spacer()
                Button("使用所选") {
                    confirm()
                }
                .keyboardShortcut(.defaultAction)
                .disabled(selected == nil || busy)
            }
        }
        .padding(16)
        .frame(width: 520, height: 440)
        .task { await search(providerOnly: false) }
        .interactiveDismissDisabled(busy)
    }

    private func confirm() {
        onPicked(selected)
        dismiss()
    }

    private func search(providerOnly: Bool) async {
        busy = true
        status = "正在搜索…"
        selected = nil
        let query = MediaSearchQuery.build(fromPath: mediaPath)
        queryText = ([query.primary] + query.alternates).filter { !$0.isEmpty }.joined(separator: " · ")
        do {
            if providerOnly {
                results = try await OnlineSubtitleClient.searchProvider(provider, query: query)
                note = results.isEmpty ? "无结果" : nil
            } else {
                let (list, n) = try await OnlineSubtitleClient.searchWithFallback(query: query)
                results = list
                note = n
                if list.allSatisfy({ $0.source == "迅雷" }) {
                    provider = .xunlei
                } else if !list.isEmpty {
                    provider = .subtitleCat
                }
            }
            selected = results.first
            status = results.isEmpty ? "无匹配结果" : "共 \(results.count) 条"
        } catch {
            results = []
            note = error.localizedDescription
            status = "搜索失败"
        }
        busy = false
    }
}
