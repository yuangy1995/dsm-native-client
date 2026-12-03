package io.github.qwertyuiop1995.dsmnativeclient.core.notifications

import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.model.ChatChannel
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class ChatNotificationWatcherTest {
    @Test
    fun `first poll establishes baseline without firing stale unread notifications`() {
        val watcher = ChatNotificationWatcher()
        val initial = listOf(
            ChatChannel(channelId = "1", name = "General", unreadCount = 3, lastPostAt = 1000L, lastMessageSummary = "old"),
        )
        val firstEvents = watcher.detectNewMessages("nas-1", initial)
        assertTrue(firstEvents.isEmpty())

        // 无新增未读时不重复提醒
        val secondEvents = watcher.detectNewMessages("nas-1", initial)
        assertTrue(secondEvents.isEmpty())

        // 未读数增加时仅上报新增增量
        val updated = listOf(
            ChatChannel(channelId = "1", name = "General", unreadCount = 5, lastPostAt = 2000L, lastMessageSummary = "hello"),
        )
        val thirdEvents = watcher.detectNewMessages("nas-1", updated)
        assertEquals(1, thirdEvents.size)
        assertEquals(2, thirdEvents.first().unreadDelta)
        assertEquals("hello", thirdEvents.first().channel.lastMessageSummary)
    }

    @Test
    fun `detects newly created unread channel and clears state on profile disconnect`() {
        val watcher = ChatNotificationWatcher()
        watcher.detectNewMessages(
            "nas-1",
            listOf(ChatChannel(channelId = "1", name = "General", unreadCount = 0, lastPostAt = 1000L)),
        )

        val newChannelEvents = watcher.detectNewMessages(
            "nas-1",
            listOf(
                ChatChannel(channelId = "1", name = "General", unreadCount = 0, lastPostAt = 1000L),
                ChatChannel(channelId = "2", name = "Alice", unreadCount = 1, lastPostAt = 1500L, lastMessageSummary = "ping"),
            ),
        )
        assertEquals(1, newChannelEvents.size)
        assertEquals("2", newChannelEvents.first().channel.channelId)
        assertEquals(1, newChannelEvents.first().unreadDelta)

        watcher.clearProfile("nas-1")
        // 清理后再次初始化重新作为基线，不补弹旧消息
        assertTrue(
            watcher.detectNewMessages(
                "nas-1",
                listOf(ChatChannel(channelId = "2", name = "Alice", unreadCount = 1, lastPostAt = 1500L)),
            ).isEmpty(),
        )
    }
}
