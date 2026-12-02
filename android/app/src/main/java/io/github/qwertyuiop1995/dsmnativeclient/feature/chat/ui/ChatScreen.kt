package io.github.qwertyuiop1995.dsmnativeclient.feature.chat.ui

import android.Manifest
import android.content.pm.PackageManager
import android.media.MediaPlayer
import android.media.MediaRecorder
import android.os.Build
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Add
import androidx.compose.material.icons.outlined.ArrowBack
import androidx.compose.material.icons.outlined.AttachFile
import androidx.compose.material.icons.outlined.DeleteOutline
import androidx.compose.material.icons.outlined.Edit
import androidx.compose.material.icons.outlined.Mic
import androidx.compose.material.icons.outlined.PlayArrow
import androidx.compose.material.icons.outlined.PushPin
import androidx.compose.material.icons.outlined.Refresh
import androidx.compose.material.icons.outlined.Send
import androidx.compose.material.icons.outlined.Stop
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashCard
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDestructiveConfirmDialog
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashPillBadge
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashSearchBar
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashStateContainer
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.PageLoadState
import io.github.qwertyuiop1995.dsmnativeclient.core.model.WorkspaceSection
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.data.ChatRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.model.ChatChannel
import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.model.ChatPost
import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.model.ChatUser
import io.github.qwertyuiop1995.dsmnativeclient.localization.localize
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme
import java.io.File
import kotlinx.coroutines.launch

@Composable
fun ChatScreen(
    workspace: ConnectedWorkspace,
    modifier: Modifier = Modifier,
) {
    val context = LocalContext.current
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

    var channels by remember(workspace.owner) { mutableStateOf<List<ChatChannel>>(emptyList()) }
    var users by remember(workspace.owner) { mutableStateOf<Map<Int, ChatUser>>(emptyMap()) }
    var activeChannel by remember(workspace.owner) { mutableStateOf<ChatChannel?>(null) }
    var posts by remember(workspace.owner) { mutableStateOf<List<ChatPost>>(emptyList()) }
    var searchQuery by remember(workspace.owner) { mutableStateOf("") }
    var composerText by remember(workspace.owner) { mutableStateOf("") }
    var loading by remember(workspace.owner) { mutableStateOf(true) }
    var errorFailure by remember(workspace.owner) { mutableStateOf<DsmFailure?>(null) }

    var showCreateGroupDialog by remember { mutableStateOf(false) }
    var editingPost by remember { mutableStateOf<ChatPost?>(null) }
    var deletingPost by remember { mutableStateOf<ChatPost?>(null) }

    // 主动语音录制状态（绝不自动开麦，录完可试听再确认发送）。
    var isRecording by remember { mutableStateOf(false) }
    var recorder by remember { mutableStateOf<MediaRecorder?>(null) }
    var recordedVoiceFile by remember { mutableStateOf<File?>(null) }

    fun loadChannels() {
        scope.launch {
            loading = true
            errorFailure = null
            try {
                users = runCatching { repository.listUsers().associateBy { it.userId } }.getOrDefault(emptyMap())
                channels = repository.listChannels()
            } catch (error: DsmFailure) {
                errorFailure = error
            } finally {
                loading = false
            }
        }
    }

    fun loadPosts(channel: ChatChannel) {
        scope.launch {
            loading = true
            errorFailure = null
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
                errorFailure = error
            } finally {
                loading = false
            }
        }
    }

    LaunchedEffect(workspace.owner) { loadChannels() }
    LaunchedEffect(activeChannel?.channelId) { activeChannel?.let(::loadPosts) }

    DisposableEffect(workspace.owner) {
        val ws = runCatching {
            repository.openRealtime {
                activeChannel?.let(::loadPosts) ?: loadChannels()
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
            val name = uri.lastPathSegment?.substringAfterLast('/')?.ifBlank { "attachment.bin" } ?: "attachment.bin"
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
                    IconButton(onClick = { showCreateGroupDialog = true }) {
                        Icon(Icons.Outlined.Add, contentDescription = stringResource(R.string.chat_new_group))
                    }
                    IconButton(onClick = { loadChannels() }) {
                        Icon(Icons.Outlined.Refresh, contentDescription = stringResource(R.string.action_refresh))
                    }
                }
            }
            val pageState = when {
                loading -> PageLoadState.LOADING
                errorFailure != null -> PageLoadState.ERROR
                channels.isEmpty() -> PageLoadState.EMPTY
                else -> PageLoadState.CONTENT
            }
            LanStashStateContainer(
                state = pageState,
                modifier = Modifier.weight(1f),
                errorTitle = errorFailure?.localize(context)?.message ?: stringResource(R.string.state_error_title),
                errorDescription = errorFailure?.localize(context)?.recovery,
                onRetry = { loadChannels() },
            ) {
                LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    items(channels, key = { it.channelId }) { channel ->
                        LanStashCard(
                            modifier = Modifier.fillMaxWidth(),
                            onClick = { activeChannel = channel },
                        ) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Column(modifier = Modifier.weight(1f)) {
                                    Text(
                                        text = channel.name.ifBlank { stringResource(R.string.chat_direct_conversation) },
                                        style = MaterialTheme.typography.titleSmall,
                                        maxLines = 1,
                                        overflow = TextOverflow.Ellipsis,
                                    )
                                    if (channel.purpose.isNotBlank()) {
                                        Text(
                                            text = channel.purpose,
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
        Column(modifier = modifier.fillMaxSize()) {
            Surface(color = LanStashTheme.palette.surface) {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 8.dp, vertical = 8.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    IconButton(onClick = { activeChannel = null; searchQuery = "" }) {
                        Icon(Icons.Outlined.ArrowBack, contentDescription = stringResource(R.string.action_back))
                    }
                    Text(
                        text = currentChannel.name.ifBlank { stringResource(R.string.chat_direct_conversation) },
                        style = MaterialTheme.typography.titleMedium,
                        modifier = Modifier.weight(1f),
                    )
                    IconButton(onClick = { loadPosts(currentChannel) }) {
                        Icon(Icons.Outlined.Refresh, contentDescription = stringResource(R.string.action_refresh))
                    }
                }
            }
            LanStashSearchBar(
                query = searchQuery,
                onQueryChange = { searchQuery = it },
                placeholder = stringResource(R.string.chat_search_hint),
                onSubmit = { loadPosts(currentChannel) },
                modifier = Modifier.padding(horizontal = 16.dp, vertical = 6.dp),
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
                LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    items(posts, key = { it.postId }) { post ->
                        val author = users[post.creatorId]?.displayName ?: "#${post.creatorId}"
                        LanStashCard(modifier = Modifier.fillMaxWidth()) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Text(text = author, style = MaterialTheme.typography.labelLarge, color = LanStashTheme.palette.accent)
                                Row {
                                    IconButton(onClick = {
                                        scope.launch {
                                            repository.setPin(currentChannel.channelId, post.postId, pin = !post.isSticky)
                                            loadPosts(currentChannel)
                                        }
                                    }) {
                                        Icon(Icons.Outlined.PushPin, contentDescription = stringResource(R.string.chat_pin), modifier = Modifier.size(18.dp))
                                    }
                                    IconButton(onClick = { editingPost = post }) {
                                        Icon(Icons.Outlined.Edit, contentDescription = stringResource(R.string.action_edit), modifier = Modifier.size(18.dp))
                                    }
                                    IconButton(onClick = { deletingPost = post }) {
                                        Icon(Icons.Outlined.DeleteOutline, contentDescription = stringResource(R.string.action_delete), modifier = Modifier.size(18.dp))
                                    }
                                }
                            }
                            if (!post.fileName.isNullOrBlank()) {
                                LanStashPillBadge(label = post.fileName)
                                Spacer(modifier = Modifier.height(4.dp))
                            }
                            if (post.message.isNotBlank()) {
                                Text(text = post.message, style = MaterialTheme.typography.bodyMedium)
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

            Surface(color = LanStashTheme.palette.surface) {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 12.dp, vertical = 8.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    IconButton(onClick = { attachmentLauncher.launch(arrayOf("*/*")) }) {
                        Icon(Icons.Outlined.AttachFile, contentDescription = stringResource(R.string.chat_attach))
                    }
                    IconButton(onClick = {
                        if (isRecording) {
                            runCatching { recorder?.stop(); recorder?.release() }
                            recorder = null
                            isRecording = false
                        } else if (ContextCompat.checkSelfPermission(context, Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED) {
                            startRecording()
                        } else {
                            audioPermissionLauncher.launch(Manifest.permission.RECORD_AUDIO)
                        }
                    }) {
                        Icon(
                            imageVector = if (isRecording) Icons.Outlined.Stop else Icons.Outlined.Mic,
                            contentDescription = stringResource(R.string.chat_voice_record),
                            tint = if (isRecording) MaterialTheme.colorScheme.error else MaterialTheme.colorScheme.onSurface,
                        )
                    }
                    OutlinedTextField(
                        value = composerText,
                        onValueChange = { composerText = it },
                        placeholder = { Text(stringResource(R.string.chat_message_hint)) },
                        singleLine = true,
                        shape = RoundedCornerShape(12.dp),
                        modifier = Modifier.weight(1f),
                    )
                    IconButton(
                        enabled = composerText.isNotBlank() && !currentChannel.encrypted,
                        onClick = {
                            val text = composerText.trim()
                            composerText = ""
                            scope.launch {
                                repository.sendMessage(currentChannel.channelId, text)
                                loadPosts(currentChannel)
                            }
                        },
                    ) {
                        Icon(Icons.Outlined.Send, contentDescription = stringResource(R.string.action_send), tint = LanStashTheme.palette.accent)
                    }
                }
            }
        }
    }

    if (showCreateGroupDialog) {
        var groupName by remember { mutableStateOf("") }
        AlertDialog(
            onDismissRequest = { showCreateGroupDialog = false },
            containerColor = LanStashTheme.palette.surface,
            title = { Text(stringResource(R.string.chat_new_group)) },
            text = {
                OutlinedTextField(
                    value = groupName,
                    onValueChange = { groupName = it },
                    label = { Text(stringResource(R.string.chat_group_name)) },
                    singleLine = true,
                    shape = RoundedCornerShape(10.dp),
                )
            },
            confirmButton = {
                Button(onClick = {
                    showCreateGroupDialog = false
                    scope.launch {
                        repository.createPrivateGroup(groupName.trim(), emptyList())
                        loadChannels()
                    }
                }) { Text(stringResource(R.string.action_confirm)) }
            },
            dismissButton = { TextButton(onClick = { showCreateGroupDialog = false }) { Text(stringResource(R.string.action_cancel)) } },
        )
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
}
