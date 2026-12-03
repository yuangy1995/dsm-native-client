package io.github.qwertyuiop1995.dsmnativeclient.core.notifications

import android.content.Context
import io.github.qwertyuiop1995.dsmnativeclient.core.model.WorkspaceSection
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.data.ChatRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.model.ChatChannel
import java.util.concurrent.ConcurrentHashMap

internal data class ChatChannelSnapshot(
    val lastPostAt: Long,
    val unreadCount: Int,
)

/**
 * 轻量级消息新动态检测器：
 * - 首次拉取只建立基线，不重复打扰历史未读；
 * - 后续轮询发现某频道未读数增长或产生更新消息时，在状态栏弹出新消息提醒；
 * - 若用户当前正在前台查看该 NAS 的消息页，自动静默避免重复打扰。
 */
class ChatNotificationWatcher {
    private val initializedProfiles = ConcurrentHashMap.newKeySet<String>()
    private val snapshots = ConcurrentHashMap<String, ChatChannelSnapshot>()

    suspend fun pollWorkspace(
        context: Context,
        workspace: ConnectedWorkspace,
        suppressNotification: Boolean,
    ) {
        if (!workspace.isModuleAllowed(WorkspaceSection.CHAT)) return
        val channels = runCatching { ChatRepository(workspace).listChannels() }.getOrNull() ?: return
        val incoming = detectNewMessages(
            profileId = workspace.profile.id,
            channels = channels,
        )
        if (suppressNotification || incoming.isEmpty()) return
        incoming.forEach { event ->
            AppNotificationCenter.notifyNewChatMessage(
                context = context,
                profileId = workspace.profile.id,
                profileName = workspace.profile.name,
                channelId = event.channel.channelId,
                channelName = event.channel.name,
                unreadDelta = event.unreadDelta,
                summary = event.channel.lastMessageSummary,
            )
        }
    }

    internal data class IncomingChannelEvent(
        val channel: ChatChannel,
        val unreadDelta: Int,
    )

    internal fun detectNewMessages(
        profileId: String,
        channels: List<ChatChannel>,
    ): List<IncomingChannelEvent> {
        val isBaseline = initializedProfiles.add(profileId)
        val events = mutableListOf<IncomingChannelEvent>()
        channels.forEach { channel ->
            val key = "$profileId:${channel.channelId}"
            val current = ChatChannelSnapshot(
                lastPostAt = channel.lastPostAt,
                unreadCount = channel.unreadCount,
            )
            val previous = snapshots.put(key, current)
            if (!isBaseline && channel.unreadCount > 0) {
                val delta = when {
                    previous == null -> channel.unreadCount
                    channel.unreadCount > previous.unreadCount -> channel.unreadCount - previous.unreadCount
                    channel.lastPostAt > previous.lastPostAt -> 1
                    else -> 0
                }
                if (delta > 0) {
                    events += IncomingChannelEvent(channel = channel, unreadDelta = delta)
                }
            }
        }
        return events
    }

    fun clearProfile(profileId: String) {
        initializedProfiles.remove(profileId)
        val prefix = "$profileId:"
        snapshots.keys.removeIf { it.startsWith(prefix) }
    }
}
