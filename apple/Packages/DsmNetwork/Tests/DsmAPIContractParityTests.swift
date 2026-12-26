import DsmCore
import Foundation
import XCTest
@testable import DsmNetwork

private actor APIRoutedTransport: DsmHTTPTransport {
    private let responsesByAPI: [String: DsmHTTPResponse]

    init(responsesByAPI: [String: DsmHTTPResponse]) {
        self.responsesByAPI = responsesByAPI
    }

    func send(_ request: URLRequest) async throws -> DsmHTTPResponse {
        let api: String?
        if let body = request.httpBody, let text = String(data: body, encoding: .utf8) {
            api = URLComponents(string: "https://fixture.invalid/?\(text)")?.queryItems?.first(where: { $0.name == "api" })?.value
        } else {
            api = URLComponents(url: request.url!, resolvingAgainstBaseURL: false)?.queryItems?.first(where: { $0.name == "api" })?.value
        }
        guard let api, let response = responsesByAPI[api] else {
            throw URLError(.badServerResponse)
        }
        return response
    }
}

/// 依据真实 DSM 7.2.1-69057 Update 13 网页真值快照与最新 API 文档补充的聚焦协议/解码回归测试。
final class DsmAPIContractParityTests: XCTestCase {
    private let syntheticSession = AuthSession(sid: "synthetic-sid", synoToken: nil, did: nil, isPortalPort: false)

    private func makeProfile() throws -> NasProfile {
        try NasProfile(
            displayName: "Synthetic NAS",
            host: "nas.example.invalid",
            port: 5001,
            usernameHint: "operator"
        )
    }

    // MARK: - 1. FileStation JSON 格式全链路与 posix 宽容解码

    func testFileStation在真实JSON格式下开放恢复分享新建复制并按JSON编码参数() async throws {
        let profile = try makeProfile()
        func jsonCap(_ api: String, maxVersion: Int) -> (String, ApiCapability) {
            (api, ApiCapability(name: api, path: "entry.cgi", minVersion: 1, maxVersion: maxVersion, requestFormat: .json, selectedVersion: maxVersion))
        }
        let caps = CapabilitySet(Dictionary(uniqueKeysWithValues: [
            jsonCap(DsmAPIName.fileStationList, maxVersion: 2),
            jsonCap(DsmAPIName.fileStationCheckPermission, maxVersion: 3),
            jsonCap(DsmAPIName.fileStationCreateFolder, maxVersion: 2),
            jsonCap(DsmAPIName.fileStationRename, maxVersion: 2),
            jsonCap(DsmAPIName.fileStationCopyMove, maxVersion: 3),
            jsonCap(DsmAPIName.fileStationDelete, maxVersion: 2),
            jsonCap(DsmAPIName.fileStationSharing, maxVersion: 3),
        ]))

        // 1) allowsVerifiedRestore 与 fileShareLinkAvailability 不再因 JSON 格式关闭
        let probeRepo = try DsmFileRepository(
            profile: profile, capabilities: caps, session: syntheticSession,
            transport: MockHTTPTransport(responses: [])
        )
        XCTAssertTrue(probeRepo.allowsVerifiedRestore)
        XCTAssertEqual(probeRepo.fileShareLinkAvailability.status, .available)
        XCTAssertEqual(probeRepo.fileShareLinkAvailability.resolvedVersion, 3)

        // 2) createFolderResult 在 JSON 格式下编码带引号 JSON 字符串
        let createTransport = MockHTTPTransport(responses: [
            jsonResponse(#"{"success":true,"data":{"files":[{"name":"home","path":"/home","isdir":true,"additional":{"owner":{"user":"operator","group":"users"},"time":{"mtime":1700000000},"perm":{"posix":"755","adv_right":{"read":true,"write":true,"delete":true}}}}]}}"#),
            jsonResponse(#"{"success":true,"data":{"files":[{"path":"/home/新建","code":408}]}}"#),
            jsonResponse(#"{"success":true}"#),
            jsonResponse(#"{"success":true}"#),
            jsonResponse(#"{"success":true,"data":{"files":[{"name":"新建","path":"/home/新建","isdir":true,"additional":{"owner":{"user":"operator","group":"users"},"time":{"mtime":1700000001},"perm":{"posix":755,"adv_right":{"read":true,"write":true,"delete":true}}}}]}}"#)
        ])
        let createRepo = try DsmFileRepository(
            profile: profile, capabilities: caps, session: syntheticSession, transport: createTransport
        )
        let createOutcome = try await createRepo.createFolderResult(parentPath: "/home", name: "新建")
        XCTAssertEqual(createOutcome.result.status, .confirmedSuccess)
        let createRequests = await createTransport.recordedRequests()
        let createReq = try XCTUnwrap(createRequests.first { formValue("method", in: $0) == "create" })
        XCTAssertEqual(try decodeJSONStringParam("folder_path", in: createReq), "/home")
        XCTAssertEqual(try decodeJSONStringParam("name", in: createReq), "新建")
        XCTAssertEqual(formValue("force_parent", in: createReq), "false")

        // 3) copyMoveResult 在 JSON 格式下可用且 dest_folder_path 按 JSON 字符串编码
        let sourceItem = FileItem(
            profileID: profile.id, name: "a.txt", path: "/home/a.txt", kind: .file,
            sizeBytes: 12,
            times: FileTimes(modifiedAt: Date(timeIntervalSince1970: 1_700_000_000), createdAt: nil, accessedAt: nil),
            permissions: FilePermissions(canRead: true, canWrite: true, canDelete: true, posixMode: 755)
        )
        let copyTransport = MockHTTPTransport(responses: [
            jsonResponse(#"{"success":true,"data":{"files":[{"name":"a.txt","path":"/home/a.txt","isdir":false,"additional":{"size":12,"owner":{"user":"operator","group":"users"},"time":{"mtime":1700000000},"perm":{"posix":"755","adv_right":{"read":true,"write":true,"delete":true}}}},{"name":"dest","path":"/home/dest","isdir":true,"additional":{"owner":{"user":"operator","group":"users"},"time":{"mtime":1700000000},"perm":{"posix":755,"adv_right":{"read":true,"write":true,"delete":true}}}}]}}"#),
            jsonResponse(#"{"success":true,"data":{"files":[{"path":"/home/dest/a.txt","code":408}]}}"#),
            jsonResponse(#"{"success":true}"#),
            jsonResponse(#"{"success":true,"data":{"taskid":"cm-json-1"}}"#),
            jsonResponse(#"{"success":true,"data":{"finished":true,"progress":100}}"#),
            jsonResponse(#"{"success":true,"data":{"files":[{"name":"a.txt","path":"/home/a.txt","isdir":false,"additional":{"size":12,"owner":{"user":"operator","group":"users"},"time":{"mtime":1700000000},"perm":{"posix":755}}},{"name":"a.txt","path":"/home/dest/a.txt","isdir":false,"additional":{"size":12,"owner":{"user":"operator","group":"users"},"time":{"mtime":1700000000},"perm":{"posix":755}}}]}}"#)
        ])
        let copyRepo = try DsmFileRepository(
            profile: profile, capabilities: caps, session: syntheticSession, transport: copyTransport
        )
        let copyOutcome = try await copyRepo.copyMoveResult(
            FileCopyMoveRequest(profileID: profile.id, operation: .copy, source: sourceItem, destinationFolderPath: "/home/dest", overwrite: false),
            progress: { _, _ in }
        )
        XCTAssertEqual(copyOutcome.result.status, .confirmedSuccess)
        let copyRequests = await copyTransport.recordedRequests()
        let copyStart = try XCTUnwrap(copyRequests.first {
            formValue("api", in: $0) == DsmAPIName.fileStationCopyMove && formValue("method", in: $0) == "start"
        })
        XCTAssertEqual(try decodeJSONStringParam("dest_folder_path", in: copyStart), "/home/dest")
        XCTAssertEqual(try decodeJSONStringArrayParam("path", in: copyStart), ["/home/a.txt"])
    }

    func testFilePermissionPayload兼容数字字符串Posix并保留ACL与权限字段() async throws {
        let profile = try makeProfile()
        let transport = MockHTTPTransport(responses: [
            jsonResponse(#"{"success":true,"data":{"files":[{"name":"doc.txt","path":"/home/doc.txt","isdir":false,"additional":{"size":"42","perm":{"posix":"755","is_acl_mode":true,"acl":{"read":true,"write":true,"del":false},"adv_right":{"disable_modify":false}}}}]}}"#)
        ])
        let caps = CapabilitySet([
            DsmAPIName.fileStationList: ApiCapability(
                name: DsmAPIName.fileStationList, path: "entry.cgi",
                minVersion: 1, maxVersion: 2, requestFormat: .json, selectedVersion: 2
            )
        ])
        let repo = try DsmFileRepository(
            profile: profile, capabilities: caps, session: syntheticSession, transport: transport
        )
        let items = try await repo.getInfo(paths: ["/home/doc.txt"])
        XCTAssertEqual(items.count, 1)
        XCTAssertEqual(items[0].permissions?.posixMode, 755)
        XCTAssertEqual(items[0].permissions?.canRead, true)
        XCTAssertEqual(items[0].permissions?.canWrite, true)
        XCTAssertEqual(items[0].permissions?.canDelete, false)
    }

    // MARK: - 2. Synology Photos discoveryAPIs 完整性

    func testSynologyPhotos能力发现清单包含已调用的Wizard与Index接口() {
        let required = ["SYNO.Foto.Setting.Wizard", "SYNO.Foto.Index", "SYNO.FotoTeam.Index"]
        for name in required {
            XCTAssertTrue(SynologyPhotosRepository.discoveryAPIs.contains(name), "Missing \(name) in SynologyPhotosRepository.discoveryAPIs")
            XCTAssertTrue(DsmCapabilityDiscovery.initialAPIs.contains(name), "Missing \(name) in DsmCapabilityDiscovery.initialAPIs")
        }
    }

    // MARK: - 3. Synology Chat total_member_count 与 last_post_at

    func testChat会话列表解析total_member_count与last_post_at且不误判多人未命名群聊为私聊() async throws {
        let profile = try makeProfile()
        let transport = MockHTTPTransport(responses: [
            jsonResponse(#"{"success":true,"data":{"users":[{"user_id":1,"username":"operator","nickname":"Op"}]}}"#),
            jsonResponse(#"{"success":true,"data":{"channels":[{"channel_id":90,"name":"","type":"private","encrypted":false,"total_member_count":5,"last_post_at":1760000123456,"last_view_at":1760000100000,"unread":2}]}}"#)
        ])
        let caps = CapabilitySet([
            DsmAPIName.chatUser: ApiCapability(name: DsmAPIName.chatUser, path: "entry.cgi", minVersion: 1, maxVersion: 2, requestFormat: .json, selectedVersion: 2),
            DsmAPIName.chatChannel: ApiCapability(name: DsmAPIName.chatChannel, path: "entry.cgi", minVersion: 1, maxVersion: 5, requestFormat: .json, selectedVersion: 5),
        ])
        let repo = try DsmChatRepository(
            profile: profile, capabilities: caps, session: syntheticSession, transport: transport
        )
        let conversations = try await repo.listConversations()
        XCTAssertEqual(conversations.count, 1)
        XCTAssertEqual(conversations[0].kind, .group)
        XCTAssertEqual(conversations[0].memberCount, 5)
        XCTAssertEqual(conversations[0].lastActivityAt, Date(timeIntervalSince1970: 1_760_000_123.456))
    }

    // MARK: - 4. DownloadStation2 整型状态与 VMM 解码对齐

    func testDownloadStation2整型状态按官方枚举映射为标准状态字符串() async throws {
        let profile = try makeProfile()
        let transport = MockHTTPTransport(responses: [
            jsonResponse(#"{"success":true,"data":{"offset":0,"total":5,"task":[{"id":"t1","title":"A","size":100,"status":2},{"id":"t2","title":"B","size":100,"status":5},{"id":"t3","title":"C","size":100,"status":8},{"id":"t4","title":"D","size":100,"status":10},{"id":"t5","title":"E","size":100,"status":102}]}}"#),
            jsonResponse(#"{"success":true,"data":{"download_rate":1024,"upload_rate":512}}"#),
            jsonResponse(#"{"success":true,"data":{"default_destination":"downloads"}}"#)
        ])
        let caps = CapabilitySet([
            DsmAPIName.downloadStation2Task: ApiCapability(name: DsmAPIName.downloadStation2Task, path: "entry.cgi", minVersion: 1, maxVersion: 2, requestFormat: .json, selectedVersion: 2),
            DsmAPIName.downloadStation2Statistic: ApiCapability(name: DsmAPIName.downloadStation2Statistic, path: "entry.cgi", minVersion: 1, maxVersion: 1, requestFormat: .json, selectedVersion: 1),
            DsmAPIName.downloadStation2Location: ApiCapability(name: DsmAPIName.downloadStation2Location, path: "entry.cgi", minVersion: 1, maxVersion: 1, requestFormat: .json, selectedVersion: 1),
        ])
        let repo = try DsmServiceManagementRepository(
            profile: profile, capabilities: caps, session: syntheticSession, transport: transport
        )
        let snapshot = try await repo.loadDownloadStation()
        XCTAssertEqual(snapshot.tasks.map(\.status), ["downloading", "finished", "seeding", "extracting", "error"])
    }

    func testVMM公开Guest数组IP与StorageUsed字段及ProtectIDs空列表兼容() async throws {
        let profile = try makeProfile()
        let transport = APIRoutedTransport(responsesByAPI: [
            DsmAPIName.virtualizationAPIGuest: jsonResponse(#"{"success":true,"data":{"guests":[{"guest_id":"g1","guest_name":"VM1","status":"running","vcpu_num":2,"vram_size":2048,"ip":["192.0.2.10","192.0.2.11"],"autorun":0},{"guest_id":"g2","guest_name":"VM2","status":"shutdown","vcpu_num":1,"vram_size":1024,"ip":[],"autorun":0}]}}"#),
            DsmAPIName.virtualizationAPIHost: jsonResponse(#"{"success":true,"data":{"hosts":[{"host_id":"h1","host_name":"Host1","status":"running"}]}}"#),
            DsmAPIName.virtualizationAPIStorage: jsonResponse(#"{"success":true,"data":{"storages":[{"storage_id":"s1","storage_name":"Pool1","size":1000000,"used":400000,"status":"online"}]}}"#),
            DsmAPIName.virtualizationAPINetwork: jsonResponse(#"{"success":true,"data":{"networks":[{"network_id":"n1","network_name":"Default"}]}}"#),
            DsmAPIName.virtualizationAPIGuestImage: jsonResponse(#"{"success":true,"data":{"images":[{"image_id":"i1","image_name":"ISO","type":"iso"}]}}"#),
            DsmAPIName.virtualizationProtectionPlan: jsonResponse(#"{"success":true,"data":{"protect_ids":[]}}"#),
            DsmAPIName.virtualizationLog: jsonResponse(#"{"success":true,"data":{"logs":[],"total":0}}"#)
        ])
        let caps = CapabilitySet([
            DsmAPIName.virtualizationAPIGuest: ApiCapability(name: DsmAPIName.virtualizationAPIGuest, path: "entry.cgi", minVersion: 1, maxVersion: 1, requestFormat: .json, selectedVersion: 1),
            DsmAPIName.virtualizationAPIHost: ApiCapability(name: DsmAPIName.virtualizationAPIHost, path: "entry.cgi", minVersion: 1, maxVersion: 1, requestFormat: .json, selectedVersion: 1),
            DsmAPIName.virtualizationAPIStorage: ApiCapability(name: DsmAPIName.virtualizationAPIStorage, path: "entry.cgi", minVersion: 1, maxVersion: 1, requestFormat: .json, selectedVersion: 1),
            DsmAPIName.virtualizationAPINetwork: ApiCapability(name: DsmAPIName.virtualizationAPINetwork, path: "entry.cgi", minVersion: 1, maxVersion: 1, requestFormat: .json, selectedVersion: 1),
            DsmAPIName.virtualizationAPIGuestImage: ApiCapability(name: DsmAPIName.virtualizationAPIGuestImage, path: "entry.cgi", minVersion: 1, maxVersion: 1, requestFormat: .json, selectedVersion: 1),
            DsmAPIName.virtualizationProtectionPlan: ApiCapability(name: DsmAPIName.virtualizationProtectionPlan, path: "entry.cgi", minVersion: 1, maxVersion: 2, requestFormat: .json, selectedVersion: 2),
            DsmAPIName.virtualizationLog: ApiCapability(name: DsmAPIName.virtualizationLog, path: "entry.cgi", minVersion: 1, maxVersion: 1, requestFormat: .json, selectedVersion: 1),
        ])
        let repo = try DsmServiceManagementRepository(
            profile: profile, capabilities: caps, session: syntheticSession, transport: transport
        )
        let snapshot = try await repo.loadVirtualMachineManager()
        XCTAssertEqual(snapshot.machines.first(where: { $0.id == "g1" })?.ipAddress, "192.0.2.10, 192.0.2.11")
        XCTAssertNil(snapshot.machines.first(where: { $0.id == "g2" })?.ipAddress)
        XCTAssertEqual(snapshot.storages.first?.allocatedBytes, 400_000)
        XCTAssertEqual(snapshot.storages.first?.capacityBytes, 1_000_000)
        XCTAssertFalse(snapshot.failedSections.contains(.protection))
        XCTAssertTrue(snapshot.protectionPlans.isEmpty)
    }

    // MARK: - 5. NAS Admin：Package 4501、User 三态 expired、Storage next_schedule_time=0、Upgrade available=false

    func test套件安装配置在默认卷返回4501时降级而不失败() async throws {
        let profile = try makeProfile()
        let transport = MockHTTPTransport(responses: [
            jsonResponse(#"{"success":true}"#),
            jsonResponse(#"{"success":true,"data":{"default_vol":"no_default_vol","volume_list":[{"mount_point":"/volume1","display":"Volume 1","size_free":"100000","size_total":"200000"}]}}"#),
            jsonResponse(#"{"success":false,"error":{"code":4501}}"#)
        ])
        let caps = CapabilitySet([
            DsmAPIName.corePackage: ApiCapability(name: DsmAPIName.corePackage, path: "entry.cgi", minVersion: 1, maxVersion: 2, requestFormat: .json, selectedVersion: 2),
            DsmAPIName.corePackageSetting: ApiCapability(name: DsmAPIName.corePackageSetting, path: "entry.cgi", minVersion: 1, maxVersion: 1, requestFormat: .json, selectedVersion: 1),
            DsmAPIName.corePackageSettingVolume: ApiCapability(name: DsmAPIName.corePackageSettingVolume, path: "entry.cgi", minVersion: 1, maxVersion: 1, requestFormat: .json, selectedVersion: 1),
        ])
        let repo = try DsmNasAdministrationRepository(
            profile: profile, capabilities: caps, session: syntheticSession, transport: transport
        )
        let checked = try JSONDecoder().decode(
            DsmDynamicJSON.self,
            from: Data(#"{"id":"SyntheticPkg","version":"1.0.0","additional":{"startable":true}}"#.utf8)
        )
        let entry = NasPackageCatalogEntry(packageID: "SyntheticPkg", name: "Synthetic", version: "1.0.0", description: "", isOfficial: false)
        let config = try await repo.packageConfiguration(checked, expected: entry)
        XCTAssertEqual(config.defaultVolumeID, "/volume1")
        XCTAssertEqual(config.volumes.count, 1)
    }

    func test账号列表兼容自定义到期日期并禁止二态编辑器覆写() async throws {
        let profile = try makeProfile()
        let transport = APIRoutedTransport(responsesByAPI: [
            DsmAPIName.coreUser: jsonResponse(#"{"success":true,"data":{"users":[{"name":"future-user","description":"ok","email":"f@example.invalid","expired":"2099-12-31"},{"name":"past-user","description":"ok","email":"p@example.invalid","expired":"2000-01-01"}]}}"#),
            DsmAPIName.coreGroup: jsonResponse(#"{"success":true,"data":{"groups":[]}}"#)
        ])
        let caps = CapabilitySet([
            DsmAPIName.coreUser: ApiCapability(name: DsmAPIName.coreUser, path: "entry.cgi", minVersion: 1, maxVersion: 1, requestFormat: .json, selectedVersion: 1),
            DsmAPIName.coreGroup: ApiCapability(name: DsmAPIName.coreGroup, path: "entry.cgi", minVersion: 1, maxVersion: 1, requestFormat: .json, selectedVersion: 1),
        ])
        let repo = try DsmNasAdministrationRepository(
            profile: profile, capabilities: caps, session: syntheticSession, transport: transport
        )
        let directory = try await repo.loadAccountsAndGroups()
        let futureUser = try XCTUnwrap(directory.users.first { $0.name == "future-user" })
        let pastUser = try XCTUnwrap(directory.users.first { $0.name == "past-user" })
        XCTAssertFalse(futureUser.isExpired)
        XCTAssertTrue(pastUser.isExpired)
        XCTAssertFalse(futureUser.canEdit)
        XCTAssertFalse(pastUser.canEdit)
    }

    func test存储池next_schedule_time为零时不解析为1970年且更新检查尊重available为false() async throws {
        let profile = try makeProfile()
        let storageTransport = MockHTTPTransport(responses: [
            jsonResponse(#"{"success":true,"data":{"disks":[{"id":"d1","device":"/dev/sda","smart_test_support":true}],"storagePools":[{"id":"pool_1","desc":"Pool 1","next_schedule_time":0,"data_scrubbing":{"status":"idle"},"is_actioning":false,"is_writable":true,"size":{"total":"1000","used":"200"}}],"volumes":[]}}"#)
        ])
        let storageCaps = CapabilitySet([
            DsmAPIName.storageOverview: ApiCapability(name: DsmAPIName.storageOverview, path: "entry.cgi", minVersion: 1, maxVersion: 1, requestFormat: .json, selectedVersion: 1)
        ])
        let storageRepo = try DsmNasAdministrationRepository(
            profile: profile, capabilities: storageCaps, session: syntheticSession, transport: storageTransport
        )
        let storage = try await storageRepo.loadStorage()
        XCTAssertNil(storage.pools.first?.nextScrubbingDate)

        let updateTransport = MockHTTPTransport(responses: [
            jsonResponse(#"{"success":true,"data":{"firmware_ver":"DSM 7.2.1-69057 Update 13"}}"#),
            jsonResponse(#"{"success":true,"data":{"update":{"available":false,"version":"DSM 7.2.1-69057 Update 13-alt","rss_result":"success"}}}"#)
        ])
        let updateCaps = CapabilitySet([
            DsmAPIName.coreSystem: ApiCapability(name: DsmAPIName.coreSystem, path: "entry.cgi", minVersion: 1, maxVersion: 3, requestFormat: .json, selectedVersion: 3),
            DsmAPIName.coreUpgradeServer: ApiCapability(name: DsmAPIName.coreUpgradeServer, path: "entry.cgi", minVersion: 1, maxVersion: 4, requestFormat: .json, selectedVersion: 4),
        ])
        let updateRepo = try DsmNasAdministrationRepository(
            profile: profile, capabilities: updateCaps, session: syntheticSession, transport: updateTransport
        )
        let updateInfo = try await updateRepo.checkSystemUpdate()
        XCTAssertFalse(updateInfo.isUpdateAvailable)
    }

    // MARK: - Helpers

    private func jsonResponse(_ json: String) -> DsmHTTPResponse {
        DsmHTTPResponse(data: Data(json.utf8), statusCode: 200)
    }

    private func formValue(_ name: String, in request: URLRequest) -> String? {
        guard let body = request.httpBody, let text = String(data: body, encoding: .utf8) else { return nil }
        return URLComponents(string: "https://fixture.invalid/?\(text)")?.queryItems?.first(where: { $0.name == name })?.value
    }

    private func decodeJSONStringParam(_ name: String, in request: URLRequest) throws -> String {
        let raw = try XCTUnwrap(formValue(name, in: request))
        XCTAssertTrue(raw.hasPrefix("\"") && raw.hasSuffix("\""), "参数 \(name) 应按 JSON 字符串带双引号编码，实得 \(raw)")
        return try JSONDecoder().decode(String.self, from: Data(raw.utf8))
    }

    private func decodeJSONStringArrayParam(_ name: String, in request: URLRequest) throws -> [String] {
        let raw = try XCTUnwrap(formValue(name, in: request))
        return try JSONDecoder().decode([String].self, from: Data(raw.utf8))
    }
}
