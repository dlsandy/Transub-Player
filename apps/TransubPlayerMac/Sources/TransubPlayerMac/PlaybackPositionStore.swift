import Foundation

/// Remember last playback position per media path.
enum PlaybackPositionStore {
    private static let name = "playback-positions.json"

    static func loadAll() -> [String: Double] {
        AppStorageStore.load(name, as: [String: Double].self) ?? [:]
    }

    static func position(for path: String) -> Double? {
        let v = loadAll()[path]
        guard let v, v > 2 else { return nil }
        return v
    }

    static func save(path: String, position: Double, duration: Double) {
        guard !path.contains("://") else { return }
        guard duration > 30, position > 2, position < duration - 5 else {
            clear(path: path)
            return
        }
        var all = loadAll()
        all[path] = position
        if all.count > 200 {
            let kept = all.sorted { $0.value > $1.value }.prefix(200).map { ($0.key, $0.value) }
            all = Dictionary(uniqueKeysWithValues: kept)
        }
        AppStorageStore.save(all, as: name)
    }

    static func clear(path: String) {
        var all = loadAll()
        all.removeValue(forKey: path)
        AppStorageStore.save(all, as: name)
    }
}
