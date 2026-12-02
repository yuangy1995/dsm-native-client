package io.github.qwertyuiop1995.dsmnativeclient.feature.downloads.ui

import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.horizontalScroll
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
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Add
import androidx.compose.material.icons.outlined.DeleteOutline
import androidx.compose.material.icons.outlined.Download
import androidx.compose.material.icons.outlined.Folder
import androidx.compose.material.icons.outlined.Pause
import androidx.compose.material.icons.outlined.PlayArrow
import androidx.compose.material.icons.outlined.Refresh
import androidx.compose.material.icons.outlined.UploadFile
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Checkbox
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalClipboardManager
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashCard
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashProgressCard
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashSearchBar
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashStateContainer
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.PageLoadState
import io.github.qwertyuiop1995.dsmnativeclient.core.model.WorkspaceSection
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.feature.downloads.data.*
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.ui.formatByteSize
import io.github.qwertyuiop1995.dsmnativeclient.localization.localize
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme
import kotlinx.coroutines.launch

private enum class DownloadsTab { TASKS, BT_SEARCH, RSS }

@Composable
fun DownloadsScreen(
    workspace: ConnectedWorkspace,
    modifier: Modifier = Modifier,
) {
    val context = LocalContext.current
    val clipboard = LocalClipboardManager.current
    val scope = rememberCoroutineScope()
    val repository = remember(workspace.owner) { DownloadStationRepository(workspace) }

    if (!workspace.isModuleAllowed(WorkspaceSection.DOWNLOADS)) {
        LanStashStateContainer(
            state = PageLoadState.EMPTY,
            emptyTitle = stringResource(R.string.module_unavailable_title),
            emptyDescription = stringResource(R.string.module_unavailable_downloads),
            modifier = modifier,
        ) {}
        return
    }

    var activeTab by remember(workspace.owner) { mutableStateOf(DownloadsTab.TASKS) }
    var tasks by remember(workspace.owner) { mutableStateOf<List<DownloadTaskItem>>(emptyList()) }
    var stats by remember(workspace.owner) { mutableStateOf(DownloadStats(0, 0)) }
    var rssSites by remember(workspace.owner) { mutableStateOf<List<RssSite>>(emptyList()) }
    var btQuery by remember(workspace.owner) { mutableStateOf("") }
    var btResults by remember(workspace.owner) { mutableStateOf<List<BtSearchResult>>(emptyList()) }
    var loading by remember(workspace.owner) { mutableStateOf(true) }
    var errorFailure by remember(workspace.owner) { mutableStateOf<DsmFailure?>(null) }

    var showCreateUrlDialog by remember { mutableStateOf(false) }
    var editDestTask by remember { mutableStateOf<DownloadTaskItem?>(null) }
    var deleteTask by remember { mutableStateOf<DownloadTaskItem?>(null) }

    fun loadCurrent() {
        scope.launch {
            loading = true
            errorFailure = null
            try {
                when (activeTab) {
                    DownloadsTab.TASKS -> {
                        stats = runCatching { repository.getStats() }.getOrDefault(DownloadStats(0, 0))
                        tasks = repository.listTasks()
                    }
                    DownloadsTab.RSS -> rssSites = repository.listRssSites()
                    DownloadsTab.BT_SEARCH -> if (btQuery.isNotBlank()) btResults = repository.btSearch(btQuery)
                }
            } catch (error: DsmFailure) {
                errorFailure = error
            } finally {
                loading = false
            }
        }
    }

    LaunchedEffect(workspace.owner, activeTab) { loadCurrent() }

    val torrentPicker = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri == null) return@rememberLauncherForActivityResult
        scope.launch {
            val resolver = context.contentResolver
            val name = uri.lastPathSegment?.substringAfterLast('/')?.ifBlank { "task.torrent" } ?: "task.torrent"
            val size = resolver.openAssetFileDescriptor(uri, "r")?.use { it.length }?.takeIf { it > 0 } ?: 0L
            repository.createFromFile(
                filename = name,
                contentType = resolver.getType(uri),
                contentLength = size,
                destination = null,
                openInputStream = { requireNotNull(resolver.openInputStream(uri)) },
            )
            loadCurrent()
        }
    }

    Column(modifier = modifier.fillMaxSize()) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .horizontalScroll(rememberScrollState())
                .padding(horizontal = 16.dp, vertical = 8.dp),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            FilterChip(selected = activeTab == DownloadsTab.TASKS, onClick = { activeTab = DownloadsTab.TASKS }, label = { Text(stringResource(R.string.downloads_tab_tasks)) })
            FilterChip(selected = activeTab == DownloadsTab.BT_SEARCH, onClick = { activeTab = DownloadsTab.BT_SEARCH }, label = { Text(stringResource(R.string.downloads_tab_bt)) })
            FilterChip(selected = activeTab == DownloadsTab.RSS, onClick = { activeTab = DownloadsTab.RSS }, label = { Text(stringResource(R.string.downloads_tab_rss)) })
            OutlinedButton(onClick = { showCreateUrlDialog = true }, shape = RoundedCornerShape(10.dp)) {
                Icon(Icons.Outlined.Add, contentDescription = null, modifier = Modifier.size(16.dp))
                Text(stringResource(R.string.downloads_add_link))
            }
            IconButton(onClick = { torrentPicker.launch(arrayOf("*/*")) }) {
                Icon(Icons.Outlined.UploadFile, contentDescription = stringResource(R.string.downloads_add_torrent))
            }
            IconButton(onClick = { loadCurrent() }) {
                Icon(Icons.Outlined.Refresh, contentDescription = stringResource(R.string.action_refresh))
            }
        }

        if (activeTab == DownloadsTab.TASKS) {
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 16.dp, vertical = 4.dp),
                horizontalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                Text(
                    text = "↓ ${formatByteSize(stats.downloadSpeed)}/s",
                    style = MaterialTheme.typography.labelLarge,
                    color = LanStashTheme.palette.accent,
                )
                Text(
                    text = "↑ ${formatByteSize(stats.uploadSpeed)}/s",
                    style = MaterialTheme.typography.labelLarge,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
        }

        if (activeTab == DownloadsTab.BT_SEARCH) {
            LanStashSearchBar(
                query = btQuery,
                onQueryChange = { btQuery = it },
                placeholder = stringResource(R.string.downloads_bt_search_hint),
                onSubmit = { loadCurrent() },
                modifier = Modifier.padding(horizontal = 16.dp, vertical = 6.dp),
            )
        }

        val pageState = when {
            loading -> PageLoadState.LOADING
            errorFailure != null -> PageLoadState.ERROR
            activeTab == DownloadsTab.TASKS && tasks.isEmpty() -> PageLoadState.EMPTY
            activeTab == DownloadsTab.RSS && rssSites.isEmpty() -> PageLoadState.EMPTY
            activeTab == DownloadsTab.BT_SEARCH && btResults.isEmpty() -> PageLoadState.EMPTY
            else -> PageLoadState.CONTENT
        }

        LanStashStateContainer(
            state = pageState,
            modifier = Modifier.weight(1f),
            errorTitle = errorFailure?.localize(context)?.message ?: stringResource(R.string.state_error_title),
            errorDescription = errorFailure?.localize(context)?.recovery,
            onRetry = { loadCurrent() },
        ) {
            when (activeTab) {
                DownloadsTab.TASKS -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    items(tasks, key = { it.id }) { task ->
                        val isPaused = task.status.equals("paused", ignoreCase = true)
                        LanStashProgressCard(
                            title = task.title,
                            subtitle = "${task.status} · ${formatByteSize(task.downloadedBytes)} / ${formatByteSize(task.size)}",
                            progress = task.progress,
                            trailing = {
                                Row {
                                    IconButton(onClick = {
                                        scope.launch {
                                            repository.pauseOrResume(listOf(task.id), pause = !isPaused)
                                            loadCurrent()
                                        }
                                    }) {
                                        Icon(
                                            imageVector = if (isPaused) Icons.Outlined.PlayArrow else Icons.Outlined.Pause,
                                            contentDescription = stringResource(if (isPaused) R.string.action_resume else R.string.action_pause),
                                        )
                                    }
                                    IconButton(onClick = { editDestTask = task }) {
                                        Icon(Icons.Outlined.Folder, contentDescription = stringResource(R.string.downloads_edit_destination))
                                    }
                                    IconButton(onClick = { deleteTask = task }) {
                                        Icon(Icons.Outlined.DeleteOutline, contentDescription = stringResource(R.string.action_delete), tint = MaterialTheme.colorScheme.error)
                                    }
                                }
                            },
                        )
                    }
                }
                DownloadsTab.BT_SEARCH -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    items(btResults) { item ->
                        LanStashCard(modifier = Modifier.fillMaxWidth()) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Column(modifier = Modifier.weight(1f)) {
                                    Text(text = item.title, style = MaterialTheme.typography.titleSmall)
                                    Text(
                                        text = "${formatByteSize(item.size)} · S:${item.seeds} L:${item.leechs}",
                                        style = MaterialTheme.typography.bodySmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    )
                                }
                                IconButton(onClick = {
                                    scope.launch {
                                        repository.createFromUri(item.downloadUri)
                                        activeTab = DownloadsTab.TASKS
                                    }
                                }) {
                                    Icon(Icons.Outlined.Download, contentDescription = stringResource(R.string.action_download), tint = LanStashTheme.palette.accent)
                                }
                            }
                        }
                    }
                }
                DownloadsTab.RSS -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    items(rssSites, key = { it.id }) { site ->
                        LanStashCard(modifier = Modifier.fillMaxWidth()) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Text(text = site.title, style = MaterialTheme.typography.titleSmall, modifier = Modifier.weight(1f))
                                IconButton(onClick = { scope.launch { repository.refreshRssSite(site.id); loadCurrent() } }) {
                                    Icon(Icons.Outlined.Refresh, contentDescription = stringResource(R.string.action_refresh))
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    if (showCreateUrlDialog) {
        val clipText = remember {
            clipboard.getText()?.text?.trim()?.takeIf {
                it.startsWith("magnet:", ignoreCase = true) || it.startsWith("http://", ignoreCase = true) || it.startsWith("https://", ignoreCase = true)
            }.orEmpty()
        }
        var urlText by remember { mutableStateOf(clipText) }
        var destText by remember { mutableStateOf("") }
        AlertDialog(
            onDismissRequest = { showCreateUrlDialog = false },
            containerColor = LanStashTheme.palette.surface,
            title = { Text(stringResource(R.string.downloads_add_link)) },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedTextField(
                        value = urlText,
                        onValueChange = { urlText = it },
                        label = { Text(stringResource(R.string.downloads_link_label)) },
                        shape = RoundedCornerShape(10.dp),
                    )
                    OutlinedTextField(
                        value = destText,
                        onValueChange = { destText = it },
                        label = { Text(stringResource(R.string.files_destination_path)) },
                        singleLine = true,
                        shape = RoundedCornerShape(10.dp),
                    )
                }
            },
            confirmButton = {
                Button(onClick = {
                    showCreateUrlDialog = false
                    scope.launch {
                        repository.createFromUri(urlText, destText.takeIf { it.isNotBlank() })
                        loadCurrent()
                    }
                }) { Text(stringResource(R.string.action_confirm)) }
            },
            dismissButton = { TextButton(onClick = { showCreateUrlDialog = false }) { Text(stringResource(R.string.action_cancel)) } },
        )
    }

    editDestTask?.let { task ->
        var dest by remember(task.id) { mutableStateOf(task.destination) }
        AlertDialog(
            onDismissRequest = { editDestTask = null },
            containerColor = LanStashTheme.palette.surface,
            title = { Text(stringResource(R.string.downloads_edit_destination)) },
            text = {
                OutlinedTextField(
                    value = dest,
                    onValueChange = { dest = it },
                    label = { Text(stringResource(R.string.files_destination_path)) },
                    singleLine = true,
                    shape = RoundedCornerShape(10.dp),
                )
            },
            confirmButton = {
                Button(onClick = {
                    editDestTask = null
                    scope.launch {
                        repository.editDestination(task.id, dest)
                        loadCurrent()
                    }
                }) { Text(stringResource(R.string.action_save)) }
            },
            dismissButton = { TextButton(onClick = { editDestTask = null }) { Text(stringResource(R.string.action_cancel)) } },
        )
    }

    deleteTask?.let { task ->
        var moveIncomplete by remember { mutableStateOf(false) }
        AlertDialog(
            onDismissRequest = { deleteTask = null },
            containerColor = LanStashTheme.palette.surface,
            title = { Text(stringResource(R.string.action_delete)) },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Text(text = stringResource(R.string.downloads_remove_confirm, task.title))
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Checkbox(checked = moveIncomplete, onCheckedChange = { moveIncomplete = it })
                        Text(text = stringResource(R.string.downloads_move_incomplete), style = MaterialTheme.typography.bodySmall)
                    }
                }
            },
            confirmButton = {
                Button(onClick = {
                    deleteTask = null
                    scope.launch {
                        repository.deleteTasks(listOf(task.id), moveIncompleteFiles = moveIncomplete)
                        loadCurrent()
                    }
                }) { Text(stringResource(R.string.action_delete)) }
            },
            dismissButton = { TextButton(onClick = { deleteTask = null }) { Text(stringResource(R.string.action_cancel)) } },
        )
    }
}
