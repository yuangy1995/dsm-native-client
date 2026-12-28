import DsmCore
import DsmLocalization
import Foundation

extension DsmFileRepository {
    private func requireFileExtendedCapability(_ apiName: String, preferredVersion: Int? = nil) throws -> (ApiCapability, Int) {
        guard let capability = capabilities[apiName],
              let selected = preferredVersion ?? capability.selectedVersion,
              capability.minVersion <= selected,
              capability.maxVersion >= selected else {
            throw AppError(
                category: .apiUnavailable,
                isRetryable: false,
                safeUserMessage: L10n.string("files.advanced.unavailable")
            )
        }
        return (capability, selected)
    }

    // MARK: - 批量重命名

    public func batchRename(items: [FileBatchRenameItem]) async throws -> [FileItem] {
        guard !items.isEmpty else { return [] }
        let cleaned = items.map {
            FileBatchRenameItem(
                path: $0.path,
                oldName: $0.oldName,
                newName: $0.newName.trimmingCharacters(in: .whitespacesAndNewlines)
            )
        }
        guard cleaned.allSatisfy({ !$0.newName.isEmpty && !$0.newName.contains("/") }) else {
            throw AppError(
                category: .conflict,
                isRetryable: false,
                safeUserMessage: L10n.string("files.batch_rename.invalid_name")
            )
        }
        let (capability, version) = try requireFileExtendedCapability(DsmAPIName.fileStationRename)
        let payload: DsmDynamicJSON
        do {
            payload = try await client.call(
                path: capability.path,
                api: capability.name,
                version: version,
                method: "rename",
                requestFormat: capability.requestFormat,
                parameters: [
                    "path": .stringArray(cleaned.map(\.path)),
                    "name": .stringArray(cleaned.map(\.newName))
                ],
                credential: credential,
                as: DsmDynamicJSON.self
            )
        } catch let error as DsmNetworkError {
            throw DsmErrorMapper.map(error)
        }
        let renamedPaths = (payload["files"]?.array ?? []).compactMap { $0.string(["path"]) }
        guard !renamedPaths.isEmpty else { return [] }
        return try await getInfo(paths: renamedPaths)
    }

    // MARK: - 多选聚合大小与 Btrfs 实际压缩占用

    public func calculateMultiPathSize(paths: [String]) async throws -> FileDirectorySizeSummary {
        let uniquePaths = Array(NSOrderedSet(array: paths)) as? [String] ?? paths
        guard !uniquePaths.isEmpty else {
            return FileDirectorySizeSummary(totalBytes: 0, fileCount: 0, directoryCount: 0)
        }
        let (capability, version) = try requireFileExtendedCapability(DsmAPIName.fileStationDirSize)
        let start: DsmDynamicJSON
        do {
            start = try await client.call(
                path: capability.path,
                api: capability.name,
                version: version,
                method: "start",
                requestFormat: capability.requestFormat,
                parameters: ["path": .stringArray(uniquePaths)],
                credential: credential,
                as: DsmDynamicJSON.self
            )
        } catch let error as DsmNetworkError {
            throw DsmErrorMapper.map(error)
        }
        guard let taskID = start.string(["taskid"]), !taskID.isEmpty else {
            throw AppError(
                category: .invalidResponse,
                isRetryable: true,
                safeUserMessage: L10n.string("shared.ddcb8aa6d1e5322c")
            )
        }
        var finished = false
        defer {
            if !finished {
                let stopClient = client
                let stopCred = credential
                Task.detached {
                    try? await stopClient.callVoid(
                        path: capability.path,
                        api: capability.name,
                        version: version,
                        method: "stop",
                        requestFormat: capability.requestFormat,
                        parameters: ["taskid": .string(taskID)],
                        credential: stopCred
                    )
                }
            }
        }
        var delay: UInt64 = 250_000_000
        for _ in 0..<240 {
            try Task.checkCancellation()
            let status: DsmDynamicJSON
            do {
                status = try await client.call(
                    path: capability.path,
                    api: capability.name,
                    version: version,
                    method: "status",
                    requestFormat: capability.requestFormat,
                    parameters: ["taskid": .string(taskID)],
                    credential: credential,
                    as: DsmDynamicJSON.self
                )
            } catch let error as DsmNetworkError {
                throw DsmErrorMapper.map(error)
            }
            if status.boolean(["finished"]) == true {
                finished = true
                return FileDirectorySizeSummary(
                    totalBytes: status.integer(["total_size"]) ?? 0,
                    fileCount: Int(status.integer(["num_file"]) ?? 0),
                    directoryCount: Int(status.integer(["num_dir"]) ?? 0)
                )
            }
            try await Task.sleep(nanoseconds: delay)
            delay = min(delay * 2, 1_000_000_000)
        }
        throw AppError(
            category: .timeout,
            isRetryable: true,
            safeUserMessage: L10n.string("dirsize.timeout")
        )
    }

    public func fileCompressedDiskSize(remotePath: String) async throws -> Int64? {
        guard let listCap = capabilities[DsmAPIName.fileStationList],
              let listVersion = listCap.selectedVersion,
              let compressCap = capabilities[DsmAPIName.fileStationPropertyCompressSize],
              compressCap.minVersion <= 1, compressCap.maxVersion >= 1 else {
            return nil
        }
        let infoPayload = try await client.call(
            path: listCap.path,
            api: listCap.name,
            version: listVersion,
            method: "getinfo",
            requestFormat: listCap.requestFormat,
            parameters: [
                "path": .stringArray([remotePath]),
                "additional": .stringArray(["real_path"])
            ],
            credential: credential,
            as: DsmDynamicJSON.self
        )
        guard let realPath = infoPayload["files"]?.array?.first?["additional"]?.string(["real_path"]),
              !realPath.isEmpty else {
            return nil
        }
        let sizePayload = try await client.call(
            path: compressCap.path,
            api: compressCap.name,
            version: 1,
            method: "get",
            requestFormat: compressCap.requestFormat,
            parameters: ["file": .string(realPath)],
            credential: credential,
            as: DsmDynamicJSON.self
        )
        return sizePayload.integer(["diskSize"])
    }

    // MARK: - 收藏重命名、清理失效项与重排

    public func renameFavorite(path: String, newName: String) async throws {
        let trimmed = newName.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return }
        let (capability, version) = try requireFileExtendedCapability(DsmAPIName.fileStationFavorite)
        do {
            try await client.callVoid(
                path: capability.path,
                api: capability.name,
                version: version,
                method: "edit",
                requestFormat: capability.requestFormat,
                parameters: [
                    "path": .string(path),
                    "name": .string(trimmed)
                ],
                credential: credential
            )
        } catch let error as DsmNetworkError {
            throw DsmErrorMapper.map(error)
        }
    }

    public func clearBrokenFavorites() async throws {
        let (capability, version) = try requireFileExtendedCapability(DsmAPIName.fileStationFavorite)
        do {
            try await client.callVoid(
                path: capability.path,
                api: capability.name,
                version: version,
                method: "clear_broken",
                requestFormat: capability.requestFormat,
                parameters: [:],
                credential: credential
            )
        } catch let error as DsmNetworkError {
            throw DsmErrorMapper.map(error)
        }
    }

    public func replaceFavorites(_ items: [FavoriteLocation]) async throws {
        let (capability, version) = try requireFileExtendedCapability(DsmAPIName.fileStationFavorite)
        do {
            try await client.callVoid(
                path: capability.path,
                api: capability.name,
                version: version,
                method: "replace_all",
                requestFormat: capability.requestFormat,
                parameters: [
                    "path": .stringArray(items.map(\.path)),
                    "name": .stringArray(items.map(\.name))
                ],
                credential: credential
            )
        } catch let error as DsmNetworkError {
            throw DsmErrorMapper.map(error)
        }
    }

    // MARK: - 搜索历史

    public func listSearchHistory(offset: Int, limit: Int) async throws -> [FileSearchHistoryEntry] {
        guard let capability = capabilities[DsmAPIName.fileStationSearchHistory],
              capability.minVersion <= 1, capability.maxVersion >= 1 else {
            return []
        }
        let payload: DsmDynamicJSON
        do {
            payload = try await client.call(
                path: capability.path,
                api: capability.name,
                version: 1,
                method: "get",
                requestFormat: capability.requestFormat,
                parameters: [
                    "offset": .integer(max(0, offset)),
                    "limit": .integer(max(1, limit))
                ],
                credential: credential,
                as: DsmDynamicJSON.self,
                emptySuccessPayload: .object([:])
            )
        } catch let error as DsmNetworkError {
            throw DsmErrorMapper.map(error)
        }
        return (payload["history"]?.array ?? []).compactMap { row in
            guard let pattern = row.string(["pattern"]) else { return nil }
            let folders = (row["folder_path"]?.array ?? []).compactMap(\.scalarString)
            let recursive = row.boolean(["recursive"]) ?? true
            let timestamp = row.integer(["timestamp"]) ?? 0
            return FileSearchHistoryEntry(
                pattern: pattern,
                folderPaths: folders,
                recursive: recursive,
                timestamp: timestamp
            )
        }
    }

    public func deleteSearchHistory(pattern: String) async throws {
        let (capability, _) = try requireFileExtendedCapability(DsmAPIName.fileStationSearchHistory, preferredVersion: 1)
        do {
            try await client.callVoid(
                path: capability.path,
                api: capability.name,
                version: 1,
                method: "delete",
                requestFormat: capability.requestFormat,
                parameters: ["pattern": .string(pattern)],
                credential: credential
            )
        } catch let error as DsmNetworkError {
            throw DsmErrorMapper.map(error)
        }
    }

    // MARK: - 远程挂载一键重连

    public func reconnectRemoteMount(mountPoint: String) async throws {
        let (capability, _) = try requireFileExtendedCapability(DsmAPIName.fileStationMountList, preferredVersion: 1)
        do {
            try await client.callVoid(
                path: capability.path,
                api: capability.name,
                version: 1,
                method: "reconnect",
                requestFormat: capability.requestFormat,
                parameters: ["mount_point": .stringArray([mountPoint])],
                credential: credential
            )
        } catch let error as DsmNetworkError {
            throw DsmErrorMapper.map(error)
        }
    }

    // MARK: - 回收站清空

    public func loadRecycleBinStatus() async throws -> FileRecycleBinStatus {
        guard let capability = capabilities[DsmAPIName.coreRecycleBin],
              capability.minVersion <= 1, capability.maxVersion >= 1 else {
            return FileRecycleBinStatus(isCleaning: false)
        }
        let payload: DsmDynamicJSON
        do {
            payload = try await client.call(
                path: capability.path,
                api: capability.name,
                version: 1,
                method: "get",
                requestFormat: capability.requestFormat,
                parameters: [:],
                credential: credential,
                as: DsmDynamicJSON.self,
                emptySuccessPayload: .object([:])
            )
        } catch let error as DsmNetworkError {
            throw DsmErrorMapper.map(error)
        }
        return FileRecycleBinStatus(isCleaning: payload.boolean(["is_cleaning"]) ?? false)
    }

    public func emptyRecycleBin(shareName: String?) async throws {
        let (capability, _) = try requireFileExtendedCapability(DsmAPIName.coreRecycleBin, preferredVersion: 1)
        var params: [String: DsmParameterValue] = [:]
        if let shareName, !shareName.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            params["share"] = .string(shareName.trimmingCharacters(in: .whitespacesAndNewlines))
        }
        do {
            _ = try await client.call(
                path: capability.path,
                api: capability.name,
                version: 1,
                method: "start",
                requestFormat: capability.requestFormat,
                parameters: params,
                credential: credential,
                as: DsmDynamicJSON.self,
                emptySuccessPayload: .object([:])
            )
        } catch let error as DsmNetworkError {
            throw DsmErrorMapper.map(error)
        }
    }

    // MARK: - File Station 传输日志

    public func listFileTransferLogs(offset: Int, limit: Int) async throws -> FileTransferLogPage {
        let (capability, version) = try requireFileExtendedCapability(DsmAPIName.coreSystemLog)
        let payload: DsmDynamicJSON
        do {
            payload = try await client.call(
                path: capability.path,
                api: capability.name,
                version: version,
                method: "list",
                requestFormat: capability.requestFormat,
                parameters: [
                    "logtype": .string("xfer"),
                    "offset": .integer(max(0, offset)),
                    "limit": .integer(max(1, limit))
                ],
                credential: credential,
                as: DsmDynamicJSON.self,
                emptySuccessPayload: .object([:])
            )
        } catch let error as DsmNetworkError {
            throw DsmErrorMapper.map(error)
        }
        let total = Int(payload.integer(["total"]) ?? 0)
        let items = payload["items"]?.array ?? payload["logs"]?.array ?? []
        let entries = items.enumerated().map { idx, row in
            FileTransferLogEntry(
                id: row.string(["id", "log_id"]) ?? "\(offset)-\(idx)",
                timestamp: row.string(["time", "ldate", "timestamp"]) ?? "",
                level: row.string(["level", "level_str"]) ?? "info",
                user: row.string(["who", "user"]) ?? "",
                ipAddress: row.string(["ip", "host"]) ?? "",
                command: row.string(["cmd", "event", "protocol"]) ?? "",
                message: row.string(["descr", "msg", "message"]) ?? ""
            )
        }
        return FileTransferLogPage(total: total, offset: offset, entries: entries)
    }
}
