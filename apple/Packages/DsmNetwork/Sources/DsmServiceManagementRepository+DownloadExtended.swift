import DsmCore
import DsmLocalization
import Foundation

extension DsmServiceManagementRepository {
    private func requireDS2Capability(_ apiName: String, preferredVersion: Int? = nil) throws -> (ApiCapability, Int) {
        guard let capability = capabilities[apiName],
              let version = preferredVersion ?? capability.selectedVersion,
              capability.minVersion <= version,
              capability.maxVersion >= version else {
            throw AppError(
                category: .apiUnavailable,
                isRetryable: false,
                safeUserMessage: L10n.string("shared.2096260091060844")
            )
        }
        return (capability, version)
    }

    private func ds2Call(
        _ apiName: String,
        method: String,
        preferredVersion: Int? = nil,
        parameters: [String: DsmParameterValue] = [:],
        emptySuccessPayload: DsmDynamicJSON? = nil
    ) async throws -> DsmDynamicJSON {
        let (capability, version) = try requireDS2Capability(apiName, preferredVersion: preferredVersion)
        do {
            return try await client.call(
                path: capability.path,
                api: capability.name,
                version: version,
                method: method,
                requestFormat: capability.requestFormat,
                parameters: parameters,
                credential: credential,
                as: DsmDynamicJSON.self,
                emptySuccessPayload: emptySuccessPayload
            )
        } catch let error as DsmNetworkError {
            throw DsmErrorMapper.map(error)
        }
    }

    private func ds2CallVoid(
        _ apiName: String,
        method: String,
        preferredVersion: Int? = nil,
        parameters: [String: DsmParameterValue] = [:]
    ) async throws {
        let (capability, version) = try requireDS2Capability(apiName, preferredVersion: preferredVersion)
        do {
            try await client.callVoid(
                path: capability.path,
                api: capability.name,
                version: version,
                method: method,
                requestFormat: capability.requestFormat,
                parameters: parameters,
                credential: credential
            )
        } catch let error as DsmNetworkError {
            throw DsmErrorMapper.map(error)
        }
    }

    // MARK: - 代理转发既有任务改路径与 RSS 单站点刷新

    public func refreshDownloadRSSSite(_ site: DownloadRSSSite) async throws -> DownloadRSSRefreshReceipt {
        try await refreshDownloadRSSSite(site, willSubmit: {})
    }

    public func changeDownloadTaskDestination(task: DownloadStationTask, destination: String) async throws -> MutationResult {
        let normalized = destination.trimmingCharacters(in: .whitespacesAndNewlines)
        let stripped = normalized.hasPrefix("/") ? String(normalized.dropFirst()) : normalized
        let change = DownloadTaskDestinationChange(task: task, destination: stripped)
        let outcome = try await changeDownloadTaskDestination(change, willSubmit: {})
        switch outcome {
        case .complete:
            return try MutationResult(
                status: .confirmedSuccess,
                operation: "downloadDestinationEdit",
                submitted: true,
                requiresRefresh: true,
                counts: MutationResultCounts(succeeded: 1, failed: 0, unknown: 0),
                errorCategory: nil,
                localizationKey: "downloads.toast.destination_changed",
                diagnosticTag: "download.destination.complete"
            )
        case .pending:
            return try MutationResult(
                status: .submittedButUnverified,
                operation: "downloadDestinationEdit",
                submitted: true,
                requiresRefresh: true,
                counts: MutationResultCounts(succeeded: 0, failed: 0, unknown: 1),
                errorCategory: .unknown,
                localizationKey: "download.edit.changed",
                diagnosticTag: "download.destination.pending"
            )
        case .denied:
            return try MutationResult(
                status: .permissionDenied,
                operation: "downloadDestinationEdit",
                submitted: false,
                requiresRefresh: false,
                counts: MutationResultCounts(succeeded: 0, failed: 1, unknown: 0),
                errorCategory: .permission,
                localizationKey: "download.edit.changed",
                diagnosticTag: "download.destination.denied"
            )
        case .changed, .rejected:
            return try MutationResult(
                status: .confirmedFailure,
                operation: "downloadDestinationEdit",
                submitted: false,
                requiresRefresh: true,
                counts: MutationResultCounts(succeeded: 0, failed: 1, unknown: 0),
                errorCategory: .conflict,
                localizationKey: "download.edit.changed",
                diagnosticTag: "download.destination.rejected"
            )
        case .cancelledBeforeSubmission:
            return try MutationResult(
                status: .cancelledBeforeSubmission,
                operation: "downloadDestinationEdit",
                submitted: false,
                requiresRefresh: false,
                counts: MutationResultCounts(succeeded: 0, failed: 0, unknown: 0),
                errorCategory: nil,
                localizationKey: "download.edit.changed",
                diagnosticTag: "download.destination.cancelled"
            )
        }
    }

    // MARK: - 批量链接与认证创建

    public func createDownloadTasksBatch(
        uris: [String],
        destination: String?,
        username: String?,
        password: String?
    ) async throws {
        let cleaned = uris.map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }.filter { !$0.isEmpty }
        guard !cleaned.isEmpty else { return }
        if capabilities[DsmAPIName.downloadStation2Task] != nil {
            var params: [String: DsmParameterValue] = [
                "type": .string("url"),
                "url": .stringArray(cleaned),
                "create_list": .boolean(false)
            ]
            if let destination, !destination.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                let normalized = destination.trimmingCharacters(in: .whitespacesAndNewlines)
                params["destination"] = .string(normalized.hasPrefix("/") ? String(normalized.dropFirst()) : normalized)
            }
            if let username, !username.isEmpty {
                params["username"] = .string(username)
                params["password"] = .string(password ?? "")
            }
            _ = try await ds2Call(
                DsmAPIName.downloadStation2Task,
                method: "create",
                preferredVersion: 2,
                parameters: params,
                emptySuccessPayload: .object([:])
            )
            return
        }
        // 降级到公开接口逐条提交。
        for uri in cleaned {
            try await createDownloadTask(uri: uri, destination: destination)
        }
    }

    // MARK: - BT 子文件与优先级管理

    public func loadDownloadTaskBTFiles(taskID: String) async throws -> [DownloadBTFileEntry] {
        let payload = try await ds2Call(
            DsmAPIName.downloadStation2TaskBTFile,
            method: "list",
            preferredVersion: 2,
            parameters: [
                "task_id": .string(taskID),
                "offset": .integer(0),
                "limit": .integer(500),
                "sort_by": .string("name"),
                "order": .string("ASC")
            ],
            emptySuccessPayload: .object([:])
        )
        return (payload["items"]?.array ?? []).compactMap { row in
            guard let index = row.integer(["index"]) else { return nil }
            let size = row.integer(["size"]) ?? 0
            let downloaded = row.integer(["size_downloaded"]) ?? 0
            let progress = row.number(["progress"]) ?? (size > 0 ? Double(downloaded) / Double(size) : 0)
            return DownloadBTFileEntry(
                index: Int(index),
                name: row.string(["name"]) ?? "",
                sizeBytes: size,
                downloadedBytes: downloaded,
                progress: progress,
                priority: row.string(["priority"]) ?? "normal",
                wanted: row.boolean(["wanted"]) ?? true
            )
        }
    }

    public func updateDownloadTaskBTFiles(
        taskID: String,
        indices: [Int],
        wanted: Bool?,
        priority: String?
    ) async throws {
        guard !indices.isEmpty else { return }
        var params: [String: DsmParameterValue] = [
            "task_id": .string(taskID),
            "index": .integerArray(indices)
        ]
        if let wanted { params["wanted"] = .boolean(wanted) }
        if let priority, !priority.isEmpty { params["priority"] = .string(priority) }
        try await ds2CallVoid(
            DsmAPIName.downloadStation2TaskBTFile,
            method: "set",
            preferredVersion: 2,
            parameters: params
        )
    }

    // MARK: - BT Tracker 增删管理

    public func loadDownloadTaskBTTrackers(taskID: String) async throws -> [DownloadBTTrackerEntry] {
        let payload = try await ds2Call(
            DsmAPIName.downloadStation2TaskBTTracker,
            method: "list",
            preferredVersion: 2,
            parameters: [
                "task_id": .string(taskID),
                "offset": .integer(0),
                "limit": .integer(200)
            ],
            emptySuccessPayload: .object([:])
        )
        return (payload["items"]?.array ?? []).compactMap { row in
            guard let rawURL = row.string(["url"]) else { return nil }
            let sanitized = Self.sanitizeTrackerDisplay(rawURL)
            return DownloadBTTrackerEntry(
                rawURL: rawURL,
                displayAddress: sanitized,
                status: row.string(["status"]) ?? "",
                seeds: Int(row.integer(["seeds"]) ?? 0),
                peers: Int(row.integer(["peers"]) ?? 0)
            )
        }
    }

    public func addDownloadTaskBTTrackers(taskID: String, trackers: [String]) async throws {
        let cleaned = trackers.map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }.filter {
            let lower = $0.lowercased()
            return lower.hasPrefix("http://") || lower.hasPrefix("https://") || lower.hasPrefix("udp://")
        }
        guard !cleaned.isEmpty else { return }
        try await ds2CallVoid(
            DsmAPIName.downloadStation2TaskBTTracker,
            method: "add",
            preferredVersion: 2,
            parameters: [
                "task_id": .string(taskID),
                "tracker": .stringArray(cleaned)
            ]
        )
    }

    public func deleteDownloadTaskBTTrackers(taskID: String, trackers: [String]) async throws {
        guard !trackers.isEmpty else { return }
        try await ds2CallVoid(
            DsmAPIName.downloadStation2TaskBTTracker,
            method: "delete",
            preferredVersion: 2,
            parameters: [
                "task_id": .string(taskID),
                "tracker": .stringArray(trackers)
            ]
        )
    }

    // MARK: - RSS 订阅源与过滤规则 CRUD

    public func addDownloadRSSFeed(url: String, username: String?, password: String?) async throws {
        let trimmed = url.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return }
        var params: [String: DsmParameterValue] = ["url": .string(trimmed)]
        if let username, !username.isEmpty {
            params["username"] = .string(username)
            params["password"] = .string(password ?? "")
        }
        try await ds2CallVoid(
            DsmAPIName.downloadStation2RSSFeed,
            method: "add",
            preferredVersion: 1,
            parameters: params
        )
    }

    public func deleteDownloadRSSFeeds(ids: [Int]) async throws {
        guard !ids.isEmpty else { return }
        try await ds2CallVoid(
            DsmAPIName.downloadStation2RSSFeed,
            method: "delete",
            preferredVersion: 1,
            parameters: ["id": .integerArray(ids)]
        )
    }

    public func refreshAllDownloadRSSFeeds() async throws {
        try await ds2CallVoid(
            DsmAPIName.downloadStation2RSSFeed,
            method: "updateall",
            preferredVersion: 1
        )
    }

    public func listDownloadRSSFilters(feedID: Int) async throws -> [DownloadRSSFilterRule] {
        let payload = try await ds2Call(
            DsmAPIName.downloadStation2RSSFilter,
            method: "list",
            preferredVersion: 1,
            parameters: [
                "feed_id": .integer(feedID),
                "offset": .integer(0),
                "limit": .integer(200),
                "sort_by": .string("name")
            ],
            emptySuccessPayload: .object([:])
        )
        return (payload["items"]?.array ?? []).compactMap { row in
            guard let id = row.integer(["id"]) else { return nil }
            return DownloadRSSFilterRule(
                id: Int(id),
                feedID: Int(row.integer(["feed_id"]) ?? Int64(feedID)),
                name: row.string(["name"]) ?? "",
                match: row["match"]?.scalarString ?? "",
                notMatch: row["not_match"]?.scalarString ?? "",
                destination: row["destination"]?.scalarString ?? "",
                isEnabled: row.boolean(["enable"]) ?? true,
                isRegex: row.boolean(["is_regex"]) ?? false
            )
        }
    }

    public func saveDownloadRSSFilter(_ rule: DownloadRSSFilterRule) async throws {
        var params: [String: DsmParameterValue] = [
            "feed_id": .integer(rule.feedID),
            "name": .string(rule.name.trimmingCharacters(in: .whitespacesAndNewlines)),
            "match": .string(rule.match),
            "not_match": .string(rule.notMatch),
            "destination": .string(rule.destination.hasPrefix("/") ? String(rule.destination.dropFirst()) : rule.destination),
            "enable": .boolean(rule.isEnabled),
            "is_regex": .boolean(rule.isRegex)
        ]
        let method: String
        if let id = rule.id {
            method = "set"
            params["id"] = .integer(id)
        } else {
            method = "add"
        }
        try await ds2CallVoid(
            DsmAPIName.downloadStation2RSSFilter,
            method: method,
            preferredVersion: 1,
            parameters: params
        )
    }

    public func deleteDownloadRSSFilters(ids: [Int]) async throws {
        guard !ids.isEmpty else { return }
        try await ds2CallVoid(
            DsmAPIName.downloadStation2RSSFilter,
            method: "delete",
            preferredVersion: 1,
            parameters: ["id": .integerArray(ids)]
        )
    }

    public func testDownloadRSSFilter(
        match: String,
        notMatch: String,
        isRegex: Bool,
        testString: String
    ) async throws -> Bool {
        let payload = try await ds2Call(
            DsmAPIName.downloadStation2RSSFilter,
            method: "test",
            preferredVersion: 1,
            parameters: [
                "match": .string(match),
                "not_match": .string(notMatch),
                "is_regex": .boolean(isRegex),
                "test_string": .string(testString)
            ]
        )
        return payload.boolean(["matched"]) ?? false
    }

    // MARK: - Download Station 2 高级设置读写与搜索插件启停

    public func loadDownloadAdvancedSettings() async throws -> DownloadAdvancedSettings {
        async let locTask = try? ds2Call(DsmAPIName.downloadStation2Location, method: "get", preferredVersion: 1)
        async let btTask = try? ds2Call(DsmAPIName.downloadStation2SettingsBT, method: "get", preferredVersion: 1)
        async let extTask = try? ds2Call(DsmAPIName.downloadStation2SettingsAutoExtraction, method: "get", preferredVersion: 1)
        async let schTask = try? ds2Call(DsmAPIName.downloadStation2SettingsScheduler, method: "get", preferredVersion: 1)
        async let ftpTask = try? ds2Call(DsmAPIName.downloadStation2SettingsFtpHttp, method: "get", preferredVersion: 1)
        async let rssTask = try? ds2Call(DsmAPIName.downloadStation2SettingsRss, method: "get", preferredVersion: 1)

        let (loc, bt, ext, sch, ftp, rss) = await (locTask, btTask, extTask, schTask, ftpTask, rssTask)
        var result = DownloadAdvancedSettings()
        if let loc {
            result.defaultDestination = loc["default_destination"]?.scalarString ?? ""
            result.enableWatchFolder = loc.boolean(["enable_torrent_nzb_watch"]) ?? false
            result.deleteWatchedFile = loc.boolean(["enable_delete_torrent_nzb_watch"]) ?? false
            result.watchFolderPath = loc["torrent_nzb_watch_folder"]?.scalarString ?? ""
        }
        if let bt {
            result.btTcpPort = Int(bt.integer(["tcp_port"]) ?? 16881)
            result.btDhtPort = Int(bt.integer(["dht_port"]) ?? 6881)
            result.btEnableDHT = bt.boolean(["enable_dht"]) ?? true
            result.btEnablePortForwarding = bt.boolean(["enable_port_forwarding"]) ?? true
            result.btEnablePreview = bt.boolean(["enable_preview"]) ?? true
            result.btEnableSeedingAutoRemove = bt.boolean(["enable_seeding_auto_remove"]) ?? false
            result.btEncryptMode = bt.string(["encrypt"]) ?? "auto"
            result.btMaxDownloadRate = Int(bt.integer(["max_download_rate"]) ?? 0)
            result.btMaxUploadRate = Int(bt.integer(["max_upload_rate"]) ?? 0)
            result.btMaxPeers = Int(bt.integer(["max_peer"]) ?? 50)
            result.btSeedingRatio = Int(bt.integer(["seeding_ratio"]) ?? 0)
            result.btSeedingIntervalMinutes = Int(bt.integer(["seeding_interval"]) ?? 0)
        }
        if let ext {
            result.enableAutoExtract = ext.boolean(["enable_unzip"]) ?? false
            result.extractToCustomPath = (ext.string(["unzip_location"]) ?? "default") == "custom"
            result.extractPath = ext["unzip_to_path"]?.scalarString ?? ""
            result.extractCreateSubfolder = ext.boolean(["create_subfolder"]) ?? false
            result.extractOverwrite = ext.boolean(["unzip_overwrite"]) ?? false
            result.extractDeleteArchive = ext.boolean(["delete_archive"]) ?? false
        }
        if let sch {
            result.enableSchedule = sch.boolean(["enable_schedule"]) ?? false
            let grid = sch["schedule"]?.scalarString ?? ""
            result.scheduleGrid = grid.count == 168 ? grid : String(repeating: "1", count: 168)
            result.scheduleDownloadRate = Int(sch.integer(["download_rate"]) ?? 0)
            result.scheduleUploadRate = Int(sch.integer(["upload_rate"]) ?? 0)
            result.maxActiveTasks = Int(sch.integer(["max_tasks"]) ?? 10)
            result.maxActiveTasksLimit = Int(sch.integer(["max_tasks_limit"]) ?? 80)
            result.taskOrder = sch.string(["order"]) ?? "request"
        }
        if let ftp {
            result.ftpHttpMaxDownloadRate = Int(ftp.integer(["ftp_http_max_download_rate"]) ?? 0)
            result.enableFtpMaxConnections = ftp.boolean(["enable_ftp_max_conn"]) ?? false
            result.ftpMaxConnections = Int(ftp.integer(["ftp_max_conn"]) ?? 3)
        }
        if let rss {
            result.rssUpdateIntervalMinutes = Int(rss.integer(["update_interval"]) ?? 60)
        }
        return result
    }

    public func saveDownloadAdvancedSettings(_ settings: DownloadAdvancedSettings) async throws {
        if capabilities[DsmAPIName.downloadStation2Location] != nil {
            let cleanDest = settings.defaultDestination.hasPrefix("/")
                ? String(settings.defaultDestination.dropFirst()) : settings.defaultDestination
            let cleanWatch = settings.watchFolderPath.hasPrefix("/")
                ? String(settings.watchFolderPath.dropFirst()) : settings.watchFolderPath
            try await ds2CallVoid(
                DsmAPIName.downloadStation2Location,
                method: "set",
                preferredVersion: 1,
                parameters: [
                    "default_destination": .string(cleanDest),
                    "enable_torrent_nzb_watch": .boolean(settings.enableWatchFolder),
                    "enable_delete_torrent_nzb_watch": .boolean(settings.deleteWatchedFile),
                    "torrent_nzb_watch_folder": .string(cleanWatch)
                ]
            )
        }
        if capabilities[DsmAPIName.downloadStation2SettingsBT] != nil {
            try await ds2CallVoid(
                DsmAPIName.downloadStation2SettingsBT,
                method: "set",
                preferredVersion: 1,
                parameters: [
                    "tcp_port": .integer(settings.btTcpPort),
                    "dht_port": .integer(settings.btDhtPort),
                    "enable_dht": .boolean(settings.btEnableDHT),
                    "enable_port_forwarding": .boolean(settings.btEnablePortForwarding),
                    "enable_preview": .boolean(settings.btEnablePreview),
                    "enable_seeding_auto_remove": .boolean(settings.btEnableSeedingAutoRemove),
                    "encrypt": .string(settings.btEncryptMode),
                    "max_download_rate": .integer(max(0, settings.btMaxDownloadRate)),
                    "max_upload_rate": .integer(max(0, settings.btMaxUploadRate)),
                    "max_peer": .integer(max(1, settings.btMaxPeers)),
                    "seeding_ratio": .integer(max(0, settings.btSeedingRatio)),
                    "seeding_interval": .integer(max(0, settings.btSeedingIntervalMinutes))
                ]
            )
        }
        if capabilities[DsmAPIName.downloadStation2SettingsFtpHttp] != nil {
            try await ds2CallVoid(
                DsmAPIName.downloadStation2SettingsFtpHttp,
                method: "set",
                preferredVersion: 1,
                parameters: [
                    "ftp_http_max_download_rate": .integer(max(0, settings.ftpHttpMaxDownloadRate)),
                    "enable_ftp_max_conn": .boolean(settings.enableFtpMaxConnections),
                    "ftp_max_conn": .integer(max(1, settings.ftpMaxConnections))
                ]
            )
        }
        if capabilities[DsmAPIName.downloadStation2SettingsAutoExtraction] != nil {
            let cleanExtract = settings.extractPath.hasPrefix("/")
                ? String(settings.extractPath.dropFirst()) : settings.extractPath
            try await ds2CallVoid(
                DsmAPIName.downloadStation2SettingsAutoExtraction,
                method: "set",
                preferredVersion: 1,
                parameters: [
                    "enable_unzip": .boolean(settings.enableAutoExtract),
                    "unzip_location": .string(settings.extractToCustomPath ? "custom" : "default"),
                    "unzip_to_path": .string(cleanExtract),
                    "create_subfolder": .boolean(settings.extractCreateSubfolder),
                    "unzip_overwrite": .boolean(settings.extractOverwrite),
                    "delete_archive": .boolean(settings.extractDeleteArchive)
                ]
            )
        }
        if capabilities[DsmAPIName.downloadStation2SettingsScheduler] != nil {
            let normalizedGrid = settings.scheduleGrid.count == 168
                ? settings.scheduleGrid : String(repeating: "1", count: 168)
            try await ds2CallVoid(
                DsmAPIName.downloadStation2SettingsScheduler,
                method: "set",
                preferredVersion: 1,
                parameters: [
                    "dl_when_type": .string(settings.enableSchedule ? "schedule" : "now"),
                    "schedule": .string(normalizedGrid),
                    "download_rate": .integer(max(0, settings.scheduleDownloadRate)),
                    "upload_rate": .integer(max(0, settings.scheduleUploadRate)),
                    "max_tasks": .integer(max(1, min(settings.maxActiveTasksLimit, settings.maxActiveTasks))),
                    "order": .string(settings.taskOrder)
                ]
            )
        }
        if capabilities[DsmAPIName.downloadStation2SettingsRss] != nil {
            try await ds2CallVoid(
                DsmAPIName.downloadStation2SettingsRss,
                method: "set",
                preferredVersion: 1,
                parameters: [
                    "update_interval": .integer(max(15, settings.rssUpdateIntervalMinutes))
                ]
            )
        }
    }

    public func toggleDownloadBTSearchPlugins(_ plugins: [DownloadBTSearchModule]) async throws {
        let payload: [[String: DsmJSONValue]] = plugins.map { plugin in
            [
                "name": .string(plugin.id),
                "is_enable": .boolean(plugin.isEnabled)
            ]
        }
        try await ds2CallVoid(
            DsmAPIName.downloadStation2SettingsBTSearch,
            method: "toggle_plugins",
            preferredVersion: 1,
            parameters: ["plugins": .objectArray(payload)]
        )
    }

    private static func sanitizeTrackerDisplay(_ raw: String) -> String {
        guard let components = URLComponents(string: raw),
              let scheme = components.scheme,
              let host = components.host else {
            return raw
        }
        if let port = components.port {
            return "\(scheme)://\(host):\(port)"
        }
        return "\(scheme)://\(host)"
    }
}
