import DsmCore
import DsmLocalization
import Foundation

extension DsmServiceManagementRepository {
    private func requireDockerCapability(_ apiName: String, version: Int = 1) throws -> ApiCapability {
        guard let capability = capabilities[apiName],
              capability.minVersion <= version,
              capability.maxVersion >= version else {
            throw AppError(
                category: .apiUnavailable,
                isRetryable: false,
                safeUserMessage: L10n.string("shared.2096260091060844")
            )
        }
        return capability
    }

    private func dockerCall(
        _ apiName: String,
        method: String,
        version: Int = 1,
        parameters: [String: DsmParameterValue] = [:],
        emptySuccessPayload: DsmDynamicJSON? = nil
    ) async throws -> DsmDynamicJSON {
        let capability = try requireDockerCapability(apiName, version: version)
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

    private func dockerCallVoid(
        _ apiName: String,
        method: String,
        version: Int = 1,
        parameters: [String: DsmParameterValue] = [:]
    ) async throws {
        let capability = try requireDockerCapability(apiName, version: version)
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

    private func dockerDownloadRaw(
        _ apiName: String,
        method: String,
        version: Int = 1,
        parameters: [String: DsmParameterValue] = [:]
    ) async throws -> Data {
        let capability = try requireDockerCapability(apiName, version: version)
        let requestID = UUID()
        let request: URLRequest
        do {
            request = try DsmRequestBuilder.build(
                baseURL: baseURL,
                path: capability.path,
                api: capability.name,
                version: version,
                method: method,
                requestFormat: capability.requestFormat,
                parameters: parameters,
                credential: credential,
                httpMethod: "POST"
            )
        } catch {
            throw DsmErrorMapper.map(.invalidRequest(requestID: requestID))
        }
        let response: DsmHTTPResponse
        do {
            response = try await transport.send(request)
        } catch let error as DsmCertificateTrustError {
            throw error
        } catch let error as DsmNetworkError {
            throw DsmErrorMapper.map(error)
        } catch is CancellationError {
            throw CancellationError()
        } catch {
            throw DsmErrorMapper.map(.transport(code: URLError.unknown.rawValue, requestID: requestID))
        }
        guard (200..<300).contains(response.statusCode) else {
            throw DsmErrorMapper.map(.httpStatus(code: response.statusCode, requestID: requestID))
        }
        return response.data
    }

    // MARK: - 容器详情、统计、进程与日志

    public func loadContainerDetail(name: String) async throws -> ContainerDetail {
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else {
            throw AppError(
                category: .conflict,
                isRetryable: false,
                safeUserMessage: L10n.string("container.control.changed")
            )
        }
        let payload = try await dockerCall(
            DsmAPIName.dockerContainer,
            method: "get",
            parameters: ["name": .string(trimmed)]
        )
        return try Self.parseContainerDetail(payload, fallbackName: trimmed)
    }

    public func loadContainerStats() async throws -> [ContainerLiveStat] {
        let payload = try await dockerCall(
            DsmAPIName.dockerContainer,
            method: "stats",
            emptySuccessPayload: .object([:])
        )
        guard let map = payload.object else { return [] }
        var stats: [ContainerLiveStat] = []
        for (key, item) in map {
            guard let obj = item.object else { continue }
            let rawName = obj["name"]?.scalarString ?? key
            let cleanName = rawName.hasPrefix("/") ? String(rawName.dropFirst()) : rawName
            let id = obj["id"]?.scalarString ?? key
            let cpuPercent = Self.computeContainerCPUPercent(obj)
            let memUsage = Int64(obj["memory_stats"]?["usage"]?.scalarNumber ?? 0)
            let memCache = Int64(obj["memory_stats"]?["stats"]?["cache"]?.scalarNumber ?? 0)
            let effectiveMem = max(0, memUsage - memCache)
            let memLimit = Int64(obj["memory_stats"]?["limit"]?.scalarNumber ?? 0)
            var rx: Int64 = 0
            var tx: Int64 = 0
            if let nets = obj["networks"]?.object {
                for (_, netVal) in nets {
                    rx += Int64(netVal["rx_bytes"]?.scalarNumber ?? 0)
                    tx += Int64(netVal["tx_bytes"]?.scalarNumber ?? 0)
                }
            }
            let procs = Int(obj["num_procs"]?.scalarNumber ?? 0)
            stats.append(ContainerLiveStat(
                id: id,
                name: cleanName,
                cpuPercent: cpuPercent,
                memoryUsageBytes: effectiveMem > 0 ? effectiveMem : memUsage,
                memoryLimitBytes: memLimit,
                networkRxBytes: rx,
                networkTxBytes: tx,
                processCount: procs
            ))
        }
        return stats.sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
    }

    public func loadContainerProcesses(name: String) async throws -> [ContainerProcess] {
        let payload = try await dockerCall(
            DsmAPIName.dockerContainer,
            method: "get_process",
            parameters: ["name": .string(name)],
            emptySuccessPayload: .object([:])
        )
        guard let rows = payload["processes"]?.array else { return [] }
        return rows.compactMap { row in
            guard let pid = row.string(["pid"]) else { return nil }
            return ContainerProcess(
                pid: pid,
                command: row.string(["command"]) ?? "",
                cpuPercent: row.number(["cpu"]) ?? 0,
                memoryBytes: row.integer(["memory"]) ?? 0,
                memoryPercent: row.number(["memoryPercent"]) ?? 0,
                startedAt: row.string(["start"]) ?? ""
            )
        }
    }

    public func loadContainerLogs(
        name: String,
        level: String?,
        keyword: String,
        sortDescending: Bool,
        offset: Int,
        limit: Int
    ) async throws -> ContainerLogPage {
        var params: [String: DsmParameterValue] = [
            "name": .string(name),
            "sort_dir": .string(sortDescending ? "DESC" : "ASC"),
            "offset": .integer(max(0, offset)),
            "limit": .integer(max(1, limit))
        ]
        if let level, !level.isEmpty, level != "all" {
            params["level"] = .string(level)
        }
        let trimmedKeyword = keyword.trimmingCharacters(in: .whitespacesAndNewlines)
        if !trimmedKeyword.isEmpty {
            params["keyword"] = .string(trimmedKeyword)
        }
        let payload = try await dockerCall(
            DsmAPIName.dockerContainerLog,
            method: "get",
            parameters: params,
            emptySuccessPayload: .object([:])
        )
        let total = Int(payload.integer(["total"]) ?? 0)
        let resolvedOffset = Int(payload.integer(["offset"]) ?? Int64(offset))
        let resolvedLimit = Int(payload.integer(["limit"]) ?? Int64(limit))
        let rows = payload["logs"]?.array ?? []
        let entries = rows.enumerated().map { idx, row in
            let docID = row.string(["docid"]) ?? "\(resolvedOffset)-\(idx)"
            return ContainerLogEntry(
                id: docID,
                createdAt: row.string(["created"]) ?? "",
                stream: row.string(["stream"]) ?? "stdout",
                text: row["text"]?.scalarString ?? ""
            )
        }
        return ContainerLogPage(total: total, offset: resolvedOffset, limit: resolvedLimit, entries: entries)
    }

    public func exportContainerLogs(
        name: String,
        format: String,
        level: String?,
        keyword: String
    ) async throws -> Data {
        var params: [String: DsmParameterValue] = [
            "name": .string(name),
            "format": .string(format),
            "sort_dir": .string("DESC"),
            "offset": .integer(0),
            "limit": .integer(-1)
        ]
        if let level, !level.isEmpty, level != "all" {
            params["level"] = .string(level)
        }
        let trimmedKeyword = keyword.trimmingCharacters(in: .whitespacesAndNewlines)
        if !trimmedKeyword.isEmpty {
            params["keyword"] = .string(trimmedKeyword)
        }
        return try await dockerDownloadRaw(
            DsmAPIName.dockerContainerLog,
            method: "export",
            parameters: params
        )
    }

    // MARK: - 容器写操作：强制停止、创建、编辑、重置、导出

    public func forceStopContainers(ids: [String]) async throws {
        guard !ids.isEmpty else { return }
        let snapshot = try await loadContainerManager()
        let targets = snapshot.containers.filter { ids.contains($0.id) }
        guard targets.count == ids.count else {
            throw AppError(
                category: .conflict,
                isRetryable: false,
                safeUserMessage: L10n.string("container.control.changed")
            )
        }
        for target in targets {
            try await dockerCallVoid(
                DsmAPIName.dockerContainer,
                method: "signal",
                parameters: [
                    "name": .string(target.name),
                    "signal": .integer(9)
                ]
            )
        }
    }

    public func createContainer(
        _ profile: ContainerProfileConfiguration,
        runInstantly: Bool
    ) async throws {
        let cleanedName = profile.name.trimmingCharacters(in: .whitespacesAndNewlines)
        let cleanedImage = profile.image.trimmingCharacters(in: .whitespacesAndNewlines)
        guard cleanedName.count >= 2, cleanedName.count <= 64, !cleanedImage.isEmpty else {
            throw AppError(
                category: .conflict,
                isRetryable: false,
                safeUserMessage: L10n.string("container.create.invalid_input")
            )
        }
        var normalized = profile
        normalized.name = cleanedName
        normalized.image = cleanedImage
        let profileJSON = Self.encodeContainerProfile(normalized)
        _ = try await dockerCall(
            DsmAPIName.dockerContainer,
            method: "create",
            parameters: [
                "is_run_instantly": .boolean(runInstantly),
                "profile": .object(profileJSON)
            ],
            emptySuccessPayload: .object([:])
        )
        // 写后回读确认新建容器已可见。
        _ = try await loadContainerDetail(name: cleanedName)
    }

    public func updateContainer(
        originalName: String,
        profile: ContainerProfileConfiguration
    ) async throws {
        let sourceName = originalName.trimmingCharacters(in: .whitespacesAndNewlines)
        let targetName = profile.name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !sourceName.isEmpty, targetName.count >= 2, targetName.count <= 64 else {
            throw AppError(
                category: .conflict,
                isRetryable: false,
                safeUserMessage: L10n.string("container.create.invalid_input")
            )
        }
        // 读取当前完整配置再覆盖已编辑字段，保留 DSM 私有字段与版本信息。
        let currentPayload = try await dockerCall(
            DsmAPIName.dockerContainer,
            method: "get",
            parameters: ["name": .string(sourceName)]
        )
        var mergedProfile: [String: DsmJSONValue] = [:]
        if let rawProfile = currentPayload["profile"]?.object {
            for (k, v) in rawProfile {
                mergedProfile[k] = Self.dynamicToJSONValue(v)
            }
        }
        var normalized = profile
        normalized.name = targetName
        for (k, v) in Self.encodeContainerProfile(normalized) {
            mergedProfile[k] = v
        }
        _ = try await dockerCall(
            DsmAPIName.dockerContainer,
            method: "set",
            parameters: [
                "name": .string(sourceName),
                "edit_name": .string(targetName),
                "profile": .object(mergedProfile)
            ],
            emptySuccessPayload: .object([:])
        )
        _ = try await loadContainerDetail(name: targetName)
    }

    public func resetContainer(name: String) async throws {
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return }
        try await dockerCallVoid(
            DsmAPIName.dockerContainer,
            method: "delete",
            parameters: [
                "name": .string(trimmed),
                "force": .boolean(false),
                "preserve_profile": .boolean(true)
            ]
        )
        // 重置保留配置档，回读确认容器仍存在。
        _ = try await loadContainerDetail(name: trimmed)
    }

    public func exportContainerProfile(name: String, dsmPath: String?) async throws -> Data {
        var params: [String: DsmParameterValue] = ["name": .string(name)]
        if let dsmPath, !dsmPath.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            params["path"] = .string(dsmPath.trimmingCharacters(in: .whitespacesAndNewlines))
            _ = try await dockerCall(
                DsmAPIName.dockerContainerProfile,
                method: "export",
                parameters: params,
                emptySuccessPayload: .object([:])
            )
            return Data()
        }
        return try await dockerDownloadRaw(
            DsmAPIName.dockerContainerProfile,
            method: "export",
            parameters: params
        )
    }

    public func exportContainerArchive(name: String, dsmPath: String?) async throws -> Data {
        var params: [String: DsmParameterValue] = ["name": .string(name)]
        if let dsmPath, !dsmPath.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            params["path"] = .string(dsmPath.trimmingCharacters(in: .whitespacesAndNewlines))
            _ = try await dockerCall(
                DsmAPIName.dockerContainer,
                method: "export",
                parameters: params,
                emptySuccessPayload: .object([:])
            )
            return Data()
        }
        return try await dockerDownloadRaw(
            DsmAPIName.dockerContainer,
            method: "export",
            parameters: params
        )
    }

    // MARK: - 容器交互终端（/docker/ws）

    public func openContainerTerminal(name: String) async throws -> any ContainerTerminalSession {
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else {
            throw AppError(
                category: .conflict,
                isRetryable: false,
                safeUserMessage: L10n.string("container.control.changed")
            )
        }
        guard let socketURL = Self.dockerWebSocketURL(from: baseURL) else {
            throw AppError(
                category: .apiUnavailable,
                isRetryable: false,
                safeUserMessage: L10n.string("container.terminal.unavailable")
            )
        }
        return DsmContainerTerminalSession(
            containerName: trimmed,
            socketURL: socketURL,
            baseURL: baseURL,
            sid: credential.sid,
            expectedHost: expectedHost,
            pinnedFingerprint: pinnedCertificateSHA256,
            requiresSystemTrust: requiresSystemCertificateTrust
        )
    }

    // MARK: - 网络关联管理

    public func loadContainerNetworkCandidates() async throws -> [String] {
        let payload = try await dockerCall(
            DsmAPIName.dockerNetwork,
            method: "list_container",
            parameters: [
                "offset": .integer(0),
                "limit": .integer(-1)
            ],
            emptySuccessPayload: .object([:])
        )
        return (payload["containers"]?.array ?? [])
            .compactMap { $0.string(["name"]) }
            .sorted { $0.localizedStandardCompare($1) == .orderedAscending }
    }

    public func updateContainerNetworkMembers(networkName: String, containers: [String]) async throws {
        let trimmed = networkName.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return }
        _ = try await dockerCall(
            DsmAPIName.dockerNetwork,
            method: "set",
            parameters: [
                "networkName": .string(trimmed),
                "containers": .stringArray(containers)
            ],
            emptySuccessPayload: .object([:])
        )
        // 写后回读确认网络成员变更已生效。
        let refreshed = try await loadContainerManager()
        guard refreshed.networks.contains(where: { $0.name == trimmed }) else {
            throw AppError(
                category: .conflict,
                isRetryable: false,
                safeUserMessage: L10n.string("container.network.members.failed")
            )
        }
    }

    // MARK: - Compose 项目全生命周期

    public func loadContainerProjectShareInfo(path: String) async throws -> ContainerProjectShareInfo {
        let payload = try await dockerCall(
            DsmAPIName.dockerProject,
            method: "get_share_info",
            parameters: ["path": .string(path)],
            emptySuccessPayload: .object([:])
        )
        return ContainerProjectShareInfo(
            composePath: payload.string(["compose_path"]) ?? "",
            existingContent: payload["content"]?.scalarString ?? "",
            hasExistingComposeFile: payload.boolean(["is_docker_compose_yml_exist"]) ?? false
        )
    }

    public func loadContainerProjectDetail(id: String) async throws -> ContainerProjectDetail {
        let payload = try await dockerCall(
            DsmAPIName.dockerProject,
            method: "get",
            parameters: ["id": .string(id)]
        )
        return Self.parseProjectDetail(payload, fallbackID: id)
    }

    public func createContainerProject(_ request: ContainerProjectCreation) async throws -> ContainerProjectDetail {
        let trimmedName = request.name.trimmingCharacters(in: .whitespacesAndNewlines)
        let trimmedPath = request.sharePath.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmedName.isEmpty, !trimmedPath.isEmpty else {
            throw AppError(
                category: .conflict,
                isRetryable: false,
                safeUserMessage: L10n.string("container.project.invalid_input")
            )
        }
        var params: [String: DsmParameterValue] = [
            "name": .string(trimmedName),
            "share_path": .string(trimmedPath),
            "content": .string(request.content),
            "enable_service_portal": .boolean(request.enableServicePortal)
        ]
        if request.enableServicePortal {
            params["service_portal_name"] = .string(request.servicePortalName)
            params["service_portal_port"] = .integer(request.servicePortalPort)
            params["service_portal_protocol"] = .string(request.servicePortalProtocol)
        }
        let payload = try await dockerCall(
            DsmAPIName.dockerProject,
            method: "create",
            parameters: params
        )
        return Self.parseProjectDetail(payload, fallbackID: payload.string(["id"]) ?? "")
    }

    public func updateContainerProject(id: String, content: String) async throws -> ContainerProjectDetail {
        let payload = try await dockerCall(
            DsmAPIName.dockerProject,
            method: "update",
            parameters: [
                "id": .string(id),
                "content": .string(content)
            ]
        )
        return Self.parseProjectDetail(payload, fallbackID: id)
    }

    public func runContainerProjectAction(
        id: String,
        action: ContainerProjectAction,
        onOutput: @escaping @Sendable (String) async -> Void
    ) async throws -> String {
        let data = try await dockerDownloadRaw(
            DsmAPIName.dockerProject,
            method: action.rawValue,
            parameters: ["id": .string(id)]
        )
        let text = String(data: data, encoding: .utf8) ?? ""
        await onOutput(text)
        // 检查 DSM 流式输出末尾的退出码或 JSON 错误包。
        if let decoded = try? JSONDecoder().decode(DsmDynamicJSON.self, from: data),
           decoded.boolean(["success"]) == false,
           let code = decoded["error"]?.integer(["code"]) {
            throw DsmErrorMapper.map(.api(code: Int(code), requestID: UUID()))
        }
        let lines = text.split(whereSeparator: \.isNewline).map { $0.trimmingCharacters(in: .whitespaces) }
        if let exitLine = lines.last(where: { $0.hasPrefix("Exit Code:") }) {
            let codeText = exitLine.replacingOccurrences(of: "Exit Code:", with: "").trimmingCharacters(in: .whitespaces)
            if let exitCode = Int(codeText), exitCode != 0 {
                throw AppError(
                    category: .unknown,
                    isRetryable: false,
                    safeUserMessage: L10n.string("container.project.action.failed_exit", String(exitCode))
                )
            }
        }
        return text
    }

    public func loadContainerProjectLog(id: String) async throws -> String {
        let payload = try await dockerCall(
            DsmAPIName.dockerProject,
            method: "log",
            parameters: ["id": .string(id)],
            emptySuccessPayload: .string("")
        )
        return payload.scalarString ?? ""
    }

    public func deleteContainerProject(id: String) async throws {
        try await dockerCallVoid(
            DsmAPIName.dockerProject,
            method: "delete",
            parameters: ["id": .string(id)]
        )
        let refreshed = try await loadContainerManager()
        if refreshed.projects.contains(where: { $0.id == id }) {
            throw AppError(
                category: .conflict,
                isRetryable: false,
                safeUserMessage: L10n.string("container.project.delete.failed")
            )
        }
    }

    // MARK: - 映像更新、清理、导出/导入与注册表管理

    public func upgradeContainerImage(
        repository: String,
        onProgress: @escaping @Sendable (String) async -> Void
    ) async throws {
        let start = try await dockerCall(
            DsmAPIName.dockerImage,
            method: "upgrade_start",
            parameters: ["repository": .string(repository)]
        )
        guard let taskID = start.string(["task_id"]), !taskID.isEmpty else {
            throw AppError(
                category: .unknown,
                isRetryable: false,
                safeUserMessage: L10n.string("container.image.upgrade.failed")
            )
        }
        for _ in 0..<240 {
            try Task.checkCancellation()
            let status = try await dockerCall(
                DsmAPIName.dockerImage,
                method: "upgrade_status",
                parameters: ["task_id": .string(taskID)]
            )
            let state = status.string(["state"]) ?? ""
            if !state.isEmpty {
                await onProgress(state)
            }
            if status.boolean(["finished"]) == true {
                return
            }
            try await Task.sleep(nanoseconds: 2_000_000_000)
        }
        throw AppError(
            category: .timeout,
            isRetryable: true,
            safeUserMessage: L10n.string("container.image.upgrade.failed")
        )
    }

    public func pruneContainerImages() async throws {
        try await dockerCallVoid(
            DsmAPIName.dockerImage,
            method: "prune"
        )
    }

    public func exportContainerImage(repository: String, tag: String, dsmPath: String) async throws {
        try await dockerCallVoid(
            DsmAPIName.dockerImage,
            method: "export",
            parameters: [
                "repo": .string(repository),
                "tag": .string(tag),
                "path": .string(dsmPath)
            ]
        )
    }

    public func importContainerImage(dsmPath: String) async throws {
        try await dockerCallVoid(
            DsmAPIName.dockerImage,
            method: "import",
            parameters: ["path": .string(dsmPath)]
        )
    }

    public func loadContainerRegistries() async throws -> ContainerRegistrySnapshot {
        let payload = try await dockerCall(
            DsmAPIName.dockerRegistry,
            method: "get",
            parameters: [
                "offset": .integer(0),
                "limit": .integer(-1)
            ]
        )
        let usingName = payload.string(["using"]) ?? ""
        let rows = payload["registries"]?.array ?? []
        let entries = rows.compactMap { row -> ContainerRegistryEntry? in
            guard let name = row.string(["name"]) else { return nil }
            let mirrors = (row["mirror_urls"]?.array ?? []).compactMap { item -> String? in
                if let direct = item.scalarString, !direct.isEmpty { return direct }
                return item.string(["url"])
            }
            return ContainerRegistryEntry(
                name: name,
                url: row.string(["url"]) ?? "",
                isDefaultSynology: row.boolean(["syno"]) ?? false,
                isCurrent: name == usingName,
                enableMirror: row.boolean(["enable_registry_mirror"]) ?? false,
                mirrorURLs: mirrors,
                enableTrustSelfSigned: row.boolean(["enable_trust_SSC"]) ?? false,
                username: row.string(["username"]) ?? ""
            )
        }
        return ContainerRegistrySnapshot(currentRegistryName: usingName, registries: entries)
    }

    public func selectContainerRegistry(name: String) async throws {
        try await dockerCallVoid(
            DsmAPIName.dockerRegistry,
            method: "using",
            parameters: ["name": .string(name)]
        )
    }

    public func createContainerRegistry(_ draft: ContainerRegistryDraft) async throws {
        let cleanedURL = Self.trimTrailingSlashes(draft.url)
        var params: [String: DsmParameterValue] = [
            "name": .string(draft.name.trimmingCharacters(in: .whitespacesAndNewlines)),
            "url": .string(cleanedURL),
            "enable_trust_SSC": .boolean(draft.enableTrustSelfSigned)
        ]
        if !draft.username.isEmpty {
            params["username"] = .string(draft.username)
            params["password"] = .string(draft.password)
        }
        try await dockerCallVoid(
            DsmAPIName.dockerRegistry,
            method: "create",
            parameters: params
        )
    }

    public func updateContainerRegistry(_ draft: ContainerRegistryDraft) async throws {
        let cleanedURL = Self.trimTrailingSlashes(draft.url)
        var params: [String: DsmParameterValue] = [
            "name": .string(draft.name.trimmingCharacters(in: .whitespacesAndNewlines)),
            "url": .string(cleanedURL),
            "enable_trust_SSC": .boolean(draft.enableTrustSelfSigned),
            "enable_registry_mirror": .boolean(draft.enableMirror),
            "handle_mirror": .boolean(draft.handleMirrorChange),
            "mirror_urls": .stringArray(
                draft.enableMirror
                    ? draft.mirrorURLs.map { Self.trimTrailingSlashes($0) }.filter { !$0.isEmpty }
                    : []
            )
        ]
        if !draft.username.isEmpty {
            params["username"] = .string(draft.username)
            if !draft.password.isEmpty {
                params["password"] = .string(draft.password)
            }
        }
        try await dockerCallVoid(
            DsmAPIName.dockerRegistry,
            method: "set",
            parameters: params
        )
    }

    public func deleteContainerRegistry(name: String) async throws {
        try await dockerCallVoid(
            DsmAPIName.dockerRegistry,
            method: "delete",
            parameters: ["name": .string(name)]
        )
    }

    public func exportContainerActivityLogs(format: String, level: String?, keyword: String) async throws -> Data {
        let normalizedFormat = format == "html" ? "html" : "csv"
        let normalizedLevel = (level == nil || level == "all") ? "" : (level ?? "")
        return try await dockerDownloadRaw(
            DsmAPIName.dockerLog,
            method: "export",
            parameters: [
                "format": .string(normalizedFormat),
                "loglevel": .string(normalizedLevel),
                "filter_content": .string(keyword),
                "datefrom": .integer(0),
                "dateto": .integer(0)
            ]
        )
    }

    // MARK: - 解码与编码辅助

    private static func trimTrailingSlashes(_ raw: String) -> String {
        var value = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        while value.hasSuffix("/") { value.removeLast() }
        return value
    }

    private static func dockerWebSocketURL(from baseURL: URL) -> URL? {
        guard var components = URLComponents(url: baseURL, resolvingAgainstBaseURL: false) else {
            return nil
        }
        components.scheme = (components.scheme?.lowercased() == "http") ? "ws" : "wss"
        components.path = "/docker/ws"
        components.query = nil
        components.fragment = nil
        return components.url
    }

    private static func computeContainerCPUPercent(_ obj: [String: DsmDynamicJSON]) -> Double {
        let currentTotal = obj["cpu_stats"]?["cpu_usage"]?["total_usage"]?.scalarNumber ?? 0
        let prevTotal = obj["precpu_stats"]?["cpu_usage"]?["total_usage"]?.scalarNumber ?? 0
        let currentSystem = obj["cpu_stats"]?["system_cpu_usage"]?.scalarNumber ?? 0
        let prevSystem = obj["precpu_stats"]?["system_cpu_usage"]?.scalarNumber ?? 0
        let cpuDelta = currentTotal - prevTotal
        let systemDelta = currentSystem - prevSystem
        guard cpuDelta > 0, systemDelta > 0 else { return 0 }
        let onlineCPUs = obj["cpu_stats"]?["online_cpus"]?.scalarNumber
            ?? Double(obj["cpu_stats"]?["cpu_usage"]?["percpu_usage"]?.array?.count ?? 1)
        return max(0, (cpuDelta / systemDelta) * max(1, onlineCPUs) * 100.0)
    }

    private static func parseISO8601(_ raw: String?) -> Date? {
        guard let raw, !raw.isEmpty, !raw.hasPrefix("0001-01-01") else { return nil }
        let fractional = ISO8601DateFormatter()
        fractional.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        if let date = fractional.date(from: raw) { return date }
        let standard = ISO8601DateFormatter()
        standard.formatOptions = [.withInternetDateTime]
        return standard.date(from: raw)
    }

    private static func parseContainerDetail(_ payload: DsmDynamicJSON, fallbackName: String) throws -> ContainerDetail {
        let details = payload["details"]
        let prof = payload["profile"]
        let state = details?["State"]
        let config = details?["Config"]
        let netSettings = details?["NetworkSettings"]

        let rawName = prof?.string(["name"]) ?? details?.string(["Name"]) ?? fallbackName
        let cleanName = rawName.hasPrefix("/") ? String(rawName.dropFirst()) : rawName
        let id = prof?.string(["id"]) ?? details?.string(["Id"]) ?? cleanName
        let image = prof?.string(["image"]) ?? config?.string(["Image"]) ?? details?.string(["Image"]) ?? ""
        let status = state?.string(["Status"]) ?? details?.string(["status"]) ?? "unknown"
        let isRunning = state?.boolean(["Running"]) ?? (status.lowercased() == "running")
        let isPaused = state?.boolean(["Paused"]) ?? false
        let isRestarting = state?.boolean(["Restarting"]) ?? false
        let isPackage = prof?.boolean(["is_package"]) ?? false
        let isExporting = prof?.boolean(["exporting"]) ?? false

        var ipAddress = netSettings?.string(["IPAddress"])
        var macAddress = netSettings?.string(["MacAddress"])
        if (ipAddress == nil || ipAddress?.isEmpty == true), let networks = netSettings?["Networks"]?.object {
            for (_, netObj) in networks {
                if let ip = netObj.string(["IPAddress"]), !ip.isEmpty {
                    ipAddress = ip
                    macAddress = macAddress ?? netObj.string(["MacAddress"])
                    break
                }
            }
        }

        let ports = (prof?["port_bindings"]?.array ?? []).compactMap { item -> ContainerPortBinding? in
            guard let containerPort = item.integer(["container_port"]) else { return nil }
            let hostPort = Int(item.integer(["host_port"]) ?? 0)
            let proto = item.string(["type"]) ?? "tcp"
            return ContainerPortBinding(hostPort: hostPort, containerPort: Int(containerPort), protocolType: proto)
        }
        let volumes = (prof?["volume_bindings"]?.array ?? []).compactMap { item -> ContainerVolumeBinding? in
            guard let host = item.string(["host_volume_file"]),
                  let mount = item.string(["mount_point"]) else { return nil }
            return ContainerVolumeBinding(
                hostPath: host,
                mountPoint: mount,
                accessType: item.string(["type"]) ?? "rw",
                isDirectory: item.boolean(["is_directory"]) ?? true
            )
        }
        let envs = (prof?["env_variables"]?.array ?? []).compactMap { item -> ContainerEnvVariable? in
            guard let key = item.string(["key"]) else { return nil }
            return ContainerEnvVariable(key: key, value: item["value"]?.scalarString ?? "")
        }
        let nets = (prof?["network"]?.array ?? []).compactMap { item -> ContainerNetworkBinding? in
            guard let name = item.string(["name"]) else { return nil }
            return ContainerNetworkBinding(name: name, driver: item.string(["driver"]) ?? "bridge")
        }
        let links = (prof?["links"]?.array ?? []).compactMap { item -> ContainerLinkBinding? in
            guard let target = item.string(["link_container"]),
                  let alias = item.string(["alias"]) else { return nil }
            return ContainerLinkBinding(containerName: target, alias: alias)
        }
        let capAdd = (prof?["CapAdd"]?.array ?? []).compactMap(\.scalarString)
        let capDrop = (prof?["CapDrop"]?.array ?? []).compactMap(\.scalarString)
        var labels: [String: String] = [:]
        if let rawLabels = prof?["labels"]?.object ?? config?["Labels"]?.object {
            for (k, v) in rawLabels {
                if let s = v.scalarString { labels[k] = s }
            }
        }
        let shortcut = prof?["shortcut"]
        let profileConfig = ContainerProfileConfiguration(
            name: cleanName,
            image: image,
            command: prof?["cmd"]?.scalarString ?? details?["exe_cmd"]?.scalarString ?? "",
            cpuPriority: Int(prof?.integer(["cpu_priority"]) ?? 50),
            memoryLimitBytes: prof?.integer(["memory_limit"]) ?? 0,
            enableRestartPolicy: prof?.boolean(["enable_restart_policy"]) ?? false,
            privileged: prof?.boolean(["privileged"]) ?? false,
            useHostNetwork: prof?.boolean(["use_host_network"]) ?? false,
            enablePublishAllPorts: prof?.boolean(["enable_publish_all_ports"]) ?? false,
            portBindings: ports,
            volumeBindings: volumes,
            envVariables: envs,
            networks: nets.isEmpty ? [ContainerNetworkBinding(name: "bridge", driver: "bridge")] : nets,
            links: links,
            capAdd: capAdd,
            capDrop: capDrop,
            enableWebShortcut: shortcut?.boolean(["enable_web_page"]) ?? false,
            webShortcutURL: shortcut?.string(["web_page_url"]) ?? ""
        )

        return ContainerDetail(
            id: id,
            name: cleanName,
            image: image,
            status: status,
            isRunning: isRunning,
            isPaused: isPaused,
            isRestarting: isRestarting,
            isPackageManaged: isPackage,
            isExporting: isExporting,
            createdAt: parseISO8601(details?.string(["Created"])),
            startedAt: parseISO8601(state?.string(["StartedAt"])),
            finishedAt: parseISO8601(state?.string(["FinishedAt"])),
            exitCode: state?.integer(["ExitCode"]).map(Int.init),
            restartCount: details?.integer(["RestartCount"]).map(Int.init),
            pid: state?.integer(["Pid"]).map(Int.init),
            ipAddress: ipAddress,
            macAddress: macAddress,
            hostname: config?.string(["Hostname"]),
            workingDirectory: config?.string(["WorkingDir"]),
            memoryBytes: details?.integer(["memory"]),
            memoryPercent: details?.number(["memoryPercent"]),
            labels: labels,
            profile: profileConfig
        )
    }

    private static func encodeContainerProfile(_ profile: ContainerProfileConfiguration) -> [String: DsmJSONValue] {
        // 兼容 DSM 官方前端 `qJ` 规则：tcp_udp 展开为独立的 tcp 与 udp 绑定。
        var expandedPorts: [DsmJSONValue] = []
        for port in profile.portBindings {
            let proto = port.protocolType.lowercased()
            if proto == "tcp_udp" {
                expandedPorts.append(.object([
                    "host_port": .integer(port.hostPort),
                    "container_port": .integer(port.containerPort),
                    "type": .string("tcp")
                ]))
                expandedPorts.append(.object([
                    "host_port": .integer(port.hostPort),
                    "container_port": .integer(port.containerPort),
                    "type": .string("udp")
                ]))
            } else {
                expandedPorts.append(.object([
                    "host_port": .integer(port.hostPort),
                    "container_port": .integer(port.containerPort),
                    "type": .string(proto == "udp" ? "udp" : "tcp")
                ]))
            }
        }
        let volumes = profile.volumeBindings.map { vol -> DsmJSONValue in
            .object([
                "host_volume_file": .string(vol.hostPath),
                "mount_point": .string(vol.mountPoint),
                "type": .string(vol.accessType == "ro" ? "ro" : "rw"),
                "is_directory": .boolean(vol.isDirectory)
            ])
        }
        let envs = profile.envVariables.filter { !$0.key.trimmingCharacters(in: .whitespaces).isEmpty }.map { env -> DsmJSONValue in
            .object([
                "key": .string(env.key),
                "value": .string(env.value)
            ])
        }
        let nets = profile.networks.map { net -> DsmJSONValue in
            .object([
                "name": .string(net.name),
                "driver": .string(net.driver)
            ])
        }
        let links = profile.links.map { link -> DsmJSONValue in
            .object([
                "link_container": .string(link.containerName),
                "alias": .string(link.alias)
            ])
        }
        var dict: [String: DsmJSONValue] = [
            "name": .string(profile.name),
            "image": .string(profile.image),
            "cmd": .string(profile.command),
            "cpu_priority": .integer(profile.cpuPriority),
            "memory_limit": .integer(Int(profile.memoryLimitBytes)),
            "enable_restart_policy": .boolean(profile.enableRestartPolicy),
            "privileged": .boolean(profile.privileged),
            "use_host_network": .boolean(profile.useHostNetwork),
            "enable_publish_all_ports": .boolean(profile.enablePublishAllPorts),
            "port_bindings": .array(expandedPorts),
            "volume_bindings": .array(volumes),
            "env_variables": .array(envs),
            "network": .array(nets),
            "links": .array(links),
            "shortcut": .object([
                "enable_shortcut": .boolean(profile.enableWebShortcut),
                "enable_status_page": .boolean(false),
                "enable_web_page": .boolean(profile.enableWebShortcut),
                "web_page_url": .string(profile.webShortcutURL)
            ])
        ]
        if !profile.capAdd.isEmpty {
            dict["CapAdd"] = .array(profile.capAdd.map(DsmJSONValue.string))
        }
        if !profile.capDrop.isEmpty {
            dict["CapDrop"] = .array(profile.capDrop.map(DsmJSONValue.string))
        }
        return dict
    }

    private static func dynamicToJSONValue(_ value: DsmDynamicJSON) -> DsmJSONValue {
        switch value {
        case .null: return .null
        case .boolean(let v): return .boolean(v)
        case .string(let v): return .string(v)
        case .number(let v):
            if v.rounded() == v, let intVal = Int(exactly: v) { return .integer(intVal) }
            return .decimal(v)
        case .array(let items): return .array(items.map(dynamicToJSONValue))
        case .object(let map):
            var out: [String: DsmJSONValue] = [:]
            for (k, v) in map { out[k] = dynamicToJSONValue(v) }
            return .object(out)
        }
    }

    private static func parseProjectDetail(_ payload: DsmDynamicJSON, fallbackID: String) -> ContainerProjectDetail {
        let id = payload.string(["id"]) ?? fallbackID
        let containerIDs = (payload["containerIds"]?.array ?? []).compactMap(\.scalarString)
        return ContainerProjectDetail(
            id: id,
            name: payload.string(["name"]) ?? id,
            status: payload.string(["status"]) ?? "UNKNOWN",
            state: payload.string(["state"]) ?? "",
            sharePath: payload.string(["share_path"]) ?? "",
            volumePath: payload.string(["path"]) ?? "",
            content: payload["content"]?.scalarString ?? "",
            containerIDs: containerIDs,
            isPackageManaged: payload.boolean(["is_package"]) ?? false,
            enableServicePortal: payload.boolean(["enable_service_portal"]) ?? false,
            servicePortalName: payload.string(["service_portal_name"]) ?? "",
            servicePortalPort: Int(payload.integer(["service_portal_port"]) ?? 0),
            servicePortalProtocol: payload.string(["service_portal_protocol"]) ?? "",
            createdAt: parseISO8601(payload.string(["created_at"])),
            updatedAt: parseISO8601(payload.string(["updated_at"]))
        )
    }
}

// MARK: - 原生 /docker/ws 交互终端客户端

private final class DockerSocketTLSDelegate: NSObject, URLSessionWebSocketDelegate, @unchecked Sendable {
    let tls: DsmTLSDelegate
    let opened: AsyncThrowingStream<Bool, Error>
    private let continuation: AsyncThrowingStream<Bool, Error>.Continuation

    init(expectedHost: String, fingerprint: String?, requiresSystemTrust: Bool) {
        tls = DsmTLSDelegate(
            expectedHost: expectedHost,
            pinnedFingerprint: fingerprint,
            requiresSystemTrust: requiresSystemTrust,
            allowsRedirects: false
        )
        (opened, continuation) = AsyncThrowingStream.makeStream(bufferingPolicy: .bufferingNewest(1))
    }

    func urlSession(_ session: URLSession, webSocketTask: URLSessionWebSocketTask, didOpenWithProtocol protocol: String?) {
        continuation.yield(true)
        continuation.finish()
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, didCompleteWithError error: (any Error)?) {
        continuation.finish(throwing: tls.consumeFailure(for: task) ?? error ?? CancellationError())
        tls.unregisterTask(task)
    }

    func urlSession(_ session: URLSession, webSocketTask: URLSessionWebSocketTask, didCloseWith closeCode: URLSessionWebSocketTask.CloseCode, reason: Data?) {
        continuation.finish(throwing: CancellationError())
    }

    func urlSession(_ session: URLSession, didReceive challenge: URLAuthenticationChallenge,
                    completionHandler: @escaping @Sendable (URLSession.AuthChallengeDisposition, URLCredential?) -> Void) {
        tls.urlSession(session, didReceive: challenge, completionHandler: completionHandler)
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, didReceive challenge: URLAuthenticationChallenge,
                    completionHandler: @escaping @Sendable (URLSession.AuthChallengeDisposition, URLCredential?) -> Void) {
        tls.urlSession(session, task: task, didReceive: challenge, completionHandler: completionHandler)
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                    newRequest request: URLRequest, completionHandler: @escaping @Sendable (URLRequest?) -> Void) {
        completionHandler(nil)
    }
}

/// 遵循 DSM `/docker/ws` 协议的容器交互终端：monitor 通道管理 TTY 列表，terminal 通道收发实时输入输出。
final actor DsmContainerTerminalSession: ContainerTerminalSession {
    nonisolated let events: AsyncStream<ContainerTerminalEvent>
    private let continuation: AsyncStream<ContainerTerminalEvent>.Continuation

    private let containerName: String
    private let socketURL: URL
    private let baseURL: URL
    private let sid: String
    private let expectedHost: String
    private let pinnedFingerprint: String?
    private let requiresSystemTrust: Bool

    private var monitorSession: URLSession?
    private var monitorSocket: URLSessionWebSocketTask?
    private var monitorTask: Task<Void, Never>?

    private var terminalSession: URLSession?
    private var terminalSocket: URLSessionWebSocketTask?
    private var terminalTask: Task<Void, Never>?
    private var activeTTYID: String?
    private var tabs: [ContainerTerminalTab] = []
    private var closed = false

    init(
        containerName: String,
        socketURL: URL,
        baseURL: URL,
        sid: String,
        expectedHost: String,
        pinnedFingerprint: String?,
        requiresSystemTrust: Bool
    ) {
        self.containerName = containerName
        self.socketURL = socketURL
        self.baseURL = baseURL
        self.sid = sid
        self.expectedHost = expectedHost
        self.pinnedFingerprint = pinnedFingerprint
        self.requiresSystemTrust = requiresSystemTrust
        (events, continuation) = AsyncStream.makeStream(bufferingPolicy: .unbounded)
    }

    func start() async throws {
        guard !closed else { return }
        let (session, socket) = try await openSocket()
        monitorSession = session
        monitorSocket = socket
        try await sendJSON(["enter", containerName, "monitor"], on: socket)
        monitorTask = Task { [weak self] in
            await self?.runMonitorLoop(socket: socket)
        }
    }

    func createTerminal(command: String) async throws {
        guard let monitorSocket, !closed else {
            throw AppError(
                category: .networkUnavailable,
                isRetryable: true,
                safeUserMessage: L10n.string("container.terminal.disconnected")
            )
        }
        let cmd = command.trimmingCharacters(in: .whitespacesAndNewlines)
        try await sendJSON(["create", cmd.isEmpty ? "/bin/sh" : cmd], on: monitorSocket)
    }

    func attach(ttyID: String, force: Bool) async throws {
        guard !closed else { return }
        closeTerminalChannel()
        let (session, socket) = try await openSocket()
        terminalSession = session
        terminalSocket = socket
        activeTTYID = ttyID
        try await sendJSON(["enter", containerName, "terminal"], on: socket)
        terminalTask = Task { [weak self] in
            await self?.runTerminalLoop(socket: socket, ttyID: ttyID, force: force)
        }
    }

    func sendInput(_ text: String) async throws {
        guard let terminalSocket, !closed else { return }
        try await sendJSON(["data", text], on: terminalSocket)
    }

    func resize(rows: Int, cols: Int) async throws {
        guard let terminalSocket, !closed else { return }
        try await sendJSON(["resize", max(8, rows), max(20, cols)], on: terminalSocket)
    }

    func renameTerminal(ttyID: String, title: String) async throws {
        guard let monitorSocket, !closed else { return }
        try await sendJSON(["title", ttyID, title], on: monitorSocket)
    }

    func deleteTerminal(ttyID: String) async throws {
        guard let monitorSocket, !closed else { return }
        try await sendJSON(["delete", ttyID], on: monitorSocket)
        if activeTTYID == ttyID {
            closeTerminalChannel()
        }
    }

    func close() async {
        guard !closed else { return }
        closed = true
        closeTerminalChannel()
        monitorTask?.cancel()
        monitorTask = nil
        monitorSocket?.cancel(with: .goingAway, reason: nil)
        monitorSocket = nil
        monitorSession?.invalidateAndCancel()
        monitorSession = nil
        continuation.finish()
    }

    private func closeTerminalChannel() {
        terminalTask?.cancel()
        terminalTask = nil
        terminalSocket?.cancel(with: .goingAway, reason: nil)
        terminalSocket = nil
        terminalSession?.invalidateAndCancel()
        terminalSession = nil
        activeTTYID = nil
    }

    private func openSocket() async throws -> (URLSession, URLSessionWebSocketTask) {
        var request = URLRequest(url: socketURL)
        request.setValue("id=\(sid)", forHTTPHeaderField: "Cookie")
        if var origin = URLComponents(url: baseURL, resolvingAgainstBaseURL: false) {
            origin.path = ""
            origin.query = nil
            origin.fragment = nil
            if let originString = origin.string {
                request.setValue(originString, forHTTPHeaderField: "Origin")
            }
        }
        let delegate = DockerSocketTLSDelegate(
            expectedHost: expectedHost,
            fingerprint: pinnedFingerprint,
            requiresSystemTrust: requiresSystemTrust
        )
        let config = URLSessionConfiguration.ephemeral
        config.urlCache = nil
        config.httpCookieStorage = nil
        config.httpShouldSetCookies = false
        config.httpCookieAcceptPolicy = .never
        config.requestCachePolicy = .reloadIgnoringLocalCacheData
        config.timeoutIntervalForRequest = 30
        config.timeoutIntervalForResource = 24 * 60 * 60
        let session = URLSession(configuration: config, delegate: delegate, delegateQueue: nil)
        let socket = session.webSocketTask(with: request)
        socket.maximumMessageSize = 8 * 1_024 * 1_024
        delegate.tls.registerTaskForTrustFailures(socket)
        socket.resume()
        var iterator = delegate.opened.makeAsyncIterator()
        do {
            guard try await iterator.next() == true else {
                session.invalidateAndCancel()
                throw AppError(
                    category: .networkUnavailable,
                    isRetryable: true,
                    safeUserMessage: L10n.string("container.terminal.disconnected")
                )
            }
            return (session, socket)
        } catch {
            socket.cancel(with: .goingAway, reason: nil)
            session.invalidateAndCancel()
            if let certError = error as? DsmCertificateTrustError { throw certError }
            throw AppError(
                category: .networkUnavailable,
                isRetryable: true,
                safeUserMessage: L10n.string("container.terminal.disconnected")
            )
        }
    }

    private func sendJSON(_ array: [Any], on socket: URLSessionWebSocketTask) async throws {
        let data = try JSONSerialization.data(withJSONObject: array, options: [])
        guard let text = String(data: data, encoding: .utf8) else { return }
        try await socket.send(.string(text))
    }

    private func runMonitorLoop(socket: URLSessionWebSocketTask) async {
        while !Task.isCancelled && !closed {
            do {
                let message = try await socket.receive()
                guard let payload = decodeMessage(message),
                      let event = payload.first as? String else { continue }
                switch event {
                case "enter":
                    if let ok = payload.dropFirst().first as? Bool, !ok {
                        continuation.yield(.closed(ttyID: nil, message: L10n.string("container.terminal.enter_failed")))
                        return
                    }
                case "list":
                    if let flat = payload.dropFirst().first as? [Any] {
                        var parsed: [ContainerTerminalTab] = []
                        var i = 0
                        while i + 1 < flat.count {
                            if let id = flat[i] as? String, let title = flat[i + 1] as? String {
                                parsed.append(ContainerTerminalTab(id: id, title: title))
                            }
                            i += 2
                        }
                        tabs = parsed
                        continuation.yield(.tabsUpdated(parsed))
                    }
                case "title":
                    if payload.count >= 3,
                       let id = payload[1] as? String,
                       let title = payload[2] as? String {
                        if let idx = tabs.firstIndex(where: { $0.id == id }) {
                            tabs[idx].title = title
                            continuation.yield(.tabsUpdated(tabs))
                        }
                    }
                default:
                    break
                }
            } catch {
                if !closed {
                    continuation.yield(.closed(ttyID: nil, message: L10n.string("container.terminal.disconnected")))
                }
                return
            }
        }
    }

    private func runTerminalLoop(socket: URLSessionWebSocketTask, ttyID: String, force: Bool) async {
        while !Task.isCancelled && !closed {
            do {
                let message = try await socket.receive()
                guard let payload = decodeMessage(message),
                      let event = payload.first as? String else { continue }
                switch event {
                case "enter":
                    if let ok = payload.dropFirst().first as? Bool, ok {
                        try? await sendJSON(["attach", ttyID, force], on: socket)
                    } else {
                        continuation.yield(.closed(ttyID: ttyID, message: L10n.string("container.terminal.enter_failed")))
                        return
                    }
                case "attach":
                    let code = (payload.dropFirst().first as? NSNumber)?.intValue ?? 0
                    if code == 1503 {
                        continuation.yield(.attached(ttyID: ttyID))
                        try? await sendJSON(["resize", 28, 100], on: socket)
                    } else if code == 1504 && !force {
                        try? await sendJSON(["attach", ttyID, true], on: socket)
                    } else {
                        continuation.yield(.closed(ttyID: ttyID, message: L10n.string("container.terminal.attach_failed")))
                        return
                    }
                case "data":
                    if let text = payload.dropFirst().first as? String {
                        continuation.yield(.output(ttyID: ttyID, text: text))
                    }
                case "close":
                    continuation.yield(.closed(ttyID: ttyID, message: nil))
                    return
                default:
                    break
                }
            } catch {
                if !closed && activeTTYID == ttyID {
                    continuation.yield(.closed(ttyID: ttyID, message: nil))
                }
                return
            }
        }
    }

    private func decodeMessage(_ message: URLSessionWebSocketTask.Message) -> [Any]? {
        let data: Data
        switch message {
        case .string(let text):
            guard let encoded = text.data(using: .utf8) else { return nil }
            data = encoded
        case .data(let raw):
            data = raw
        @unknown default:
            return nil
        }
        return (try? JSONSerialization.jsonObject(with: data)) as? [Any]
    }
}
