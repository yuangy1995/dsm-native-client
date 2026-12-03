package io.github.qwertyuiop1995.dsmnativeclient.feature

import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.data.ChatRepository.Companion.toPost
import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.model.ChatAttachmentKind
import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.ui.ChatEmojiShortcodes
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class ChatParsingAndEmojiTest {
    private val json = Json { ignoreUnknownKeys = true }

    @Test
    fun `empty auxiliary synobot post is filtered out like macOS`() {
        val raw = json.parseToJsonElement(
            """
            {
              "post_id": "1001",
              "channel_id": "10",
              "creator_id": 1,
              "message": "",
              "type": "system",
              "create_at": 1754562300000
            }
            """.trimIndent(),
        ) as JsonObject
        assertNull(raw.toPost("10"))
    }

    @Test
    fun `deleted post is filtered out`() {
        val raw = json.parseToJsonElement(
            """
            {
              "post_id": "1002",
              "channel_id": "10",
              "creator_id": 2,
              "message": "hello",
              "delete_at": 1754562400000
            }
            """.trimIndent(),
        ) as JsonObject
        assertNull(raw.toPost("10"))
    }

    @Test
    fun `json-encoded file_props parses HEIC image and MP4 video attachments`() {
        val imagePost = (json.parseToJsonElement(
            """
            {
              "post_id": "2001",
              "channel_id": "10",
              "creator_id": 2,
              "message": "",
              "type": "file",
              "file_props": "{\"name\":\"IMG_3765.HEIC\",\"size\":2457600,\"has_thumbnail\":true}"
            }
            """.trimIndent(),
        ) as JsonObject).toPost("10")
        assertNotNull(imagePost)
        assertEquals("IMG_3765.HEIC", imagePost!!.fileName)
        assertEquals(ChatAttachmentKind.IMAGE, imagePost.attachmentKind)
        assertTrue(imagePost.isImageAttachment)
        assertEquals(2457600L, imagePost.fileSizeBytes)
        assertTrue(imagePost.hasThumbnail)

        val videoPost = (json.parseToJsonElement(
            """
            {
              "post_id": "2002",
              "channel_id": "10",
              "creator_id": 2,
              "message": "",
              "file_props": {
                "name": "clip.mp4",
                "content_type": "video/mp4",
                "size": 8192000
              }
            }
            """.trimIndent(),
        ) as JsonObject).toPost("10")
        assertNotNull(videoPost)
        assertEquals(ChatAttachmentKind.VIDEO, videoPost!!.attachmentKind)
        assertTrue(videoPost.isVideoAttachment)
    }

    @Test
    fun `emoji shortcodes replace known tokens and preserve unknown text`() {
        assertEquals("😂", ChatEmojiShortcodes.replaceShortcodes(":joy:"))
        assertEquals("太棒了 👍🔥", ChatEmojiShortcodes.replaceShortcodes("太棒了 :+1::fire:"))
        assertEquals("12:30:45 :unknown_code:", ChatEmojiShortcodes.replaceShortcodes("12:30:45 :unknown_code:"))
        assertTrue(ChatEmojiShortcodes.isPureEmojiMessage("😂"))
        assertTrue(ChatEmojiShortcodes.isPureEmojiMessage("👍🔥"))
        assertFalse(ChatEmojiShortcodes.isPureEmojiMessage("你好 😂"))
        assertFalse(ChatEmojiShortcodes.isPureEmojiMessage("111"))
    }
}
