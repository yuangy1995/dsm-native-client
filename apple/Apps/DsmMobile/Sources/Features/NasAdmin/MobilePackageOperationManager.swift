import DsmCore
import DsmLocalization
import DsmNetwork
import Foundation
import Observation

/// 标识一台 NAS 下的某个套件后台任务，切页或切模块不丢失进度。
struct MobilePackageOperationKey: Hashable, Sendable {
    let profileID: UUID
    let packageID: String
}

/// 套件安装/升级阶段。
enum MobilePackageOperationPhase: Equatable, Sendable {
    case preparing
    case downloading
    case awaitingOptions
    case installing
    case verifying
    case succeeded
    case failed
    case cancelled

    var isActive: Bool {
        switch self {
        case .preparing, .downloading, .awaitingOptions, .installing, .verifying: true
        case .succeeded, .failed, .cancelled: false
        }
    }

    var titleKey: String {
        switch self {
        case .preparing: "ios.nas.packages.op.preparing"
        case .downloading: "ios.nas.packages.op.downloading"
        case .awaitingOptions: "ios.nas.packages.op.awaiting-options"
        case .installing: "ios.nas.packages.op.installing"
        case .verifying: "ios.nas.packages.op.verifying"
        case .succeeded: "ios.nas.packages.op.succeeded"
        case .failed: "ios.nas.packages.op.failed"
        case .cancelled: "ios.nas.packages.op.cancelled"
        }
    }
}

/// 单个套件的后台安装/升级实时状态。
struct MobilePackageOperationState: Equatable, Identifiable, Sendable {
    let key: MobilePackageOperationKey
    let packageName: String
    let isUpgrade: Bool
    let previousVersion: String?
    let targetVersion: String
    var phase: MobilePackageOperationPhase
    var isTwoPhase: Bool
    var progress: Double?
    var jobID: UUID?
    var pendingConfiguration: NasPackageInstallConfiguration?
    var errorMessage: String?

    var id: MobilePackageOperationKey { key }
    var isActive: Bool { phase.isActive }

    /// 步骤条当前步骤（1-based）：快速安装为 3 步（准备→安装→确认），两阶段为 4 步（准备→下载→安装→确认）。
    var stepIndex: Int {
        switch phase {
        case .preparing: 1
        case .downloading: 2
        case .awaitingOptions: 2
        case .installing: isTwoPhase ? 3 : 2
        case .verifying: isTwoPhase ? 4 : 3
        case .succeeded: totalSteps
        case .failed, .cancelled: isTwoPhase ? 3 : 2
        }
    }

    var totalSteps: Int { isTwoPhase ? 4 : 3 }
}

/// 后台套件安装/升级依赖协议，便于在单元测试中隔离驱动与核验逻辑。
protocol MobilePackageOperationDriver: Sendable {
    func preparePackageInstallation(catalogIDs: [String]) async throws -> NasPackageInstallPlan
    func startPackageInstallation(planID: UUID, volumes: [String: String], startAfterInstall: Bool) async throws -> NasPackageInstallProgress
    func advancePackageInstallation(id: UUID) async throws -> NasPackageInstallProgress
    func configurePackageInstallation(
        id: UUID,
        volumeID: String,
        startAfterInstall: Bool,
        licenseAccepted: Bool,
        values: [String: NasPackageOptionValue]
    ) async throws -> NasPackageInstallProgress
    func cancelPackageInstallation(id: UUID) async throws -> NasPackageInstallProgress
    func loadPackages() async throws -> [NasPackage]
}

/// 基于 `DsmNasAdministrationRepository` 的默认生产驱动。
struct DsmNasPackageOperationDriver: MobilePackageOperationDriver {
    private let repositoryProvider: @MainActor @Sendable () -> DsmNasAdministrationRepository

    init(repositoryProvider: @escaping @MainActor @Sendable () -> DsmNasAdministrationRepository) {
        self.repositoryProvider = repositoryProvider
    }

    private func repository() async -> DsmNasAdministrationRepository {
        await MainActor.run { repositoryProvider() }
    }

    func preparePackageInstallation(catalogIDs: [String]) async throws -> NasPackageInstallPlan {
        try await repository().preparePackageInstallation(catalogIDs: catalogIDs)
    }

    func startPackageInstallation(planID: UUID, volumes: [String: String], startAfterInstall: Bool) async throws -> NasPackageInstallProgress {
        try await repository().startPackageInstallation(planID: planID, volumes: volumes, startAfterInstall: startAfterInstall)
    }

    func advancePackageInstallation(id: UUID) async throws -> NasPackageInstallProgress {
        try await repository().advancePackageInstallation(id: id)
    }

    func configurePackageInstallation(
        id: UUID,
        volumeID: String,
        startAfterInstall: Bool,
        licenseAccepted: Bool,
        values: [String: NasPackageOptionValue]
    ) async throws -> NasPackageInstallProgress {
        try await repository().configurePackageInstallation(
            id: id,
            volumeID: volumeID,
            startAfterInstall: startAfterInstall,
            licenseAccepted: licenseAccepted,
            values: values
        )
    }

    func cancelPackageInstallation(id: UUID) async throws -> NasPackageInstallProgress {
        try await repository().cancelPackageInstallation(id: id)
    }

    func loadPackages() async throws -> [NasPackage] {
        try await repository().loadPackages()
    }
}

/// App 级套件安装与升级后台管理器：
/// - 任务由全局单例持有，切走 NAS 管理页或切换标签不会丢失进度与步骤条。
/// - 完整支持快速安装（`blqinst=true`）与非快速/第三方两阶段安装（`blqinst=false`：下载→校验→安装）。
/// - 结束后强制重新拉取 `loadPackages()` 核验目标版本号确实变化，绝不允许“假成功”。
@MainActor
@Observable
final class MobilePackageOperationManager {
    static let shared = MobilePackageOperationManager()

    private(set) var operations: [MobilePackageOperationKey: MobilePackageOperationState] = [:]

    @ObservationIgnored private var runningTasks: [MobilePackageOperationKey: Task<Void, Never>] = [:]
    @ObservationIgnored private var drivers: [MobilePackageOperationKey: any MobilePackageOperationDriver] = [:]
    @ObservationIgnored private var completionHandlers: [MobilePackageOperationKey: @MainActor (MobilePackageOperationState) -> Void] = [:]

    @ObservationIgnored private let pollInterval: Duration
    @ObservationIgnored private let verificationInterval: Duration
    @ObservationIgnored private let maxPollAttempts: Int
    @ObservationIgnored private let maxVerificationAttempts: Int
    @ObservationIgnored private let sleep: @Sendable (Duration) async throws -> Void

    init(
        pollInterval: Duration = .milliseconds(1_200),
        verificationInterval: Duration = .milliseconds(1_500),
        maxPollAttempts: Int = 240,
        maxVerificationAttempts: Int = 5,
        sleep: @escaping @Sendable (Duration) async throws -> Void = { try await Task.sleep(for: $0) }
    ) {
        self.pollInterval = pollInterval
        self.verificationInterval = verificationInterval
        self.maxPollAttempts = maxPollAttempts
        self.maxVerificationAttempts = maxVerificationAttempts
        self.sleep = sleep
    }

    func state(for profileID: UUID, packageID: String) -> MobilePackageOperationState? {
        operations[MobilePackageOperationKey(profileID: profileID, packageID: packageID)]
    }

    func operations(for profileID: UUID) -> [MobilePackageOperationState] {
        operations.values
            .filter { $0.key.profileID == profileID }
            .sorted { lhs, rhs in
                if lhs.isActive != rhs.isActive { return lhs.isActive }
                return lhs.packageName.localizedStandardCompare(rhs.packageName) == .orderedAscending
            }
    }

    func hasActiveOperation(for profileID: UUID) -> Bool {
        operations.values.contains { $0.key.profileID == profileID && $0.isActive }
    }

    func dismissFinishedOperation(for key: MobilePackageOperationKey) {
        guard let state = operations[key], !state.isActive else { return }
        operations[key] = nil
        drivers[key] = nil
        completionHandlers[key] = nil
    }

    /// 启动套件安装或升级；若该套件已有进行中的任务则复用而不重复提交。
    @discardableResult
    func startOperation(
        profileID: UUID,
        packageID: String,
        packageName: String,
        catalogID: String,
        previousVersion: String?,
        targetVersion: String,
        startAfterInstall: Bool = true,
        driver: any MobilePackageOperationDriver,
        onFinished: (@MainActor (MobilePackageOperationState) -> Void)? = nil
    ) -> MobilePackageOperationKey {
        let key = MobilePackageOperationKey(profileID: profileID, packageID: packageID)
        if let existing = operations[key], existing.isActive {
            if let onFinished { completionHandlers[key] = onFinished }
            return key
        }
        runningTasks[key]?.cancel()
        drivers[key] = driver
        if let onFinished { completionHandlers[key] = onFinished }

        let initial = MobilePackageOperationState(
            key: key,
            packageName: packageName,
            isUpgrade: previousVersion != nil,
            previousVersion: previousVersion,
            targetVersion: targetVersion,
            phase: .preparing,
            isTwoPhase: false,
            progress: 0.05,
            jobID: nil,
            pendingConfiguration: nil,
            errorMessage: nil
        )
        operations[key] = initial

        runningTasks[key] = Task { [weak self] in
            guard let self else { return }
            await self.runInitialFlow(
                key: key,
                catalogID: catalogID,
                startAfterInstall: startAfterInstall,
                driver: driver
            )
        }
        return key
    }

    /// 当非快速/第三方安装包下载校验完毕且需要用户确认许可或选项时，由 UI 提交并继续第二阶段同步安装。
    func submitOptions(
        key: MobilePackageOperationKey,
        volumeID: String,
        startAfterInstall: Bool,
        licenseAccepted: Bool,
        values: [String: NasPackageOptionValue]
    ) {
        guard var current = operations[key],
              current.phase == .awaitingOptions,
              let jobID = current.jobID,
              let driver = drivers[key] else { return }
        current.phase = .installing
        current.pendingConfiguration = nil
        current.progress = max(current.progress ?? 0.6, 0.65)
        operations[key] = current

        runningTasks[key]?.cancel()
        runningTasks[key] = Task { [weak self] in
            guard let self else { return }
            await self.runSecondPhaseAndVerify(
                key: key,
                jobID: jobID,
                volumeID: volumeID,
                startAfterInstall: startAfterInstall,
                licenseAccepted: licenseAccepted,
                values: values,
                driver: driver
            )
        }
    }

    /// 取消处于下载中或等待选项确认的套件任务。
    func cancelOperation(key: MobilePackageOperationKey) {
        guard let current = operations[key],
              let jobID = current.jobID,
              let driver = drivers[key],
              current.phase == .downloading || current.phase == .awaitingOptions else { return }

        runningTasks[key]?.cancel()
        runningTasks[key] = Task { [weak self] in
            guard let self else { return }
            do {
                let cancelled = try await driver.cancelPackageInstallation(id: jobID)
                // 非快速安装包的下载取消仅提交请求，必须继续轮询直到仓库作业进入终态释放占锁。
                if cancelled.phase != .cancelled && cancelled.phase != .failed {
                    for attempt in 0..<min(self.maxPollAttempts, 20) {
                        if attempt > 0 {
                            try? await self.sleep(self.pollInterval)
                        }
                        if let next = try? await driver.advancePackageInstallation(id: jobID),
                           [.cancelled, .failed, .completed].contains(next.phase) {
                            break
                        }
                    }
                }
                self.finish(key: key, phase: .cancelled, errorMessage: nil)
            } catch {
                self.finish(
                    key: key,
                    phase: .failed,
                    errorMessage: MobileNasMetricFormatter.userSafeMessage(
                        for: error,
                        fallbackKey: "ios.nas.packages.op.cancel-failed"
                    )
                )
            }
        }
    }

    /// 等待指定任务结束（供单元测试确定性同步使用）。
    func waitForOperation(_ key: MobilePackageOperationKey) async {
        await runningTasks[key]?.value
    }

    // MARK: - 内部执行状态机

    private func runInitialFlow(
        key: MobilePackageOperationKey,
        catalogID: String,
        startAfterInstall: Bool,
        driver: any MobilePackageOperationDriver
    ) async {
        do {
            let plan = try await driver.preparePackageInstallation(catalogIDs: [catalogID])
            try Task.checkCancellation()
            let volumeMap = Dictionary(uniqueKeysWithValues: plan.items.map { ($0.id, $0.defaultVolumeID) })
            let started = try await driver.startPackageInstallation(
                planID: plan.id,
                volumes: volumeMap,
                startAfterInstall: startAfterInstall
            )
            try Task.checkCancellation()

            update(key: key) { state in
                state.jobID = started.id
                if started.phase == .downloading {
                    state.isTwoPhase = true
                    state.phase = .downloading
                } else if started.phase == .installing {
                    state.phase = .installing
                }
                if let fraction = started.fraction {
                    state.progress = Self.mappedProgress(for: started.phase, raw: fraction, isTwoPhase: state.isTwoPhase)
                }
            }

            if started.phase == .failed {
                finish(
                    key: key,
                    phase: .failed,
                    errorMessage: started.messageKey.map { L10n.string($0) }
                        ?? L10n.string("ios.nas.packages.op.failed-generic")
                )
                return
            }
            if started.phase == .cancelled {
                finish(key: key, phase: .cancelled, errorMessage: nil)
                return
            }

            await pollUntilTerminalOrOptions(
                key: key,
                jobID: started.id,
                defaultStartAfterInstall: startAfterInstall,
                driver: driver
            )
        } catch is CancellationError {
            return
        } catch {
            finish(
                key: key,
                phase: .failed,
                errorMessage: MobileNasMetricFormatter.userSafeMessage(
                    for: error,
                    fallbackKey: "ios.nas.packages.op.failed-generic"
                )
            )
        }
    }

    private func pollUntilTerminalOrOptions(
        key: MobilePackageOperationKey,
        jobID: UUID,
        defaultStartAfterInstall: Bool,
        driver: any MobilePackageOperationDriver
    ) async {
        for attempt in 0..<maxPollAttempts {
            if attempt > 0 {
                do { try await sleep(pollInterval) } catch { return }
            }
            let progress: NasPackageInstallProgress
            do {
                progress = try await driver.advancePackageInstallation(id: jobID)
            } catch is CancellationError {
                return
            } catch {
                // 轮询遇到网络波动时尝试通过强制拉取列表核验实际版本；未更新则报错。
                await verifyAndFinalize(key: key, driver: driver)
                return
            }

            switch progress.phase {
            case .downloading:
                update(key: key) { state in
                    state.isTwoPhase = true
                    state.phase = .downloading
                    state.progress = Self.mappedProgress(for: .downloading, raw: progress.fraction, isTwoPhase: true)
                }
            case .installing:
                update(key: key) { state in
                    state.phase = .installing
                    state.progress = Self.mappedProgress(for: .installing, raw: progress.fraction, isTwoPhase: state.isTwoPhase)
                }
            case .needsOptions:
                update(key: key) { state in
                    state.isTwoPhase = true
                    state.progress = 0.58
                }
                guard let config = progress.configuration else {
                    finish(key: key, phase: .failed, errorMessage: L10n.string("ios.nas.packages.op.options-missing"))
                    return
                }
                let interactiveFields = config.fields.filter { $0.kind != .description }
                if config.license == nil && interactiveFields.isEmpty {
                    // 非快速安装包无需用户填写自定义选项与许可时，自动推进第二阶段同步安装。
                    let volume = config.defaultVolumeID.isEmpty
                        ? (config.volumes.first?.id ?? "")
                        : config.defaultVolumeID
                    await runSecondPhaseAndVerify(
                        key: key,
                        jobID: jobID,
                        volumeID: volume,
                        startAfterInstall: defaultStartAfterInstall && config.canStart,
                        licenseAccepted: true,
                        values: [:],
                        driver: driver
                    )
                    return
                }
                update(key: key) { state in
                    state.phase = .awaitingOptions
                    state.pendingConfiguration = config
                }
                return
            case .completed, .unverified:
                // 即使服务端返回完成或未核验，都必须强制重拉 loadPackages() 校验真实版本号！
                await verifyAndFinalize(key: key, driver: driver)
                return
            case .failed:
                finish(
                    key: key,
                    phase: .failed,
                    errorMessage: progress.messageKey.map { L10n.string($0) }
                        ?? L10n.string("ios.nas.packages.op.failed-generic")
                )
                return
            case .cancelled:
                finish(key: key, phase: .cancelled, errorMessage: nil)
                return
            }
        }
        await verifyAndFinalize(key: key, driver: driver)
    }

    private func runSecondPhaseAndVerify(
        key: MobilePackageOperationKey,
        jobID: UUID,
        volumeID: String,
        startAfterInstall: Bool,
        licenseAccepted: Bool,
        values: [String: NasPackageOptionValue],
        driver: any MobilePackageOperationDriver
    ) async {
        update(key: key) { state in
            state.isTwoPhase = true
            state.phase = .installing
            state.pendingConfiguration = nil
            state.progress = 0.72
        }
        do {
            let result = try await driver.configurePackageInstallation(
                id: jobID,
                volumeID: volumeID,
                startAfterInstall: startAfterInstall,
                licenseAccepted: licenseAccepted,
                values: values
            )
            if result.phase == .failed {
                finish(
                    key: key,
                    phase: .failed,
                    errorMessage: result.messageKey.map { L10n.string($0) }
                        ?? L10n.string("ios.nas.packages.op.failed-generic")
                )
                return
            }
            if result.phase == .installing {
                // 通知仓库完成最终步骤推进（会触发一次版本比对）
                _ = try? await driver.advancePackageInstallation(id: jobID)
            }
        } catch is CancellationError {
            return
        } catch {
            // 同步安装超时或网络抖动时不盲目宣判失败，转入强制版本核验。
            if let appError = error as? AppError,
               [.permissionDenied, .authenticationRequired, .apiUnavailable, .invalidResponse].contains(appError.category) {
                finish(
                    key: key,
                    phase: .failed,
                    errorMessage: appError.safeUserMessage
                )
                return
            }
        }
        await verifyAndFinalize(key: key, driver: driver)
    }

    /// 强制重新拉取已安装套件列表并核对目标版本是否真正生效，杜绝假成功。
    private func verifyAndFinalize(
        key: MobilePackageOperationKey,
        driver: any MobilePackageOperationDriver
    ) async {
        guard let snapshot = operations[key] else { return }
        update(key: key) { state in
            state.phase = .verifying
            state.progress = 0.94
        }

        for attempt in 0..<max(1, maxVerificationAttempts) {
            if attempt > 0 {
                do { try await sleep(verificationInterval) } catch { return }
            }
            do {
                let installed = try await driver.loadPackages()
                if Self.matchesExpectedInstalledVersion(
                    packages: installed,
                    packageID: key.packageID,
                    previousVersion: snapshot.previousVersion,
                    targetVersion: snapshot.targetVersion
                ) {
                    update(key: key) { state in
                        state.progress = 1.0
                    }
                    finish(key: key, phase: .succeeded, errorMessage: nil)
                    return
                }
            } catch is CancellationError {
                return
            } catch {
                // 继续重试核验直到次数耗尽
            }
        }

        // 尝试推进挂起的仓库安装作业使其收尾，避免后续安装被 package.center.busy 锁死。
        if let jobID = snapshot.jobID {
            _ = try? await driver.advancePackageInstallation(id: jobID)
        }

        // 版本号未变化或仍未安装：绝不能报告成功！
        let messageKey = snapshot.isUpgrade
            ? "ios.nas.packages.op.version-unchanged"
            : "ios.nas.packages.op.install-unconfirmed"
        finish(key: key, phase: .failed, errorMessage: L10n.string(messageKey))
    }

    static func matchesExpectedInstalledVersion(
        packages: [NasPackage],
        packageID: String,
        previousVersion: String?,
        targetVersion: String
    ) -> Bool {
        guard let installed = packages.first(where: { $0.id == packageID }),
              let actualVersion = installed.version,
              !actualVersion.isEmpty else {
            return false
        }
        if let previousVersion, actualVersion == previousVersion {
            return false
        }
        return actualVersion == targetVersion
    }

    private static func mappedProgress(
        for phase: NasPackageInstallProgress.Phase,
        raw: Double?,
        isTwoPhase: Bool
    ) -> Double {
        let clamped = raw.map { min(max($0, 0), 1) }
        switch phase {
        case .downloading:
            return 0.10 + (clamped ?? 0.3) * 0.45
        case .installing:
            if isTwoPhase {
                return 0.62 + (clamped ?? 0.5) * 0.28
            }
            return 0.12 + (clamped ?? 0.4) * 0.78
        default:
            return clamped ?? 0.5
        }
    }

    private func update(key: MobilePackageOperationKey, _ mutate: (inout MobilePackageOperationState) -> Void) {
        guard var state = operations[key] else { return }
        mutate(&state)
        operations[key] = state
    }

    private func finish(key: MobilePackageOperationKey, phase: MobilePackageOperationPhase, errorMessage: String?) {
        guard var state = operations[key] else { return }
        state.phase = phase
        state.pendingConfiguration = nil
        state.errorMessage = errorMessage
        if phase == .succeeded { state.progress = 1.0 }
        operations[key] = state
        runningTasks[key] = nil
        let callback = completionHandlers[key]
        drivers[key] = nil
        completionHandlers[key] = nil
        callback?(state)
    }
}
