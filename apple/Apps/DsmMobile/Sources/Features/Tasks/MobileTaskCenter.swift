import DsmCore
import DsmLocalization
import DsmNetwork
import Foundation
import Observation

/// 统一持久化后台任务中心：管理上传、下载与跨 NAS 复制／移动，支持断点续传、重启恢复与移动网络流量保护。
@MainActor
@Observable
final class MobileTaskCenter {
    typealias BackendResolver = @MainActor (UUID) async throws -> any MobileTransferBackend
    typealias NotificationPoster = @Sendable (String, String, String, UUID?) -> Void

    private struct QueueEnvelope: Codable {
        var version = 1
        var tasks: [MobileTransferTask]
    }

    private(set) var tasks: [MobileTransferTask] = []
    /// 运行中任务的实时速率（字节/秒），仅保留在内存，不落盘。
    private(set) var taskSpeedsBytesPerSec: [UUID: Double] = [:]

    /// 进行中、排队中与待确认处理的任务数量，用于顶栏角标。
    var activeCount: Int {
        tasks.reduce(into: 0) { count, task in
            if task.status.countsAsActive { count += 1 }
        }
    }

    @ObservationIgnored private let storageRoot: URL
    @ObservationIgnored private let manifestURL: URL
    @ObservationIgnored private weak var session: MobileSessionModel?
    @ObservationIgnored private var settings: MobileAppSettings?
    @ObservationIgnored private var toasts: LSToastCenter?
    @ObservationIgnored private var network: MobileNetworkMonitor?
    @ObservationIgnored private var networkHandlerID: UUID?
    @ObservationIgnored private var customBackendResolver: BackendResolver?
    @ObservationIgnored private let notificationPoster: NotificationPoster
    @ObservationIgnored private var runningTaskID: UUID?
    @ObservationIgnored private var runner: Task<Void, Never>?
    @ObservationIgnored private var lastProgressPersistAt = Date.distantPast
    @ObservationIgnored private var autoRunEnabled = true
    @ObservationIgnored private var speedSamples: [UUID: (bytes: Int64, phase: MobileTransferPhase, timestamp: Date)] = [:]

    /// 供 `MobileSessionModel` 默认初始化使用；持久化至 App Group（不可用时回退私有 Application Support）。
    convenience init() {
        self.init(
            storageRoot: Self.defaultStorageRoot(),
            network: nil,
            settings: nil,
            toasts: nil,
            backendResolver: nil,
            notificationPoster: MobileNotificationRouter.postTaskNotification,
            autoRunEnabled: true
        )
    }

    init(
        storageRoot: URL,
        network: MobileNetworkMonitor? = nil,
        settings: MobileAppSettings? = nil,
        toasts: LSToastCenter? = nil,
        backendResolver: BackendResolver? = nil,
        notificationPoster: @escaping NotificationPoster = MobileNotificationRouter.postTaskNotification,
        autoRunEnabled: Bool = true
    ) {
        self.storageRoot = storageRoot
        self.manifestURL = storageRoot.appendingPathComponent("tasks-v1.json")
        self.network = network
        self.settings = settings
        self.toasts = toasts
        self.customBackendResolver = backendResolver
        self.notificationPoster = notificationPoster
        self.autoRunEnabled = autoRunEnabled
        loadPersistedTasks()
        if let network {
            subscribeToNetwork(network)
        }
        if backendResolver != nil {
            scheduleNextIfNeeded()
        }
    }

    /// 幂等绑定 App 级依赖（可由 `MobileAppModel.live()`、`MobileFilesRootView` 与 `MobileTaskCenterView` 多次安全调用）。
    func attach(
        session: MobileSessionModel,
        settings: MobileAppSettings,
        toasts: LSToastCenter,
        network: MobileNetworkMonitor
    ) {
        self.session = session
        self.settings = settings
        self.toasts = toasts
        if self.network !== network {
            if let existing = self.network, let handlerID = networkHandlerID {
                existing.removeHandler(handlerID)
            }
            networkHandlerID = nil
            self.network = network
            subscribeToNetwork(network)
        } else if networkHandlerID == nil {
            subscribeToNetwork(network)
        }
        applyCellularGuardToRecoveredTasksIfNeeded()
        scheduleNextIfNeeded()
    }

    /// 仅补充会话与基础提示（文件页无法直接访问 `MobileAppModel` 时调用，不覆盖已绑定的正式设置）。
    func attachFromWorkspace(_ context: MobileWorkspaceContext) {
        if let session = context.session {
            self.session = session
        }
        if toasts == nil {
            toasts = context.toasts
        }
        if settings == nil {
            settings = MobileAppSettings(defaults: .standard)
        }
        if network == nil {
            network = context.network
            subscribeToNetwork(context.network)
        } else if networkHandlerID == nil, let network {
            subscribeToNetwork(network)
        }
        applyCellularGuardToRecoveredTasksIfNeeded()
        scheduleNextIfNeeded()
    }

    // MARK: - 本地路径

    func localURL(for task: MobileTransferTask) -> URL? {
        guard let relative = task.relativeLocalPath, !relative.isEmpty else { return nil }
        let rootPath = storageRoot.standardizedFileURL.path
        let candidate = storageRoot.appendingPathComponent(relative).standardizedFileURL
        // 严格限制在任务根目录的子目录内，防止损坏的持久化记录越界访问或误删根目录。
        let parentPath = candidate.deletingLastPathComponent().path
        guard candidate.path.hasPrefix(rootPath + "/"),
              parentPath.hasPrefix(rootPath + "/") else {
            return nil
        }
        return candidate
    }

    /// 返回已完成下载文件的本地路径（仅文件真实存在时返回）。
    func completedDownloadURL(for task: MobileTransferTask) -> URL? {
        guard task.kind == .download, task.status == .completed,
              let url = localURL(for: task),
              FileManager.default.fileExists(atPath: url.path) else { return nil }
        return url
    }

    // MARK: - 流量分级评估

    func warningKind(
        for workspace: MobileWorkspace?,
        isCrossNas: Bool,
        estimatedBytes: Int64
    ) -> MobileTransferWarningKind {
        let networkKind = network?.transferKind(for: workspace) ?? .freeWiFi
        let guardEnabled = settings?.cellularTransferGuard ?? true
        return MobileTransferGuard.warningKind(
            for: networkKind,
            isCrossNas: isCrossNas,
            estimatedBytes: estimatedBytes,
            guardEnabled: guardEnabled
        )
    }

    // MARK: - 入队

    @discardableResult
    func enqueueUpload(
        profileID: UUID,
        profileName: String,
        sourceFileURL: URL,
        targetFolderPath: String,
        fileName: String,
        overwrite: Bool = false,
        bypassInitialCellularPause: Bool = false
    ) throws -> MobileTransferTask {
        let id = UUID()
        let safeName = Self.sanitizedFileName(fileName)
        let relative = "Uploads/\(id.uuidString)/\(safeName)"
        let destination = storageRoot.appendingPathComponent(relative)
        try prepareParentDirectory(for: destination)
        if FileManager.default.fileExists(atPath: destination.path) {
            try FileManager.default.removeItem(at: destination)
        }
        try FileManager.default.copyItem(at: sourceFileURL, to: destination)
        let size = Self.fileSize(at: destination)
        let task = MobileTransferTask(
            id: id,
            kind: .upload,
            fileName: safeName,
            sourceProfileID: profileID,
            sourceProfileName: profileName,
            sourcePath: relative,
            targetProfileID: profileID,
            targetProfileName: profileName,
            targetFolderPath: targetFolderPath,
            relativeLocalPath: relative,
            overwrite: overwrite,
            totalBytes: size,
            phase: .uploading,
            status: initialQueueStatus(bypassCellularPause: bypassInitialCellularPause)
        )
        insert(task)
        return task
    }

    @discardableResult
    func enqueueDownload(
        profileID: UUID,
        profileName: String,
        remotePath: String,
        fileName: String,
        expectedSize: Int64,
        bypassInitialCellularPause: Bool = false
    ) -> MobileTransferTask {
        let id = UUID()
        let safeName = Self.sanitizedFileName(fileName)
        let relative = "Downloads/\(id.uuidString)/\(safeName)"
        let task = MobileTransferTask(
            id: id,
            kind: .download,
            fileName: safeName,
            sourceProfileID: profileID,
            sourceProfileName: profileName,
            sourcePath: remotePath,
            relativeLocalPath: relative,
            totalBytes: max(0, expectedSize),
            phase: .downloading,
            status: initialQueueStatus(bypassCellularPause: bypassInitialCellularPause)
        )
        insert(task)
        return task
    }

    @discardableResult
    func enqueueArchiveDownload(
        profileID: UUID,
        profileName: String,
        remotePaths: [String],
        archiveFileName: String,
        bypassInitialCellularPause: Bool = false
    ) -> MobileTransferTask {
        let id = UUID()
        let cleaned = Self.sanitizedFileName(archiveFileName)
        let safeName = cleaned.lowercased().hasSuffix(".zip") ? cleaned : "\(cleaned).zip"
        let relative = "Downloads/\(id.uuidString)/\(safeName)"
        let primaryPath = remotePaths.first ?? ""
        let task = MobileTransferTask(
            id: id,
            kind: .download,
            fileName: safeName,
            sourceProfileID: profileID,
            sourceProfileName: profileName,
            sourcePath: primaryPath,
            archiveRemotePaths: remotePaths,
            relativeLocalPath: relative,
            totalBytes: 0,
            phase: .downloading,
            status: initialQueueStatus(bypassCellularPause: bypassInitialCellularPause)
        )
        insert(task)
        return task
    }

    @discardableResult
    func enqueueCrossNasTransfer(
        kind: MobileTransferKind,
        sourceProfileID: UUID,
        sourceProfileName: String,
        sourcePath: String,
        fileName: String,
        expectedSize: Int64,
        targetProfileID: UUID,
        targetProfileName: String,
        targetFolderPath: String,
        overwrite: Bool = false,
        bypassInitialCellularPause: Bool = false
    ) -> MobileTransferTask {
        let transferKind: MobileTransferKind = kind == .crossNasMove ? .crossNasMove : .crossNasCopy
        let id = UUID()
        let safeName = Self.sanitizedFileName(fileName)
        let relative = "Staging/\(id.uuidString)/\(safeName)"
        let task = MobileTransferTask(
            id: id,
            kind: transferKind,
            fileName: safeName,
            sourceProfileID: sourceProfileID,
            sourceProfileName: sourceProfileName,
            sourcePath: sourcePath,
            targetProfileID: targetProfileID,
            targetProfileName: targetProfileName,
            targetFolderPath: targetFolderPath,
            relativeLocalPath: relative,
            overwrite: overwrite,
            totalBytes: max(0, expectedSize),
            phase: .downloading,
            status: initialQueueStatus(bypassCellularPause: bypassInitialCellularPause)
        )
        insert(task)
        return task
    }

    // MARK: - 筛选与实时速率统计

    func filteredTasks(filter: MobileTaskFilter, scopeProfileID: UUID? = nil) -> [MobileTransferTask] {
        tasks.filter { task in
            if let scopeProfileID, !task.belongs(to: scopeProfileID) {
                return false
            }
            return filter.matches(task)
        }
    }

    func speedBytesPerSec(for taskID: UUID) -> Double {
        taskSpeedsBytesPerSec[taskID] ?? 0
    }

    func etaText(for task: MobileTransferTask) -> String? {
        guard task.status == .running else { return nil }
        let speed = speedBytesPerSec(for: task.id)
        let remaining = MobileTransferMetricsFormatter.remainingBytes(for: task)
        return MobileTransferMetricsFormatter.formatETA(remainingBytes: remaining, bytesPerSecond: speed)
    }

    func combinedSpeedBytesPerSec(for subset: [MobileTransferTask]? = nil) -> Double {
        let source = subset ?? tasks
        return source.reduce(0.0) { total, task in
            guard task.status == .running else { return total }
            return total + (taskSpeedsBytesPerSec[task.id] ?? 0)
        }
    }

    func recordProgressSample(
        taskID: UUID,
        completed: Int64,
        phase: MobileTransferPhase,
        now: Date = Date()
    ) {
        let clampedCompleted = max(0, completed)
        guard let previous = speedSamples[taskID], previous.phase == phase else {
            speedSamples[taskID] = (clampedCompleted, phase, now)
            taskSpeedsBytesPerSec.removeValue(forKey: taskID)
            return
        }
        let delta = clampedCompleted - previous.bytes
        if delta < 0 {
            speedSamples[taskID] = (clampedCompleted, phase, now)
            taskSpeedsBytesPerSec.removeValue(forKey: taskID)
            return
        }
        let elapsed = now.timeIntervalSince(previous.timestamp)
        guard elapsed >= 0.25 else { return }
        let instant = Double(delta) / elapsed
        if let existing = taskSpeedsBytesPerSec[taskID] {
            taskSpeedsBytesPerSec[taskID] = existing * 0.4 + instant * 0.6
        } else {
            taskSpeedsBytesPerSec[taskID] = instant
        }
        speedSamples[taskID] = (clampedCompleted, phase, now)
    }

    // MARK: - 任务控制

    func pause(taskID: UUID) {
        guard let index = tasks.firstIndex(where: { $0.id == taskID }) else { return }
        guard tasks[index].status == .running || tasks[index].status == .queued else { return }
        if runningTaskID == taskID {
            runner?.cancel()
            runner = nil
            runningTaskID = nil
        }
        clearSpeedTracking(for: taskID)
        if tasks[index].isArchiveDownload {
            tasks[index].transferredBytes = 0
            tasks[index].totalBytes = 0
        }
        tasks[index].status = .paused
        tasks[index].updatedAt = Date()
        persist()
        if tasks[index].isArchiveDownload {
            cleanupArtifacts(for: tasks[index], alsoRemovePartials: true)
        }
        scheduleNextIfNeeded()
    }

    func pauseAll(profileID: UUID? = nil) {
        var changed = false
        var pausedArchives: [MobileTransferTask] = []
        for index in tasks.indices {
            if let profileID, !tasks[index].belongs(to: profileID) { continue }
            guard tasks[index].status == .running || tasks[index].status == .queued else { continue }
            let id = tasks[index].id
            if runningTaskID == id {
                runner?.cancel()
                runner = nil
                runningTaskID = nil
            }
            clearSpeedTracking(for: id)
            if tasks[index].isArchiveDownload {
                tasks[index].transferredBytes = 0
                tasks[index].totalBytes = 0
                pausedArchives.append(tasks[index])
            }
            tasks[index].status = .paused
            tasks[index].updatedAt = Date()
            changed = true
        }
        if changed {
            persist()
            for task in pausedArchives {
                cleanupArtifacts(for: task, alsoRemovePartials: true)
            }
            scheduleNextIfNeeded()
        }
    }

    func resume(taskID: UUID) {
        guard let index = tasks.firstIndex(where: { $0.id == taskID }) else { return }
        guard tasks[index].status.isPaused || tasks[index].status == .failed else { return }
        tasks[index].status = .queued
        tasks[index].errorMessage = nil
        tasks[index].updatedAt = Date()
        persist()
        scheduleNextIfNeeded()
    }

    func resumeAll(profileID: UUID? = nil) {
        var changed = false
        for index in tasks.indices {
            if let profileID, !tasks[index].belongs(to: profileID) { continue }
            guard tasks[index].status.isPaused else { continue }
            tasks[index].status = .queued
            tasks[index].errorMessage = nil
            tasks[index].updatedAt = Date()
            changed = true
        }
        if changed {
            persist()
            scheduleNextIfNeeded()
        }
    }

    func retry(taskID: UUID) {
        resume(taskID: taskID)
    }

    func cancel(taskID: UUID) {
        guard let index = tasks.firstIndex(where: { $0.id == taskID }) else { return }
        let task = tasks[index]
        guard !task.status.isFinished else { return }
        if runningTaskID == taskID {
            runner?.cancel()
            runner = nil
            runningTaskID = nil
        }
        clearSpeedTracking(for: taskID)
        tasks[index].status = .cancelled
        tasks[index].errorMessage = nil
        tasks[index].updatedAt = Date()
        persist()
        cleanupArtifacts(for: task, alsoRemovePartials: true)
        scheduleNextIfNeeded()
    }

    func remove(taskID: UUID) {
        guard let index = tasks.firstIndex(where: { $0.id == taskID }) else { return }
        let task = tasks[index]
        if runningTaskID == taskID {
            runner?.cancel()
            runner = nil
            runningTaskID = nil
        }
        clearSpeedTracking(for: taskID)
        tasks.remove(at: index)
        persist()
        cleanupArtifacts(for: task, alsoRemovePartials: true)
        scheduleNextIfNeeded()
    }

    func removeTasks(ids: Set<UUID>) {
        guard !ids.isEmpty else { return }
        let removed = tasks.filter { ids.contains($0.id) }
        guard !removed.isEmpty else { return }
        for task in removed {
            if runningTaskID == task.id {
                runner?.cancel()
                runner = nil
                runningTaskID = nil
            }
            clearSpeedTracking(for: task.id)
        }
        tasks.removeAll { ids.contains($0.id) }
        persist()
        for task in removed {
            cleanupArtifacts(for: task, alsoRemovePartials: true)
        }
        scheduleNextIfNeeded()
    }

    func clearFinished(profileID: UUID? = nil) {
        let finished = tasks.filter { task in
            guard task.status.isFinished else { return false }
            if let profileID { return task.belongs(to: profileID) }
            return true
        }
        guard !finished.isEmpty else { return }
        let finishedIDs = Set(finished.map(\.id))
        for id in finishedIDs { clearSpeedTracking(for: id) }
        tasks.removeAll { finishedIDs.contains($0.id) }
        persist()
        for task in finished {
            cleanupArtifacts(for: task, alsoRemovePartials: true)
        }
    }

    /// 跨 NAS 移动完成后，仅在用户显式点击确认后才删除源 NAS 文件。
    func confirmDeleteSource(taskID: UUID) async {
        guard let index = tasks.firstIndex(where: { $0.id == taskID }),
              tasks[index].kind == .crossNasMove,
              tasks[index].status == .awaitingSourceDeleteConfirm else { return }
        let task = tasks[index]
        tasks[index].phase = .finalizing
        tasks[index].errorMessage = nil
        tasks[index].updatedAt = Date()
        persist()
        do {
            let backend = try await resolveBackend(for: task.sourceProfileID)
            let result = try await backend.deleteResult(paths: [task.sourcePath]) { _, _ in }
            guard let refreshedIndex = tasks.firstIndex(where: { $0.id == taskID }) else { return }
            if result.status == .confirmedSuccess {
                tasks[refreshedIndex].status = .completed
                tasks[refreshedIndex].updatedAt = Date()
                persist()
                toasts?.show(L10n.string("ios.tasks.toast.source-deleted", task.fileName))
            } else {
                tasks[refreshedIndex].status = .awaitingSourceDeleteConfirm
                tasks[refreshedIndex].errorMessage = L10n.string("ios.tasks.error.source-delete-failed")
                tasks[refreshedIndex].updatedAt = Date()
                persist()
                toasts?.show(L10n.string("ios.tasks.error.source-delete-failed"), kind: .error)
            }
        } catch {
            guard let refreshedIndex = tasks.firstIndex(where: { $0.id == taskID }) else { return }
            tasks[refreshedIndex].status = .awaitingSourceDeleteConfirm
            tasks[refreshedIndex].errorMessage = Self.safeErrorMessage(for: error)
            tasks[refreshedIndex].updatedAt = Date()
            persist()
            toasts?.show(Self.safeErrorMessage(for: error), kind: .error)
        }
    }

    /// 跨 NAS 移动完成后选择保留源文件，直接结束任务。
    func keepSourceAndComplete(taskID: UUID) {
        guard let index = tasks.firstIndex(where: { $0.id == taskID }),
              tasks[index].kind == .crossNasMove,
              tasks[index].status == .awaitingSourceDeleteConfirm else { return }
        tasks[index].status = .completed
        tasks[index].errorMessage = nil
        tasks[index].updatedAt = Date()
        persist()
        toasts?.show(L10n.string("ios.tasks.toast.source-kept", tasks[index].fileName), kind: .info)
    }

    /// 供测试或外部主动触发下一条排队任务执行。
    func startPendingIfNeeded() {
        autoRunEnabled = true
        scheduleNextIfNeeded()
    }

    // MARK: - 网络变化响应

    func handleNetworkChange(_ change: MobileNetworkChange) {
        let guardEnabled = settings?.cellularTransferGuard ?? true
        if change.becameMetered && guardEnabled {
            var pausedAny = false
            for index in tasks.indices where tasks[index].status == .running || tasks[index].status == .queued {
                if runningTaskID == tasks[index].id {
                    runner?.cancel()
                    runner = nil
                    runningTaskID = nil
                }
                clearSpeedTracking(for: tasks[index].id)
                tasks[index].status = .pausedByCellular
                tasks[index].updatedAt = Date()
                pausedAny = true
            }
            if pausedAny {
                persist()
                toasts?.show(L10n.string("ios.tasks.toast.paused-by-cellular"), kind: .info)
            }
        } else if change.becameUnmetered {
            var resumedAny = false
            for index in tasks.indices where tasks[index].status == .pausedByCellular {
                tasks[index].status = .queued
                tasks[index].updatedAt = Date()
                resumedAny = true
            }
            if resumedAny {
                persist()
                toasts?.show(L10n.string("ios.tasks.toast.resumed-on-wifi"), kind: .info)
                scheduleNextIfNeeded()
            }
        }
    }

    // MARK: - 内部调度与执行

    private func subscribeToNetwork(_ monitor: MobileNetworkMonitor) {
        networkHandlerID = monitor.addHandler { [weak self] change in
            self?.handleNetworkChange(change)
        }
    }

    private func initialQueueStatus(bypassCellularPause: Bool = false) -> MobileTransferStatus {
        guard !bypassCellularPause else { return .queued }
        let isMetered = network?.kind.isMetered == true
        let guardEnabled = settings?.cellularTransferGuard ?? true
        return (isMetered && guardEnabled) ? .pausedByCellular : .queued
    }

    private func insert(_ task: MobileTransferTask) {
        tasks.insert(task, at: 0)
        persist()
        scheduleNextIfNeeded()
    }

    private func scheduleNextIfNeeded() {
        guard autoRunEnabled, runningTaskID == nil else { return }
        guard let next = tasks.last(where: { $0.status == .queued }) else { return }
        runningTaskID = next.id
        runner = Task { [weak self] in
            await self?.execute(taskID: next.id)
        }
    }

    private func execute(taskID: UUID) async {
        defer {
            clearSpeedTracking(for: taskID)
            if runningTaskID == taskID {
                runningTaskID = nil
                runner = nil
            }
            scheduleNextIfNeeded()
        }
        guard let index = tasks.firstIndex(where: { $0.id == taskID }),
              tasks[index].status == .queued else { return }
        tasks[index].status = .running
        tasks[index].errorMessage = nil
        tasks[index].updatedAt = Date()
        persist()

        let snapshot = tasks[index]
        do {
            switch snapshot.kind {
            case .upload:
                try await runUpload(taskID: taskID)
            case .download:
                try await runDownload(taskID: taskID)
            case .crossNasCopy, .crossNasMove:
                try await runCrossNasTransfer(taskID: taskID)
            }
        } catch is CancellationError {
            // 暂停或取消时已写入对应状态，这里保留暂存分片不误报失败。
            return
        } catch {
            guard let currentIndex = tasks.firstIndex(where: { $0.id == taskID }),
                  tasks[currentIndex].status == .running else { return }
            let message = Self.safeErrorMessage(for: error)
            tasks[currentIndex].status = .failed
            tasks[currentIndex].errorMessage = message
            tasks[currentIndex].updatedAt = Date()
            persist()
            notificationPoster(
                "task.failed.\(taskID.uuidString)",
                L10n.string("ios.tasks.notification.failed.title"),
                L10n.string("ios.tasks.notification.failed.body", snapshot.fileName),
                snapshot.sourceProfileID
            )
        }
    }

    private func runUpload(taskID: UUID) async throws {
        guard let task = task(for: taskID),
              let localURL = localURL(for: task),
              let targetFolder = task.targetFolderPath else {
            throw MobileTaskExecutionError.missingLocalFile
        }
        guard FileManager.default.fileExists(atPath: localURL.path) else {
            throw MobileTaskExecutionError.missingLocalFile
        }
        let actualSize = Self.fileSize(at: localURL)
        updateTask(taskID) { item in
            item.phase = .uploading
            if item.totalBytes <= 0 { item.totalBytes = actualSize }
        }
        let backend = try await resolveBackend(for: task.targetProfileID ?? task.sourceProfileID)
        try Task.checkCancellation()
        try await backend.upload(localURL: localURL, to: targetFolder, overwrite: task.overwrite) { [weak self] done, total in
            Task { @MainActor [weak self] in
                self?.recordProgress(taskID: taskID, completed: done, total: total ?? actualSize)
            }
        }
        try Task.checkCancellation()
        if let targetPath = task.targetFilePath {
            updateTask(taskID) { $0.phase = .finalizing }
            let verified = try await backend.getInfo(paths: [targetPath])
            guard verified.contains(where: { $0.path == targetPath && !$0.isDirectory }) else {
                throw MobileTaskExecutionError.verificationFailed
            }
        }
        completeTask(taskID: taskID, notifyProfileID: task.targetProfileID ?? task.sourceProfileID, keepLocalFile: false)
    }

    private func runDownload(taskID: UUID) async throws {
        guard let task = task(for: taskID),
              let destinationURL = localURL(for: task) else {
            throw MobileTaskExecutionError.missingLocalFile
        }
        try prepareParentDirectory(for: destinationURL)
        updateTask(taskID) { $0.phase = .downloading }
        let backend = try await resolveBackend(for: task.sourceProfileID)
        try Task.checkCancellation()
        if let archivePaths = task.archiveRemotePaths, !archivePaths.isEmpty {
            updateTask(taskID) { item in
                item.transferredBytes = 0
                item.totalBytes = 0
            }
            do {
                try await backend.downloadArchive(remotePaths: archivePaths, to: destinationURL) { [weak self] done, total in
                    Task { @MainActor [weak self] in
                        self?.recordProgress(taskID: taskID, completed: done, total: total)
                    }
                }
            } catch {
                try? FileManager.default.removeItem(at: destinationURL)
                await backend.removePartialDownload(to: destinationURL)
                throw error
            }
        } else {
            let expected = task.totalBytes > 0 ? task.totalBytes : nil
            try await backend.download(remotePath: task.sourcePath, to: destinationURL, expectedSize: expected) { [weak self] done, total in
                Task { @MainActor [weak self] in
                    self?.recordProgress(taskID: taskID, completed: done, total: total)
                }
            }
        }
        try Task.checkCancellation()
        let downloadedSize = Self.fileSize(at: destinationURL)
        updateTask(taskID) { item in
            if downloadedSize > 0 {
                item.totalBytes = downloadedSize
                item.transferredBytes = downloadedSize
            }
        }
        completeTask(taskID: taskID, notifyProfileID: task.sourceProfileID, keepLocalFile: true)
    }

    /// 跨 NAS 两阶段断点续传：
    /// - 阶段 A（0–50%）：从源 NAS Range 续传到私有持久暂存文件；若暂存文件已完整则跳过。
    /// - 阶段 B（50–100%）：获取或静默重连目标 NAS、防重复上传校验、流式上传、回读确认、清理暂存。
    /// - 若为跨 NAS 移动，停在 `awaitingSourceDeleteConfirm`，由用户显式确认后再删源文件。
    private func runCrossNasTransfer(taskID: UUID) async throws {
        guard let task = task(for: taskID),
              let targetProfileID = task.targetProfileID,
              let targetFolder = task.targetFolderPath,
              let targetFilePath = task.targetFilePath,
              let stagingURL = localURL(for: task) else {
            throw MobileTaskExecutionError.invalidDestination
        }
        try prepareParentDirectory(for: stagingURL)

        // 阶段 A：下载到持久暂存文件（支持 Range 续传，已完整存在则直接进入阶段 B）
        let stagingComplete = FileManager.default.fileExists(atPath: stagingURL.path)
            && task.totalBytes > 0
            && Self.fileSize(at: stagingURL) == task.totalBytes

        if !stagingComplete {
            updateTask(taskID) { item in
                item.phase = .downloading
                item.transferredBytes = 0
            }
            let sourceBackend = try await resolveBackend(for: task.sourceProfileID)
            try Task.checkCancellation()
            var expectedSize: Int64? = task.totalBytes > 0 ? task.totalBytes : nil
            if expectedSize == nil,
               let info = try? await sourceBackend.getInfo(paths: [task.sourcePath]).first(where: { $0.path == task.sourcePath }),
               let size = info.sizeBytes, size > 0 {
                expectedSize = size
                updateTask(taskID) { $0.totalBytes = size }
            }
            try await sourceBackend.download(
                remotePath: task.sourcePath,
                to: stagingURL,
                expectedSize: expectedSize
            ) { [weak self] done, total in
                Task { @MainActor [weak self] in
                    self?.recordProgress(taskID: taskID, completed: done, total: total)
                }
            }
            try Task.checkCancellation()
        }

        let stagingSize = Self.fileSize(at: stagingURL)
        updateTask(taskID) { item in
            if stagingSize > 0 { item.totalBytes = stagingSize }
            item.phase = .uploading
            item.transferredBytes = 0
        }
        persist()

        // 阶段 B：按需连接目标 NAS；仅当本任务此前已发起过上传（重启/重试恢复）时，才按目标完整性跳过以防重复上传。
        let targetBackend = try await resolveBackend(for: targetProfileID)
        try Task.checkCancellation()

        let alreadyCompleteOnTarget: Bool
        if task.uploadAttempted,
           !task.overwrite,
           let existing = try? await targetBackend.getInfo(paths: [targetFilePath])
               .first(where: { $0.path == targetFilePath && !$0.isDirectory }),
           let existingSize = existing.sizeBytes,
           stagingSize > 0,
           existingSize == stagingSize {
            alreadyCompleteOnTarget = true
        } else {
            alreadyCompleteOnTarget = false
        }

        if !alreadyCompleteOnTarget {
            updateTask(taskID) { item in
                item.uploadAttempted = true
            }
            persist()
            try await targetBackend.upload(
                localURL: stagingURL,
                to: targetFolder,
                overwrite: task.overwrite
            ) { [weak self] done, total in
                Task { @MainActor [weak self] in
                    self?.recordProgress(taskID: taskID, completed: done, total: total ?? stagingSize)
                }
            }
            try Task.checkCancellation()
        }

        // 回读确认目标文件已完整落盘
        updateTask(taskID) { item in
            item.phase = .finalizing
            item.transferredBytes = item.totalBytes
        }
        let verified = try await targetBackend.getInfo(paths: [targetFilePath])
        guard let targetItem = verified.first(where: { $0.path == targetFilePath && !$0.isDirectory }),
              stagingSize == 0 || targetItem.sizeBytes == nil || targetItem.sizeBytes == stagingSize else {
            throw MobileTaskExecutionError.verificationFailed
        }

        // 清理暂存文件
        cleanupArtifacts(for: task, alsoRemovePartials: false)

        if task.kind == .crossNasMove {
            updateTask(taskID) { item in
                item.status = .awaitingSourceDeleteConfirm
                item.phase = .finalizing
                item.transferredBytes = item.totalBytes
                item.errorMessage = nil
                item.updatedAt = Date()
            }
            persist()
            notificationPoster(
                "task.awaiting-delete.\(taskID.uuidString)",
                L10n.string("ios.tasks.notification.awaiting-delete.title"),
                L10n.string("ios.tasks.notification.awaiting-delete.body", task.fileName),
                targetProfileID
            )
        } else {
            completeTask(taskID: taskID, notifyProfileID: targetProfileID, keepLocalFile: false)
        }
    }

    private func completeTask(taskID: UUID, notifyProfileID: UUID, keepLocalFile: Bool) {
        guard let index = tasks.firstIndex(where: { $0.id == taskID }) else { return }
        let snapshot = tasks[index]
        tasks[index].status = .completed
        tasks[index].transferredBytes = tasks[index].totalBytes
        tasks[index].errorMessage = nil
        tasks[index].updatedAt = Date()
        persist()
        if !keepLocalFile {
            cleanupArtifacts(for: snapshot, alsoRemovePartials: false)
        }
        notificationPoster(
            "task.completed.\(taskID.uuidString)",
            L10n.string("ios.tasks.notification.completed.title"),
            L10n.string("ios.tasks.notification.completed.body", snapshot.fileName),
            notifyProfileID
        )
    }

    private func resolveBackend(for profileID: UUID) async throws -> any MobileTransferBackend {
        if let customBackendResolver {
            return try await customBackendResolver(profileID)
        }
        guard let session else {
            throw MobileSilentConnectError()
        }
        if let context = session.context(for: profileID) {
            return context.files
        }
        let connected = try await session.connectSilently(profileID)
        return connected.files
    }

    private func recordProgress(taskID: UUID, completed: Int64, total: Int64?) {
        guard let index = tasks.firstIndex(where: { $0.id == taskID }),
              tasks[index].status == .running else { return }
        let clamped = max(0, completed)
        tasks[index].transferredBytes = clamped
        if let total, total > 0 {
            tasks[index].totalBytes = total
        }
        let now = Date()
        tasks[index].updatedAt = now
        recordProgressSample(taskID: taskID, completed: clamped, phase: tasks[index].phase, now: now)
        if now.timeIntervalSince(lastProgressPersistAt) >= 1.0 {
            lastProgressPersistAt = now
            persist()
        }
    }

    private func clearSpeedTracking(for taskID: UUID) {
        taskSpeedsBytesPerSec.removeValue(forKey: taskID)
        speedSamples.removeValue(forKey: taskID)
    }

    private func task(for id: UUID) -> MobileTransferTask? {
        tasks.first { $0.id == id }
    }

    private func updateTask(_ id: UUID, _ mutate: (inout MobileTransferTask) -> Void) {
        guard let index = tasks.firstIndex(where: { $0.id == id }) else { return }
        mutate(&tasks[index])
        tasks[index].updatedAt = Date()
    }

    // MARK: - 持久化与重启恢复

    private func loadPersistedTasks() {
        guard FileManager.default.fileExists(atPath: manifestURL.path),
              let data = try? Data(contentsOf: manifestURL),
              let envelope = try? JSONDecoder().decode(QueueEnvelope.self, from: data),
              envelope.version == 1 else {
            tasks = []
            return
        }
        let shouldPauseForCellular = (network?.kind.isMetered == true) && (settings?.cellularTransferGuard ?? true)
        var recovered = envelope.tasks
        var mutated = false
        for index in recovered.indices {
            switch recovered[index].status {
            case .running:
                // 复制阶段（上传、下载、跨 NAS 复制及跨 NAS 移动的复制阶段）重启后自动恢复排队；
                // 若重启时处于蜂窝/计费网络且流量保护开启，则先按流量保护自动暂停。
                recovered[index].status = shouldPauseForCellular ? .pausedByCellular : .queued
                recovered[index].updatedAt = Date()
                mutated = true
            case .queued:
                if shouldPauseForCellular {
                    recovered[index].status = .pausedByCellular
                    recovered[index].updatedAt = Date()
                    mutated = true
                }
            case .awaitingSourceDeleteConfirm:
                // 跨 NAS 移动删除源文件绝不在重启时自动执行，必须等待用户再次显式确认。
                break
            case .paused, .pausedByCellular, .completed, .failed, .cancelled:
                break
            }
        }
        tasks = recovered
        if mutated { persist() }
    }

    private func applyCellularGuardToRecoveredTasksIfNeeded() {
        let shouldPauseForCellular = (network?.kind.isMetered == true) && (settings?.cellularTransferGuard ?? true)
        guard shouldPauseForCellular else { return }
        var changed = false
        for index in tasks.indices where tasks[index].status == .queued {
            tasks[index].status = .pausedByCellular
            tasks[index].updatedAt = Date()
            changed = true
        }
        if changed { persist() }
    }

    private func persist() {
        do {
            try FileManager.default.createDirectory(at: storageRoot, withIntermediateDirectories: true)
            let data = try JSONEncoder().encode(QueueEnvelope(version: 1, tasks: tasks))
            try data.write(to: manifestURL, options: [.atomic, .completeFileProtection])
        } catch {
            // 持久化写入失败不中断前台展示，下次状态变化继续重试落盘。
        }
    }

    private func prepareParentDirectory(for fileURL: URL) throws {
        try FileManager.default.createDirectory(
            at: fileURL.deletingLastPathComponent(),
            withIntermediateDirectories: true
        )
    }

    private func cleanupArtifacts(for task: MobileTransferTask, alsoRemovePartials: Bool) {
        guard let url = localURL(for: task) else { return }
        let folder = url.deletingLastPathComponent()
        try? FileManager.default.removeItem(at: folder)
        if alsoRemovePartials, task.kind == .download || task.kind.isCrossNas {
            let profileID = task.sourceProfileID
            Task { [weak self] in
                if let backend = try? await self?.resolveBackend(for: profileID) {
                    await backend.removePartialDownload(to: url)
                }
            }
        }
    }

    private static func defaultStorageRoot() -> URL {
        if let groupRoot = try? MobileExtensionStorage.rootURL() {
            return groupRoot.appendingPathComponent("TransferTasks", isDirectory: true)
        }
        let base = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask).first
            ?? FileManager.default.temporaryDirectory
        return base.appendingPathComponent("LanStashTasks", isDirectory: true)
    }

    private static func sanitizedFileName(_ name: String) -> String {
        let last = (name as NSString).lastPathComponent
        let cleaned = last.replacingOccurrences(of: "/", with: "_").replacingOccurrences(of: "\0", with: "")
        return cleaned.isEmpty || cleaned == "." || cleaned == ".." ? "file" : cleaned
    }

    private static func fileSize(at url: URL) -> Int64 {
        Int64((try? url.resourceValues(forKeys: [.fileSizeKey]).fileSize) ?? 0)
    }

    private static func safeErrorMessage(for error: Error) -> String {
        if let appError = error as? AppError { return appError.safeUserMessage }
        if let silent = error as? MobileSilentConnectError, let desc = silent.errorDescription { return desc }
        if let taskError = error as? MobileTaskExecutionError { return taskError.userMessage }
        return L10n.string("ios.tasks.error.generic")
    }
}

enum MobileTaskExecutionError: Error, Equatable {
    case missingLocalFile
    case invalidDestination
    case verificationFailed

    var userMessage: String {
        switch self {
        case .missingLocalFile: L10n.string("ios.tasks.error.missing-local-file")
        case .invalidDestination: L10n.string("ios.tasks.error.invalid-destination")
        case .verificationFailed: L10n.string("ios.tasks.error.incomplete")
        }
    }
}
