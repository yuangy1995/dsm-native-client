package io.github.qwertyuiop1995.dsmnativeclient.feature.chat.model

data class ChatUser(
    val userId: Int,
    val username: String,
    val nickname: String,
    val deleted: Boolean = false,
) {
    val displayName: String get() = nickname.ifBlank { username }
}

data class ChatChannel(
    val channelId: String,
    val name: String,
    val purpose: String = "",
    val type: String = "channel",
    val encrypted: Boolean = false,
    val unreadCount: Int = 0,
    val lastPostAt: Long = 0L,
    val totalMemberCount: Int = 0,
)

data class ChatPost(
    val postId: String,
    val channelId: String,
    val creatorId: Int,
    val message: String,
    val type: String = "normal",
    val createAt: Long = 0L,
    val editAt: Long? = null,
    val isSticky: Boolean = false,
    val commentCount: Int = 0,
    val threadId: String? = null,
    val fileName: String? = null,
)

data class ChatVoteChoice(
    val choiceId: String,
    val text: String,
    val count: Int,
    val votedByMe: Boolean,
)

data class ChatReminder(
    val postId: String,
    val message: String,
    val remindAt: Long,
)

data class ChatScheduledPost(
    val cronjobId: String,
    val message: String,
    val sendAt: Long,
)

data class ChatAdminPolicy(
    val allowEditMessage: Boolean = true,
    val editWindowMinutes: Int = 0,
    val fileSizeLimitBytes: Long = 32L * 1024L * 1024L,
)
