import DsmCore
import XCTest
@testable import DsmMobile

@MainActor
final class MobileChatTests: XCTestCase {
    // MARK: - 1. 语音输入状态机（按住录制 / 上滑取消 / 松手试听后再发送）

    func test语音上滑取消立即丢弃录音并回到空闲() async {
        let driver = FakeChatAudioDriver(granted: true, duration: 2.0)
        let root = makeTempDirectory()
        defer { try? FileManager.default.removeItem(at: root) }

        let audio = MobileChatAudioModel(driver: driver, root: root)
        let composer = MobileChatVoiceComposer()

        XCTAssertEqual(composer.phase, .idle)
        composer.beginHold(audio: audio) { true }
        await yieldMainActor()
        XCTAssertTrue(audio.isRecording)
        XCTAssertEqual(composer.phase, .recording(cancelling: false))

        composer.updateDrag(translationY: -MobileChatVoiceComposer.cancelDragThreshold)
        XCTAssertEqual(composer.phase, .recording(cancelling: true))
        XCTAssertTrue(composer.isCancelling)

        composer.endHold(audio: audio)
        XCTAssertEqual(composer.phase, .idle)
        XCTAssertFalse(audio.isRecording)
        XCTAssertNil(audio.recording)
        XCTAssertFalse(audio.canSendRecording)
    }

    func test语音松手后先进入试听确认态再发送或丢弃() async {
        let driver = FakeChatAudioDriver(granted: true, duration: 3.2)
        let root = makeTempDirectory()
        defer { try? FileManager.default.removeItem(at: root) }

        let audio = MobileChatAudioModel(driver: driver, root: root)
        let composer = MobileChatVoiceComposer()

        composer.beginHold(audio: audio) { true }
        await yieldMainActor()
        composer.updateDrag(translationY: -12)
        XCTAssertFalse(composer.isCancelling)

        composer.endHold(audio: audio)
        XCTAssertEqual(composer.phase, .preview, "松手后必须进入试听确认态，绝不未经确认自动发送")
        XCTAssertTrue(audio.canSendRecording)

        var sentCount = 0
        await composer.sendPreview(send: {
            sentCount += 1
            _ = audio.takeRecording()
        }, audio: audio)

        XCTAssertEqual(sentCount, 1)
        XCTAssertEqual(composer.phase, .idle)
        XCTAssertNil(audio.recording)
    }

    func test不允许录音时不会自动开始录音() async {
        let driver = FakeChatAudioDriver(granted: true, duration: 1.5)
        let root = makeTempDirectory()
        defer { try? FileManager.default.removeItem(at: root) }

        let audio = MobileChatAudioModel(driver: driver, root: root)
        let composer = MobileChatVoiceComposer()

        composer.beginHold(audio: audio) { false }
        await yieldMainActor()
        XCTAssertEqual(composer.phase, .idle)
        XCTAssertFalse(audio.isRecording)
        XCTAssertEqual(driver.recordStartCount, 0)
    }

    // MARK: - 2. 15 秒保鲜窗口与隐藏暂停

    func test聊天十五秒保鲜窗口内复用超时静默刷新() throws {
        let context = try makeWorkspaceContext()
        let base = Date(timeIntervalSince1970: 10_000)

        XCTAssertEqual(context.freshnessAction(for: "chat.conversations", window: MobileFreshness.chatWindow, now: base), .load)
        context.markFresh("chat.conversations", now: base)
        XCTAssertEqual(
            context.freshnessAction(for: "chat.conversations", window: MobileFreshness.chatWindow, now: base.addingTimeInterval(14.9)),
            .reuse
        )
        XCTAssertEqual(
            context.freshnessAction(for: "chat.conversations", window: MobileFreshness.chatWindow, now: base.addingTimeInterval(15.1)),
            .refreshInBackground
        )
    }

    func test切离消息页时暂停前台实时通道与轮询() async {
        let repo = FakeChatRepository()
        let profileID = UUID()
        let recoveryRoot = makeTempDirectory()
        defer { try? FileManager.default.removeItem(at: recoveryRoot) }

        let model = MobileChatModel(
            realtimePollingIntervalNanoseconds: 60_000_000_000,
            interactionRecoveryRoot: recoveryRoot,
            notifications: MobileChatNotifications(driver: FakeChatNotificationDriver())
        )
        await model.activate(profileID: profileID, repository: repo, context: "ctx-\(profileID)")

        await model.setForegroundRealtimeActive(true)
        var started = 0
        for _ in 0..<200 {
            started = await repo.realtimeStartCount
            if started >= 1 { break }
            try? await Task.sleep(for: .milliseconds(10))
        }
        XCTAssertEqual(started, 1)
        XCTAssertTrue(model.isForegroundActive)

        await model.setForegroundRealtimeActive(false)
        let stopped = await repo.realtimeStopCount
        XCTAssertGreaterThanOrEqual(stopped, 1)
        XCTAssertFalse(model.isForegroundActive)
    }

    // MARK: - 3. 路线热切换不重置当前会话与草稿

    func test路线热切换保留已打开会话与草稿并切换仓库() async {
        let repoA = FakeChatRepository()
        let repoB = FakeChatRepository()
        let profileID = UUID()
        let recoveryRoot = makeTempDirectory()
        defer { try? FileManager.default.removeItem(at: recoveryRoot) }

        let model = MobileChatModel(
            realtimePollingIntervalNanoseconds: 60_000_000_000,
            interactionRecoveryRoot: recoveryRoot,
            notifications: MobileChatNotifications(driver: FakeChatNotificationDriver())
        )
        await model.activate(profileID: profileID, repository: repoA, context: "ctx-\(profileID)")
        let conv = try! XCTUnwrap(model.state.conversations.first)
        await model.selectConversation(conv)
        model.setDraft("draft-before-switch")
        await model.setForegroundRealtimeActive(true)
        await yieldMainActor(rounds: 4)

        model.rebindRepository(repoB)
        await yieldMainActor(rounds: 4)

        XCTAssertEqual(model.state.selectedConversationID, conv.id)
        XCTAssertEqual(model.state.selectedDraft, "draft-before-switch")
        let repoBStarts = await repoB.realtimeStartCount
        let repoAStops = await repoA.realtimeStopCount
        XCTAssertEqual(repoBStarts, 1)
        XCTAssertGreaterThanOrEqual(repoAStops, 1)

        await model.setForegroundRealtimeActive(false)
    }

    // MARK: - 4. 发送恢复防重复重发门禁

    func test未确认发送仅回读恢复绝不自动重发() async throws {
        let repo = FakeChatRepository()
        await repo.setUnverifiedSendMode(true)
        let recoveryRoot = makeTempDirectory()
        defer { try? FileManager.default.removeItem(at: recoveryRoot) }

        let store = MobileChatSendStore(root: recoveryRoot)
        let sendModel = MobileChatSendModel(context: "ctx-send", repository: repo, recovery: store)
        sendModel.updateAvailability(ChatAvailability(status: .available, supportedFeatures: [.textMessage]))

        let firstResult = await sendModel.send(conversationID: "100", text: "hello once")
        XCTAssertFalse(firstResult)
        let firstSendCount = await repo.sendCallCount
        XCTAssertEqual(firstSendCount, 1)

        // 相同文案处于未确认状态时禁止再次提交，防止重复消息。
        XCTAssertFalse(sendModel.canSend(conversationID: "100", text: "hello once"))

        let pendingEntry = try XCTUnwrap(sendModel.entries.first)
        XCTAssertEqual(pendingEntry.phase, .submitted)

        // 恢复操作必须走只读 recoverMessageSend，不得再次调用 sendMessageResult。
        let recovered = await sendModel.run(pendingEntry.id, sendPrepared: false)
        XCTAssertTrue(recovered)
        let finalSendCount = await repo.sendCallCount
        let recoverCount = await repo.recoverCallCount
        XCTAssertEqual(finalSendCount, 1, "已提交回执只允许回读，绝不能重放发送")
        XCTAssertEqual(recoverCount, 1)
    }

    // MARK: - 5. 通知路由负载解析与前台新消息触发

    func test本地通知负载正确解析聊天目标与非法输入() {
        let profileID = UUID()
        let parsed = MobileNotificationRouter.parse(userInfo: [
            MobileNotificationRouter.destinationKey: "chat",
            MobileNotificationRouter.profileIDKey: profileID.uuidString,
            MobileNotificationRouter.channelIDKey: 42
        ])
        XCTAssertEqual(parsed, .chat(profileID: profileID, channelID: 42))

        let missingProfile = MobileNotificationRouter.parse(userInfo: [
            MobileNotificationRouter.destinationKey: "chat",
            MobileNotificationRouter.channelIDKey: 42
        ])
        XCTAssertNil(missingProfile)

        let unknownDest = MobileNotificationRouter.parse(userInfo: [
            MobileNotificationRouter.destinationKey: "other",
            MobileNotificationRouter.profileIDKey: profileID.uuidString
        ])
        XCTAssertNil(unknownDest)
    }

    func test前台新消息通过通知驱动携带配置档与会话标识() async throws {
        let suite = "MobileChatTests.\(UUID().uuidString)"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }

        let driver = FakeChatNotificationDriver(authorizationStatus: .allowed)
        let baseDate = Date(timeIntervalSince1970: 20_000)
        let notifications = MobileChatNotifications(defaults: defaults, driver: driver, now: { baseDate })
        let profileID = UUID()
        notifications.configure(context: "ctx-notif", profileID: profileID)
        notifications.isForeground = true
        await notifications.refreshAuthorization()

        let repo = FakeChatRepository()
        let initialConversation = ChatConversation(
            id: "100", kind: .direct, title: "Bob", memberIDs: ["u1", "u2"],
            lastMessageSummary: "old", lastActivityAt: baseDate.addingTimeInterval(-10), unreadCount: 0
        )
        await notifications.processIncoming([initialConversation], repository: repo, suppressConversation: { _ in false })
        XCTAssertTrue(driver.addedNotices.isEmpty, "首次建立基线不误发历史通知")

        let incomingTime = baseDate.addingTimeInterval(30)
        await repo.setLatestIncomingMessage(ChatMessage(
            id: "m-new", conversationID: "100", senderID: "u2", senderDisplayName: "Bob",
            isFromCurrentUser: false, sentAt: incomingTime, text: "hi"
        ))
        let updatedConversation = ChatConversation(
            id: "100", kind: .direct, title: "Bob", memberIDs: ["u1", "u2"],
            lastMessageSummary: "hi", lastActivityAt: incomingTime, unreadCount: 1
        )
        await notifications.processIncoming([updatedConversation], repository: repo, suppressConversation: { _ in false })

        XCTAssertEqual(driver.addedNotices.count, 1)
        XCTAssertEqual(driver.addedNotices.first?.profileID, profileID)
        XCTAssertEqual(driver.addedNotices.first?.conversationID, "100")
        XCTAssertEqual(driver.addedNotices.first?.messageID, "m-new")
    }

    // MARK: - 6. 表情短码转换、纯短表情判定、5 分钟时间分组与会话类型角标

    func test表情短码转换与未收录短码保持原样() {
        XCTAssertEqual(MobileChatEmojiShortcodes.renderShortcodes(":smile:"), "😄")
        XCTAssertEqual(MobileChatEmojiShortcodes.renderShortcodes(":+1: :-1: :HEART:"), "👍 👎 ❤️")
        XCTAssertEqual(
            MobileChatEmojiShortcodes.renderShortcodes("Hi :wave: 12:30 :not_a_real_code: :tada:"),
            "Hi 👋 12:30 :not_a_real_code: 🎉"
        )
        XCTAssertEqual(MobileChatEmojiShortcodes.renderShortcodes("plain text"), "plain text")
    }

    func test一到三个纯表情气泡放大判定() {
        XCTAssertTrue(MobileChatEmojiShortcodes.isPureShortEmoji("😀"))
        XCTAssertTrue(MobileChatEmojiShortcodes.isPureShortEmoji("👍🎉"))
        XCTAssertTrue(MobileChatEmojiShortcodes.isPureShortEmoji("😀 😂 😍"))
        XCTAssertTrue(MobileChatEmojiShortcodes.isPureShortEmoji("❤️"))
        XCTAssertTrue(MobileChatEmojiShortcodes.isPureShortEmoji("👍🏻"))
        XCTAssertTrue(MobileChatEmojiShortcodes.isPureShortEmoji("👨‍👩‍👧"))
        XCTAssertTrue(
            MobileChatEmojiShortcodes.isPureShortEmoji(
                MobileChatEmojiShortcodes.renderShortcodes(":smile: :+1:")
            )
        )

        XCTAssertFalse(MobileChatEmojiShortcodes.isPureShortEmoji(""))
        XCTAssertFalse(MobileChatEmojiShortcodes.isPureShortEmoji("   "))
        XCTAssertFalse(MobileChatEmojiShortcodes.isPureShortEmoji("😀😂😍🥳"))
        XCTAssertFalse(MobileChatEmojiShortcodes.isPureShortEmoji("123"))
        XCTAssertFalse(MobileChatEmojiShortcodes.isPureShortEmoji("#"))
        XCTAssertFalse(MobileChatEmojiShortcodes.isPureShortEmoji("hello 😀"))
        XCTAssertFalse(MobileChatEmojiShortcodes.isPureShortEmoji(":smile:"))
    }

    func test五分钟消息时间分割线分组() {
        let base = Date(timeIntervalSince1970: 1_700_000_000)
        let messages = [
            ChatMessage(id: "m1", conversationID: "100", senderID: "u1", sentAt: base, text: "a"),
            ChatMessage(id: "m2", conversationID: "100", senderID: "u2", sentAt: base.addingTimeInterval(299), text: "b"),
            ChatMessage(id: "m3", conversationID: "100", senderID: "u1", sentAt: base.addingTimeInterval(599), text: "c"),
            ChatMessage(id: "m4", conversationID: "100", senderID: "u2", sentAt: base.addingTimeInterval(1_200), text: "d")
        ]

        XCTAssertTrue(MobileChatTimestampGrouping.shouldShowDivider(at: 0, in: messages))
        XCTAssertFalse(MobileChatTimestampGrouping.shouldShowDivider(at: 1, in: messages))
        XCTAssertTrue(MobileChatTimestampGrouping.shouldShowDivider(at: 2, in: messages))
        XCTAssertTrue(MobileChatTimestampGrouping.shouldShowDivider(at: 3, in: messages))
        XCTAssertFalse(MobileChatTimestampGrouping.shouldShowDivider(at: 4, in: messages))
    }

    func test会话类型角标正确区分私聊群组与机器人() {
        let direct = ChatConversation(id: "1", kind: .direct, title: "Alice", memberIDs: ["u1", "u2"])
        let group = ChatConversation(id: "2", kind: .group, title: "Design", memberIDs: ["u1", "u2", "u3"], memberCount: 3)
        let namedBot = ChatConversation(id: "3", kind: .direct, title: "Notify Bot", memberIDs: ["u1"])
        let soloGroupBot = ChatConversation(id: "4", kind: .group, title: "System Alert", memberIDs: ["u1"], memberCount: 1)

        XCTAssertEqual(MobileChatConversationBadgeKind.classify(direct), .direct)
        XCTAssertEqual(MobileChatConversationBadgeKind.classify(group), .group)
        XCTAssertEqual(MobileChatConversationBadgeKind.classify(namedBot), .bot)
        XCTAssertEqual(MobileChatConversationBadgeKind.classify(soloGroupBot), .bot)
    }

    // MARK: - Helpers

    private func makeTempDirectory() -> URL {
        let url = FileManager.default.temporaryDirectory.appendingPathComponent("MobileChatTests-\(UUID().uuidString)", isDirectory: true)
        try? FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
        return url
    }

    private func yieldMainActor(rounds: Int = 2) async {
        for _ in 0..<rounds {
            await Task.yield()
        }
    }

    private func makeWorkspaceContext() throws -> MobileWorkspaceContext {
        let profile = try NasProfile(displayName: "NAS", host: "nas.example.com", port: 5001, usernameHint: "alice")
        let workspace = MobileWorkspace(
            profile: profile,
            connection: profile,
            capabilities: CapabilitySet([:]),
            session: AuthSession(sid: "sid", synoToken: nil, did: nil, isPortalPort: false)
        )
        return try MobileWorkspaceContext(
            workspace: workspace,
            toasts: LSToastCenter(),
            network: MobileNetworkMonitor(),
            tasks: MobileTaskCenter(),
            session: nil
        )
    }
}

// MARK: - 测试替身

@MainActor
private final class FakeChatAudioDriver: MobileChatAudioDriving {
    let granted: Bool
    var recordedDuration: TimeInterval
    private(set) var recordStartCount = 0

    init(granted: Bool, duration: TimeInterval) {
        self.granted = granted
        self.recordedDuration = duration
    }

    func requestRecordPermission() async -> Bool { granted }

    func record(to url: URL, limit: TimeInterval, finished: @escaping @MainActor (Bool) -> Void) throws {
        recordStartCount += 1
        try Data("fake-aac".utf8).write(to: url)
    }

    func stopRecording() {}
    func play(_ url: URL, finished: @escaping @MainActor (Bool) -> Void) throws {}
    func pause() {}
    func resume() throws {}
    func stopPlayback() {}
}

@MainActor
private final class FakeChatNotificationDriver: MobileChatNotificationDriving {
    var onOpen: ((String, String, String) -> Void)?
    var shouldPresent: ((String) -> Bool)?
    let authorizationStatus: MobileChatNotificationAuthorization
    private(set) var addedNotices: [MobileChatNotice] = []

    init(authorizationStatus: MobileChatNotificationAuthorization = .denied) {
        self.authorizationStatus = authorizationStatus
    }

    func authorization() async -> MobileChatNotificationAuthorization { authorizationStatus }
    func requestAuthorization() async throws -> Bool { authorizationStatus == .allowed }
    func add(_ notice: MobileChatNotice) async throws { addedNotices.append(notice) }
    func remove(ids: [String]) async {}
    func removeReminders(scope: String, keepingIDs: Set<String>) async {}
    func removeAll(exceptScope: String?) async {}
}

private actor FakeChatRepository: ChatRepository {
    private(set) var realtimeStartCount = 0
    private(set) var realtimeStopCount = 0
    private(set) var sendCallCount = 0
    private(set) var recoverCallCount = 0
    private var unverifiedSendMode = false
    private var latestMessage = ChatMessage(
        id: "m1", conversationID: "100", senderID: "u1", senderDisplayName: "Alice",
        isFromCurrentUser: true, sentAt: Date(timeIntervalSince1970: 1_000), text: "hello"
    )

    func setUnverifiedSendMode(_ value: Bool) { unverifiedSendMode = value }
    func setLatestIncomingMessage(_ value: ChatMessage) { latestMessage = value }

    func availability() async -> ChatAvailability {
        ChatAvailability(status: .available, supportedFeatures: [.textMessage, .readSynchronization])
    }

    func listUsers() async throws -> [ChatUser] { [] }

    func listConversations() async throws -> [ChatConversation] {
        [
            ChatConversation(
                id: "100", kind: .direct, title: "Bob", memberIDs: ["u1", "u2"],
                lastMessageSummary: latestMessage.text, lastActivityAt: latestMessage.sentAt, unreadCount: 0
            )
        ]
    }

    func listConversationMembers(conversationID: String) async throws -> [ChatUser] { [] }
    func listPinnedMessages(conversationID: String) async throws -> [ChatMessage] { [] }
    func setMessagePinned(conversationID: String, messageID: String, isPinned: Bool, clientRequestID: UUID) async throws {}
    func openDirectConversation(userID: String, clientRequestID: UUID) async throws -> ChatConversation { throw CancellationError() }
    func createGroup(_ draft: ChatGroupDraft) async throws -> ChatConversation { throw CancellationError() }

    func listMessages(conversationID: String, before cursor: String?, limit: Int) async throws -> ChatMessagePage {
        ChatMessagePage(messages: [latestMessage], previousCursor: nil, hasMoreBefore: false)
    }

    func sendMessage(_ draft: ChatMessageDraft, progress: @escaping FileTransferProgress) async throws -> ChatMessage {
        throw CancellationError()
    }

    func sendMessageResult(
        _ draft: ChatMessageDraft,
        progress: @escaping FileTransferProgress,
        recordProgress: @escaping @Sendable (ChatMessageSendReceipt) async throws -> Void
    ) async throws -> ChatMessageSendOutcome {
        sendCallCount += 1
        var receipt = try ChatMessageSendReceipt(draft: draft, currentUserID: "u1")
        try await recordProgress(receipt)
        receipt.candidateMessageID = "srv-msg-1"
        try await recordProgress(receipt)
        if unverifiedSendMode {
            let result = try MutationResult(
                status: .submittedButUnverified,
                operation: "chatTextSend",
                submitted: true,
                requiresRefresh: true,
                counts: MutationResultCounts(succeeded: 0, failed: 0, unknown: 1),
                errorCategory: .network,
                diagnosticTag: "test.unverified"
            )
            return ChatMessageSendOutcome(
                result: result,
                conversationID: draft.conversationID,
                clientRequestID: draft.clientRequestID,
                confirmedMessage: nil
            )
        }
        let confirmed = ChatMessage(
            id: "srv-msg-1", clientRequestID: draft.clientRequestID,
            conversationID: draft.conversationID, senderID: "u1",
            isFromCurrentUser: true, sentAt: Date(), text: draft.text
        )
        let result = try MutationResult(
            status: .confirmedSuccess,
            operation: "chatTextSend",
            submitted: true,
            requiresRefresh: false,
            counts: MutationResultCounts(succeeded: 1, failed: 0, unknown: 0),
            errorCategory: nil,
            diagnosticTag: "test.ok"
        )
        return ChatMessageSendOutcome(
            result: result,
            conversationID: draft.conversationID,
            clientRequestID: draft.clientRequestID,
            confirmedMessage: confirmed
        )
    }

    func recoverMessageSend(
        _ receipt: ChatMessageSendReceipt,
        recordProgress: @escaping @Sendable (ChatMessageSendReceipt) async throws -> Void
    ) async throws -> ChatMessageSendOutcome {
        recoverCallCount += 1
        let confirmed = ChatMessage(
            id: receipt.candidateMessageID ?? "srv-msg-1",
            clientRequestID: receipt.clientRequestID,
            conversationID: receipt.conversationID,
            senderID: receipt.currentUserID,
            isFromCurrentUser: true,
            sentAt: Date(),
            text: "hello once"
        )
        let result = try MutationResult(
            status: .confirmedSuccess,
            operation: "chatTextSend",
            submitted: true,
            requiresRefresh: false,
            counts: MutationResultCounts(succeeded: 1, failed: 0, unknown: 0),
            errorCategory: nil,
            diagnosticTag: "test.recovered"
        )
        return ChatMessageSendOutcome(
            result: result,
            conversationID: receipt.conversationID,
            clientRequestID: receipt.clientRequestID,
            confirmedMessage: confirmed
        )
    }

    func deleteMessage(conversationID: String, messageID: String, clientRequestID: UUID) async throws {}
    func closeConversation(conversationID: String, clientRequestID: UUID) async throws {}
    func forwardMessage(messageID: String, toConversationIDs: [String], clientRequestID: UUID) async throws {}
    func setReminder(messageID: String, remindAt: Date, clientRequestID: UUID) async throws -> ChatReminder { throw CancellationError() }
    func listReminders(conversationID: String) async throws -> [ChatReminder] { [] }
    func deleteReminder(messageID: String, conversationID: String, clientRequestID: UUID) async throws {}
    func loadAttachmentThumbnail(messageID: String, size: ChatAttachmentThumbnailSize) async throws -> Data { Data() }
    func downloadAttachment(messageID: String, to destinationURL: URL, progress: @escaping FileTransferProgress) async throws {}
    func listScheduledMessages(conversationID: String) async throws -> [ChatScheduledMessage] { [] }
    func createScheduledMessage(conversationID: String, text: String, sendAt: Date, clientRequestID: UUID) async throws -> ChatScheduledMessage { throw CancellationError() }
    func deleteScheduledMessage(id: String, conversationID: String, clientRequestID: UUID) async throws {}
    func createPoll(_ draft: ChatPollDraft) async throws -> ChatMessage { throw CancellationError() }

    func realtimeEvents() async -> AsyncStream<ChatRealtimeEvent> {
        AsyncStream { continuation in
            continuation.yield(.connected)
            continuation.onTermination = { _ in }
        }
    }

    func startRealtime() async { realtimeStartCount += 1 }
    func stopRealtime() async { realtimeStopCount += 1 }
}
