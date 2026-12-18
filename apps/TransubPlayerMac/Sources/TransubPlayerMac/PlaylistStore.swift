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
        if activeIndex < 0 {
            items.remove(atOffsets: offsets)
            activeIndex = -1
            persist()
            return
        }
        let removedBefore = offsets.filter { $0 < activeIndex }.count
        let removedActive = offsets.contains(activeIndex)
        items.remove(atOffsets: offsets)
        if items.isEmpty {
            activeIndex = -1
        } else if removedActive {
            activeIndex = min(activeIndex - removedBefore, items.count - 1)
        } else {
            activeIndex -= removedBefore
        }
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

    /// Peek without committing index — commit via <c>activate</c> after open succeeds.
    func peekNext() -> String? {
        guard !items.isEmpty else { return nil }
        let next = activeIndex + 1
        guard next < items.count else { return nil }
        return items[next]
    }

    func peekPrevious() -> String? {
        guard !items.isEmpty else { return nil }
        let prev = activeIndex - 1
        guard prev >= 0 else { return nil }
        return items[prev]
    }

    func next() -> String? {
        guard let path = peekNext() else { return nil }
        if let idx = items.firstIndex(of: path) { activeIndex = idx }
        return path
    }

    func previous() -> String? {
        guard let path = peekPrevious() else { return nil }
        if let idx = items.firstIndex(of: path) { activeIndex = idx }
        return path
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
