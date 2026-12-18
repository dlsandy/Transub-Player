import Foundation

/// Remember last playback position per media path.
enum PlaybackPositionStore {
    private static let name = "playback-positions.json"
    private static var cache: [String: Record]?

    private struct Record: Codable {
        var position: Double
        var savedAt: Double
    }

    static func loadAll() -> [String: Double] {
        Dictionary(uniqueKeysWithValues: loadRecords().map { ($0.key, $0.value.position) })
    }

    static func position(for path: String) -> Double? {
        let v = loadRecords()[path]?.position
        guard let v, v > 2 else { return nil }
        return v
    }

    static func save(path: String, position: Double, duration: Double) {
        guard !path.contains("://") else { return }
        // Duration not known yet — keep any existing bookmark; never wipe on a transient 0.
        guard duration > 1 else { return }
        guard duration > 30, position > 2, position < duration - 5 else {
            clear(path: path)
            return
        }
        var all = loadRecords()
        all[path] = Record(position: position, savedAt: Date().timeIntervalSince1970)
        if all.count > 200 {
            // Keep most recently saved entries (old code pruned by position value — wrong).
            let kept = all.sorted { $0.value.savedAt > $1.value.savedAt }.prefix(200)
            all = Dictionary(uniqueKeysWithValues: kept.map { ($0.key, $0.value) })
        }
        cache = all
        persist(all)
    }

    static func clear(path: String) {
        var all = loadRecords()
        guard all.removeValue(forKey: path) != nil else { return }
        cache = all
        persist(all)
    }

    // MARK: - Disk

    private static func loadRecords() -> [String: Record] {
        if let cache { return cache }
        let url = AppStorageStore.root.appendingPathComponent(name)
        guard let data = try? Data(contentsOf: url) else {
            cache = [:]
            return [:]
        }
        if let records = try? JSONDecoder().decode([String: Record].self, from: data) {
            cache = records
            return records
        }
        // Migrate legacy `[path: position]` payloads.
        if let legacy = try? JSONDecoder().decode([String: Double].self, from: data) {
            let now = Date().timeIntervalSince1970
            let migrated = legacy.mapValues { Record(position: $0, savedAt: now) }
            cache = migrated
            persist(migrated)
            return migrated
        }
        cache = [:]
        return [:]
    }

    private static func persist(_ all: [String: Record]) {
        AppStorageStore.save(all, as: name)
    }
}
