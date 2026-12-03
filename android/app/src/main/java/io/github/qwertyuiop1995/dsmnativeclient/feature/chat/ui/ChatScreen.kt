package io.github.qwertyuiop1995.dsmnativeclient.feature.chat.ui

import android.Manifest
import android.content.pm.PackageManager
import android.graphics.Bitmap
import android.media.MediaPlayer
import android.media.MediaRecorder
import android.os.Build
import android.util.LruCache
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.outlined.ArrowBack
import androidx.compose.material.icons.automirrored.outlined.Backspace
import androidx.compose.material.icons.outlined.Add
import androidx.compose.material.icons.outlined.AddCircleOutline
import androidx.compose.material.icons.outlined.AttachFile
import androidx.compose.material.icons.outlined.BrokenImage
import androidx.compose.material.icons.outlined.DeleteOutline
import androidx.compose.material.icons.outlined.Download
import androidx.compose.material.icons.outlined.Edit
import androidx.compose.material.icons.outlined.Folder
import androidx.compose.material.icons.outlined.Keyboard
import androidx.compose.material.icons.outlined.Mic
import androidx.compose.material.icons.outlined.PhotoLibrary
import androidx.compose.material.icons.outlined.PlayArrow
import androidx.compose.material.icons.outlined.PushPin
import androidx.compose.material.icons.outlined.Refresh
import androidx.compose.material.icons.outlined.Search
import androidx.compose.material.icons.outlined.SentimentSatisfied
import androidx.compose.material.icons.outlined.Stop
import androidx.compose.material.icons.outlined.Videocam
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Checkbox
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalSoftwareKeyboardController
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.content.ContextCompat
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashCard
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDestructiveConfirmDialog
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashPillBadge
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashSearchBar
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashStateContainer
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.ToastFeedbackBridge
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.PageLoadState
import io.github.qwertyuiop1995.dsmnativeclient.core.model.MutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.model.WorkspaceSection
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.core.ui.LocalTabActive
import io.github.qwertyuiop1995.dsmnativeclient.core.ui.TabRefreshPolicy
import io.github.qwertyuiop1995.dsmnativeclient.core.ui.resolveDisplayFilename
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.data.ChatRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.model.ChatChannel
import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.model.ChatPost
import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.model.ChatUser
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.ui.decodeSampledBitmap
import io.github.qwertyuiop1995.dsmnativeclient.localization.localize
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme
import java.io.File
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import kotlinx.coroutines.withContext

private enum class ChatComposerDrawer {
    NONE,
    EMOJI,
    MORE,
}

private val QUICK_CHAT_EMOJIS = listOf(
    "😀", "😄", "😁", "😂", "🤣", "😅", "😊",
    "😍", "🥰", "😘", "😉", "😋", "😎", "🤔",
    "😐", "🙄", "😏", "😌", "😔", "😢", "😭",
    "😱", "😡", "🤯", "🥳", "🥺", "😴", "🤧",
    "👍", "👎", "👌", "✌️", "👏", "🙌", "🙏",
    "🤝", "💪", "❤️", "💔", "🔥", "✨", "🎉",
)

@OptIn(ExperimentalFoundationApi::class, ExperimentalMaterial3Api::class)
@Composable
fun ChatScreen(
    workspace: ConnectedWorkspace,
    modifier: Modifier = Modifier,
) {
    val context = LocalContext.current
    val keyboardController = LocalSoftwareKeyboardController.current
    val scope = rememberCoroutineScope()
    val repository = remember(workspace.owner) { ChatRepository(workspace) }

    if (!workspace.isModuleAllowed(WorkspaceSection.CHAT)) {
        LanStashStateContainer(
            state = PageLoadState.EMPTY,
            emptyTitle = stringResource(R.string.module_unavailable_title),
            emptyDescription = stringResource(R.string.module_unavailable_chat),
            modifier = modifier,
        ) {}
        return
    }

    val ownerKey = workspace.owner.toString()
    var channels by remember(workspace.owner) { mutableStateOf<List<ChatChannel>>(emptyList()) }
    var users by remember(workspace.owner) { mutableStateOf<Map<Int, ChatUser>>(emptyMap()) }
    var activeChannelId by rememberSaveable(ownerKey) { mutableStateOf<String?>(null) }
    val activeChannel = channels.firstOrNull { it.channelId == activeChannelId }
    var posts by remember(workspace.owner) { mutableStateOf<List<ChatPost>>(emptyList()) }
    var searchQuery by rememberSaveable(ownerKey) { mutableStateOf("") }
    var composerText by remember(workspace.owner) { mutableStateOf("") }
    var loading by remember(workspace.owner) { mutableStateOf(true) }
    var errorFailure by remember(workspace.owner) { mutableStateOf<DsmFailure?>(null) }

    var showStartChatSheet by remember { mutableStateOf(false) }
    var showChannelSearch by rememberSaveable(ownerKey) { mutableStateOf(false) }
    var channelSearchQuery by rememberSaveable(ownerKey) { mutableStateOf("") }
    var showSearchBar by rememberSaveable(ownerKey) { mutableStateOf(false) }
    var voiceInputMode by rememberSaveable(ownerKey) { mutableStateOf(false) }
    var composerDrawer by remember { mutableStateOf(ChatComposerDrawer.NONE) }
    var editingPost by remember { mutableStateOf<ChatPost?>(null) }
    var deletingPost by remember { mutableStateOf<ChatPost?>(null) }
    var previewingMediaPostId by remember { mutableStateOf<String?>(null) }
    var pendingDownloadPost by remember { mutableStateOf<ChatPost?>(null) }
    var actionFeedback by remember { mutableStateOf<String?>(null) }
    val thumbCache = remember(workspace.owner) { LruCache<String, Bitmap>(64) }
    val thumbSemaphore = remember(workspace.owner) { Semaphore(3) }
    val attachmentSavedText = stringResource(R.string.chat_attachment_saved)
    val attachmentSaveFailedText = stringResource(R.string.chat_attachment_save_failed)

    val downloadAttachmentLauncher = rememberLauncherForActivityResult(ActivityResultContracts.CreateDocument("*/*")) { uri ->
        val targetPost = pendingDownloadPost
        pendingDownloadPost = null
        if (uri == null || targetPost == null) return@rememberLauncherForActivityResult
        scope.launch {
            val saved = runCatching {
                withContext(Dispatchers.IO) {
                    context.contentResolver.openOutputStream(uri)?.use { out ->
                        repository.downloadAttachmentToOutput(
                            postId = targetPost.postId,
                            output = out,
                            expectedBytes = targetPost.fileSizeBytes,
                        )
                    } ?: error("Output stream unavailable")
                }
            }.isSuccess
            actionFeedback = if (saved) attachmentSavedText else attachmentSaveFailedText
        }
    }

    fun requestDownloadAttachment(post: ChatPost) {
        pendingDownloadPost = post
        downloadAttachmentLauncher.launch(post.fileName?.takeIf(String::isNotBlank) ?: "attachment.bin")
    }

    // 主动语音录制状态（绝不自动开麦，录完可试听再确认发送）。
    var isRecording by remember { mutableStateOf(false) }
    var recorder by remember { mutableStateOf<MediaRecorder?>(null) }
    var recordedVoiceFile by remember { mutableStateOf<File?>(null) }

    val isTabActive = LocalTabActive.current
    var lastLoadedAtMillis by remember(workspace.owner) { mutableStateOf(0L) }
    var wasTabActive by remember(workspace.owner) { mutableStateOf(true) }

    fun loadChannels(silent: Boolean = false) {
        scope.launch {
            if (!silent) {
                loading = true
                errorFailure = null
            }
            try {
                val loadedUsers = runCatching { repository.listUsers().associateBy { it.userId } }.getOrDefault(emptyMap())
                users = loadedUsers
                channels = repository.listChannels(knownUsers = loadedUsers)
            } catch (error: DsmFailure) {
                if (!silent) errorFailure = error
            } finally {
                loading = false
                lastLoadedAtMillis = System.currentTimeMillis()
            }
        }
    }

    fun loadPosts(channel: ChatChannel, silent: Boolean = false) {
        scope.launch {
            if (!silent) {
                loading = true
                errorFailure = null
            }
            try {
                posts = if (searchQuery.isNotBlank()) {
                    repository.searchPosts(channel.channelId, searchQuery.trim())
                } else {
                    repository.listPosts(channel.channelId)
                }
                posts.lastOrNull()?.let { latest ->
                    runCatching { repository.markViewed(channel.channelId, latest.createAt) }
                }
            } catch (error: DsmFailure) {
                if (!silent) errorFailure = error
            } finally {
                loading = false
                lastLoadedAtMillis = System.currentTimeMillis()
            }
        }
    }

    LaunchedEffect(workspace.owner) { loadChannels() }
    LaunchedEffect(activeChannel?.channelId) { activeChannel?.let { loadPosts(it) } }
    LaunchedEffect(isTabActive) {
        if (isTabActive &&
            !wasTabActive &&
            TabRefreshPolicy.shouldSilentRefresh(lastLoadedAtMillis, freshWindowMillis = TabRefreshPolicy.REALTIME_FRESH_WINDOW_MS)
        ) {
            val current = activeChannel
            if (current != null) {
                loadPosts(current, silent = true)
            } else {
                loadChannels(silent = true)
            }
        }
        wasTabActive = isTabActive
    }

    DisposableEffect(workspace.owner) {
        val ws = runCatching {
            repository.openRealtime {
                val current = activeChannel
                if (current != null) {
                    loadPosts(current, silent = true)
                } else {
                    loadChannels(silent = true)
                }
            }
        }.getOrNull()
        onDispose {
            ws?.close(1000, "Leaving chat")
            runCatching { recorder?.stop(); recorder?.release() }
            recorder = null
            recordedVoiceFile?.delete()
        }
    }

    val attachmentLauncher = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        val channel = activeChannel ?: return@rememberLauncherForActivityResult
        if (uri == null) return@rememberLauncherForActivityResult
        scope.launch {
            val resolver = context.contentResolver
            val name = resolveDisplayFilename(context, uri, fallback = "attachment.bin")
            val size = resolver.openAssetFileDescriptor(uri, "r")?.use { it.length }?.takeIf { it >= 0 } ?: 0L
            repository.sendAttachment(
                channelId = channel.channelId,
                message = composerText.trim(),
                filename = name,
                contentType = resolver.getType(uri),
                contentLength = size,
                openInputStream = { requireNotNull(resolver.openInputStream(uri)) },
            )
            composerText = ""
            loadPosts(channel)
        }
    }

    fun startRecording() {
        val out = File(workspace.cacheDirectories.chatPreviews.apply { mkdirs() }, "voice_${System.currentTimeMillis()}.m4a")
        val mediaRecorder = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            MediaRecorder(context)
        } else {
            @Suppress("DEPRECATION")
            MediaRecorder()
        }
        runCatching {
            mediaRecorder.setAudioSource(MediaRecorder.AudioSource.MIC)
            mediaRecorder.setOutputFormat(MediaRecorder.OutputFormat.MPEG_4)
            mediaRecorder.setAudioEncoder(MediaRecorder.AudioEncoder.AAC)
            mediaRecorder.setOutputFile(out.absolutePath)
            mediaRecorder.prepare()
            mediaRecorder.start()
            recorder = mediaRecorder
            recordedVoiceFile = out
            isRecording = true
        }.onFailure {
            runCatching { mediaRecorder.release() }
            out.delete()
        }
    }

    val audioPermissionLauncher = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        if (granted) startRecording()
    }

    val currentChannel = activeChannel
    if (currentChannel == null) {
        BackHandler(enabled = isTabActive && (showChannelSearch || channelSearchQuery.isNotBlank())) {
            showChannelSearch = false
            channelSearchQuery = ""
        }
        val filteredChannels = remember(channels, channelSearchQuery, users) {
            val q = channelSearchQuery.trim()
            if (q.isEmpty()) {
                channels
            } else {
                channels.filter { ch ->
                    ch.name.contains(q, ignoreCase = true) ||
                        ch.lastMessageSummary.contains(q, ignoreCase = true) ||
                        ch.purpose.contains(q, ignoreCase = true) ||
                        ch.memberIds.any { id ->
                            val u = users[id]
                            u != null && (u.displayName.contains(q, ignoreCase = true) || u.username.contains(q, ignoreCase = true))
                        }
                }
            }
        }
        Column(modifier = modifier.fillMaxSize()) {
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 16.dp, vertical = 10.dp),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(text = stringResource(R.string.nav_chat), style = MaterialTheme.typography.titleLarge)
                Row {
                    IconButton(onClick = {
                        showChannelSearch = !showChannelSearch
                        if (!showChannelSearch) channelSearchQuery = ""
                    }) {
                        Icon(
                            imageVector = Icons.Outlined.Search,
                            contentDescription = stringResource(R.string.chat_search_conversations),
                            tint = if (showChannelSearch) LanStashTheme.palette.accent else MaterialTheme.colorScheme.onSurface,
                        )
                    }
                    IconButton(onClick = { showStartChatSheet = true }) {
                        Icon(Icons.Outlined.Add, contentDescription = stringResource(R.string.chat_start_conversation))
                    }
                    IconButton(onClick = { loadChannels() }) {
                        Icon(Icons.Outlined.Refresh, contentDescription = stringResource(R.string.action_refresh))
                    }
                }
            }
            if (showChannelSearch || channelSearchQuery.isNotBlank()) {
                LanStashSearchBar(
                    query = channelSearchQuery,
                    onQueryChange = { channelSearchQuery = it },
                    placeholder = stringResource(R.string.chat_search_conversations),
                    onSubmit = {},
                    modifier = Modifier.padding(horizontal = 16.dp, vertical = 4.dp),
                )
            }
            val pageState = when {
                loading -> PageLoadState.LOADING
                errorFailure != null -> PageLoadState.ERROR
                filteredChannels.isEmpty() -> if (channelSearchQuery.isNotBlank()) PageLoadState.FILTERED_EMPTY else PageLoadState.EMPTY
                else -> PageLoadState.CONTENT
            }
            LanStashStateContainer(
                state = pageState,
                modifier = Modifier.weight(1f),
                errorTitle = errorFailure?.localize(context)?.message ?: stringResource(R.string.state_error_title),
                errorDescription = errorFailure?.localize(context)?.recovery,
                onRetry = { loadChannels() },
                onClearFilter = { channelSearchQuery = ""; showChannelSearch = false },
            ) {
                LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    items(filteredChannels, key = { it.channelId }) { channel ->
                        val displayTitle = channel.name.ifBlank { stringResource(R.string.chat_direct_conversation) }
                        val avatarLetter = displayTitle.firstOrNull()?.uppercaseChar()?.toString() ?: "#"
                        val subtitle = ChatEmojiShortcodes.replaceShortcodes(
                            channel.lastMessageSummary.ifBlank { channel.purpose },
                        )
                        val isBotChannel = channel.type.equals("chatbot", ignoreCase = true) ||
                            channel.name.contains("bot", ignoreCase = true) ||
                            (!channel.isDirect && channel.totalMemberCount <= 1)
                        val kindLabel = when {
                            isBotChannel -> stringResource(R.string.chat_kind_bot)
                            channel.isDirect -> stringResource(R.string.chat_kind_direct)
                            else -> stringResource(R.string.chat_kind_group)
                        }
                        LanStashCard(
                            modifier = Modifier.fillMaxWidth(),
                            contentPadding = PaddingValues(horizontal = 14.dp, vertical = 11.dp),
                            onClick = { activeChannelId = channel.channelId },
                        ) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.spacedBy(12.dp),
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Box(
                                    modifier = Modifier
                                        .size(42.dp)
                                        .clip(CircleShape)
                                        .background(LanStashTheme.palette.glassTint),
                                    contentAlignment = Alignment.Center,
                                ) {
                                    Text(
                                        text = avatarLetter,
                                        style = MaterialTheme.typography.titleMedium,
                                        color = LanStashTheme.palette.accent,
                                    )
                                }
                                Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                                    Row(
                                        verticalAlignment = Alignment.CenterVertically,
                                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                                    ) {
                                        Text(
                                            text = displayTitle,
                                            style = MaterialTheme.typography.titleSmall,
                                            maxLines = 1,
                                            overflow = TextOverflow.Ellipsis,
                                            modifier = Modifier.weight(1f, fill = false),
                                        )
                                        LanStashPillBadge(label = kindLabel)
                                    }
                                    if (subtitle.isNotBlank()) {
                                        Text(
                                            text = subtitle,
                                            style = MaterialTheme.typography.bodySmall,
                                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                                            maxLines = 1,
                                            overflow = TextOverflow.Ellipsis,
                                        )
                                    }
                                }
                                if (channel.unreadCount > 0) {
                                    LanStashPillBadge(
                                        label = channel.unreadCount.toString(),
                                        color = LanStashTheme.palette.accent,
                                        textColor = MaterialTheme.colorScheme.onPrimary,
                                    )
                                }
                            }
                        }
                    }
                }
            }
        }
    } else {
        BackHandler(enabled = isTabActive) {
            when {
                composerDrawer != ChatComposerDrawer.NONE -> composerDrawer = ChatComposerDrawer.NONE
                showSearchBar || searchQuery.isNotBlank() -> {
                    searchQuery = ""
                    showSearchBar = false
                    loadPosts(currentChannel)
                }
                else -> {
                    voiceInputMode = false
                    activeChannelId = null
                }
            }
        }
        val listState = rememberLazyListState()
        LaunchedEffect(currentChannel.channelId, posts.size) {
            if (posts.isNotEmpty() && searchQuery.isBlank()) {
                listState.scrollToItem(posts.lastIndex, scrollOffset = 10_000)
            }
        }
        Column(modifier = modifier.fillMaxSize()) {
            Surface(color = LanStashTheme.palette.surface) {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 8.dp, vertical = 6.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    IconButton(onClick = { activeChannelId = null; searchQuery = ""; showSearchBar = false }) {
                        Icon(Icons.AutoMirrored.Outlined.ArrowBack, contentDescription = stringResource(R.string.action_back))
                    }
                    Text(
                        text = currentChannel.name.ifBlank { stringResource(R.string.chat_direct_conversation) },
                        style = MaterialTheme.typography.titleMedium,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                        modifier = Modifier.weight(1f),
                    )
                    IconButton(onClick = {
                        showSearchBar = !showSearchBar
                        if (!showSearchBar && searchQuery.isNotBlank()) {
                            searchQuery = ""
                            loadPosts(currentChannel)
                        }
                    }) {
                        Icon(
                            imageVector = Icons.Outlined.Search,
                            contentDescription = stringResource(R.string.chat_search_hint),
                            tint = if (showSearchBar) LanStashTheme.palette.accent else MaterialTheme.colorScheme.onSurface,
                        )
                    }
                    IconButton(onClick = { loadPosts(currentChannel) }) {
                        Icon(Icons.Outlined.Refresh, contentDescription = stringResource(R.string.action_refresh))
                    }
                }
            }
            if (showSearchBar || searchQuery.isNotBlank()) {
                LanStashSearchBar(
                    query = searchQuery,
                    onQueryChange = { searchQuery = it },
                    placeholder = stringResource(R.string.chat_search_hint),
                    onSubmit = { loadPosts(currentChannel) },
                    modifier = Modifier.padding(horizontal = 16.dp, vertical = 6.dp),
                )
            }
            ToastFeedbackBridge(
                message = actionFeedback,
                isError = false,
                onConsumed = { actionFeedback = null },
            )
            val pageState = when {
                loading -> PageLoadState.LOADING
                errorFailure != null -> PageLoadState.ERROR
                posts.isEmpty() -> if (searchQuery.isNotBlank()) PageLoadState.FILTERED_EMPTY else PageLoadState.EMPTY
                else -> PageLoadState.CONTENT
            }
            LanStashStateContainer(
                state = pageState,
                modifier = Modifier.weight(1f),
                errorTitle = errorFailure?.localize(context)?.message ?: stringResource(R.string.state_error_title),
                errorDescription = errorFailure?.localize(context)?.recovery,
                onRetry = { loadPosts(currentChannel) },
                onClearFilter = { searchQuery = ""; loadPosts(currentChannel) },
            ) {
                val currentUserId = remember(users, workspace.profile.username) {
                    users.values
                        .firstOrNull { it.username.equals(workspace.profile.username, ignoreCase = true) }
                        ?.userId
                }
                val timeFmt = remember { SimpleDateFormat("MM-dd HH:mm", Locale.getDefault()) }
                LazyColumn(
                    state = listState,
                    contentPadding = PaddingValues(horizontal = 12.dp, vertical = 12.dp),
                    verticalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    itemsIndexed(posts, key = { _, it -> it.postId }) { index, post ->
                        val author = users[post.creatorId]?.displayName ?: "#${post.creatorId}"
                        val isMine = currentUserId != null && post.creatorId == currentUserId
                        val avatarLetter = author.firstOrNull()?.uppercaseChar()?.toString() ?: "?"
                        var menuExpanded by remember(post.postId) { mutableStateOf(false) }

                        val currentMillis = post.createAt.takeIf { it > 0L }?.let { raw ->
                            if (raw < 10_000_000_000L) raw * 1000L else raw
                        }
                        val prevMillis = posts.getOrNull(index - 1)?.createAt?.takeIf { it > 0L }?.let { raw ->
                            if (raw < 10_000_000_000L) raw * 1000L else raw
                        }
                        val showTimeDivider = currentMillis != null &&
                            (prevMillis == null || (currentMillis - prevMillis) >= 5 * 60 * 1000L)

                        Column(modifier = Modifier.fillMaxWidth()) {
                            if (showTimeDivider) {
                                Box(
                                    modifier = Modifier
                                        .fillMaxWidth()
                                        .padding(top = if (index == 0) 0.dp else 4.dp, bottom = 8.dp),
                                    contentAlignment = Alignment.Center,
                                ) {
                                    Text(
                                        text = timeFmt.format(Date(currentMillis)),
                                        style = MaterialTheme.typography.labelSmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    )
                                }
                            }
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = if (isMine) Arrangement.End else Arrangement.Start,
                                verticalAlignment = Alignment.Top,
                            ) {
                                if (!isMine) {
                                    ChatAvatarCircle(
                                        letter = avatarLetter,
                                        isMine = false,
                                    )
                                    Spacer(modifier = Modifier.size(8.dp))
                                }

                                Column(
                                    horizontalAlignment = if (isMine) Alignment.End else Alignment.Start,
                                    modifier = Modifier.widthIn(max = 268.dp),
                                ) {
                                    if (!isMine && !currentChannel.isDirect) {
                                        Text(
                                            text = author,
                                            style = MaterialTheme.typography.labelSmall,
                                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                                            maxLines = 1,
                                            overflow = TextOverflow.Ellipsis,
                                            modifier = Modifier.padding(start = 4.dp, bottom = 3.dp),
                                        )
                                    }
                                    Box {
                                        val bubbleShape = if (isMine) {
                                            RoundedCornerShape(topStart = 16.dp, topEnd = 4.dp, bottomEnd = 16.dp, bottomStart = 16.dp)
                                        } else {
                                            RoundedCornerShape(topStart = 4.dp, topEnd = 16.dp, bottomEnd = 16.dp, bottomStart = 16.dp)
                                        }
                                        val bubbleColor = if (isMine) {
                                            LanStashTheme.palette.accent
                                        } else {
                                            LanStashTheme.palette.card
                                        }
                                        val bubbleContentColor = if (isMine) {
                                            Color.White
                                        } else {
                                            MaterialTheme.colorScheme.onSurface
                                        }
                                        val renderedMessage = remember(post.message) {
                                            ChatEmojiShortcodes.replaceShortcodes(post.message)
                                        }
                                        val isPureEmoji = remember(renderedMessage) {
                                            ChatEmojiShortcodes.isPureEmojiMessage(renderedMessage)
                                        }
                                        val isMediaPost = post.isImageAttachment || post.isVideoAttachment
                                        val encryptedPlaceholder = if (post.encrypted && renderedMessage.isBlank() && !post.hasAttachment) {
                                            stringResource(R.string.chat_encrypted_message_placeholder)
                                        } else {
                                            ""
                                        }
                                        val displayText = renderedMessage.ifBlank { encryptedPlaceholder }
                                        val bubblePadding = if (isMediaPost && displayText.isBlank()) {
                                            PaddingValues(6.dp)
                                        } else {
                                            PaddingValues(horizontal = 12.dp, vertical = 9.dp)
                                        }
                                        Surface(
                                            shape = bubbleShape,
                                            color = bubbleColor,
                                            border = if (isMine) null else BorderStroke(1.dp, LanStashTheme.palette.edge),
                                            modifier = Modifier
                                                .clip(bubbleShape)
                                                .combinedClickable(
                                                    onClick = {
                                                        when {
                                                            isMediaPost -> previewingMediaPostId = post.postId
                                                            post.hasAttachment -> requestDownloadAttachment(post)
                                                        }
                                                    },
                                                    onLongClick = { menuExpanded = true },
                                                ),
                                        ) {
                                            Column(
                                                modifier = Modifier.padding(bubblePadding),
                                                verticalArrangement = Arrangement.spacedBy(6.dp),
                                            ) {
                                                if (isMediaPost && !post.fileName.isNullOrBlank()) {
                                                    ChatInlineMediaAttachment(
                                                        post = post,
                                                        isMine = isMine,
                                                        contentColor = bubbleContentColor,
                                                        repository = repository,
                                                        thumbCache = thumbCache,
                                                        thumbSemaphore = thumbSemaphore,
                                                        onDownload = { requestDownloadAttachment(post) },
                                                    )
                                                } else if (!post.fileName.isNullOrBlank()) {
                                                    Surface(
                                                        shape = RoundedCornerShape(8.dp),
                                                        color = if (isMine) Color.White.copy(alpha = 0.18f) else LanStashTheme.palette.glassTint,
                                                    ) {
                                                        Row(
                                                            modifier = Modifier.padding(horizontal = 8.dp, vertical = 6.dp),
                                                            verticalAlignment = Alignment.CenterVertically,
                                                            horizontalArrangement = Arrangement.spacedBy(6.dp),
                                                        ) {
                                                            Icon(
                                                                imageVector = Icons.Outlined.AttachFile,
                                                                contentDescription = null,
                                                                tint = if (isMine) Color.White else LanStashTheme.palette.accent,
                                                                modifier = Modifier.size(16.dp),
                                                            )
                                                            Text(
                                                                text = post.fileName,
                                                                style = MaterialTheme.typography.labelMedium,
                                                                color = bubbleContentColor,
                                                                maxLines = 1,
                                                                overflow = TextOverflow.Ellipsis,
                                                                modifier = Modifier.weight(1f, fill = false),
                                                            )
                                                            Icon(
                                                                imageVector = Icons.Outlined.Download,
                                                                contentDescription = stringResource(R.string.action_download),
                                                                tint = bubbleContentColor.copy(alpha = 0.85f),
                                                                modifier = Modifier.size(15.dp),
                                                            )
                                                        }
                                                    }
                                                }
                                                if (displayText.isNotBlank()) {
                                                    Text(
                                                        text = displayText,
                                                        style = if (isPureEmoji && !post.hasAttachment) {
                                                            MaterialTheme.typography.headlineMedium.copy(
                                                                fontSize = 28.sp,
                                                                lineHeight = 34.sp,
                                                            )
                                                        } else {
                                                            MaterialTheme.typography.bodyMedium
                                                        },
                                                        color = if (renderedMessage.isBlank()) {
                                                            bubbleContentColor.copy(alpha = 0.72f)
                                                        } else {
                                                            bubbleContentColor
                                                        },
                                                    )
                                                }
                                            }
                                        }
                                        DropdownMenu(expanded = menuExpanded, onDismissRequest = { menuExpanded = false }) {
                                            if (post.hasAttachment) {
                                                DropdownMenuItem(
                                                    text = { Text(stringResource(R.string.action_download)) },
                                                    leadingIcon = { Icon(Icons.Outlined.Download, contentDescription = null) },
                                                    onClick = {
                                                        menuExpanded = false
                                                        requestDownloadAttachment(post)
                                                    },
                                                )
                                            }
                                            DropdownMenuItem(
                                                text = { Text(stringResource(R.string.chat_pin)) },
                                                leadingIcon = { Icon(Icons.Outlined.PushPin, contentDescription = null) },
                                                onClick = {
                                                    menuExpanded = false
                                                    scope.launch {
                                                        repository.setPin(currentChannel.channelId, post.postId, pin = !post.isSticky)
                                                        loadPosts(currentChannel)
                                                    }
                                                },
                                            )
                                            if (isMine) {
                                                DropdownMenuItem(
                                                    text = { Text(stringResource(R.string.action_edit)) },
                                                    leadingIcon = { Icon(Icons.Outlined.Edit, contentDescription = null) },
                                                    onClick = {
                                                        menuExpanded = false
                                                        editingPost = post
                                                    },
                                                )
                                                DropdownMenuItem(
                                                    text = {
                                                        Text(
                                                            stringResource(R.string.action_delete),
                                                            color = MaterialTheme.colorScheme.error,
                                                        )
                                                    },
                                                    leadingIcon = {
                                                        Icon(
                                                            Icons.Outlined.DeleteOutline,
                                                            contentDescription = null,
                                                            tint = MaterialTheme.colorScheme.error,
                                                        )
                                                    },
                                                    onClick = {
                                                        menuExpanded = false
                                                        deletingPost = post
                                                    },
                                                )
                                            }
                                        }
                                    }
                                }

                                if (isMine) {
                                    Spacer(modifier = Modifier.size(8.dp))
                                    ChatAvatarCircle(
                                        letter = avatarLetter,
                                        isMine = true,
                                    )
                                }
                            }
                        }
                    }
                }
            }

            // 语音试听确认栏（录完后由用户主动试听并确认发送）
            recordedVoiceFile?.takeIf { !isRecording && it.exists() }?.let { voiceFile ->
                Surface(color = LanStashTheme.palette.glassTint) {
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(horizontal = 16.dp, vertical = 8.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.SpaceBetween,
                    ) {
                        Text(text = stringResource(R.string.chat_voice_ready), style = MaterialTheme.typography.bodyMedium)
                        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                            IconButton(onClick = {
                                runCatching {
                                    MediaPlayer().apply {
                                        setDataSource(voiceFile.absolutePath)
                                        prepare()
                                        setOnCompletionListener { it.release() }
                                        start()
                                    }
                                }
                            }) {
                                Icon(Icons.Outlined.PlayArrow, contentDescription = stringResource(R.string.chat_voice_preview))
                            }
                            TextButton(onClick = {
                                voiceFile.delete()
                                recordedVoiceFile = null
                            }) { Text(stringResource(R.string.action_cancel)) }
                            Button(onClick = {
                                scope.launch {
                                    repository.sendAttachment(
                                        channelId = currentChannel.channelId,
                                        message = "",
                                        filename = voiceFile.name,
                                        contentType = "audio/mp4",
                                        contentLength = voiceFile.length(),
                                        openInputStream = { voiceFile.inputStream() },
                                    )
                                    voiceFile.delete()
                                    recordedVoiceFile = null
                                    loadPosts(currentChannel)
                                }
                            }) { Text(stringResource(R.string.action_send)) }
                        }
                    }
                }
            }

            // 微信风格输入区：左语音/键盘切换 + 中间紧凑输入框或语音按钮 + 右表情开关 + 动态“+”扩展/发送按钮
            Surface(color = LanStashTheme.palette.surface) {
                Column(modifier = Modifier.fillMaxWidth()) {
                    HorizontalDivider(color = LanStashTheme.palette.separator)
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(horizontal = 8.dp, vertical = 7.dp),
                        verticalAlignment = Alignment.Bottom,
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        IconButton(
                            onClick = {
                                if (voiceInputMode) {
                                    voiceInputMode = false
                                } else {
                                    keyboardController?.hide()
                                    composerDrawer = ChatComposerDrawer.NONE
                                    voiceInputMode = true
                                }
                            },
                            modifier = Modifier.size(38.dp),
                        ) {
                            Icon(
                                imageVector = if (voiceInputMode) Icons.Outlined.Keyboard else Icons.Outlined.Mic,
                                contentDescription = stringResource(R.string.chat_voice_record),
                                tint = MaterialTheme.colorScheme.onSurface,
                                modifier = Modifier.size(24.dp),
                            )
                        }

                        if (voiceInputMode) {
                            Surface(
                                shape = RoundedCornerShape(8.dp),
                                color = if (isRecording) {
                                    MaterialTheme.colorScheme.error.copy(alpha = 0.14f)
                                } else {
                                    LanStashTheme.palette.card
                                },
                                border = BorderStroke(
                                    1.dp,
                                    if (isRecording) MaterialTheme.colorScheme.error else LanStashTheme.palette.edge,
                                ),
                                modifier = Modifier
                                    .weight(1f)
                                    .height(40.dp)
                                    .clip(RoundedCornerShape(8.dp))
                                    .clickable {
                                        if (isRecording) {
                                            runCatching { recorder?.stop(); recorder?.release() }
                                            recorder = null
                                            isRecording = false
                                        } else if (ContextCompat.checkSelfPermission(context, Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED) {
                                            startRecording()
                                        } else {
                                            audioPermissionLauncher.launch(Manifest.permission.RECORD_AUDIO)
                                        }
                                    },
                            ) {
                                Row(
                                    modifier = Modifier.fillMaxSize(),
                                    horizontalArrangement = Arrangement.Center,
                                    verticalAlignment = Alignment.CenterVertically,
                                ) {
                                    Icon(
                                        imageVector = if (isRecording) Icons.Outlined.Stop else Icons.Outlined.Mic,
                                        contentDescription = null,
                                        tint = if (isRecording) MaterialTheme.colorScheme.error else MaterialTheme.colorScheme.onSurface,
                                        modifier = Modifier.size(18.dp),
                                    )
                                    Spacer(modifier = Modifier.size(6.dp))
                                    Text(
                                        text = if (isRecording) {
                                            stringResource(R.string.chat_voice_tap_to_stop)
                                        } else {
                                            stringResource(R.string.chat_voice_tap_to_record)
                                        },
                                        style = MaterialTheme.typography.labelLarge,
                                        color = if (isRecording) MaterialTheme.colorScheme.error else MaterialTheme.colorScheme.onSurface,
                                    )
                                }
                            }
                        } else {
                            Surface(
                                shape = RoundedCornerShape(8.dp),
                                color = LanStashTheme.palette.card,
                                border = BorderStroke(1.dp, LanStashTheme.palette.edge),
                                modifier = Modifier
                                    .weight(1f)
                                    .heightIn(min = 40.dp, max = 112.dp),
                            ) {
                                Box(
                                    modifier = Modifier
                                        .fillMaxWidth()
                                        .padding(horizontal = 12.dp, vertical = 9.dp),
                                    contentAlignment = Alignment.CenterStart,
                                ) {
                                    if (composerText.isEmpty()) {
                                        Text(
                                            text = stringResource(R.string.chat_message_hint),
                                            style = MaterialTheme.typography.bodyMedium,
                                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                                        )
                                    }
                                    BasicTextField(
                                        value = composerText,
                                        onValueChange = { composerText = it },
                                        textStyle = MaterialTheme.typography.bodyMedium.copy(
                                            color = MaterialTheme.colorScheme.onSurface,
                                        ),
                                        cursorBrush = SolidColor(LanStashTheme.palette.accent),
                                        maxLines = 4,
                                        modifier = Modifier
                                            .fillMaxWidth()
                                            .clickable {
                                                if (composerDrawer != ChatComposerDrawer.NONE) {
                                                    composerDrawer = ChatComposerDrawer.NONE
                                                }
                                            },
                                    )
                                }
                            }
                        }

                        IconButton(
                            onClick = {
                                voiceInputMode = false
                                if (composerDrawer == ChatComposerDrawer.EMOJI) {
                                    composerDrawer = ChatComposerDrawer.NONE
                                } else {
                                    keyboardController?.hide()
                                    composerDrawer = ChatComposerDrawer.EMOJI
                                }
                            },
                            modifier = Modifier.size(38.dp),
                        ) {
                            Icon(
                                imageVector = if (composerDrawer == ChatComposerDrawer.EMOJI) {
                                    Icons.Outlined.Keyboard
                                } else {
                                    Icons.Outlined.SentimentSatisfied
                                },
                                contentDescription = stringResource(R.string.chat_emoji_picker),
                                tint = if (composerDrawer == ChatComposerDrawer.EMOJI) {
                                    LanStashTheme.palette.accent
                                } else {
                                    MaterialTheme.colorScheme.onSurface
                                },
                                modifier = Modifier.size(24.dp),
                            )
                        }

                        if (composerText.isNotBlank() && !voiceInputMode) {
                            Button(
                                enabled = !currentChannel.encrypted,
                                onClick = {
                                    val text = composerText.trim()
                                    composerText = ""
                                    composerDrawer = ChatComposerDrawer.NONE
                                    scope.launch {
                                        repository.sendMessage(currentChannel.channelId, text)
                                        loadPosts(currentChannel)
                                    }
                                },
                                shape = RoundedCornerShape(8.dp),
                                contentPadding = PaddingValues(horizontal = 14.dp, vertical = 0.dp),
                                modifier = Modifier.height(36.dp),
                            ) {
                                Text(
                                    text = stringResource(R.string.action_send),
                                    style = MaterialTheme.typography.labelLarge,
                                )
                            }
                        } else {
                            IconButton(
                                onClick = {
                                    if (composerDrawer == ChatComposerDrawer.MORE) {
                                        composerDrawer = ChatComposerDrawer.NONE
                                    } else {
                                        keyboardController?.hide()
                                        composerDrawer = ChatComposerDrawer.MORE
                                    }
                                },
                                modifier = Modifier.size(38.dp),
                            ) {
                                Icon(
                                    imageVector = Icons.Outlined.AddCircleOutline,
                                    contentDescription = stringResource(R.string.chat_more_actions),
                                    tint = if (composerDrawer == ChatComposerDrawer.MORE) {
                                        LanStashTheme.palette.accent
                                    } else {
                                        MaterialTheme.colorScheme.onSurface
                                    },
                                    modifier = Modifier.size(24.dp),
                                )
                            }
                        }
                    }

                    // 微信风格表情选择面板
                    if (composerDrawer == ChatComposerDrawer.EMOJI) {
                        HorizontalDivider(color = LanStashTheme.palette.separator)
                        Column(
                            modifier = Modifier
                                .fillMaxWidth()
                                .background(LanStashTheme.palette.content)
                                .padding(horizontal = 10.dp, vertical = 10.dp),
                        ) {
                            LazyVerticalGrid(
                                columns = GridCells.Fixed(7),
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .height(176.dp),
                                horizontalArrangement = Arrangement.spacedBy(4.dp),
                                verticalArrangement = Arrangement.spacedBy(6.dp),
                            ) {
                                items(QUICK_CHAT_EMOJIS) { emoji ->
                                    Box(
                                        modifier = Modifier
                                            .clip(RoundedCornerShape(8.dp))
                                            .clickable { composerText += emoji }
                                            .padding(vertical = 4.dp),
                                        contentAlignment = Alignment.Center,
                                    ) {
                                        Text(text = emoji, fontSize = 24.sp)
                                    }
                                }
                            }
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.End,
                            ) {
                                IconButton(
                                    enabled = composerText.isNotEmpty(),
                                    onClick = {
                                        if (composerText.isNotEmpty()) {
                                            val lastCharCount = Character.charCount(composerText.codePointBefore(composerText.length))
                                            composerText = composerText.dropLast(lastCharCount)
                                        }
                                    },
                                ) {
                                    Icon(
                                        imageVector = Icons.AutoMirrored.Outlined.Backspace,
                                        contentDescription = stringResource(R.string.action_delete),
                                    )
                                }
                            }
                        }
                    }

                    // 微信风格“+”扩展面板（相册图片视频 / 发送文件）
                    if (composerDrawer == ChatComposerDrawer.MORE) {
                        HorizontalDivider(color = LanStashTheme.palette.separator)
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .background(LanStashTheme.palette.content)
                                .padding(horizontal = 24.dp, vertical = 18.dp),
                            horizontalArrangement = Arrangement.spacedBy(28.dp),
                        ) {
                            ChatMoreDrawerTile(
                                icon = Icons.Outlined.PhotoLibrary,
                                label = stringResource(R.string.chat_more_album),
                                onClick = {
                                    composerDrawer = ChatComposerDrawer.NONE
                                    attachmentLauncher.launch(arrayOf("image/*", "video/*"))
                                },
                            )
                            ChatMoreDrawerTile(
                                icon = Icons.Outlined.Folder,
                                label = stringResource(R.string.chat_more_file),
                                onClick = {
                                    composerDrawer = ChatComposerDrawer.NONE
                                    attachmentLauncher.launch(arrayOf("*/*"))
                                },
                            )
                        }
                    }
                }
            }
        }
    }

    if (showStartChatSheet) {
        val currentUserId = remember(users, workspace.profile.username) {
            users.values
                .firstOrNull { it.username.equals(workspace.profile.username, ignoreCase = true) }
                ?.userId
        }
        val selectableUsers = remember(users, currentUserId) {
            users.values
                .filter { !it.deleted && it.userId != currentUserId && !it.username.equals("synobot", ignoreCase = true) }
                .sortedBy { it.displayName.lowercase() }
        }
        var userQuery by remember { mutableStateOf("") }
        var selectedUserIds by remember { mutableStateOf<Set<Int>>(emptySet()) }
        var groupName by remember { mutableStateOf("") }
        var submitting by remember { mutableStateOf(false) }
        val filteredUsers = remember(selectableUsers, userQuery) {
            val q = userQuery.trim()
            if (q.isEmpty()) {
                selectableUsers
            } else {
                selectableUsers.filter {
                    it.displayName.contains(q, ignoreCase = true) ||
                        it.username.contains(q, ignoreCase = true)
                }
            }
        }
        val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)
        ModalBottomSheet(
            sheetState = sheetState,
            onDismissRequest = { if (!submitting) showStartChatSheet = false },
            containerColor = LanStashTheme.palette.surface,
            shape = RoundedCornerShape(topStart = 24.dp, topEnd = 24.dp),
        ) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 20.dp, vertical = 8.dp),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                Text(
                    text = stringResource(R.string.chat_start_conversation),
                    style = MaterialTheme.typography.titleMedium,
                )
                Text(
                    text = stringResource(R.string.chat_start_conversation_hint),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                LanStashSearchBar(
                    query = userQuery,
                    onQueryChange = { userQuery = it },
                    placeholder = stringResource(R.string.chat_search_users_hint),
                    onSubmit = {},
                    modifier = Modifier.fillMaxWidth(),
                )
                if (selectedUserIds.size >= 2) {
                    OutlinedTextField(
                        value = groupName,
                        onValueChange = { groupName = it },
                        label = { Text(stringResource(R.string.chat_group_name_optional)) },
                        singleLine = true,
                        shape = RoundedCornerShape(10.dp),
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
                LazyColumn(
                    modifier = Modifier
                        .fillMaxWidth()
                        .heightIn(min = 160.dp, max = 320.dp),
                    verticalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    if (filteredUsers.isEmpty()) {
                        item {
                            Text(
                                text = stringResource(R.string.chat_no_matching_users),
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                modifier = Modifier.padding(vertical = 20.dp),
                            )
                        }
                    } else {
                        items(filteredUsers, key = { it.userId }) { user ->
                            val isSelected = user.userId in selectedUserIds
                            LanStashCard(
                                selected = isSelected,
                                contentPadding = PaddingValues(horizontal = 12.dp, vertical = 8.dp),
                                modifier = Modifier.fillMaxWidth(),
                                onClick = {
                                    selectedUserIds = if (isSelected) {
                                        selectedUserIds - user.userId
                                    } else {
                                        selectedUserIds + user.userId
                                    }
                                },
                            ) {
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    verticalAlignment = Alignment.CenterVertically,
                                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                                ) {
                                    ChatAvatarCircle(
                                        letter = user.displayName.firstOrNull()?.uppercaseChar()?.toString() ?: "?",
                                        isMine = false,
                                    )
                                    Column(modifier = Modifier.weight(1f)) {
                                        Text(
                                            text = user.displayName,
                                            style = MaterialTheme.typography.titleSmall,
                                            maxLines = 1,
                                            overflow = TextOverflow.Ellipsis,
                                        )
                                        if (user.username.isNotBlank() && !user.username.equals(user.displayName, ignoreCase = true)) {
                                            Text(
                                                text = "@${user.username}",
                                                style = MaterialTheme.typography.bodySmall,
                                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                                maxLines = 1,
                                            )
                                        }
                                    }
                                    Checkbox(
                                        checked = isSelected,
                                        onCheckedChange = { checked ->
                                            selectedUserIds = if (checked) {
                                                selectedUserIds + user.userId
                                            } else {
                                                selectedUserIds - user.userId
                                            }
                                        },
                                    )
                                }
                            }
                        }
                    }
                }
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(bottom = 16.dp),
                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    TextButton(
                        enabled = !submitting,
                        onClick = { showStartChatSheet = false },
                        modifier = Modifier.weight(1f),
                    ) {
                        Text(stringResource(R.string.action_cancel))
                    }
                    Button(
                        enabled = selectedUserIds.isNotEmpty() && !submitting,
                        onClick = {
                            val chosenIds = selectedUserIds.toList()
                            submitting = true
                            scope.launch {
                                val result = if (chosenIds.size == 1) {
                                    repository.startDirectConversation(chosenIds.first(), channels)
                                } else {
                                    val defaultTitle = chosenIds.mapNotNull { users[it]?.displayName }
                                        .joinToString("、")
                                        .take(40)
                                        .ifBlank { "Group" }
                                    val resolvedTitle = groupName.trim().ifBlank { defaultTitle }
                                    repository.createPrivateGroup(resolvedTitle, chosenIds.map { it.toString() })
                                }
                                submitting = false
                                showStartChatSheet = false
                                val loadedUsers = runCatching { repository.listUsers().associateBy { it.userId } }.getOrDefault(users)
                                users = loadedUsers
                                channels = runCatching { repository.listChannels(knownUsers = loadedUsers) }.getOrDefault(channels)
                                if (result is MutationResult.ConfirmedSuccess) {
                                    activeChannelId = result.value
                                }
                            }
                        },
                        shape = RoundedCornerShape(10.dp),
                        modifier = Modifier.weight(2f),
                    ) {
                        if (submitting) {
                            CircularProgressIndicator(modifier = Modifier.size(16.dp), strokeWidth = 2.dp, color = Color.White)
                            Spacer(modifier = Modifier.size(6.dp))
                        }
                        Text(
                            text = when (selectedUserIds.size) {
                                0 -> stringResource(R.string.chat_select_contacts)
                                1 -> stringResource(R.string.chat_start_direct_action)
                                else -> stringResource(R.string.chat_start_group_action, selectedUserIds.size)
                            },
                        )
                    }
                }
            }
        }
    }

    editingPost?.let { post ->
        var text by remember(post.postId) { mutableStateOf(post.message) }
        AlertDialog(
            onDismissRequest = { editingPost = null },
            containerColor = LanStashTheme.palette.surface,
            title = { Text(stringResource(R.string.action_edit)) },
            text = { OutlinedTextField(value = text, onValueChange = { text = it }, shape = RoundedCornerShape(10.dp)) },
            confirmButton = {
                Button(onClick = {
                    editingPost = null
                    scope.launch {
                        repository.editMessage(post.channelId, post.postId, text.trim())
                        activeChannel?.let(::loadPosts)
                    }
                }) { Text(stringResource(R.string.action_save)) }
            },
            dismissButton = { TextButton(onClick = { editingPost = null }) { Text(stringResource(R.string.action_cancel)) } },
        )
    }

    deletingPost?.let { post ->
        LanStashDestructiveConfirmDialog(
            title = stringResource(R.string.action_delete),
            message = stringResource(R.string.chat_delete_confirm),
            confirmLabel = stringResource(R.string.action_delete),
            onConfirm = {
                deletingPost = null
                scope.launch {
                    repository.deleteMessage(post.postId)
                    activeChannel?.let(::loadPosts)
                }
            },
            onDismiss = { deletingPost = null },
        )
    }

    previewingMediaPostId?.let { targetId ->
        val mediaPosts = remember(posts) {
            posts.filter { it.isImageAttachment || it.isVideoAttachment }
        }
        ChatMediaPreviewDialog(
            mediaPosts = mediaPosts,
            initialPostId = targetId,
            workspace = workspace,
            repository = repository,
            onDownload = ::requestDownloadAttachment,
            onDismiss = { previewingMediaPostId = null },
        )
    }
}

@Composable
private fun ChatInlineMediaAttachment(
    post: ChatPost,
    isMine: Boolean,
    contentColor: Color,
    repository: ChatRepository,
    thumbCache: LruCache<String, Bitmap>,
    thumbSemaphore: Semaphore,
    onDownload: () -> Unit,
) {
    var bitmap by remember(post.postId) { mutableStateOf(thumbCache.get(post.postId)) }
    var loading by remember(post.postId) { mutableStateOf(bitmap == null) }

    LaunchedEffect(post.postId) {
        if (bitmap != null) {
            loading = false
            return@LaunchedEffect
        }
        loading = true
        val decoded = withContext(Dispatchers.IO) {
            thumbSemaphore.withPermit {
                val thumbBytes = repository.loadAttachmentThumbnail(post.postId, size = "lg")
                val fromThumb = thumbBytes?.let { decodeSampledBitmap(it, 520) }
                if (fromThumb != null) {
                    fromThumb
                } else if (post.isImageAttachment) {
                    val originalBytes = runCatching {
                        repository.loadAttachmentBytes(post.postId, maxBytes = 20L * 1024L * 1024L)
                    }.getOrNull()
                    originalBytes?.let { decodeSampledBitmap(it, 520) }
                } else {
                    null
                }
            }
        }
        if (decoded != null) {
            thumbCache.put(post.postId, decoded)
            bitmap = decoded
        }
        loading = false
    }

    Column(
        modifier = Modifier.width(204.dp),
        verticalArrangement = Arrangement.spacedBy(5.dp),
    ) {
        Box(
            modifier = Modifier
                .fillMaxWidth()
                .height(164.dp)
                .clip(RoundedCornerShape(10.dp))
                .background(
                    if (post.isVideoAttachment && bitmap == null) {
                        Color(0xFF1A2230)
                    } else if (isMine) {
                        Color.White.copy(alpha = 0.16f)
                    } else {
                        LanStashTheme.palette.glassTint
                    },
                ),
            contentAlignment = Alignment.Center,
        ) {
            val loadedBitmap = bitmap
            when {
                loadedBitmap != null -> {
                    Image(
                        bitmap = loadedBitmap.asImageBitmap(),
                        contentDescription = post.fileName,
                        contentScale = ContentScale.Crop,
                        modifier = Modifier.fillMaxSize(),
                    )
                }
                loading -> {
                    CircularProgressIndicator(
                        modifier = Modifier.size(24.dp),
                        strokeWidth = 2.dp,
                        color = if (isMine) Color.White else LanStashTheme.palette.accent,
                    )
                }
                post.isVideoAttachment -> {
                    Icon(
                        imageVector = Icons.Outlined.Videocam,
                        contentDescription = post.fileName,
                        tint = Color.White.copy(alpha = 0.55f),
                        modifier = Modifier.size(36.dp),
                    )
                }
                else -> {
                    Icon(
                        imageVector = Icons.Outlined.BrokenImage,
                        contentDescription = post.fileName,
                        tint = contentColor.copy(alpha = 0.65f),
                        modifier = Modifier.size(28.dp),
                    )
                }
            }

            if (post.isVideoAttachment && !loading) {
                Box(
                    modifier = Modifier
                        .size(44.dp)
                        .clip(CircleShape)
                        .background(Color.Black.copy(alpha = 0.55f)),
                    contentAlignment = Alignment.Center,
                ) {
                    Icon(
                        imageVector = Icons.Outlined.PlayArrow,
                        contentDescription = stringResource(R.string.chat_video_play),
                        tint = Color.White,
                        modifier = Modifier.size(26.dp),
                    )
                }
            }
        }

        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 4.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            Text(
                text = post.fileName.orEmpty(),
                style = MaterialTheme.typography.labelSmall,
                color = contentColor.copy(alpha = 0.9f),
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
                modifier = Modifier.weight(1f),
            )
            Box(
                modifier = Modifier
                    .clip(CircleShape)
                    .clickable(onClick = onDownload)
                    .padding(3.dp),
                contentAlignment = Alignment.Center,
            ) {
                Icon(
                    imageVector = Icons.Outlined.Download,
                    contentDescription = stringResource(R.string.action_download),
                    tint = contentColor.copy(alpha = 0.9f),
                    modifier = Modifier.size(16.dp),
                )
            }
        }
    }
}

@Composable
private fun ChatMoreDrawerTile(
    icon: ImageVector,
    label: String,
    onClick: () -> Unit,
) {
    Column(
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(6.dp),
        modifier = Modifier
            .clip(RoundedCornerShape(12.dp))
            .clickable(onClick = onClick)
            .padding(4.dp),
    ) {
        Surface(
            shape = RoundedCornerShape(14.dp),
            color = LanStashTheme.palette.surface,
            border = BorderStroke(1.dp, LanStashTheme.palette.edge),
            modifier = Modifier.size(56.dp),
        ) {
            Box(contentAlignment = Alignment.Center) {
                Icon(
                    imageVector = icon,
                    contentDescription = label,
                    tint = LanStashTheme.palette.accent,
                    modifier = Modifier.size(26.dp),
                )
            }
        }
        Text(
            text = label,
            style = MaterialTheme.typography.labelSmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
    }
}

@Composable
private fun ChatAvatarCircle(
    letter: String,
    isMine: Boolean,
) {
    Box(
        modifier = Modifier
            .size(36.dp)
            .clip(CircleShape)
            .background(
                if (isMine) {
                    LanStashTheme.palette.accent.copy(alpha = 0.18f)
                } else {
                    LanStashTheme.palette.glassTint
                },
            ),
        contentAlignment = Alignment.Center,
    ) {
        Text(
            text = letter,
            style = MaterialTheme.typography.labelLarge,
            color = LanStashTheme.palette.accent,
        )
    }
}
