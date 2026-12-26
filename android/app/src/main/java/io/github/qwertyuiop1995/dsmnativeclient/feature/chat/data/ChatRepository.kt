package io.github.qwertyuiop1995.dsmnativeclient.feature.chat.data

import io.github.qwertyuiop1995.dsmnativeclient.core.media.DsmVideoStreamSpec
import io.github.qwertyuiop1995.dsmnativeclient.core.model.MutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.model.toMutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.domain.ApiCapability
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmErrorKind
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.model.*
import io.github.qwertyuiop1995.dsmnativeclient.network.arrayValue
import io.github.qwertyuiop1995.dsmnativeclient.network.encodeParameter
import io.github.qwertyuiop1995.dsmnativeclient.network.int
import io.github.qwertyuiop1995.dsmnativeclient.network.long
import io.github.qwertyuiop1995.dsmnativeclient.network.objectValue
import io.github.qwertyuiop1995.dsmnativeclient.network.string
import java.io.InputStream
import java.io.OutputStream
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.jsonPrimitive
import okhttp3.Request
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import okio.ByteString

/**
 * Synology Chat 仓储与前台实时事件客户端，严格遵循 docs/api/reference/chat.md。
 */
class ChatRepository(
    private val workspace: ConnectedWorkspace,
) {
    private val json = Json { ignoreUnknownKeys = true }

    private fun requireCap(name: String, requiredVersion: Int? = null): ApiCapability {
        val cap = workspace.capability(name)
            ?: throw DsmFailure(102, "Synology Chat is unavailable", "Install or enable Synology Chat.", kind = DsmErrorKind.FEATURE_UNSUPPORTED)
        if (requiredVersion != null && requiredVersion !in cap.minVersion..cap.maxVersion) {
            throw DsmFailure(104, "Version unsupported", "Update Synology Chat.", kind = DsmErrorKind.PACKAGE_VERSION_UNSUPPORTED)
        }
        return cap
    }

    suspend fun listUsers(): List<ChatUser> {
        val cap = requireCap("SYNO.Chat.User")
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 2,
        )
        return data.arrayValue("users").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            ChatUser(
                userId = obj.int("user_id") ?: return@mapNotNull null,
                username = obj.string("username").orEmpty(),
                nickname = obj.string("nickname").orEmpty(),
                deleted = obj["deleted"]?.jsonPrimitive?.booleanOrNull == true,
            )
        }
    }

    suspend fun listChannels(knownUsers: Map<Int, ChatUser> = emptyMap()): List<ChatChannel> {
        val cap = requireCap("SYNO.Chat.Channel")
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 5,
        )
        val usersById = if (knownUsers.isNotEmpty()) {
            knownUsers
        } else {
            runCatching { listUsers().associateBy { it.userId } }.getOrDefault(emptyMap())
        }
        val currentUserId = usersById.values
            .firstOrNull { it.username.equals(workspace.profile.username, ignoreCase = true) }
            ?.userId
        val memberCap = workspace.capability("SYNO.Chat.Channel.Member")
        return data.arrayValue("channels").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            val raw = obj.toChannel() ?: return@mapNotNull null
            var resolvedMembers = raw.memberIds
            if (raw.name.isBlank() && resolvedMembers.isEmpty() && memberCap != null) {
                resolvedMembers = runCatching {
                    val mData = workspace.api.call(
                        workspace.resolvedProfile, workspace.session, memberCap, "get", preferredVersion = 1,
                        parameters = mapOf("channel_id" to memberCap.encodeParameter(raw.channelId)),
                    )
                    mData.arrayValue("user_ids").mapNotNull { it.jsonPrimitive.content.toIntOrNull() }
                }.getOrDefault(emptyList())
            }
            val resolvedName = if (raw.name.isNotBlank() && !raw.isDirect) {
                raw.name
            } else {
                val others = resolvedMembers.filter { it != currentUserId }
                val visible = others.ifEmpty { resolvedMembers }
                visible.mapNotNull { usersById[it]?.displayName?.takeIf(String::isNotBlank) }
                    .joinToString("、")
                    .ifBlank { raw.name }
            }
            raw.copy(name = resolvedName, memberIds = resolvedMembers)
        }.sortedByDescending { it.lastPostAt }
    }

    suspend fun getAdminPolicy(): ChatAdminPolicy {
        val cap = requireCap("SYNO.Chat.Admin.Setting", 3)
        val data = workspace.api.call(workspace.resolvedProfile, workspace.session, cap, "get", preferredVersion = 3)
        return ChatAdminPolicy(
            allowEditMessage = data["allow_edit_message"]?.jsonPrimitive?.booleanOrNull != false,
            editWindowMinutes = data.int("allow_edit_message_time_within_min") ?: 0,
            fileSizeLimitBytes = (data.long("file_size_limit") ?: 32L) * 1024L * 1024L,
        )
    }

    /** v5 使用 prev_count / next_count / post_id 分页，忽略 offset/limit。 */
    suspend fun listPosts(
        channelId: String,
        threadId: String = "0",
        prevCount: Int = 40,
        nextCount: Int = 0,
        anchorPostId: String? = null,
    ): List<ChatPost> {
        val cap = requireCap("SYNO.Chat.Post", 5)
        val params = buildMap {
            put("channel_id", cap.encodeParameter(channelId))
            put("thread_id", cap.encodeParameter(threadId))
            put("prev_count", prevCount.toString())
            put("next_count", nextCount.toString())
            anchorPostId?.let { put("post_id", cap.encodeParameter(it)) }
        }
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 5, parameters = params,
        )
        return data.arrayValue("posts").mapNotNull { (it as? JsonObject)?.toPost(channelId) }
            .sortedBy { it.createAt }
    }

    suspend fun searchPosts(channelId: String, keyword: String): List<ChatPost> {
        val cap = requireCap("SYNO.Chat.Post", 5)
        val channelNum = channelId.toIntOrNull()
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "search", preferredVersion = 5,
            parameters = buildMap {
                put("keyword", cap.encodeParameter(keyword))
                if (channelNum != null) put("in", json.encodeToString(listOf(channelNum)))
                put("offset", "0")
                put("limit", "50")
            },
        )
        return data.arrayValue("search_results").mapNotNull { (it as? JsonObject)?.toPost(channelId) }
    }

    suspend fun sendMessage(channelId: String, message: String, threadId: String? = null): MutationResult<String> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Chat.Post", 5)
            submitted = true
            val params = buildMap {
                put("channel_id", cap.encodeParameter(channelId))
                put("message", cap.encodeParameter(message))
                if (threadId != null) {
                    put("type", cap.encodeParameter("normal"))
                    put("is_thread", "false")
                    put("thread_id", cap.encodeParameter(threadId))
                }
            }
            val data = workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "create", preferredVersion = 5, oneShot = true, parameters = params,
            )
            val postId = data.string("post_id") ?: data.objectValue("post")?.string("post_id")
                ?: return MutationResult.SubmittedButUnverified(
                    DsmFailure(null, "Message receipt missing", "Refresh the conversation.", kind = DsmErrorKind.CHANGE_NOT_CONFIRMED),
                )
            MutationResult.ConfirmedSuccess(postId)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun sendAttachment(
        channelId: String,
        message: String,
        filename: String,
        contentType: String?,
        contentLength: Long,
        openInputStream: () -> InputStream,
        onProgress: (Long, Long) -> Unit = { _, _ -> },
    ): MutationResult<String> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Chat.Post", 5)
            submitted = true
            val data = workspace.api.uploadMultipart(
                profile = workspace.resolvedProfile,
                session = workspace.session,
                capability = cap,
                version = 5,
                method = "create",
                formFields = mapOf(
                    "channel_id" to cap.encodeParameter(channelId),
                    "type" to cap.encodeParameter("file"),
                    "message" to cap.encodeParameter(message),
                    "is_thread" to "false",
                ),
                filePartName = "file",
                filename = filename,
                contentType = contentType,
                contentLength = contentLength,
                openInputStream = openInputStream,
                onProgress = onProgress,
            )
            val postId = data.string("post_id") ?: data.objectValue("post")?.string("post_id")
                ?: return MutationResult.SubmittedButUnverified(
                    DsmFailure(null, "Attachment receipt missing", "Refresh the conversation.", kind = DsmErrorKind.CHANGE_NOT_CONFIRMED),
                )
            MutationResult.ConfirmedSuccess(postId)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun editMessage(channelId: String, postId: String, newMessage: String): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Chat.Post", 8)
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "set", preferredVersion = 8, oneShot = true,
                parameters = mapOf(
                    "channel_id" to cap.encodeParameter(channelId),
                    "post_id" to cap.encodeParameter(postId),
                    "message" to cap.encodeParameter(newMessage),
                ),
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun deleteMessage(postId: String): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Chat.Post", 5)
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "delete", preferredVersion = 5, oneShot = true,
                parameters = mapOf("post_id" to cap.encodeParameter(postId)),
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun setPin(channelId: String, postId: String, pin: Boolean): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Chat.Post", 5)
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap,
                method = if (pin) "pin" else "unpin",
                preferredVersion = 5,
                oneShot = true,
                parameters = mapOf("post_id" to cap.encodeParameter(postId)),
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun forwardMessage(postId: String, targetChannelIds: List<String>): MutationResult<Unit> {
        val numericChannelIds = targetChannelIds.mapNotNull { it.trim().toIntOrNull() }
        if (targetChannelIds.isEmpty() || numericChannelIds.size != targetChannelIds.size) {
            return MutationResult.ConfirmedFailure(
                DsmFailure(null, "Invalid target channels", "Select valid channels and try again.", kind = DsmErrorKind.INVALID_RESPONSE),
            )
        }
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Chat.Post", 5)
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "forward", preferredVersion = 5, oneShot = true,
                parameters = mapOf(
                    "post_id" to cap.encodeParameter(postId),
                    "channel_ids" to json.encodeToString(numericChannelIds),
                ),
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun markViewed(channelId: String, lastViewAt: Long): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Chat.Channel", 2)
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "view", preferredVersion = 2,
                parameters = mapOf(
                    "channel_id" to cap.encodeParameter(channelId),
                    "last_view_at" to lastViewAt.toString(),
                ),
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun closeChannel(channelId: String): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Chat.Channel", 5)
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "close", preferredVersion = 5, oneShot = true,
                parameters = mapOf("channel_id" to cap.encodeParameter(channelId)),
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun startDirectConversation(
        targetUserId: Int,
        existingChannels: List<ChatChannel> = emptyList(),
    ): MutationResult<String> {
        val existing = existingChannels.firstOrNull { ch ->
            ch.isDirect && targetUserId in ch.memberIds
        }
        if (existing != null) {
            return MutationResult.ConfirmedSuccess(existing.channelId)
        }
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Chat.Channel.Anonymous")
            val version = minOf(2, cap.maxVersion).coerceAtLeast(cap.minVersion)
            submitted = true
            val created = workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "initiate",
                preferredVersion = version,
                oneShot = true,
                parameters = mapOf(
                    "user_ids" to json.encodeToString(listOf(targetUserId.toString())),
                    "encrypted" to "false",
                    "channel_key_encs" to "[]",
                ),
            )
            val directId = created.string("channel_id")
                ?: created.objectValue("channel")?.string("channel_id")
                ?: runCatching {
                    listChannels().firstOrNull { it.isDirect && targetUserId in it.memberIds }?.channelId
                }.getOrNull()
                ?: return MutationResult.SubmittedButUnverified(
                    DsmFailure(null, "Direct chat unverified", "Refresh conversations.", kind = DsmErrorKind.CHANGE_NOT_CONFIRMED),
                )
            MutationResult.ConfirmedSuccess(directId)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun createPrivateGroup(name: String, memberUserIds: List<String>): MutationResult<String> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Chat.Channel.Named", 1)
            submitted = true
            val created = workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "create", preferredVersion = 1, oneShot = true,
                parameters = mapOf("name" to cap.encodeParameter(name), "type" to cap.encodeParameter("private")),
            )
            val channelId = created.string("channel_id") ?: created.objectValue("channel")?.string("channel_id")
                ?: return MutationResult.SubmittedButUnverified(
                    DsmFailure(null, "Group creation unverified", "Refresh conversations.", kind = DsmErrorKind.CHANGE_NOT_CONFIRMED),
                )
            // 与 macOS 端一致：创建后先确保创建者已加入（117 表示已在群内），再邀请成员。
            runCatching {
                workspace.api.call(
                    workspace.resolvedProfile, workspace.session, cap, "join", preferredVersion = 1, oneShot = true,
                    parameters = mapOf("channel_id" to cap.encodeParameter(channelId)),
                )
            }
            if (memberUserIds.isNotEmpty()) {
                runCatching {
                    workspace.api.call(
                        workspace.resolvedProfile, workspace.session, cap, "invite", preferredVersion = 1, oneShot = true,
                        parameters = mapOf(
                            "channel_id" to cap.encodeParameter(channelId),
                            "user_ids" to json.encodeToString(memberUserIds),
                            "channel_key_encs" to "[]",
                        ),
                    )
                }
            }
            MutationResult.ConfirmedSuccess(channelId)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun loadAttachmentThumbnail(postId: String, size: String = "lg"): ByteArray? {
        val cap = workspace.capability("SYNO.Chat.Post.File") ?: return null
        val version = minOf(2, cap.maxVersion).coerceAtLeast(cap.minVersion)
        return runCatching {
            workspace.api.readBinary(
                profile = workspace.resolvedProfile,
                session = workspace.session,
                capability = cap,
                preferredVersion = version,
                method = "thumbnail",
                parameters = mapOf(
                    "post_id" to cap.encodeParameter(postId),
                    "type" to cap.encodeParameter(size),
                ),
                maximumBytes = 8L * 1024L * 1024L,
            )
        }.getOrNull()
    }

    suspend fun loadAttachmentBytes(postId: String, maxBytes: Long = 24L * 1024L * 1024L): ByteArray {
        val cap = requireCap("SYNO.Chat.Post.File")
        val version = minOf(2, cap.maxVersion).coerceAtLeast(cap.minVersion)
        return workspace.api.readBinary(
            profile = workspace.resolvedProfile,
            session = workspace.session,
            capability = cap,
            preferredVersion = version,
            method = "get",
            parameters = mapOf("post_id" to cap.encodeParameter(postId)),
            maximumBytes = maxBytes,
        )
    }

    suspend fun downloadAttachmentToOutput(
        postId: String,
        output: OutputStream,
        expectedBytes: Long? = null,
        onProgress: (Long, Long?) -> Unit = { _, _ -> },
    ): Long {
        val cap = requireCap("SYNO.Chat.Post.File")
        val version = minOf(2, cap.maxVersion).coerceAtLeast(cap.minVersion)
        return workspace.api.downloadBinaryToOutput(
            profile = workspace.resolvedProfile,
            session = workspace.session,
            capability = cap,
            preferredVersion = version,
            method = "get",
            parameters = mapOf("post_id" to cap.encodeParameter(postId)),
            output = output,
            expectedBytes = expectedBytes,
            onProgress = onProgress,
        )
    }

    fun videoStreamSpec(postId: String, expectedBytes: Long? = null): DsmVideoStreamSpec? {
        val cap = workspace.capability("SYNO.Chat.Post.File") ?: return null
        val version = minOf(2, cap.maxVersion).coerceAtLeast(cap.minVersion)
        return DsmVideoStreamSpec(
            capability = cap,
            preferredVersion = version,
            method = "get",
            parameters = mapOf("post_id" to cap.encodeParameter(postId)),
            expectedTotalBytes = expectedBytes,
            preferLocalTempFile = true,
        )
    }

    /** 前台实时通道：仅触发 HTTP 回读，单帧上限 1 MiB，凭据仅放 Header。 */
    fun openRealtime(onSyncNeeded: () -> Unit): WebSocket {
        val baseUrl = workspace.api.endpoint(workspace.resolvedProfile)
            .replaceFirst("https://", "wss://")
        val request = Request.Builder()
            .url("$baseUrl/sc/socket.io/?EIO=4&transport=websocket")
            .header("Cookie", "id=${workspace.session.sid}")
            .apply {
                workspace.session.synoToken?.takeIf(String::isNotBlank)?.let { header("X-SYNO-TOKEN", it) }
            }
            .build()
        return workspace.api.openWebSocket(
            request,
            object : WebSocketListener() {
                override fun onMessage(webSocket: WebSocket, text: String) {
                    if (text.toByteArray(Charsets.UTF_8).size > MAX_REALTIME_FRAME_BYTES) {
                        webSocket.close(1009, "Frame too large")
                        return
                    }
                    when {
                        text == "2" -> webSocket.send("3")
                        text.startsWith("0") -> webSocket.send("40")
                        text.startsWith("42") -> onSyncNeeded()
                    }
                }

                override fun onMessage(webSocket: WebSocket, bytes: ByteString) {
                    if (bytes.size > MAX_REALTIME_FRAME_BYTES) {
                        webSocket.close(1009, "Frame too large")
                    }
                }
            },
        )
    }

    internal companion object {
        const val MAX_REALTIME_FRAME_BYTES = 1_048_576

        fun JsonObject.toChannel(): ChatChannel? {
            val id = string("channel_id") ?: return null
            val rawMembers = arrayValue("members").ifEmpty { arrayValue("member_ids") }
            val memberIds = rawMembers.mapNotNull { el ->
                (el as? JsonObject)?.let { it.int("user_id") ?: it.int("member_id") ?: it.int("id") }
                    ?: runCatching { el.jsonPrimitive.content.toIntOrNull() }.getOrNull()
            }
            val lastPost = objectValue("last_post")
            val summary = lastPost?.string("message")
                ?: string("last_message")
                ?: string("last_post_message")
                ?: ""
            val lastAt = lastPost?.long("create_at") ?: long("last_post_at") ?: long("update_at") ?: 0L
            return ChatChannel(
                channelId = id,
                name = string("name").orEmpty(),
                purpose = string("purpose").orEmpty(),
                type = string("type") ?: "channel",
                encrypted = this["encrypted"]?.jsonPrimitive?.booleanOrNull == true,
                unreadCount = int("unread") ?: int("unread_count") ?: 0,
                lastPostAt = lastAt,
                totalMemberCount = int("total_member_count") ?: int("member_count") ?: memberIds.size,
                memberIds = memberIds,
                lastMessageSummary = summary,
            )
        }

        private val lenientJson = Json { ignoreUnknownKeys = true }

        private val IMAGE_EXTENSIONS = setOf("jpg", "jpeg", "jfif", "png", "gif", "heic", "heif", "webp", "tif", "tiff", "bmp")
        private val VIDEO_EXTENSIONS = setOf("mov", "mp4", "m4v", "avi", "mkv", "3gp", "webm")
        private val AUDIO_EXTENSIONS = setOf("aac", "mp3", "m4a", "wav", "aiff", "aif", "caf", "flac", "ogg")

        fun resolveAttachmentKind(
            fileName: String,
            mediaType: String? = null,
            extensionName: String? = null,
        ): ChatAttachmentKind {
            val mime = mediaType?.trim()?.lowercase().orEmpty()
            val ext = extensionName?.trim()?.lowercase()?.takeIf(String::isNotBlank)
                ?: fileName.substringAfterLast('.', "").lowercase()
            return when {
                mime.startsWith("image/") || ext in IMAGE_EXTENSIONS -> ChatAttachmentKind.IMAGE
                mime.startsWith("video/") || ext in VIDEO_EXTENSIONS -> ChatAttachmentKind.VIDEO
                mime.startsWith("audio/") || ext in AUDIO_EXTENSIONS -> ChatAttachmentKind.AUDIO
                else -> ChatAttachmentKind.FILE
            }
        }

        private fun JsonObject.parseFilePropsObject(): JsonObject? {
            objectValue("file_props")?.let { return it }
            val encoded = string("file_props")?.takeIf(String::isNotBlank) ?: return null
            return runCatching { lenientJson.parseToJsonElement(encoded) as? JsonObject }.getOrNull()
        }

        fun JsonObject.toPost(fallbackChannelId: String): ChatPost? {
            val id = string("post_id") ?: string("id") ?: return null
            val deleteAt = long("delete_at") ?: 0L
            if (deleteAt > 0L || this["deleted"]?.jsonPrimitive?.booleanOrNull == true) {
                return null
            }
            val postType = string("type") ?: string("post_type") ?: "normal"
            val fileProps = parseFilePropsObject()
            val firstFileObj = arrayValue("files").firstOrNull() as? JsonObject
            val attachmentObjects = arrayValue("attachments").mapNotNull { it as? JsonObject }
            val fileLikeAttachment = attachmentObjects.firstOrNull { att ->
                att.string("file_name") != null ||
                    att.string("filename") != null ||
                    att.string("file_id") != null ||
                    att.long("size") != null
            }
            val sourceFileObj = fileProps
                ?: firstFileObj
                ?: fileLikeAttachment
                ?: if (postType.lowercase() in setOf("file", "image", "video")) this else null
            val fileName = sourceFileObj?.let { obj ->
                obj.string("name")?.takeIf(String::isNotBlank)
                    ?: obj.string("file_name")?.takeIf(String::isNotBlank)
                    ?: obj.string("filename")?.takeIf(String::isNotBlank)
            } ?: string("file_name")?.takeIf(String::isNotBlank)
                ?: string("filename")?.takeIf(String::isNotBlank)
            val fileMediaType = sourceFileObj?.let { obj ->
                obj.string("content_type")?.takeIf(String::isNotBlank)
                    ?: obj.string("mime_type")?.takeIf(String::isNotBlank)
                    ?: obj.string("media_type")?.takeIf(String::isNotBlank)
            }
            val fileExtension = sourceFileObj?.let { obj ->
                obj.string("extension")?.takeIf(String::isNotBlank)
                    ?: obj.string("type")?.takeIf { it.isNotBlank() && it.length <= 8 && !it.equals("file", true) }
            }
            val fileSizeBytes = sourceFileObj?.let { obj ->
                obj.long("size") ?: obj.long("file_size") ?: obj.long("bytes")
            }
            val hasThumbnail = sourceFileObj?.let { obj ->
                obj["has_thumbnail"]?.jsonPrimitive?.booleanOrNull
                    ?: obj["thumbnail_available"]?.jsonPrimitive?.booleanOrNull
            } == true
            val attachmentKind = fileName?.let { resolveAttachmentKind(it, fileMediaType, fileExtension) }

            val rawMessage = (string("message") ?: string("text") ?: string("content")).orEmpty()
            val attachmentFallback = if (rawMessage.isBlank() && fileName.isNullOrBlank()) {
                attachmentObjects.mapNotNull { att ->
                    listOfNotNull(
                        att.string("title")?.takeIf(String::isNotBlank),
                        att.string("text")?.takeIf(String::isNotBlank),
                        att.string("fallback")?.takeIf(String::isNotBlank),
                    ).distinct().joinToString("\n").takeIf(String::isNotBlank)
                }.joinToString("\n")
            } else {
                ""
            }
            val resolvedMessage = rawMessage.ifBlank { attachmentFallback }
            val isEncrypted = this["encrypted"]?.jsonPrimitive?.booleanOrNull == true ||
                this["is_encrypted"]?.jsonPrimitive?.booleanOrNull == true
            val hasPoll = objectValue("poll") != null || objectValue("vote") != null
            val hasVisibleText = resolvedMessage.isNotBlank()
            val hasAttachment = !fileName.isNullOrBlank()

            // 与 macOS 端对齐：过滤服务端返回且无正文、无附件、无投票且未加密的辅助记录，避免生成空白占位气泡。
            if (!hasVisibleText && !hasAttachment && !hasPoll && !isEncrypted) {
                return null
            }

            val createAt = long("create_at") ?: 0L
            val editAt = long("edit_at") ?: long("update_at")?.takeIf { it > createAt }
            return ChatPost(
                postId = id,
                channelId = string("channel_id") ?: fallbackChannelId,
                creatorId = int("creator_id") ?: 0,
                message = resolvedMessage,
                type = postType,
                createAt = createAt,
                editAt = editAt,
                isSticky = this["is_sticky"]?.jsonPrimitive?.booleanOrNull == true,
                commentCount = int("comment_count") ?: 0,
                threadId = string("thread_id")?.takeIf { it != "0" && it.isNotBlank() },
                fileName = fileName,
                fileMediaType = fileMediaType,
                fileSizeBytes = fileSizeBytes,
                hasThumbnail = hasThumbnail,
                attachmentKind = attachmentKind,
                encrypted = isEncrypted,
            )
        }
    }
}
