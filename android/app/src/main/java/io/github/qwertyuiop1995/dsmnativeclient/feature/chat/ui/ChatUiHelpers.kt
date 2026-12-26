package io.github.qwertyuiop1995.dsmnativeclient.feature.chat.ui

import io.github.qwertyuiop1995.dsmnativeclient.core.model.MutationResult
import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.model.ChatChannel
import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.model.ChatPost

internal enum class ChatMutationOutcome {
    SUCCESS,
    UNCONFIRMED,
    FAILURE,
}

/** 仅允许转发到未加密、具备合法数字会话标识且非当前会话的目标。 */
internal fun selectableForwardTargets(
    channels: List<ChatChannel>,
    currentChannelId: String,
): List<ChatChannel> = channels.filter { channel ->
    !channel.encrypted &&
        channel.channelId != currentChannelId &&
        channel.channelId.trim().toIntOrNull() != null
}

internal fun canForwardPost(channel: ChatChannel, post: ChatPost): Boolean =
    !channel.encrypted && !post.encrypted && post.postId.isNotBlank()

internal fun canOpenThread(channel: ChatChannel, post: ChatPost): Boolean =
    !channel.encrypted && !post.encrypted && post.postId.isNotBlank()

/** 剔除服务端可能随线程页回传的根消息本身，并按时间升序排列。 */
internal fun extractThreadReplies(
    rootPostId: String,
    fetchedPosts: List<ChatPost>,
): List<ChatPost> = fetchedPosts
    .filter { it.postId != rootPostId }
    .sortedBy { it.createAt }

internal fun classifyChatMutationOutcome(result: MutationResult<*>): ChatMutationOutcome = when (result) {
    is MutationResult.ConfirmedSuccess -> ChatMutationOutcome.SUCCESS
    is MutationResult.SubmittedButUnverified -> ChatMutationOutcome.UNCONFIRMED
    else -> ChatMutationOutcome.FAILURE
}
