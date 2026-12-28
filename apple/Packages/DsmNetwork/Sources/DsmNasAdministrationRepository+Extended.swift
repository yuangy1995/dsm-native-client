import DsmCore
import DsmLocalization
import Foundation

/// DSM 管理扩展接口实现（共享文件夹、反向代理、登录门户、证书、安全明细、文件句柄、事件计划、S.M.A.R.T. 计划与日志中心查询）。
public extension DsmNasAdministrationRepository {
    func listSharedFolders() async throws -> [NasSharedFolder] {
        let value = try await call(
            DsmAPIName.coreShare,
            method: "list",
            version: 1,
            parameters: [
                "shareType": .string("all"),
                "additional": .stringArray(["vol_path", "recyclebin", "description", "hidden", "enc_status"])
            ]
        )
        return value.objects("shares").compactMap { raw -> NasSharedFolder? in
            let item = DsmDynamicJSON.object(raw)
            guard let name = item.string(["name"]), !name.isEmpty else { return nil }
            return NasSharedFolder(
                name: name,
                volumePath: item.string(["vol_path"]) ?? "/volume1",
                description: item.string(["desc"]) ?? "",
                enableRecycleBin: item.boolean(["enable_recycle_bin"]) ?? false,
                recycleBinAdminOnly: item.boolean(["recycle_bin_admin_only"]) ?? true,
                hidden: item.boolean(["hidden"]) ?? false,
                isUSBShare: item.boolean(["is_usb_share"]) ?? false
            )
        }
    }

    func createSharedFolder(_ draft: NasSharedFolderDraft) async throws {
        let trimmed = draft.name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else {
            throw AppError(category: .conflict, isRetryable: false, safeUserMessage: L10n.string("nas.shares.nameRequired"))
        }
        let shareInfo: [String: DsmJSONValue] = [
            "name": .string(trimmed),
            "vol_path": .string(draft.volumePath),
            "desc": .string(draft.description),
            "enable_recycle_bin": .boolean(draft.enableRecycleBin),
            "recycle_bin_admin_only": .boolean(draft.recycleBinAdminOnly),
            "hidden": .boolean(draft.hidden)
        ]
        try await callVoid(
            DsmAPIName.coreShare,
            method: "create",
            version: 1,
            parameters: [
                "name": .string(trimmed),
                "shareinfo": .object(shareInfo)
            ]
        )
    }

    func updateSharedFolder(_ draft: NasSharedFolderDraft) async throws {
        let trimmed = draft.name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else {
            throw AppError(category: .conflict, isRetryable: false, safeUserMessage: L10n.string("nas.shares.nameRequired"))
        }
        let shareInfo: [String: DsmJSONValue] = [
            "name": .string(trimmed),
            "vol_path": .string(draft.volumePath),
            "desc": .string(draft.description),
            "enable_recycle_bin": .boolean(draft.enableRecycleBin),
            "recycle_bin_admin_only": .boolean(draft.recycleBinAdminOnly),
            "hidden": .boolean(draft.hidden)
        ]
        try await callVoid(
            DsmAPIName.coreShare,
            method: "set",
            version: 1,
            parameters: [
                "name": .string(trimmed),
                "shareinfo": .object(shareInfo)
            ]
        )
    }

    func deleteSharedFolder(name: String) async throws {
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return }
        try await callVoid(
            DsmAPIName.coreShare,
            method: "delete",
            version: 1,
            parameters: ["name": .stringArray([trimmed])]
        )
    }

    func loadPortalAndReverseProxy() async throws -> NasPortalAndProxySnapshot {
        let portalData = try? await call(DsmAPIName.coreWebDSM, method: "get", version: 2)
        let portal = portalData.map { data in
            NasLoginPortalSettings(
                httpPort: data.integer(["http_port"]).map(Int.init) ?? 5000,
                httpsPort: data.integer(["https_port"]).map(Int.init) ?? 5001,
                enableHTTPSRedirect: data.boolean(["enable_https_redirect"]) ?? false,
                enableHSTS: data.boolean(["enable_hsts"]) ?? false,
                enableCustomDomain: data.boolean(["enable_custom_domain"]) ?? false,
                customDomain: data.string(["fqdn"]) ?? "",
                enableSPDY: data.boolean(["enable_spdy"]) ?? true,
                enableServerHeader: data.boolean(["enable_server_header"]) ?? true
            )
        }
        let proxyData = try? await call(DsmAPIName.coreAppPortalReverseProxy, method: "list", version: 1)
        let rules = (proxyData?.objects("entries") ?? []).map { raw -> NasReverseProxyRule in
            let item = DsmDynamicJSON.object(raw)
            let frontend = item["frontend"] ?? .object([:])
            let backend = item["backend"] ?? .object([:])
            let frontendHTTPSObj = frontend["https"] ?? .object([:])
            return NasReverseProxyRule(
                uuid: item.string(["UUID", "uuid"]) ?? "",
                description: item.string(["description"]) ?? "",
                frontendHost: frontend.string(["fqdn"]) ?? "*",
                frontendPort: frontend.integer(["port"]).map(Int.init) ?? 443,
                frontendHTTPS: (frontend.integer(["protocol"]) ?? 1) == 1,
                frontendHSTS: frontendHTTPSObj.boolean(["hsts"]) ?? false,
                backendHost: backend.string(["fqdn"]) ?? "127.0.0.1",
                backendPort: backend.integer(["port"]).map(Int.init) ?? 80,
                backendHTTPS: (backend.integer(["protocol"]) ?? 0) == 1
            )
        }
        return NasPortalAndProxySnapshot(portal: portal, rules: rules)
    }

    func createReverseProxyRule(_ rule: NasReverseProxyRule) async throws {
        let entry: [String: DsmJSONValue] = [
            "description": .string(rule.description.trimmingCharacters(in: .whitespacesAndNewlines)),
            "frontend": .object([
                "fqdn": .string(rule.frontendHost.trimmingCharacters(in: .whitespacesAndNewlines)),
                "port": .integer(rule.frontendPort),
                "protocol": .integer(rule.frontendHTTPS ? 1 : 0),
                "https": .object(["hsts": .boolean(rule.frontendHSTS)])
            ]),
            "backend": .object([
                "fqdn": .string(rule.backendHost.trimmingCharacters(in: .whitespacesAndNewlines)),
                "port": .integer(rule.backendPort),
                "protocol": .integer(rule.backendHTTPS ? 1 : 0)
            ]),
            "customize_headers": .array([]),
            "proxy_connect_timeout": .integer(60),
            "proxy_read_timeout": .integer(60),
            "proxy_send_timeout": .integer(60),
            "proxy_http_version": .integer(1),
            "proxy_intercept_errors": .boolean(false)
        ]
        try await callVoid(
            DsmAPIName.coreAppPortalReverseProxy,
            method: "create",
            version: 1,
            parameters: ["entry": .object(entry)]
        )
    }

    func deleteReverseProxyRule(uuid: String) async throws {
        guard !uuid.isEmpty else { return }
        try await callVoid(
            DsmAPIName.coreAppPortalReverseProxy,
            method: "delete",
            version: 1,
            parameters: ["uuids": .stringArray([uuid])]
        )
    }

    func loadSecurityDetails() async throws -> NasSecurityDetailsSnapshot {
        let certsData = try? await call(DsmAPIName.coreCertificateCRT, method: "list", version: 1)
        let certificates = (certsData?.objects("certificates") ?? []).enumerated().map { index, raw -> NasCertificateEntry in
            let item = DsmDynamicJSON.object(raw)
            let issuerObj = item["issuer"] ?? .object([:])
            let subjectObj = item["subject"] ?? .object([:])
            let issuer = issuerObj.string(["common_name", "organization"]) ?? item.string(["issuer"]) ?? ""
            let subject = subjectObj.string(["common_name"]) ?? item.string(["subject"]) ?? ""
            let services = item.objects("services").compactMap { svc in
                DsmDynamicJSON.object(svc).string(["display_name", "service"])
            }
            return NasCertificateEntry(
                id: item.string(["id"]) ?? "cert-\(index)",
                description: item.string(["desc"]) ?? "",
                issuer: issuer,
                subject: subject,
                validFrom: item.string(["valid_from"]) ?? "",
                validTill: item.string(["valid_till"]) ?? "",
                isDefault: item.boolean(["is_default"]) ?? false,
                isBroken: item.boolean(["is_broken"]) ?? false,
                renewable: item.boolean(["renewable"]) ?? false,
                signatureAlgorithm: item.string(["signature_algorithm"]) ?? "",
                serviceNames: services
            )
        }

        let denyData = try? await call(
            DsmAPIName.coreSecurityAutoBlockRules,
            method: "list",
            version: 1,
            parameters: ["type": .string("deny"), "limit": .integer(100), "offset": .integer(0)]
        )
        let allowData = try? await call(
            DsmAPIName.coreSecurityAutoBlockRules,
            method: "list",
            version: 1,
            parameters: ["type": .string("allow"), "limit": .integer(100), "offset": .integer(0)]
        )
        func parseAutoBlock(_ data: DsmDynamicJSON?, deny: Bool) -> [NasAutoBlockRuleEntry] {
            (data?.objects("ip_info") ?? []).compactMap { raw in
                let item = DsmDynamicJSON.object(raw)
                guard let ip = item.string(["ip"]), !ip.isEmpty else { return nil }
                return NasAutoBlockRuleEntry(
                    ip: ip,
                    isDeny: deny,
                    recordTime: item.string(["record_time"]) ?? "",
                    expireTime: item.string(["expire_time"]) ?? ""
                )
            }
        }

        let fwData = try? await call(DsmAPIName.coreSecurityFirewallProfile, method: "list", version: 1)
        let fwProfiles = fwData?.strings(["profile_names"]) ?? []

        let secDSM = try? await call(DsmAPIName.coreSecurityDSM, method: "get")
        return NasSecurityDetailsSnapshot(
            certificates: certificates,
            denyRules: parseAutoBlock(denyData, deny: true),
            allowRules: parseAutoBlock(allowData, deny: false),
            firewallProfiles: fwProfiles,
            sessionTimeoutMinutes: secDSM?.integer(["timeout"]).map(Int.init),
            enableCSRFProtection: secDSM?.boolean(["enable_csrf_protection"]),
            skipIPChecking: secDSM?.boolean(["skip_ip_checking"]),
            restartCleanSession: secDSM?.boolean(["restart_clean_session"]),
            allowStaySignedIn: secDSM?.boolean(["allow_stay_signed_in_option"]),
            allowTrustDevice2FA: secDSM?.boolean(["allow_trust_device_2fa_option"]),
            enableCSPHeader: secDSM?.boolean(["csp_header_option"])
        )
    }

    func deleteAutoBlockRule(ip: String, deny: Bool) async throws {
        try await callVoid(
            DsmAPIName.coreSecurityAutoBlockRules,
            method: "delete",
            version: 1,
            parameters: [
                "deny": .boolean(deny),
                "ips": .stringArray([ip])
            ]
        )
    }

    func loadSystemHealthDashboard() async throws -> NasSystemHealthDashboard {
        let healthData = try? await call(DsmAPIName.coreSystemHealth, method: "get", version: 1)
        let portData = try? await call(DsmAPIName.coreServicePortInfo, method: "load", version: 1)
        let netData = try? await call(DsmAPIName.coreNetwork, method: "get")
        let resMonData = try? await call(DsmAPIName.resourceMonitorSetting, method: "get", version: 1)
        let mediaData = try? await call(DsmAPIName.coreMediaIndexing, method: "status", version: 1)
        let hibData = try? await call(DsmAPIName.coreHardwareHibernation, method: "get", version: 1)
        let beepData = try? await call(DsmAPIName.coreHardwareBeepControl, method: "get", version: 1)
        let upsData = try? await call(DsmAPIName.coreExternalDeviceUPS, method: "get", version: 1)
        let handleData = try? await call(
            DsmAPIName.coreFileHandle,
            method: "get",
            version: 1,
            parameters: ["limit": .integer(100), "offset": .integer(0)]
        )
        let eventData = try? await call(DsmAPIName.coreEventScheduler, method: "list", version: 1)
        let smartData = try? await call(DsmAPIName.storageSmartScheduler, method: "list", version: 1)

        let netGeneral = netData.map { data in
            NasNetworkGeneralSettings(
                serverName: data.string(["server_name"]) ?? "",
                gateway: data.string(["gateway"]) ?? "",
                dnsManual: data.boolean(["dns_manual"]) ?? false,
                dnsPrimary: data.string(["dns_primary"]) ?? "",
                dnsSecondary: data.string(["dns_secondary"]) ?? "",
                ipv4First: data.boolean(["ipv4_first"]) ?? false,
                arpIgnore: data.boolean(["arp_ignore"]) ?? false
            )
        }

        let openedFiles = (handleData?.objects("OpenedFiles") ?? []).enumerated().map { index, raw -> NasOpenedFileHandle in
            let item = DsmDynamicJSON.object(raw)
            let pid = item.string(["pid"]) ?? ""
            let path = item.string(["path"]) ?? ""
            return NasOpenedFileHandle(
                id: "\(pid)-\(index)-\(path)",
                filename: item.string(["filename"]) ?? path,
                path: path,
                service: item.string(["service"]) ?? "",
                user: item.string(["user"]) ?? "",
                host: item.string(["host"]) ?? "",
                pid: pid
            )
        }

        let rawEvents = eventData?.array ?? eventData?.objects("tasks").map(DsmDynamicJSON.object) ?? []
        let eventTasks = rawEvents.enumerated().compactMap { index, entry -> NasEventTask? in
            guard entry.object != nil else { return nil }
            let exitInfo = entry["last_exit_info"]
            return NasEventTask(
                id: entry.string(["id", "name"]) ?? "event-\(index)",
                name: entry.string(["name"]) ?? "event-\(index)",
                event: entry.string(["event"]) ?? "",
                owner: entry.string(["owner", "real_owner"]) ?? "",
                enabled: entry.boolean(["enable"]) ?? false,
                description: entry.string(["description"]) ?? "",
                lastStartTime: entry.string(["last_start_time"]) ?? "",
                lastStopTime: entry.string(["last_stop_time"]) ?? "",
                lastExitCode: exitInfo?.integer(["exit_code"]).map(Int.init)
            )
        }

        let smartSchedules = (smartData?.objects("items") ?? []).enumerated().map { index, raw -> NasSmartScheduleItem in
            let item = DsmDynamicJSON.object(raw)
            return NasSmartScheduleItem(
                id: item.string(["id", "name"]) ?? "smart-\(index)",
                name: item.string(["name", "task_name"]) ?? "Task \(index + 1)",
                action: item.string(["action"]) ?? "",
                enabled: item.boolean(["enable", "enabled"]) ?? true,
                nextRun: item.string(["next_trigger_time"]) ?? ""
            )
        }

        let portCount = portData?.objects("port_info").count ?? 0
        return NasSystemHealthDashboard(
            hostname: healthData?.string(["hostname"]) ?? netGeneral?.serverName ?? "",
            uptime: healthData?.string(["uptime"]) ?? "",
            servicePortCount: portCount,
            networkGeneral: netGeneral,
            historyRecordingEnabled: resMonData?.boolean(["enable_history"]),
            isMediaReindexing: mediaData?.boolean(["reindexing"]),
            internalHDIdleMinutes: hibData?.integer(["internal_hd_idletime"]).map(Int.init),
            usbHDIdleMinutes: hibData?.integer(["usb_idletime"]).map(Int.init),
            beepOnFanFail: beepData?.boolean(["fan_fail"]),
            beepOnVolumeCrash: beepData?.boolean(["volume_crash"]),
            upsEnabled: upsData?.boolean(["enable"]),
            upsModel: upsData?.string(["model"]) ?? "",
            upsStatus: upsData?.string(["status"]) ?? "",
            upsChargePercent: upsData?.integer(["charge"]).map(Int.init),
            upsRuntimeSeconds: upsData?.integer(["runtime"]).map(Int.init),
            openedFiles: openedFiles,
            eventTasks: eventTasks,
            smartSchedules: smartSchedules
        )
    }

    func silenceHardwareBeep() async throws {
        try await callVoid(DsmAPIName.coreHardwareBeepControl, method: "stop", version: 1)
    }

    func triggerMediaReindex() async throws {
        try await callVoid(DsmAPIName.coreMediaIndexing, method: "reindex", version: 1)
    }

    func loadLogCenterLogs(logType: String, keyword: String, offset: Int, limit: Int) async throws -> NasLogPage {
        var params: [String: DsmParameterValue] = [
            "logtype": .string(logType),
            "offset": .integer(max(0, offset)),
            "limit": .integer(min(500, max(1, limit)))
        ]
        let trimmed = keyword.trimmingCharacters(in: .whitespacesAndNewlines)
        if !trimmed.isEmpty {
            params["keyword"] = .string(trimmed)
        }
        let value = try await call(
            DsmAPIName.logCenterLog,
            method: "list",
            version: 2,
            parameters: params
        )
        let rows = value.objects("items")
        let entries = rows.enumerated().map { index, raw -> NasLogEntry in
            let item = DsmDynamicJSON.object(raw)
            let rawTime = item.string(["time"])
            return NasLogEntry(
                id: "lc:\(logType):\(offset + index):\(rawTime ?? "")",
                date: Self.date(from: rawTime),
                source: item.string(["logtype", "host"]) ?? logType,
                level: item.string(["level"]),
                account: item.string(["who", "user"]),
                message: item.string(["descr", "msg", "message"]) ?? ""
            )
        }
        let total = value.integer(["total"]).map(Int.init) ?? (offset + entries.count)
        return NasLogPage(
            entries: entries,
            total: total,
            infoCount: nil,
            warningCount: nil,
            errorCount: nil,
            isTotalKnown: value["total"] != nil
        )
    }
}
