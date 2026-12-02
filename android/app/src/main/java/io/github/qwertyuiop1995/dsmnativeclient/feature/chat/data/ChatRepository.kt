package io.github.qwertyuiop1995.dsmnativeclient.feature.chat.data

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

    suspend fun listChannels(): List<ChatChannel> {
        val cap = requireCap("SYNO.Chat.Channel")
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 5,
        )
        return data.arrayValue("channels").mapNotNull { (it as? JsonObject)?.toChannel() }
            .sortedByDescending { it.lastPostAt }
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
                    put("is_thread", "true")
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
                parameters = mapOf(
                    "channel_id" to cap.encodeParameter(channelId),
                    "post_id" to cap.encodeParameter(postId),
                ),
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun forwardMessage(postId: String, targetChannelIds: List<String>): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Chat.Post", 5)
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "forward", preferredVersion = 5, oneShot = true,
                parameters = mapOf(
                    "post_id" to cap.encodeParameter(postId),
                    "channel_ids" to json.encodeToString(targetChannelIds),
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
            if (memberUserIds.isNotEmpty()) {
                runCatching {
                    workspace.api.call(
                        workspace.resolvedProfile, workspace.session, cap, "invite", preferredVersion = 1, oneShot = true,
                        parameters = mapOf(
                            "channel_id" to cap.encodeParameter(channelId),
                            "user_ids" to json.encodeToString(memberUserIds),
                            "channel_key_encs" to json.encodeToString(memberUserIds.map { "" }),
                        ),
                    )
                }
            }
            MutationResult.ConfirmedSuccess(channelId)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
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
            return ChatChannel(
                channelId = id,
                name = string("name").orEmpty(),
                purpose = string("purpose").orEmpty(),
                type = string("type") ?: "channel",
                encrypted = this["encrypted"]?.jsonPrimitive?.booleanOrNull == true,
                unreadCount = int("unread") ?: 0,
                lastPostAt = long("last_post_at") ?: 0L,
                totalMemberCount = int("total_member_count") ?: 0,
            )
        }

        fun JsonObject.toPost(fallbackChannelId: String): ChatPost? {
            val id = string("post_id") ?: return null
            val fileProps = objectValue("file_props")
            return ChatPost(
                postId = id,
                channelId = string("channel_id") ?: fallbackChannelId,
                creatorId = int("creator_id") ?: 0,
                message = string("message").orEmpty(),
                type = string("type") ?: "normal",
                createAt = long("create_at") ?: 0L,
                editAt = long("edit_at"),
                isSticky = this["is_sticky"]?.jsonPrimitive?.booleanOrNull == true,
                commentCount = int("comment_count") ?: 0,
                threadId = string("thread_id")?.takeIf { it != "0" && it.isNotBlank() },
                fileName = fileProps?.string("name"),
            )
        }
    }
}
