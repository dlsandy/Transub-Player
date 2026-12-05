import Foundation

/// Recent local media paths for empty-state / File menu.
@MainActor
final class RecentFilesStore: ObservableObject {
    @Published private(set) var items: [String] = []
    private let limit = 12

    init() {
        items = AppStorageStore.load("recent.json", as: [String].self) ?? []
    }

    func remember(_ path: String) {
        guard !path.contains("://") else { return }
        items.removeAll { $0 == path }
        items.insert(path, at: 0)
        if items.count > limit { items = Array(items.prefix(limit)) }
        AppStorageStore.save(items, as: "recent.json")
    }

    func clear() {
        items = []
        AppStorageStore.save(items, as: "recent.json")
    }
}
