import Foundation

/// 可重建缓存管理：仅统计并清理缩略图、预览和网络缓存，严禁触碰传输暂存、恢复目录、未保存编辑副本及持久化数据。
struct MobileCacheManager: Sendable {
    /// 严禁统计或清理的受保护目录名（统一按小写匹配）。
    static let protectedDirectoryNames: Set<String> = [
        "transfertasks",
        "lanstashtasks",
        "sharetransfers",
        "pendingtransfers",
        "staging",
        "writeback",
        "localfiles",
        "recovery",
        "mobileextensions",
        "application support",
        "com.apple.nsurlsessiond",
    ]

    /// `temporaryDirectory` 中允许清理的只读可重建预览缓存前缀。
    /// 严禁纳入 `LanStashOffice-`、`LanStashTextSave-`、`ChatSending-` 等可能含未保存修改或进行中操作的目录。
    static let regenerableTemporaryPrefixes: [String] = [
        "LanStashPhotos",
        "LanStashChatAudio",
        "LanStashPreview-",
        "LanStashPDF-",
        "LanStashText-",
    ]

    let cachesDirectories: [URL]
    let temporaryDirectory: URL?
    let excludedDirectoryNames: Set<String>
    let clearsSharedURLCache: Bool

    init(
        cachesDirectories: [URL],
        temporaryDirectory: URL? = nil,
        excludedDirectoryNames: Set<String> = MobileCacheManager.protectedDirectoryNames,
        clearsSharedURLCache: Bool = false
    ) {
        self.cachesDirectories = cachesDirectories
        self.temporaryDirectory = temporaryDirectory
        self.excludedDirectoryNames = Set(excludedDirectoryNames.map { $0.lowercased() })
        self.clearsSharedURLCache = clearsSharedURLCache
    }

    static var live: MobileCacheManager {
        MobileCacheManager(
            cachesDirectories: FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask),
            temporaryDirectory: FileManager.default.temporaryDirectory,
            excludedDirectoryNames: protectedDirectoryNames,
            clearsSharedURLCache: true
        )
    }

    /// 使用 App 当前语言格式化缓存体积。
    static func formatByteCount(_ bytes: Int64, locale: Locale) -> String {
        let clamped = max(Int64(0), bytes)
        return ByteCountFormatStyle(style: .file).locale(locale).format(clamped)
    }

    /// 异步计算当前可安全清理的缓存总字节数。
    func calculateCacheSize() async -> Int64 {
        let manager = self
        return await Task.detached(priority: .utility) {
            manager.calculateCacheSizeSync()
        }.value
    }

    /// 异步清理可安全重建的缓存，返回释放的字节数。
    func clearCaches() async -> Int64 {
        let manager = self
        return await Task.detached(priority: .utility) {
            manager.clearCachesSync()
        }.value
    }

    func calculateCacheSizeSync() -> Int64 {
        let fileManager = FileManager.default
        var total: Int64 = 0

        for directory in cachesDirectories {
            total += directoryCacheSize(at: directory, fileManager: fileManager)
        }

        if let temporaryDirectory {
            for itemURL in regenerableTemporaryItems(in: temporaryDirectory, fileManager: fileManager) {
                total += entrySize(at: itemURL, fileManager: fileManager)
            }
        }

        if clearsSharedURLCache {
            // `URLCache.shared` 的磁盘文件通常位于 `Caches` 目录内；仅当扫描值低于其磁盘记录时取较大值，避免重复叠加。
            let diskUsage = Int64(max(0, URLCache.shared.currentDiskUsage))
            total = max(total, diskUsage)
        }

        return total
    }

    @discardableResult
    func clearCachesSync() -> Int64 {
        let before = calculateCacheSizeSync()
        let fileManager = FileManager.default

        if clearsSharedURLCache {
            URLCache.shared.removeAllCachedResponses()
        }

        for directory in cachesDirectories {
            clearDirectory(at: directory, fileManager: fileManager)
        }

        if let temporaryDirectory {
            for itemURL in regenerableTemporaryItems(in: temporaryDirectory, fileManager: fileManager) {
                try? fileManager.removeItem(at: itemURL)
            }
        }

        let after = calculateCacheSizeSync()
        return max(Int64(0), before - after)
    }

    private func directoryCacheSize(at directory: URL, fileManager: FileManager) -> Int64 {
        guard let entries = try? fileManager.contentsOfDirectory(
            at: directory,
            includingPropertiesForKeys: [.isDirectoryKey, .isSymbolicLinkKey, .fileSizeKey, .totalFileAllocatedSizeKey],
            options: [.skipsHiddenFiles]
        ) else { return 0 }

        var total: Int64 = 0
        for entry in entries {
            guard !isExcluded(entry) else { continue }
            total += entrySize(at: entry, fileManager: fileManager)
        }
        return total
    }

    private func clearDirectory(at directory: URL, fileManager: FileManager) {
        guard let entries = try? fileManager.contentsOfDirectory(
            at: directory,
            includingPropertiesForKeys: [.isDirectoryKey, .isSymbolicLinkKey],
            options: [.skipsHiddenFiles]
        ) else { return }

        for entry in entries {
            guard !isExcluded(entry) else { continue }
            let values = try? entry.resourceValues(forKeys: [.isSymbolicLinkKey, .isDirectoryKey])
            if values?.isSymbolicLink == true { continue }

            if values?.isDirectory == true, containsExcludedSubdirectory(at: entry, fileManager: fileManager) {
                clearDirectory(at: entry, fileManager: fileManager)
            } else {
                try? fileManager.removeItem(at: entry)
            }
        }
    }

    private func regenerableTemporaryItems(in directory: URL, fileManager: FileManager) -> [URL] {
        guard let entries = try? fileManager.contentsOfDirectory(
            at: directory,
            includingPropertiesForKeys: [.isDirectoryKey, .isSymbolicLinkKey],
            options: [.skipsHiddenFiles]
        ) else { return [] }

        return entries.filter { entry in
            guard !isExcluded(entry) else { return false }
            let name = entry.lastPathComponent
            return Self.regenerableTemporaryPrefixes.contains { prefix in
                name == prefix || name.hasPrefix(prefix)
            }
        }
    }

    private func entrySize(at url: URL, fileManager: FileManager) -> Int64 {
        guard let values = try? url.resourceValues(forKeys: [.isDirectoryKey, .isSymbolicLinkKey, .fileSizeKey]) else {
            return 0
        }
        if values.isSymbolicLink == true { return 0 }
        if values.isDirectory != true {
            return Int64(max(0, values.fileSize ?? 0))
        }

        guard let children = try? fileManager.contentsOfDirectory(
            at: url,
            includingPropertiesForKeys: [.isDirectoryKey, .isSymbolicLinkKey, .fileSizeKey],
            options: [.skipsHiddenFiles]
        ) else { return 0 }

        var total: Int64 = 0
        for child in children {
            guard !isExcluded(child) else { continue }
            total += entrySize(at: child, fileManager: fileManager)
        }
        return total
    }

    private func containsExcludedSubdirectory(at directory: URL, fileManager: FileManager) -> Bool {
        guard let children = try? fileManager.contentsOfDirectory(
            at: directory,
            includingPropertiesForKeys: [.isDirectoryKey, .isSymbolicLinkKey],
            options: [.skipsHiddenFiles]
        ) else { return false }

        for child in children {
            if isExcluded(child) { return true }
            let values = try? child.resourceValues(forKeys: [.isDirectoryKey, .isSymbolicLinkKey])
            if values?.isSymbolicLink == true { return true }
            if values?.isDirectory == true, containsExcludedSubdirectory(at: child, fileManager: fileManager) {
                return true
            }
        }
        return false
    }

    private func isExcluded(_ url: URL) -> Bool {
        excludedDirectoryNames.contains(url.lastPathComponent.lowercased())
    }
}
