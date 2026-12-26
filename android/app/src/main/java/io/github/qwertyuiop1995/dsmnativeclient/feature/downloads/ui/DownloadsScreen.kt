package io.github.qwertyuiop1995.dsmnativeclient.feature.downloads.ui

import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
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
import androidx.compose.material.icons.outlined.CheckCircle
import androidx.compose.material.icons.outlined.DeleteOutline
import androidx.compose.material.icons.outlined.Download
import androidx.compose.material.icons.outlined.ExpandLess
import androidx.compose.material.icons.outlined.ExpandMore
import androidx.compose.material.icons.outlined.Folder
import androidx.compose.material.icons.outlined.MoreVert
import androidx.compose.material.icons.outlined.Pause
import androidx.compose.material.icons.outlined.PlayArrow
import androidx.compose.material.icons.outlined.Refresh
import androidx.compose.material.icons.outlined.Settings
import androidx.compose.material.icons.outlined.UploadFile
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Checkbox
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import android.content.ClipboardManager
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashCard
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDialogTextField
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDropdownItem
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDropdownMenu
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashModalDialog
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashPillBadge
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashProgressCard
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashSearchBar
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashStateContainer
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.ToastFeedbackBridge
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.PageLoadState
import io.github.qwertyuiop1995.dsmnativeclient.core.model.MutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.model.WorkspaceSection
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.core.ui.LocalTabActive
import io.github.qwertyuiop1995.dsmnativeclient.core.ui.TabRefreshPolicy
import io.github.qwertyuiop1995.dsmnativeclient.core.ui.NasFolderPickerDialog
import io.github.qwertyuiop1995.dsmnativeclient.core.ui.resolveDisplayFilename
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
    val scope = rememberCoroutineScope()
    val repository = remember(workspace.owner) { DownloadStationRepository(workspace) }
    val actionCompletedLabel = stringResource(R.string.action_completed)
    val operationNotCompletedLabel = stringResource(R.string.operation_not_completed)
    val unconfirmedLabel = stringResource(R.string.common_mutation_unconfirmed)
    val rssTaskCreatedLabel = stringResource(R.string.downloads_rss_task_created)

    if (!workspace.isModuleAllowed(WorkspaceSection.DOWNLOADS)) {
        LanStashStateContainer(
            state = PageLoadState.EMPTY,
            emptyTitle = stringResource(R.string.module_unavailable_title),
            emptyDescription = stringResource(R.string.module_unavailable_downloads),
            modifier = modifier,
        ) {}
        return
    }

    val ownerKey = workspace.owner.toString()
    var activeTab by rememberSaveable(ownerKey) { mutableStateOf(DownloadsTab.TASKS) }
    var tasks by remember(workspace.owner) { mutableStateOf<List<DownloadTaskItem>>(emptyList()) }
    var stats by remember(workspace.owner) { mutableStateOf(DownloadStats(0, 0)) }
    var rssSites by remember(workspace.owner) { mutableStateOf<List<RssSite>>(emptyList()) }
    var btQuery by rememberSaveable(ownerKey) { mutableStateOf("") }
    var btResults by remember(workspace.owner) { mutableStateOf<List<BtSearchResult>>(emptyList()) }
    var loading by remember(workspace.owner) { mutableStateOf(true) }
    var errorFailure by remember(workspace.owner) { mutableStateOf<DsmFailure?>(null) }
    var busyTaskId by remember(workspace.owner) { mutableStateOf<String?>(null) }
    var bannerMessage by remember(workspace.owner) { mutableStateOf<String?>(null) }
    var bannerIsError by remember(workspace.owner) { mutableStateOf(false) }

    var showCreateUrlDialog by remember { mutableStateOf(false) }
    var showSettingsDialog by remember { mutableStateOf(false) }
    var expandedRssSiteIds by remember(workspace.owner) { mutableStateOf<Set<Int>>(emptySet()) }
    var rssFeedsBySiteId by remember(workspace.owner) { mutableStateOf<Map<Int, RssSiteFeedState>>(emptyMap()) }
    var pendingRssFeed by remember { mutableStateOf<RssFeedItem?>(null) }
    var submittingRssFeed by remember { mutableStateOf(false) }
    var editDestTask by remember { mutableStateOf<DownloadTaskItem?>(null) }
    var finishSeedingTask by remember { mutableStateOf<DownloadTaskItem?>(null) }
    var deleteTask by remember { mutableStateOf<DownloadTaskItem?>(null) }
    var pendingTorrentUri by remember { mutableStateOf<android.net.Uri?>(null) }
    val canFinishSeeding = remember(workspace.owner, workspace.capabilities) {
        repository.supportsFinishSeeding()
    }

    fun loadRssFeedsForSite(siteId: Int) {
        rssFeedsBySiteId = rssFeedsBySiteId + (siteId to RssSiteFeedState.Loading)
        scope.launch {
            try {
                val feeds = repository.listRssFeeds(siteId)
                rssFeedsBySiteId = rssFeedsBySiteId + (siteId to RssSiteFeedState.Loaded(feeds))
            } catch (error: DsmFailure) {
                rssFeedsBySiteId = rssFeedsBySiteId + (siteId to RssSiteFeedState.Error(error))
            }
        }
    }

    val isTabActive = LocalTabActive.current
    var lastLoadedAtMillis by remember(workspace.owner) { mutableStateOf(0L) }
    var wasTabActive by remember(workspace.owner) { mutableStateOf(true) }

    fun loadCurrent(silent: Boolean = false) {
        scope.launch {
            if (!silent) {
                loading = true
                errorFailure = null
            }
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
                if (!silent) errorFailure = error
            } finally {
                loading = false
                lastLoadedAtMillis = System.currentTimeMillis()
            }
        }
    }

    LaunchedEffect(workspace.owner, activeTab) { loadCurrent() }
    LaunchedEffect(isTabActive) {
        if (isTabActive && !wasTabActive && TabRefreshPolicy.shouldSilentRefresh(lastLoadedAtMillis)) {
            loadCurrent(silent = true)
        }
        wasTabActive = isTabActive
    }

    val torrentPicker = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri != null) pendingTorrentUri = uri
    }

    Column(modifier = modifier.fillMaxSize()) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 16.dp, vertical = 6.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.SpaceBetween,
        ) {
            Row(
                modifier = Modifier
                    .weight(1f)
                    .horizontalScroll(rememberScrollState()),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                FilterChip(selected = activeTab == DownloadsTab.TASKS, onClick = { activeTab = DownloadsTab.TASKS }, label = { Text(stringResource(R.string.downloads_tab_tasks)) })
                FilterChip(selected = activeTab == DownloadsTab.BT_SEARCH, onClick = { activeTab = DownloadsTab.BT_SEARCH }, label = { Text(stringResource(R.string.downloads_tab_bt)) })
                FilterChip(selected = activeTab == DownloadsTab.RSS, onClick = { activeTab = DownloadsTab.RSS }, label = { Text(stringResource(R.string.downloads_tab_rss)) })
            }
            IconButton(onClick = { showSettingsDialog = true }) {
                Icon(Icons.Outlined.Settings, contentDescription = stringResource(R.string.downloads_settings_title))
            }
            IconButton(onClick = { loadCurrent() }) {
                Icon(Icons.Outlined.Refresh, contentDescription = stringResource(R.string.action_refresh))
            }
        }

        ToastFeedbackBridge(
            message = bannerMessage,
            isError = bannerIsError,
            onConsumed = { bannerMessage = null },
        )

        if (activeTab == DownloadsTab.TASKS) {
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .horizontalScroll(rememberScrollState())
                    .padding(horizontal = 16.dp, vertical = 4.dp),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                OutlinedButton(
                    onClick = { showCreateUrlDialog = true },
                    shape = RoundedCornerShape(10.dp),
                    contentPadding = PaddingValues(horizontal = 12.dp, vertical = 8.dp),
                ) {
                    Icon(Icons.Outlined.Add, contentDescription = null, modifier = Modifier.size(16.dp))
                    Spacer(modifier = Modifier.size(4.dp))
                    Text(stringResource(R.string.downloads_add_link))
                }
                OutlinedButton(
                    onClick = { torrentPicker.launch(arrayOf("*/*")) },
                    shape = RoundedCornerShape(10.dp),
                    contentPadding = PaddingValues(horizontal = 12.dp, vertical = 8.dp),
                ) {
                    Icon(Icons.Outlined.UploadFile, contentDescription = null, modifier = Modifier.size(16.dp))
                    Spacer(modifier = Modifier.size(4.dp))
                    Text(stringResource(R.string.downloads_add_torrent))
                }
            }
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
                        val isFinished = task.status.equals("finished", ignoreCase = true) ||
                            task.status.equals("finishing", ignoreCase = true)
                        var menuExpanded by remember(task.id) { mutableStateOf(false) }
                        LanStashProgressCard(
                            title = task.title,
                            subtitle = "${downloadStatusLabel(task.status)} · ${formatByteSize(task.downloadedBytes)} / ${formatByteSize(task.size)}",
                            progress = task.progress,
                            progressColor = if (isFinished) Color(0xFF2E9E5B) else LanStashTheme.palette.accent,
                            trailing = {
                                Row(verticalAlignment = Alignment.CenterVertically) {
                                    if (busyTaskId == task.id) {
                                        CircularProgressIndicator(
                                            modifier = Modifier
                                                .padding(horizontal = 12.dp)
                                                .size(20.dp),
                                            strokeWidth = 2.dp,
                                            color = LanStashTheme.palette.accent,
                                        )
                                    } else if (!isFinished) {
                                        IconButton(
                                            enabled = busyTaskId == null,
                                            onClick = {
                                                scope.launch {
                                                    busyTaskId = task.id
                                                    bannerMessage = null
                                                    val res = repository.pauseOrResume(listOf(task.id), pause = !isPaused)
                                                    busyTaskId = null
                                                    if (res is MutationResult.ConfirmedFailure) {
                                                        bannerIsError = true
                                                        bannerMessage = res.failure.localize(context).message
                                                    }
                                                    loadCurrent()
                                                }
                                            },
                                        ) {
                                            Icon(
                                                imageVector = if (isPaused) Icons.Outlined.PlayArrow else Icons.Outlined.Pause,
                                                contentDescription = stringResource(if (isPaused) R.string.action_resume else R.string.action_pause),
                                            )
                                        }
                                    }
                                    Box {
                                        IconButton(enabled = busyTaskId == null, onClick = { menuExpanded = true }) {
                                            Icon(Icons.Outlined.MoreVert, contentDescription = stringResource(R.string.action_more))
                                        }
                                        LanStashDropdownMenu(expanded = menuExpanded, onDismissRequest = { menuExpanded = false }) {
                                            if (canFinishSeeding && task.status.equals("seeding", ignoreCase = true) && task.downloadedBytes > 0L) {
                                                LanStashDropdownItem(
                                                    text = stringResource(R.string.downloads_finish_seeding),
                                                    icon = Icons.Outlined.CheckCircle,
                                                    enabled = busyTaskId == null,
                                                    onClick = {
                                                        menuExpanded = false
                                                        finishSeedingTask = task
                                                    },
                                                )
                                            }
                                            LanStashDropdownItem(
                                                text = stringResource(R.string.downloads_edit_destination),
                                                icon = Icons.Outlined.Folder,
                                                onClick = {
                                                    menuExpanded = false
                                                    editDestTask = task
                                                },
                                            )
                                            LanStashDropdownItem(
                                                text = stringResource(R.string.action_delete),
                                                icon = Icons.Outlined.DeleteOutline,
                                                destructive = true,
                                                onClick = {
                                                    menuExpanded = false
                                                    deleteTask = task
                                                },
                                            )
                                        }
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
                        val isExpanded = site.id in expandedRssSiteIds
                        val feedState = rssFeedsBySiteId[site.id]
                        LanStashCard(
                            modifier = Modifier.fillMaxWidth(),
                            onClick = {
                                val next = toggleExpandedRssSite(expandedRssSiteIds, site.id)
                                expandedRssSiteIds = next
                                if (site.id in next && (feedState == null || feedState is RssSiteFeedState.Error)) {
                                    loadRssFeedsForSite(site.id)
                                }
                            },
                        ) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Column(modifier = Modifier.weight(1f)) {
                                    Text(
                                        text = site.title,
                                        style = MaterialTheme.typography.titleSmall,
                                        maxLines = 1,
                                        overflow = TextOverflow.Ellipsis,
                                    )
                                    if (site.isUpdating) {
                                        Text(
                                            text = stringResource(R.string.downloads_rss_updating),
                                            style = MaterialTheme.typography.labelSmall,
                                            color = LanStashTheme.palette.accent,
                                        )
                                    }
                                }
                                Row(verticalAlignment = Alignment.CenterVertically) {
                                    IconButton(onClick = {
                                        scope.launch {
                                            repository.refreshRssSite(site.id)
                                            loadCurrent()
                                            if (site.id in expandedRssSiteIds) {
                                                loadRssFeedsForSite(site.id)
                                            }
                                        }
                                    }) {
                                        Icon(Icons.Outlined.Refresh, contentDescription = stringResource(R.string.action_refresh))
                                    }
                                    Icon(
                                        imageVector = if (isExpanded) Icons.Outlined.ExpandLess else Icons.Outlined.ExpandMore,
                                        contentDescription = null,
                                        tint = MaterialTheme.colorScheme.onSurfaceVariant,
                                    )
                                }
                            }
                            if (isExpanded) {
                                Spacer(modifier = Modifier.height(8.dp))
                                HorizontalDivider(color = LanStashTheme.palette.separator.copy(alpha = 0.6f))
                                Spacer(modifier = Modifier.height(8.dp))
                                when (feedState) {
                                    null, RssSiteFeedState.Loading -> {
                                        Row(
                                            verticalAlignment = Alignment.CenterVertically,
                                            horizontalArrangement = Arrangement.spacedBy(8.dp),
                                        ) {
                                            CircularProgressIndicator(modifier = Modifier.size(16.dp), strokeWidth = 2.dp)
                                            Text(
                                                text = stringResource(R.string.state_loading),
                                                style = MaterialTheme.typography.bodySmall,
                                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                            )
                                        }
                                    }
                                    is RssSiteFeedState.Error -> {
                                        Row(
                                            modifier = Modifier.fillMaxWidth(),
                                            horizontalArrangement = Arrangement.SpaceBetween,
                                            verticalAlignment = Alignment.CenterVertically,
                                        ) {
                                            Text(
                                                text = feedState.failure.localize(context).message,
                                                style = MaterialTheme.typography.bodySmall,
                                                color = MaterialTheme.colorScheme.error,
                                                modifier = Modifier.weight(1f),
                                            )
                                            TextButton(onClick = { loadRssFeedsForSite(site.id) }) {
                                                Text(stringResource(R.string.action_retry))
                                            }
                                        }
                                    }
                                    is RssSiteFeedState.Loaded -> {
                                        if (feedState.items.isEmpty()) {
                                            Text(
                                                text = stringResource(R.string.downloads_rss_empty_feeds),
                                                style = MaterialTheme.typography.bodySmall,
                                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                            )
                                        } else {
                                            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                                                feedState.items.forEachIndexed { idx, feed ->
                                                    if (idx > 0) {
                                                        HorizontalDivider(color = LanStashTheme.palette.separator.copy(alpha = 0.45f))
                                                    }
                                                    Row(
                                                        modifier = Modifier.fillMaxWidth(),
                                                        horizontalArrangement = Arrangement.SpaceBetween,
                                                        verticalAlignment = Alignment.CenterVertically,
                                                    ) {
                                                        Column(modifier = Modifier.weight(1f)) {
                                                            Text(
                                                                text = feed.title,
                                                                style = MaterialTheme.typography.bodyMedium,
                                                                maxLines = 2,
                                                                overflow = TextOverflow.Ellipsis,
                                                            )
                                                            if (feed.size.isNotBlank()) {
                                                                Text(
                                                                    text = feed.size,
                                                                    style = MaterialTheme.typography.labelSmall,
                                                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                                                )
                                                            }
                                                        }
                                                        IconButton(
                                                            enabled = !submittingRssFeed,
                                                            onClick = { pendingRssFeed = feed },
                                                        ) {
                                                            Icon(
                                                                imageVector = Icons.Outlined.Download,
                                                                contentDescription = stringResource(R.string.action_download),
                                                                tint = LanStashTheme.palette.accent,
                                                            )
                                                        }
                                                    }
                                                }
                                            }
                                        }
                                    }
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
            val clipboard = context.getSystemService(ClipboardManager::class.java)
            val clipText = clipboard?.primaryClip?.takeIf { it.itemCount > 0 }?.getItemAt(0)?.coerceToText(context)?.toString()
            clipText?.trim()?.takeIf {
                it.startsWith("magnet:", ignoreCase = true) || it.startsWith("http://", ignoreCase = true) || it.startsWith("https://", ignoreCase = true)
            }.orEmpty()
        }
        var urlText by remember { mutableStateOf(clipText) }
        var selectedDest by remember { mutableStateOf<String?>(null) }
        var showDestPicker by remember { mutableStateOf(false) }
        AlertDialog(
            onDismissRequest = { showCreateUrlDialog = false },
            containerColor = LanStashTheme.palette.surface,
            title = { Text(stringResource(R.string.downloads_add_link)) },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                    LanStashDialogTextField(
                        value = urlText,
                        onValueChange = { urlText = it },
                        label = stringResource(R.string.downloads_link_label),
                        singleLine = false,
                    )
                    LanStashCard(
                        modifier = Modifier.fillMaxWidth(),
                        onClick = { showDestPicker = true },
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Column(modifier = Modifier.weight(1f)) {
                                Text(
                                    text = stringResource(R.string.files_destination_path),
                                    style = MaterialTheme.typography.labelMedium,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                                Text(
                                    text = selectedDest?.let { "/$it" } ?: stringResource(R.string.downloads_default_folder),
                                    style = MaterialTheme.typography.bodyMedium,
                                )
                            }
                            Icon(Icons.Outlined.Folder, contentDescription = null, tint = LanStashTheme.palette.folderIcon)
                        }
                    }
                }
            },
            confirmButton = {
                Button(
                    enabled = urlText.isNotBlank(),
                    onClick = {
                        val targetUrl = urlText.trim()
                        showCreateUrlDialog = false
                        scope.launch {
                            val res = repository.createFromUri(targetUrl, selectedDest)
                            when (res) {
                                is MutationResult.ConfirmedSuccess -> {
                                    bannerIsError = false
                                    bannerMessage = actionCompletedLabel
                                }
                                is MutationResult.ConfirmedFailure -> {
                                    bannerIsError = true
                                    bannerMessage = res.failure.localize(context).message
                                }
                                is MutationResult.PermissionDenied -> {
                                    bannerIsError = true
                                    bannerMessage = res.failure.localize(context).message
                                }
                                is MutationResult.Unsupported -> {
                                    bannerIsError = true
                                    bannerMessage = res.failure.localize(context).message
                                }
                                else -> {
                                    bannerIsError = true
                                    bannerMessage = operationNotCompletedLabel
                                }
                            }
                            loadCurrent()
                        }
                    },
                ) { Text(stringResource(R.string.action_confirm)) }
            },
            dismissButton = { TextButton(onClick = { showCreateUrlDialog = false }) { Text(stringResource(R.string.action_cancel)) } },
        )
        if (showDestPicker) {
            NasFolderPickerDialog(
                workspace = workspace,
                title = stringResource(R.string.downloads_edit_destination),
                initialPath = selectedDest.orEmpty(),
                stripLeadingSlash = true,
                onSelect = { chosen ->
                    selectedDest = chosen
                    showDestPicker = false
                },
                onDismiss = { showDestPicker = false },
            )
        }
    }

    pendingTorrentUri?.let { uri ->
        NasFolderPickerDialog(
            workspace = workspace,
            title = stringResource(R.string.downloads_choose_torrent_folder),
            stripLeadingSlash = true,
            onSelect = { dest ->
                pendingTorrentUri = null
                scope.launch {
                    val resolver = context.contentResolver
                    val name = resolveDisplayFilename(context, uri, fallback = "task.torrent")
                    val size = resolver.openAssetFileDescriptor(uri, "r")?.use { it.length }?.takeIf { it > 0 } ?: 0L
                    repository.createFromFile(
                        filename = name,
                        contentType = resolver.getType(uri),
                        contentLength = size,
                        destination = dest,
                        openInputStream = { requireNotNull(resolver.openInputStream(uri)) },
                    )
                    loadCurrent()
                }
            },
            onDismiss = { pendingTorrentUri = null },
        )
    }

    editDestTask?.let { task ->
        NasFolderPickerDialog(
            workspace = workspace,
            title = stringResource(R.string.downloads_edit_destination),
            initialPath = task.destination,
            stripLeadingSlash = true,
            onSelect = { chosen ->
                editDestTask = null
                scope.launch {
                    repository.editDestination(task.id, chosen)
                    loadCurrent()
                }
            },
            onDismiss = { editDestTask = null },
        )
    }

    finishSeedingTask?.let { task ->
        AlertDialog(
            onDismissRequest = { finishSeedingTask = null },
            containerColor = LanStashTheme.palette.surface,
            title = { Text(stringResource(R.string.downloads_finish_seeding)) },
            text = { Text(text = stringResource(R.string.downloads_finish_seeding_confirm, task.title)) },
            confirmButton = {
                Button(
                    enabled = busyTaskId == null,
                    onClick = {
                        if (busyTaskId != null) return@Button
                        finishSeedingTask = null
                        scope.launch {
                            busyTaskId = task.id
                            bannerMessage = null
                            try {
                                when (val res = repository.finishSeeding(listOf(task.id))) {
                                    is MutationResult.ConfirmedSuccess -> {
                                        bannerIsError = false
                                        bannerMessage = actionCompletedLabel
                                    }
                                    is MutationResult.ConfirmedFailure -> {
                                        bannerIsError = true
                                        bannerMessage = res.failure.localize(context).message
                                    }
                                    is MutationResult.PermissionDenied -> {
                                        bannerIsError = true
                                        bannerMessage = res.failure.localize(context).message
                                    }
                                    is MutationResult.Unsupported -> {
                                        bannerIsError = true
                                        bannerMessage = res.failure.localize(context).message
                                    }
                                    else -> {
                                        bannerIsError = true
                                        bannerMessage = operationNotCompletedLabel
                                    }
                                }
                            } finally {
                                busyTaskId = null
                            }
                            loadCurrent()
                        }
                    },
                ) { Text(stringResource(R.string.action_confirm)) }
            },
            dismissButton = {
                TextButton(onClick = { finishSeedingTask = null }) {
                    Text(stringResource(R.string.action_cancel))
                }
            },
        )
    }

    if (showSettingsDialog) {
        DownloadSettingsReadOnlyDialog(
            repository = repository,
            onDismiss = { showSettingsDialog = false },
        )
    }

    pendingRssFeed?.let { feed ->
        var selectedDest by remember(feed.downloadUri) { mutableStateOf<String?>(null) }
        var showDestPicker by remember(feed.downloadUri) { mutableStateOf(false) }
        AlertDialog(
            onDismissRequest = { if (!submittingRssFeed) pendingRssFeed = null },
            containerColor = LanStashTheme.palette.surface,
            title = { Text(stringResource(R.string.downloads_rss_create_title)) },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                    Text(
                        text = feed.title,
                        style = MaterialTheme.typography.bodyMedium,
                        maxLines = 3,
                        overflow = TextOverflow.Ellipsis,
                    )
                    LanStashCard(
                        modifier = Modifier.fillMaxWidth(),
                        onClick = { if (!submittingRssFeed) showDestPicker = true },
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Column(modifier = Modifier.weight(1f)) {
                                Text(
                                    text = stringResource(R.string.files_destination_path),
                                    style = MaterialTheme.typography.labelMedium,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                                Text(
                                    text = selectedDest?.let { "/$it" } ?: stringResource(R.string.downloads_default_folder),
                                    style = MaterialTheme.typography.bodyMedium,
                                )
                            }
                            Icon(Icons.Outlined.Folder, contentDescription = null, tint = LanStashTheme.palette.folderIcon)
                        }
                    }
                }
            },
            confirmButton = {
                Button(
                    enabled = !submittingRssFeed,
                    onClick = {
                        if (submittingRssFeed) return@Button
                        submittingRssFeed = true
                        val targetUri = feed.downloadUri
                        val chosenDest = selectedDest
                        scope.launch {
                            try {
                                val res = repository.createFromUri(targetUri, chosenDest)
                                pendingRssFeed = null
                                when (res) {
                                    is MutationResult.ConfirmedSuccess -> {
                                        bannerIsError = false
                                        bannerMessage = rssTaskCreatedLabel
                                    }
                                    is MutationResult.SubmittedButUnverified -> {
                                        bannerIsError = true
                                        bannerMessage = unconfirmedLabel
                                    }
                                    is MutationResult.ConfirmedFailure -> {
                                        bannerIsError = true
                                        bannerMessage = res.failure.localize(context).message
                                    }
                                    is MutationResult.PermissionDenied -> {
                                        bannerIsError = true
                                        bannerMessage = res.failure.localize(context).message
                                    }
                                    is MutationResult.Unsupported -> {
                                        bannerIsError = true
                                        bannerMessage = res.failure.localize(context).message
                                    }
                                    else -> {
                                        bannerIsError = true
                                        bannerMessage = operationNotCompletedLabel
                                    }
                                }
                            } finally {
                                submittingRssFeed = false
                            }
                        }
                    },
                ) {
                    if (submittingRssFeed) {
                        CircularProgressIndicator(modifier = Modifier.size(16.dp), strokeWidth = 2.dp, color = Color.White)
                        Spacer(modifier = Modifier.size(6.dp))
                    }
                    Text(stringResource(R.string.action_confirm))
                }
            },
            dismissButton = {
                TextButton(
                    enabled = !submittingRssFeed,
                    onClick = { pendingRssFeed = null },
                ) {
                    Text(stringResource(R.string.action_cancel))
                }
            },
        )
        if (showDestPicker) {
            NasFolderPickerDialog(
                workspace = workspace,
                title = stringResource(R.string.downloads_edit_destination),
                initialPath = selectedDest.orEmpty(),
                stripLeadingSlash = true,
                onSelect = { chosen ->
                    selectedDest = chosen
                    showDestPicker = false
                },
                onDismiss = { showDestPicker = false },
            )
        }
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

@Composable
private fun DownloadSettingsReadOnlyDialog(
    repository: DownloadStationRepository,
    onDismiss: () -> Unit,
) {
    val context = LocalContext.current
    var settings by remember { mutableStateOf<DownloadSettings?>(null) }
    var loading by remember { mutableStateOf(true) }
    var errorFailure by remember { mutableStateOf<DsmFailure?>(null) }
    var retryTick by remember { mutableStateOf(0) }

    LaunchedEffect(repository, retryTick) {
        loading = true
        errorFailure = null
        try {
            settings = repository.getSettings()
        } catch (error: DsmFailure) {
            errorFailure = error
        } finally {
            loading = false
        }
    }

    LanStashModalDialog(
        onDismiss = onDismiss,
        title = stringResource(R.string.downloads_settings_title),
        headerAction = { LanStashPillBadge(label = stringResource(R.string.common_read_only)) },
    ) {
        when {
            loading -> {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(vertical = 20.dp),
                    horizontalArrangement = Arrangement.Center,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    CircularProgressIndicator(modifier = Modifier.size(20.dp), strokeWidth = 2.dp)
                    Spacer(modifier = Modifier.size(10.dp))
                    Text(
                        text = stringResource(R.string.state_loading),
                        style = MaterialTheme.typography.bodyMedium,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
            }
            errorFailure != null -> {
                Column(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(vertical = 12.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    val localized = errorFailure!!.localize(context)
                    Text(text = localized.message, style = MaterialTheme.typography.bodyMedium)
                    localized.recovery?.let { rec ->
                        Text(
                            text = rec,
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                    Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.End) {
                        TextButton(onClick = { retryTick++ }) {
                            Text(stringResource(R.string.action_retry))
                        }
                    }
                }
            }
            settings != null -> {
                val cfg = settings!!
                val speedFormatter: @Composable (Int) -> String = { kbps ->
                    if (isUnlimitedSpeedKbps(kbps)) {
                        stringResource(R.string.common_unlimited)
                    } else {
                        stringResource(R.string.common_speed_kbps, kbps)
                    }
                }
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    DownloadSettingRow(
                        label = stringResource(R.string.downloads_settings_default_dest),
                        value = formatDownloadDestinationDisplay(cfg.defaultDestination)
                            ?: stringResource(R.string.common_not_set),
                    )
                    HorizontalDivider(color = LanStashTheme.palette.separator.copy(alpha = 0.6f))
                    DownloadSettingRow(
                        label = stringResource(R.string.downloads_settings_bt_down),
                        value = speedFormatter(cfg.btMaxDownload),
                    )
                    HorizontalDivider(color = LanStashTheme.palette.separator.copy(alpha = 0.6f))
                    DownloadSettingRow(
                        label = stringResource(R.string.downloads_settings_bt_up),
                        value = speedFormatter(cfg.btMaxUpload),
                    )
                    HorizontalDivider(color = LanStashTheme.palette.separator.copy(alpha = 0.6f))
                    DownloadSettingRow(
                        label = stringResource(R.string.downloads_settings_http_down),
                        value = speedFormatter(cfg.httpMaxDownload),
                    )
                    HorizontalDivider(color = LanStashTheme.palette.separator.copy(alpha = 0.6f))
                    DownloadSettingRow(
                        label = stringResource(R.string.downloads_settings_auto_extract),
                        value = stringResource(if (cfg.unzipEnabled) R.string.common_enabled else R.string.common_disabled),
                    )
                    HorizontalDivider(color = LanStashTheme.palette.separator.copy(alpha = 0.6f))
                    DownloadSettingRow(
                        label = stringResource(R.string.downloads_settings_schedule),
                        value = stringResource(if (cfg.scheduleEnabled) R.string.common_enabled else R.string.common_disabled),
                    )
                }
            }
        }
    }
}

@Composable
private fun DownloadSettingRow(
    label: String,
    value: String,
) {
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .padding(vertical = 2.dp),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Text(text = label, style = MaterialTheme.typography.bodyMedium)
        Spacer(modifier = Modifier.size(12.dp))
        Text(
            text = value,
            style = MaterialTheme.typography.bodyMedium,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
            maxLines = 2,
            overflow = TextOverflow.Ellipsis,
        )
    }
}

@Composable
private fun downloadStatusLabel(status: String): String = when (status.lowercase()) {
    "waiting", "filehosting_waiting" -> stringResource(R.string.downloads_status_waiting)
    "downloading" -> stringResource(R.string.downloads_status_downloading)
    "paused" -> stringResource(R.string.downloads_status_paused)
    "finishing", "finished" -> stringResource(R.string.downloads_status_finished)
    "seeding" -> stringResource(R.string.downloads_status_seeding)
    "hash_checking" -> stringResource(R.string.downloads_status_checking)
    "extracting" -> stringResource(R.string.downloads_status_extracting)
    "error" -> stringResource(R.string.downloads_status_error)
    else -> stringResource(R.string.downloads_status_unknown)
}
