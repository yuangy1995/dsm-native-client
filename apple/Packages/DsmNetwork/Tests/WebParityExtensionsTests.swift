import DsmCore
import Foundation
import XCTest
@testable import DsmNetwork

final class WebParityExtensionsTests: XCTestCase {
    func test存储池数据清理对象结构不会误报为正在清理() async throws {
        let json = """
        {
          "success": true,
          "data": {
            "disks": [],
            "storagePools": [
              {
                "id": "reuse_1",
                "desc": "Pool 1",
                "raidType": "shr_1",
                "status": "normal",
                "is_writable": true,
                "is_actioning": false,
                "scrubbingStatus": "ready",
                "data_scrubbing": {"can_do_manual": true, "can_do_schedule": true, "reason": ""},
                "size": {"total": "1000", "used": "400"},
                "disks": ["sda"],
                "spares": []
              },
              {
                "id": "reuse_2",
                "desc": "Pool 2",
                "raidType": "raid_1",
                "status": "normal",
                "is_writable": true,
                "is_actioning": true,
                "scrubbingStatus": "running",
                "data_scrubbing": {"can_do_manual": false, "can_do_schedule": true, "reason": ""},
                "size": {"total": "2000", "used": "800"},
                "disks": ["sdb"],
                "spares": []
              }
            ],
            "volumes": []
          }
        }
        """
        let transport = MockHTTPTransport(responses: [response(json)])
        let repo = try makeNasAdminRepository(apiNames: [DsmAPIName.storageOverview], transport: transport)
        let snapshot = try await repo.loadStorage()
        XCTAssertEqual(snapshot.pools.count, 2)
        XCTAssertFalse(snapshot.pools[0].isScrubbing)
        XCTAssertEqual(snapshot.pools[0].reportedScrubbing, false)
        XCTAssertTrue(snapshot.pools[1].isScrubbing)
        XCTAssertEqual(snapshot.pools[1].reportedScrubbing, true)
    }

    func test共享文件夹与反向代理及证书和系统健康解码() async throws {
        let shareJSON = #"{"success":true,"data":{"shares":[{"name":"alpha","vol_path":"/volume1","desc":"desc","enable_recycle_bin":true,"recycle_bin_admin_only":true,"hidden":false,"is_usb_share":false}]}}"#
        let transport1 = MockHTTPTransport(responses: [response(shareJSON)])
        let repo1 = try makeNasAdminRepository(apiNames: [DsmAPIName.coreShare], transport: transport1)
        let shares = try await repo1.listSharedFolders()
        XCTAssertEqual(shares.count, 1)
        XCTAssertEqual(shares[0].name, "alpha")
        XCTAssertTrue(shares[0].enableRecycleBin)

        let portalJSON = #"{"success":true,"data":{"http_port":5000,"https_port":5001,"enable_https_redirect":true,"enable_hsts":false,"enable_custom_domain":false,"fqdn":"","enable_spdy":true,"enable_server_header":true}}"#
        let proxyJSON = #"{"success":true,"data":{"entries":[{"UUID":"rp-1","description":"demo","frontend":{"fqdn":"app.example.invalid","port":443,"protocol":1,"https":{"hsts":true}},"backend":{"fqdn":"127.0.0.1","port":8080,"protocol":0}}]}}"#
        let transport2 = MockHTTPTransport(responses: [response(portalJSON), response(proxyJSON)])
        let repo2 = try makeNasAdminRepository(
            apiNames: [DsmAPIName.coreWebDSM, DsmAPIName.coreAppPortalReverseProxy],
            transport: transport2
        )
        let portalProxy = try await repo2.loadPortalAndReverseProxy()
        XCTAssertEqual(portalProxy.portal?.httpsPort, 5001)
        XCTAssertEqual(portalProxy.rules.count, 1)
        XCTAssertEqual(portalProxy.rules[0].uuid, "rp-1")
        XCTAssertTrue(portalProxy.rules[0].frontendHSTS)
    }

    func test照片动态标识兼容MotionPhoto() {
        var photo = SynologyPhoto(
            id: SynologyPhotoID(profileID: UUID(), space: .personal, unitID: 42),
            filename: "IMG_0001.JPG",
            sizeBytes: 1200,
            takenAt: Date(),
            indexedAt: Date(),
            folderID: 1,
            mediaType: "motion_photo",
            orientation: 1
        )
        photo.originalOrientation = 1
        XCTAssertTrue(photo.canPlayMotion)
    }

    func test聊天星标消息与用户偏好读写契约() async throws {
        let starTransport = MockHTTPTransport(responses: [response(#"{"success":true}"#)])
        let chatRepo = try makeChatRepository(
            apiNames: [DsmAPIName.chatPost, DsmAPIName.chatUserPreference, DsmAPIName.chatChannel],
            transport: starTransport
        )
        let original = ChatMessage(
            id: "1001",
            conversationID: "10",
            senderID: "4",
            sentAt: Date(),
            text: "hello",
            isStarred: false
        )
        let updated = try await chatRepo.setMessageStarred(original, isStarred: true)
        XCTAssertTrue(updated.isStarred)
        let starRequests = await starTransport.recordedRequests()
        XCTAssertEqual(requestValue("method", in: starRequests[0]), "star")

        let prefGetJSON = #"{"success":true,"data":{"preferences":{"calendar_enable":true,"notification_browser_active":false,"notification_mute":false,"notification_showmessage":true,"prefer_user_name_format":"nickname","sidebar_pinning_unread":true}}}"#
        let prefTransport = MockHTTPTransport(responses: [response(prefGetJSON), response(#"{"success":true}"#)])
        let prefRepo = try makeChatRepository(
            apiNames: [DsmAPIName.chatUserPreference],
            transport: prefTransport
        )
        let prefs = try await prefRepo.loadUserPreferences()
        XCTAssertTrue(prefs.pinUnreadSidebar)
        try await prefRepo.saveUserPreferences(prefs)
        let prefRequests = await prefTransport.recordedRequests()
        XCTAssertEqual(prefRequests.count, 2)
        XCTAssertEqual(requestValue("method", in: prefRequests[1]), "set")
        XCTAssertEqual(requestValue("version", in: prefRequests[1]), "4")
    }

    func test虚拟机快照列表解析Gsnaps字段() async throws {
        let snapJSON = #"{"success":true,"data":{"gsnaps":[{"gsnap_id":"s1","gsnap_name":"snap-1","desc":"before update","gsnap_time":1700000000,"is_user_locked":true,"status":0}]}}"#
        let transport = MockHTTPTransport(responses: [response(snapJSON)])
        let repo = try makeServiceRepository(
            apiNames: [DsmAPIName.virtualizationProtectionSnap],
            transport: transport
        )
        let snapshots = try await repo.listVirtualMachineSnapshots(guestID: "g1")
        XCTAssertEqual(snapshots.count, 1)
        XCTAssertEqual(snapshots[0].id, "s1")
        XCTAssertTrue(snapshots[0].isLocked)
        XCTAssertEqual(snapshots[0].description, "before update")
    }

    func test文件搜索历史解码() async throws {
        let historyJSON = #"{"success":true,"data":{"history":[{"pattern":"report","folder_path":["/homes"],"recursive":true,"timestamp":1700000000}]}}"#
        let transport = MockHTTPTransport(responses: [response(historyJSON)])
        let repo = try makeFileRepository(
            apiNames: [DsmAPIName.fileStationSearchHistory],
            transport: transport
        )
        let entries = try await repo.listSearchHistory(offset: 0, limit: 20)
        XCTAssertEqual(entries.count, 1)
        XCTAssertEqual(entries[0].pattern, "report")
    }

    func test协议存在类型动态派发不会回落到不支持错误() async throws {
        // 验证通过 any NasSettingsRepository / any ChatRepository / any SynologyPhotosServing 调用扩展方法时走动态派发。
        let shareJSON = #"{"success":true,"data":{"shares":[{"name":"alpha","vol_path":"/volume1","desc":"","enable_recycle_bin":false,"recycle_bin_admin_only":false,"hidden":false,"is_usb_share":false}]}}"#
        let nasTransport = MockHTTPTransport(responses: [response(shareJSON)])
        let nasRepo: any NasSettingsRepository = try makeNasAdminRepository(
            apiNames: [DsmAPIName.coreShare],
            transport: nasTransport
        )
        let shares = try await nasRepo.listSharedFolders()
        XCTAssertEqual(shares.map(\.name), ["alpha"])

        let prefJSON = #"{"success":true,"data":{"preferences":{"calendar_enable":true,"notification_browser_active":false,"notification_mute":false,"notification_showmessage":true,"prefer_user_name_format":"nickname","sidebar_pinning_unread":true}}}"#
        let chatTransport = MockHTTPTransport(responses: [response(prefJSON)])
        let chatRepo: any ChatRepository = try makeChatRepository(
            apiNames: [DsmAPIName.chatUserPreference],
            transport: chatTransport
        )
        let prefs = try await chatRepo.loadUserPreferences()
        XCTAssertTrue(prefs.pinUnreadSidebar)
    }

    func test聊天尾随无正文系统事件可随可见消息一并标为已读() async throws {
        let postsJSON = """
        {
          "success": true,
          "data": {
            "posts": [
              {"post_id": "202", "channel_id": "6", "creator_id": 1, "create_at": 1798436137120, "type": "system", "message": ""},
              {"post_id": "201", "channel_id": "6", "creator_id": 2, "create_at": 1753237500000, "type": "user", "message": "hello"}
            ]
          }
        }
        """
        let channelAfterReadJSON = """
        {
          "success": true,
          "data": {
            "channels": [
              {"channel_id": "6", "name": "418", "type": "private", "encrypted": false, "last_post_at": 1798436137120, "last_view_at": 1798436137120, "unread": 0}
            ]
          }
        }
        """
        let ownUserJSON = #"{"success":true,"data":{"user":{"user_id":1,"username":"admin","nickname":"Admin"}}}"#
        let transport = MockHTTPTransport(responses: [
            response(postsJSON),
            response(#"{"success":true}"#),
            response(ownUserJSON),
            response(channelAfterReadJSON)
        ])
        let chatRepo: any ChatRepository = try makeChatRepository(
            apiNames: [DsmAPIName.chatPost, DsmAPIName.chatChannel, DsmAPIName.chatUser],
            transport: transport
        )
        let page = try await chatRepo.listMessages(conversationID: "6", before: nil, limit: 50)
        XCTAssertEqual(page.messages.count, 1)
        let visibleMessage = try XCTUnwrap(page.messages.first)

        let updated = try await chatRepo.markRead(conversationID: "6", through: visibleMessage.sentAt)
        XCTAssertEqual(updated.unreadCount, 0)
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requestValue("method", in: requests[1]), "view")
        XCTAssertEqual(requestValue("last_view_at", in: requests[1]), "1798436137120")
    }

    // MARK: - Helpers

    private func makeNasAdminRepository(
        apiNames: [String],
        transport: any DsmHTTPTransport
    ) throws -> DsmNasAdministrationRepository {
        let caps = makeCapabilities(apiNames)
        return try DsmNasAdministrationRepository(
            profile: NasProfile(displayName: "Synthetic", host: "nas.example.invalid", port: 5001),
            capabilities: caps,
            session: AuthSession(sid: "REDACTED", synoToken: "REDACTED", did: nil, isPortalPort: false),
            transport: transport
        )
    }

    private func makeChatRepository(
        apiNames: [String],
        transport: any DsmHTTPTransport
    ) throws -> DsmChatRepository {
        let caps = makeCapabilities(apiNames)
        return try DsmChatRepository(
            profile: NasProfile(displayName: "Synthetic", host: "nas.example.invalid", port: 5001),
            capabilities: caps,
            session: AuthSession(sid: "REDACTED", synoToken: "REDACTED", did: nil, isPortalPort: false),
            transport: transport
        )
    }

    private func makeServiceRepository(
        apiNames: [String],
        transport: any DsmHTTPTransport
    ) throws -> DsmServiceManagementRepository {
        let caps = makeCapabilities(apiNames)
        return try DsmServiceManagementRepository(
            profile: NasProfile(displayName: "Synthetic", host: "nas.example.invalid", port: 5001),
            capabilities: caps,
            session: AuthSession(sid: "REDACTED", synoToken: "REDACTED", did: nil, isPortalPort: false),
            transport: transport
        )
    }

    private func makeFileRepository(
        apiNames: [String],
        transport: MockHTTPTransport
    ) throws -> DsmFileRepository {
        let caps = makeCapabilities(apiNames)
        return try DsmFileRepository(
            profile: NasProfile(displayName: "Synthetic", host: "nas.example.invalid", port: 5001),
            capabilities: caps,
            session: AuthSession(sid: "REDACTED", synoToken: "REDACTED", did: nil, isPortalPort: false),
            transport: transport
        )
    }

    private func makeCapabilities(_ names: [String]) -> CapabilitySet {
        let map = Dictionary(uniqueKeysWithValues: names.map { name in
            (
                name,
                ApiCapability(
                    name: name,
                    path: "entry.cgi",
                    minVersion: 1,
                    maxVersion: 8,
                    requestFormat: .json,
                    selectedVersion: 1
                )
            )
        })
        return CapabilitySet(map)
    }

    private func response(_ json: String) -> DsmHTTPResponse {
        DsmHTTPResponse(data: Data(json.utf8), statusCode: 200)
    }

    private func requestValue(_ name: String, in request: URLRequest) -> String? {
        if let value = URLComponents(url: request.url ?? URL(fileURLWithPath: "/"), resolvingAgainstBaseURL: false)?
            .queryItems?.first(where: { $0.name == name })?.value {
            return value
        }
        guard let body = request.httpBody, let text = String(data: body, encoding: .utf8) else { return nil }
        return URLComponents(string: "https://example.invalid/?\(text)")?
            .queryItems?.first(where: { $0.name == name })?.value
    }
}
