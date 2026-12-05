import Foundation

@MainActor
final class PlaylistStore: ObservableObject {
    @Published private(set) var items: [String] = []
    @Published var activeIndex: Int = -1

    init() {
        items = AppStorageStore.load("playlist.json", as: [String].self) ?? []
    }

    func replace(_ paths: [String]) {
        items = paths
        activeIndex = paths.isEmpty ? -1 : 0
        persist()
    }

    func append(_ paths: [String]) {
        for p in paths where !items.contains(p) {
            items.append(p)
        }
        persist()
    }

    func remove(at offsets: IndexSet) {
        items.remove(atOffsets: offsets)
        if activeIndex >= items.count { activeIndex = items.count - 1 }
        persist()
    }

    var current: String? {
        guard activeIndex >= 0, activeIndex < items.count else { return nil }
        return items[activeIndex]
    }

    func activate(_ path: String) {
        if let idx = items.firstIndex(of: path) {
            activeIndex = idx
        }
    }

    func next() -> String? {
        guard !items.isEmpty else { return nil }
        let next = activeIndex + 1
        guard next < items.count else { return nil }
        activeIndex = next
        return items[next]
    }

    func previous() -> String? {
        guard !items.isEmpty else { return nil }
        let prev = activeIndex - 1
        guard prev >= 0 else { return nil }
        activeIndex = prev
        return items[prev]
    }

    func clear() {
        items = []
        activeIndex = -1
        persist()
    }

    private func persist() {
        AppStorageStore.save(items, as: "playlist.json")
    }
}

@MainActor
final class FavoritesStore: ObservableObject {
    @Published private(set) var items: [String] = []

    init() {
        items = AppStorageStore.load("favorites.json", as: [String].self) ?? []
    }

    func toggle(_ path: String) {
        if let idx = items.firstIndex(of: path) {
            items.remove(at: idx)
        } else {
            items.insert(path, at: 0)
        }
        AppStorageStore.save(items, as: "favorites.json")
    }

    func contains(_ path: String) -> Bool {
        items.contains(path)
    }
}
