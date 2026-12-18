import Foundation

/// Recent local media paths for empty-state / File menu.
@MainActor
final class RecentFilesStore: ObservableObject {
    @Published private(set) var items: [String] = []

    init() {
        items = AppStorageStore.load("recent.json", as: [String].self) ?? []
    }

    func remember(_ path: String, enabled: Bool = true, limit: Int = 12) {
        guard enabled, !path.contains("://") else { return }
        let cap = max(5, min(50, limit))
        items.removeAll { $0 == path }
        items.insert(path, at: 0)
        if items.count > cap { items = Array(items.prefix(cap)) }
        AppStorageStore.save(items, as: "recent.json")
    }

    func clear() {
        items = []
        AppStorageStore.save(items, as: "recent.json")
    }
}
