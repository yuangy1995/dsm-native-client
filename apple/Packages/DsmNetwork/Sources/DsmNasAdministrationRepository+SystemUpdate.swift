import DsmCore
import DsmLocalization
import Foundation

extension DsmNasAdministrationRepository {
    public func loadSystemUpdateStatus() async throws -> NasSystemUpdateStatus {
        let value = try await call(DsmAPIName.coreUpgrade, method: "basic_status", version: 1)
        switch value.string(["status"]) {
        case "none":
            if let plan = systemUpdateSubmittedPlan, let submittedAt = systemUpdateSubmittedAt {
                let system = try await loadSystemOverview()
                if plan.confirmsCompletion(version: system.version, uptimeSeconds: system.uptimeSeconds, submittedAt: submittedAt) {
                    systemUpdateWasSubmitted = false
                    systemUpdateSubmittedPlan = nil
                    systemUpdateSubmittedAt = nil
                    return .init(phase: .completed, installedVersion: system.version)
                }
            }
            return .init(phase: .idle)
        case "downloading":
            guard value.string(["target"]) == "update" else { return .init(phase: .unknown) }
            let progress = try await call(DsmAPIName.coreUpgradeDownload, method: "progress", version: 2,
                                          parameters: ["need_download_target": .boolean(true)])
            return .init(phase: .downloading, percent: updatePercent(progress))
        case "ready_upgrade":
            let kind = resolvedSystemUpdateKind(value)
            let canInstallUpdate: Bool
            switch kind {
            case .smallUpdate:
                canInstallUpdate = supportsSystemUpdateInstallation
            case .dsm:
                canInstallUpdate = supportsMajorSystemUpdateInstallation
            case nil:
                canInstallUpdate = false
            }
            return .init(phase: .ready, canInstall: canInstallUpdate && value["allow_upgrade"] == .boolean(true))
        case "upgrading": return try await loadSystemUpdateProgress()
        default: return .init(phase: .unknown)
        }
    }

    public func downloadSystemUpdate(expectedVersion: String) async throws {
        guard !systemUpdateRequestActive, !systemUpdateWasSubmitted, !isPowerActionActive else { throw updateError(.serverBusy, "system-update.busy") }
        systemUpdateRequestActive = true
        defer { systemUpdateRequestActive = false }
        let info = try await checkSystemUpdate()
        guard info.isUpdateAvailable, info.latestVersion == expectedVersion else { throw updateError(.conflict, "system-update.changed") }
        let status = try await call(DsmAPIName.coreUpgrade, method: "basic_status", version: 1)
        guard status.string(["status"]) == "none", status["allow_upgrade"] == .boolean(true) else { throw updateError(.conflict, "system-update.unavailable") }
        try Task.checkCancellation()
        try await callVoid(DsmAPIName.coreUpgradeDownload, method: "start", version: 2,
                           parameters: ["target": .string("update"), "need_auto_smallupdate": .boolean(true)])
    }

    public func prepareSystemUpdate(expectedVersion: String) async throws -> NasSystemUpdatePlan {
        guard !systemUpdateRequestActive, !systemUpdateWasSubmitted, !isPowerActionActive else { throw updateError(.serverBusy, "system-update.busy") }
        systemUpdateRequestActive = true
        defer { systemUpdateRequestActive = false }
        systemUpdatePlan = nil
        let plan = try await checkedSystemUpdatePlan(expectedVersion: expectedVersion)
        systemUpdatePlan = plan
        return plan
    }

    public func installSystemUpdate(plan: NasSystemUpdatePlan) async throws -> NasSystemUpdateSubmission {
        guard !systemUpdateRequestActive, !systemUpdateWasSubmitted, !isPowerActionActive else { throw updateError(.serverBusy, "system-update.busy") }
        guard systemUpdatePlan == plan else { throw updateError(.conflict, "system-update.changed") }
        systemUpdateRequestActive = true
        systemUpdatePlan = nil
        defer { systemUpdateRequestActive = false }
        let current = try await checkedSystemUpdatePlan(expectedVersion: plan.version)
        guard current.build == plan.build,
              current.update == plan.update,
              current.updateKind == plan.updateKind,
              current.requiresNASRestart == plan.requiresNASRestart,
              current.preCheckNotice == plan.preCheckNotice,
              current.eulaContent == plan.eulaContent else { throw updateError(.conflict, "system-update.changed") }
        try Task.checkCancellation()
        // 从可能提交起禁止重放，网络错误不能解释为安装失败。
        systemUpdateWasSubmitted = true
        systemUpdateSubmittedPlan = plan
        systemUpdateSubmittedAt = Date()
        do {
            try await callVoid(DsmAPIName.coreUpgrade, method: "start", version: 1,
                               parameters: ["force": .boolean(true), "type": .string("server")])
            return .accepted
        } catch let error as AppError {
            let explicitRejection = error.dsmCode != nil && [.authenticationRequired, .otpRequired, .permissionDenied,
                .apiUnavailable, .versionUnsupported, .conflict, .serverBusy].contains(error.category)
            if explicitRejection || [.tlsUntrusted, .tlsCertificateChanged].contains(error.category) {
                systemUpdateWasSubmitted = false
                systemUpdateSubmittedPlan = nil
                systemUpdateSubmittedAt = nil
                throw error
            }
            return .uncertain
        } catch let error as DsmCertificateTrustError {
            systemUpdateWasSubmitted = false
            systemUpdateSubmittedPlan = nil
            systemUpdateSubmittedAt = nil
            throw error
        } catch {
            return .uncertain
        }
    }

    public func loadSystemUpdateProgress() async throws -> NasSystemUpdateStatus {
        let progress = try await call(DsmAPIName.coreUpgrade, method: "progress", version: 1)
        return .init(phase: .installing, percent: updatePercent(progress))
    }

    private var supportsSystemUpdateInstallation: Bool {
        // 集群另有角色与故障转移预检，不能借普通单机确认绕过。
        capabilities[DsmAPIName.haUpgrade] == nil && capabilities[DsmAPIName.coreUpgrade]?.selectedVersion != nil
    }

    private var supportsMajorSystemUpdateInstallation: Bool {
        guard supportsSystemUpdateInstallation,
              let precheck = capabilities[DsmAPIName.coreUpgradePreCheck] else { return false }
        return precheck.minVersion <= 2 && precheck.maxVersion >= 2
    }

    private func resolvedSystemUpdateKind(_ value: DsmDynamicJSON) -> NasSystemUpdateKind? {
        guard value.string(["target"]) == "update",
              let rawType = value["patch_info"]?.string(["upgradetype"]) else { return nil }
        return NasSystemUpdateKind(rawValue: rawType)
    }

    private func checkedSystemUpdatePlan(expectedVersion: String) async throws -> NasSystemUpdatePlan {
        guard supportsSystemUpdateInstallation else { throw updateError(.apiUnavailable, "system-update.use-dsm") }
        let info = try await checkSystemUpdate()
        guard info.isUpdateAvailable, info.latestVersion == expectedVersion else { throw updateError(.conflict, "system-update.changed") }
        let value = try await call(DsmAPIName.coreUpgrade, method: "basic_status", version: 1)
        guard value["allow_upgrade"] == .boolean(true),
              let updateKind = resolvedSystemUpdateKind(value),
              value.string(["status"]) == "ready_upgrade",
              let patch = value["patch_info"], let build = updateInteger(patch["buildnumber"]),
              let update = updateInteger(patch["smallfixnumber"]) else { throw updateError(.conflict, "system-update.use-dsm") }
        if updateKind == .dsm && !supportsMajorSystemUpdateInstallation {
            throw updateError(.apiUnavailable, "system-update.use-dsm")
        }
        let basePlan = NasSystemUpdatePlan(version: expectedVersion, build: build, update: update, updateKind: updateKind)
        guard basePlan.matchesTargetPatch else { throw updateError(.conflict, "system-update.changed") }
        let feasibility = try await call(DsmAPIName.coreUpgrade, method: "status", version: 1,
                                         parameters: ["feasibility_check": .boolean(true)])
        guard feasibility["allow_upgrade"] == .boolean(true),
              ["", "none"].contains(feasibility.string(["check_type"]) ?? "") else { throw updateError(.conflict, "system-update.use-dsm") }
        // 官方安装前检查；失败必须原样阻止安装，所有安装均明确提示重启与服务中断。
        let drives = try await call(DsmAPIName.coreUpgrade, method: "check_having_upgradeable_drives", version: 1,
                           parameters: ["upgrade_to": .object(["base": .integer(build), "nano": .integer(update)])])

        var preCheckNotice: NasSystemUpdatePreCheckNotice?
        var eulaContent: String?
        if updateKind == .dsm {
            let precheckResult = try await runMajorUpdatePreCheck()
            preCheckNotice = precheckResult.notice
            eulaContent = precheckResult.eulaContent
        }

        let requiresRestart = updateKind == .dsm
            || patch["reboot"] == .boolean(true)
            || patch.string(["reboot"]) == "now"
            || drives != .boolean(false)

        return .init(
            id: basePlan.id,
            version: expectedVersion,
            build: build,
            update: update,
            requiresNASRestart: requiresRestart,
            updateKind: updateKind,
            preCheckNotice: preCheckNotice,
            eulaContent: eulaContent
        )
    }

    private func runMajorUpdatePreCheck() async throws -> (notice: NasSystemUpdatePreCheckNotice?, eulaContent: String?) {
        let response: DsmDynamicJSON
        do {
            response = try await call(
                DsmAPIName.coreUpgradePreCheck,
                method: "start",
                version: 2,
                parameters: [
                    "lang": .string(Self.dsmPreCheckLanguageCode()),
                    "type": .string("server")
                ]
            )
        } catch let error as AppError {
            throw error
        } catch {
            throw updateError(.unknown, "system-update.precheck.failed")
        }

        var eulaContent: String?
        if response["eulacheck"] == .boolean(true) {
            let cleanedEula = Self.sanitizePreCheckHTML(response.string(["eulacheck_content"]) ?? "")
            guard !cleanedEula.isEmpty else {
                // 标记需要同意条款但未提供正文时不能跳过，转回 DSM 处理。
                throw updateError(.conflict, "system-update.use-dsm")
            }
            eulaContent = cleanedEula
        }

        var notice: NasSystemUpdatePreCheckNotice?
        if response["precheck"] == .boolean(true) {
            guard let info = response["precheck_info"] else {
                throw updateError(.conflict, "system-update.use-dsm")
            }
            let leadingNote = Self.sanitizePreCheckHTML(info.string(["leading_note"]) ?? "")
            let message = Self.sanitizePreCheckHTML(info.string(["message"]) ?? "")
            let canContinue = info["can_continue"] == .boolean(true)
            if !canContinue {
                let parts = [leadingNote, message].filter { !$0.isEmpty }
                let combined = parts.isEmpty ? L10n.string("system-update.precheck.failed") : parts.joined(separator: "\n\n")
                throw AppError(category: .conflict, isRetryable: false, safeUserMessage: combined)
            }
            if !message.isEmpty {
                notice = NasSystemUpdatePreCheckNotice(
                    leadingNote: leadingNote.isEmpty ? nil : leadingNote,
                    message: message,
                    canContinue: true
                )
            }
        }
        return (notice, eulaContent)
    }

    private static func dsmPreCheckLanguageCode() -> String {
        let identifier = L10n.locale.identifier.lowercased()
        if identifier.hasPrefix("zh") {
            return "chs"
        }
        return "enu"
    }

    /// 清洗 DSM PreCheck 返回的 HTML（剥离内联 style/script 与标签，保留段落结构与链接网址）。
    static func sanitizePreCheckHTML(_ raw: String) -> String {
        guard !raw.isEmpty else { return "" }
        var text = raw
        text = text.replacingOccurrences(
            of: #"(?is)<(style|script)\b[^>]*>.*?</\1>"#,
            with: "",
            options: .regularExpression
        )
        // 将 <a href="https://...">标签文本</a> 转为可读纯文本“标签文本 (https://...)”
        if let anchorRegex = try? NSRegularExpression(
            pattern: #"(?is)<a\b[^>]*href\s*=\s*(?:"([^"]+)"|'([^']+)'|([^\s>]+))[^>]*>(.*?)</a>"#
        ) {
            let nsText = text as NSString
            let matches = anchorRegex.matches(in: text, range: NSRange(location: 0, length: nsText.length))
            for match in matches.reversed() {
                let urlRange = [1, 2, 3].map { match.range(at: $0) }.first { $0.location != NSNotFound }
                let labelRange = match.range(at: 4)
                let href = urlRange.map { nsText.substring(with: $0) } ?? ""
                let label = labelRange.location != NSNotFound ? nsText.substring(with: labelRange) : ""
                let cleanLabel = label.replacingOccurrences(of: #"<[^>]+>"#, with: "", options: .regularExpression)
                    .trimmingCharacters(in: .whitespacesAndNewlines)
                let replacement: String
                if !href.isEmpty, href.lowercased().hasPrefix("http"), cleanLabel != href {
                    replacement = cleanLabel.isEmpty ? href : "\(cleanLabel) (\(href))"
                } else {
                    replacement = cleanLabel
                }
                text = (text as NSString).replacingCharacters(in: match.range, with: replacement)
            }
        }
        text = text.replacingOccurrences(
            of: #"(?i)<br\s*/?>"#,
            with: "\n",
            options: .regularExpression
        )
        text = text.replacingOccurrences(
            of: #"(?i)</(div|p|li|h[1-6]|tr)>"#,
            with: "\n",
            options: .regularExpression
        )
        text = text.replacingOccurrences(
            of: #"<[^>]+>"#,
            with: "",
            options: .regularExpression
        )
        let entities: [(String, String)] = [
            ("&nbsp;", " "),
            ("&amp;", "&"),
            ("&lt;", "<"),
            ("&gt;", ">"),
            ("&quot;", "\""),
            ("&#39;", "'"),
            ("&apos;", "'")
        ]
        for (entity, value) in entities {
            text = text.replacingOccurrences(of: entity, with: value)
        }
        let lines = text
            .components(separatedBy: .newlines)
            .map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }
            .filter { !$0.isEmpty }
        return lines.joined(separator: "\n")
    }

    private func updateInteger(_ value: DsmDynamicJSON?) -> Int? {
        guard case .number(let number) = value, number.isFinite, number >= 0, number <= Double(Int32.max), number.rounded() == number else { return nil }
        return Int(number)
    }

    private func updatePercent(_ value: DsmDynamicJSON) -> Double? {
        guard case .number(let number) = value["percent"], number.isFinite, (0...100).contains(number) else { return nil }
        return number
    }

    private func updateError(_ category: AppErrorCategory, _ key: String) -> AppError {
        .init(category: category, isRetryable: false, safeUserMessage: L10n.string(key))
    }
}
