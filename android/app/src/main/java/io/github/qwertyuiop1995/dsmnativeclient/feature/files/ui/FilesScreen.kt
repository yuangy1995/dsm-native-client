package io.github.qwertyuiop1995.dsmnativeclient.feature.files.ui

import android.content.Intent
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.combinedClickable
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
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Archive
import androidx.compose.material.icons.outlined.ArrowUpward
import androidx.compose.material.icons.outlined.CloudUpload
import androidx.compose.material.icons.outlined.CreateNewFolder
import androidx.compose.material.icons.outlined.DeleteOutline
import androidx.compose.material.icons.outlined.Description
import androidx.compose.material.icons.outlined.Download
import androidx.compose.material.icons.outlined.DriveFileRenameOutline
import androidx.compose.material.icons.outlined.Folder
import androidx.compose.material.icons.outlined.GridView
import androidx.compose.material.icons.outlined.Image
import androidx.compose.material.icons.outlined.Info
import androidx.compose.material.icons.outlined.Link
import androidx.compose.material.icons.outlined.List
import androidx.compose.material.icons.outlined.Lock
import androidx.compose.material.icons.outlined.MoreVert
import androidx.compose.material.icons.outlined.Movie
import androidx.compose.material.icons.outlined.QrCode
import androidx.compose.material.icons.outlined.Refresh
import androidx.compose.material.icons.outlined.Share
import androidx.compose.material.icons.outlined.Star
import androidx.compose.material.icons.outlined.StarBorder
import androidx.compose.material.icons.outlined.SwapHoriz
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Checkbox
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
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
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashCard
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDestructiveConfirmDialog
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashPillBadge
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashSearchBar
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashSectionHeader
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashStateContainer
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashStatusBanner
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.PageLoadState
import io.github.qwertyuiop1995.dsmnativeclient.core.model.MutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.model.WorkspaceSection
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTask
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTaskCenter
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTaskKind
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTaskStatus
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.data.FileStationRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.model.*
import io.github.qwertyuiop1995.dsmnativeclient.localization.localize
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme
import kotlinx.coroutines.launch

@OptIn(ExperimentalMaterial3Api::class, ExperimentalFoundationApi::class)
@Composable
fun FilesScreen(
    workspace: ConnectedWorkspace,
    otherWorkspaces: List<ConnectedWorkspace>,
    taskCenter: WorkspaceTaskCenter,
    modifier: Modifier = Modifier,
) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val repository = remember(workspace.owner) { FileStationRepository(workspace) }

    if (!workspace.isModuleAllowed(WorkspaceSection.FILES)) {
        LanStashStateContainer(
            state = PageLoadState.EMPTY,
            emptyTitle = stringResource(R.string.module_unavailable_title),
            emptyDescription = stringResource(R.string.module_unavailable_files),
            modifier = modifier,
        ) {}
        return
    }

    var activeTab by remember(workspace.owner) { mutableStateOf(FileBrowserTab.BROWSE) }
    var currentPath by remember(workspace.owner) { mutableStateOf("") }
    var items by remember(workspace.owner) { mutableStateOf<List<FileItem>>(emptyList()) }
    var favorites by remember(workspace.owner) { mutableStateOf<List<FileFavorite>>(emptyList()) }
    var shareLinks by remember(workspace.owner) { mutableStateOf<List<FileShareLink>>(emptyList()) }
    var mounts by remember(workspace.owner) { mutableStateOf<List<FileMountEntry>>(emptyList()) }
    var vfsProfiles by remember(workspace.owner) { mutableStateOf<List<FileVfsProfile>>(emptyList()) }
    var backgroundTasks by remember(workspace.owner) { mutableStateOf<List<FileBackgroundTask>>(emptyList()) }
    var fsSettings by remember(workspace.owner) { mutableStateOf<FileStationSettings?>(null) }

    var loading by remember(workspace.owner) { mutableStateOf(true) }
    var errorFailure by remember(workspace.owner) { mutableStateOf<DsmFailure?>(null) }
    var bannerMessage by remember(workspace.owner) { mutableStateOf<String?>(null) }
    var searchQuery by remember(workspace.owner) { mutableStateOf("") }
    var searchContentEnabled by remember(workspace.owner) { mutableStateOf(false) }
    var isSearchActive by remember(workspace.owner) { mutableStateOf(false) }
    var sortField by remember { mutableStateOf(FileSortField.NAME) }
    var sortAscending by remember { mutableStateOf(true) }
    var viewMode by remember { mutableStateOf(FileViewMode.LIST) }
    var selectedPaths by remember(workspace.owner) { mutableStateOf<Set<String>>(emptySet()) }

    var contextItem by remember { mutableStateOf<FileItem?>(null) }
    var previewItem by remember { mutableStateOf<FileItem?>(null) }
    var createFolderDialog by remember { mutableStateOf(false) }
    var renameTarget by remember { mutableStateOf<FileItem?>(null) }
    var deleteTargets by remember { mutableStateOf<List<FileItem>>(emptyList()) }
    var permissionSummary by remember { mutableStateOf<FilePermissionSummary?>(null) }
    var archiveEntries by remember { mutableStateOf<Pair<FileItem, List<ArchiveEntry>>?>(null) }
    var qrShareLink by remember { mutableStateOf<FileShareLink?>(null) }
    var pendingDownloadItems by remember { mutableStateOf<List<FileItem>>(emptyList()) }
    var crossNasTargetItem by remember { mutableStateOf<FileItem?>(null) }

    fun loadCurrent() {
        scope.launch {
            loading = true
            errorFailure = null
            try {
                when (activeTab) {
                    FileBrowserTab.BROWSE -> {
                        if (isSearchActive && searchQuery.isNotBlank()) {
                            val roots = if (currentPath.isEmpty()) listOf("/") else listOf(currentPath)
                            val result = repository.search(roots, searchQuery.trim(), searchContent = searchContentEnabled)
                            items = result.items
                        } else {
                            val page = if (currentPath.isEmpty()) {
                                repository.listShares(ascending = sortAscending)
                            } else {
                                repository.listFolder(currentPath, sortBy = sortField, ascending = sortAscending)
                            }
                            items = page.items
                        }
                    }
                    FileBrowserTab.FAVORITES -> favorites = repository.listFavorites()
                    FileBrowserTab.SHARES -> shareLinks = repository.listShareLinks()
                    FileBrowserTab.REMOTE -> {
                        mounts = runCatching { repository.listMounts() }.getOrDefault(emptyList())
                        vfsProfiles = runCatching { repository.listVfsProfiles() }.getOrDefault(emptyList())
                    }
                    FileBrowserTab.SETTINGS -> {
                        backgroundTasks = runCatching { repository.listBackgroundTasks() }.getOrDefault(emptyList())
                        fsSettings = runCatching { repository.getSettings() }.getOrNull()
                    }
                }
            } catch (error: DsmFailure) {
                errorFailure = error
            } finally {
                loading = false
            }
        }
    }

    LaunchedEffect(workspace.owner, activeTab, currentPath, sortField, sortAscending, isSearchActive) {
        loadCurrent()
    }

    val uploadLauncher = rememberLauncherForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { uris ->
        if (uris.isEmpty() || currentPath.isEmpty()) return@rememberLauncherForActivityResult
        uris.forEach { uri ->
            scope.launch {
                val resolver = context.contentResolver
                val name = uri.lastPathSegment?.substringAfterLast('/')?.ifBlank { "upload.bin" } ?: "upload.bin"
                val size = resolver.openAssetFileDescriptor(uri, "r")?.use { it.length }?.takeIf { it >= 0 } ?: 0L
                val taskId = taskCenter.register(
                    WorkspaceTask(
                        profileId = workspace.profile.id,
                        profileName = workspace.profile.name,
                        kind = WorkspaceTaskKind.UPLOAD,
                        title = name,
                        detail = currentPath,
                        totalBytes = size,
                    ),
                )
                val result = repository.uploadFile(
                    destinationFolder = currentPath,
                    filename = name,
                    contentType = resolver.getType(uri),
                    contentLength = size,
                    overwrite = false,
                    openInputStream = { requireNotNull(resolver.openInputStream(uri)) },
                    onProgress = { done, total -> taskCenter.updateProgress(taskId, done, total) },
                )
                val status = when (result) {
                    is MutationResult.ConfirmedSuccess -> WorkspaceTaskStatus.COMPLETED
                    is MutationResult.SubmittedButUnverified -> WorkspaceTaskStatus.UNVERIFIED
                    else -> WorkspaceTaskStatus.FAILED
                }
                taskCenter.finish(taskId, status)
                loadCurrent()
            }
        }
    }

    val downloadLauncher = rememberLauncherForActivityResult(ActivityResultContracts.CreateDocument("*/*")) { uri ->
        val targets = pendingDownloadItems
        pendingDownloadItems = emptyList()
        if (uri == null || targets.isEmpty()) return@rememberLauncherForActivityResult
        scope.launch {
            val label = if (targets.size == 1) targets.first().name else "${targets.first().name}.zip"
            val taskId = taskCenter.register(
                WorkspaceTask(
                    profileId = workspace.profile.id,
                    profileName = workspace.profile.name,
                    kind = WorkspaceTaskKind.DOWNLOAD,
                    title = label,
                    detail = workspace.profile.name,
                    totalBytes = targets.singleOrNull()?.size,
                ),
            )
            try {
                context.contentResolver.openOutputStream(uri)?.use { out ->
                    repository.downloadToOutput(
                        paths = targets.map { it.path },
                        output = out,
                        expectedBytes = targets.singleOrNull()?.size,
                        onProgress = { done, total -> taskCenter.updateProgress(taskId, done, total) },
                    )
                }
                taskCenter.finish(taskId, WorkspaceTaskStatus.COMPLETED)
            } catch (_: Throwable) {
                taskCenter.finish(taskId, WorkspaceTaskStatus.FAILED)
            }
        }
    }

    Column(modifier = modifier.fillMaxSize()) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .horizontalScroll(rememberScrollState())
                .padding(horizontal = 16.dp, vertical = 8.dp),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            FileBrowserTab.entries.forEach { tab ->
                FilterChip(
                    selected = activeTab == tab,
                    onClick = {
                        activeTab = tab
                        selectedPaths = emptySet()
                    },
                    label = { Text(fileTabLabel(tab)) },
                )
            }
        }

        if (bannerMessage != null) {
            LanStashStatusBanner(
                message = bannerMessage!!,
                modifier = Modifier.padding(horizontal = 16.dp, vertical = 4.dp),
            )
        }

        if (activeTab == FileBrowserTab.BROWSE) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 16.dp, vertical = 4.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    LanStashSearchBar(
                        query = searchQuery,
                        onQueryChange = {
                            searchQuery = it
                            if (it.isBlank()) isSearchActive = false
                        },
                        placeholder = stringResource(R.string.files_search_hint),
                        onSubmit = { isSearchActive = searchQuery.isNotBlank() },
                        modifier = Modifier.weight(1f),
                    )
                    IconButton(onClick = { viewMode = if (viewMode == FileViewMode.LIST) FileViewMode.GRID else FileViewMode.LIST }) {
                        Icon(
                            imageVector = if (viewMode == FileViewMode.LIST) Icons.Outlined.GridView else Icons.Outlined.List,
                            contentDescription = stringResource(R.string.files_toggle_view),
                        )
                    }
                    IconButton(onClick = { loadCurrent() }) {
                        Icon(Icons.Outlined.Refresh, contentDescription = stringResource(R.string.action_refresh))
                    }
                }
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .horizontalScroll(rememberScrollState()),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    if (currentPath.isNotEmpty()) {
                        OutlinedButton(
                            onClick = {
                                val parent = currentPath.substringBeforeLast('/')
                                currentPath = if (parent == currentPath) "" else parent
                                isSearchActive = false
                            },
                            shape = RoundedCornerShape(10.dp),
                        ) {
                            Icon(Icons.Outlined.ArrowUpward, contentDescription = null, modifier = Modifier.size(16.dp))
                            Text(text = stringResource(R.string.files_up))
                        }
                    }
                    val segments = currentPath.split('/').filter { it.isNotBlank() }
                    TextButton(onClick = { currentPath = ""; isSearchActive = false }) {
                        Text(text = stringResource(R.string.files_root))
                    }
                    segments.forEachIndexed { index, segment ->
                        val target = "/" + segments.take(index + 1).joinToString("/")
                        TextButton(onClick = { currentPath = target; isSearchActive = false }) {
                            Text(text = segment, maxLines = 1, overflow = TextOverflow.Ellipsis)
                        }
                    }
                }
                if (currentPath.isNotEmpty()) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        OutlinedButton(onClick = { createFolderDialog = true }, shape = RoundedCornerShape(10.dp)) {
                            Icon(Icons.Outlined.CreateNewFolder, contentDescription = null, modifier = Modifier.size(18.dp))
                            Spacer(modifier = Modifier.size(6.dp))
                            Text(text = stringResource(R.string.files_new_folder))
                        }
                        OutlinedButton(onClick = { uploadLauncher.launch(arrayOf("*/*")) }, shape = RoundedCornerShape(10.dp)) {
                            Icon(Icons.Outlined.CloudUpload, contentDescription = null, modifier = Modifier.size(18.dp))
                            Spacer(modifier = Modifier.size(6.dp))
                            Text(text = stringResource(R.string.files_upload))
                        }
                        FilterChip(
                            selected = searchContentEnabled,
                            onClick = { searchContentEnabled = !searchContentEnabled },
                            label = { Text(stringResource(R.string.files_content_search)) },
                        )
                    }
                }
            }
        }

        val pageState = when {
            loading -> PageLoadState.LOADING
            errorFailure != null -> PageLoadState.ERROR
            activeTab == FileBrowserTab.BROWSE && items.isEmpty() ->
                if (isSearchActive) PageLoadState.FILTERED_EMPTY else PageLoadState.EMPTY
            activeTab == FileBrowserTab.FAVORITES && favorites.isEmpty() -> PageLoadState.EMPTY
            activeTab == FileBrowserTab.SHARES && shareLinks.isEmpty() -> PageLoadState.EMPTY
            activeTab == FileBrowserTab.REMOTE && mounts.isEmpty() && vfsProfiles.isEmpty() -> PageLoadState.EMPTY
            else -> PageLoadState.CONTENT
        }

        LanStashStateContainer(
            state = pageState,
            modifier = Modifier.weight(1f),
            errorTitle = errorFailure?.localize(context)?.message ?: stringResource(R.string.state_error_title),
            errorDescription = errorFailure?.localize(context)?.recovery,
            onRetry = { loadCurrent() },
            onClearFilter = { searchQuery = ""; isSearchActive = false },
        ) {
            when (activeTab) {
                FileBrowserTab.BROWSE -> {
                    if (viewMode == FileViewMode.LIST) {
                        LazyColumn(
                            contentPadding = PaddingValues(horizontal = 16.dp, vertical = 10.dp),
                            verticalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            items(items, key = { it.path }) { item ->
                                val isSelected = item.path in selectedPaths
                                FileItemRow(
                                    item = item,
                                    selected = isSelected,
                                    selectionMode = selectedPaths.isNotEmpty(),
                                    onClick = {
                                        if (selectedPaths.isNotEmpty()) {
                                            selectedPaths = if (isSelected) selectedPaths - item.path else selectedPaths + item.path
                                        } else if (item.isDir) {
                                            currentPath = item.path
                                            isSearchActive = false
                                        } else {
                                            previewItem = item
                                        }
                                    },
                                    onLongClick = {
                                        selectedPaths = if (isSelected) selectedPaths - item.path else selectedPaths + item.path
                                    },
                                    onMore = { contextItem = item },
                                )
                            }
                        }
                    } else {
                        LazyVerticalGrid(
                            columns = GridCells.Adaptive(148.dp),
                            contentPadding = PaddingValues(horizontal = 16.dp, vertical = 10.dp),
                            horizontalArrangement = Arrangement.spacedBy(10.dp),
                            verticalArrangement = Arrangement.spacedBy(10.dp),
                        ) {
                            items(items, key = { it.path }) { item ->
                                val isSelected = item.path in selectedPaths
                                LanStashCard(
                                    selected = isSelected,
                                    modifier = Modifier.combinedClickable(
                                        onClick = {
                                            if (item.isDir) {
                                                currentPath = item.path
                                                isSearchActive = false
                                            } else {
                                                previewItem = item
                                            }
                                        },
                                        onLongClick = {
                                            selectedPaths = if (isSelected) selectedPaths - item.path else selectedPaths + item.path
                                        },
                                    ),
                                ) {
                                    Icon(
                                        imageVector = fileItemIcon(item),
                                        contentDescription = null,
                                        tint = if (item.isDir) LanStashTheme.palette.folderIcon else LanStashTheme.palette.accent,
                                        modifier = Modifier.size(32.dp),
                                    )
                                    Spacer(modifier = Modifier.height(8.dp))
                                    Text(text = item.name, style = MaterialTheme.typography.titleSmall, maxLines = 2, overflow = TextOverflow.Ellipsis)
                                    if (!item.isDir) {
                                        Text(
                                            text = formatByteSize(item.size),
                                            style = MaterialTheme.typography.bodySmall,
                                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                                        )
                                    }
                                }
                            }
                        }
                    }
                }
                FileBrowserTab.FAVORITES -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    items(favorites, key = { it.path }) { fav ->
                        LanStashCard(
                            modifier = Modifier.fillMaxWidth(),
                            onClick = {
                                activeTab = FileBrowserTab.BROWSE
                                currentPath = fav.path
                            },
                        ) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Column(modifier = Modifier.weight(1f)) {
                                    Text(text = fav.name, style = MaterialTheme.typography.titleSmall)
                                    Text(text = fav.path, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                                }
                                IconButton(onClick = {
                                    scope.launch {
                                        repository.setFavorite(fav.path, fav.name, add = false)
                                        loadCurrent()
                                    }
                                }) {
                                    Icon(Icons.Outlined.Star, contentDescription = stringResource(R.string.files_unfavorite), tint = LanStashTheme.palette.accent)
                                }
                            }
                        }
                    }
                }
                FileBrowserTab.SHARES -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    items(shareLinks, key = { it.id }) { link ->
                        LanStashCard(modifier = Modifier.fillMaxWidth()) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.SpaceBetween,
                            ) {
                                Column(modifier = Modifier.weight(1f)) {
                                    Text(text = link.name, style = MaterialTheme.typography.titleSmall)
                                    Text(text = link.path, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                                    if (link.hasPassword) {
                                        Spacer(modifier = Modifier.height(4.dp))
                                        LanStashPillBadge(label = stringResource(R.string.files_password_protected))
                                    }
                                }
                                IconButton(onClick = { qrShareLink = link }) {
                                    Icon(Icons.Outlined.QrCode, contentDescription = stringResource(R.string.files_show_qr))
                                }
                                IconButton(onClick = {
                                    val intent = Intent(Intent.ACTION_SEND).apply {
                                        type = "text/plain"
                                        putExtra(Intent.EXTRA_TEXT, link.url)
                                    }
                                    context.startActivity(Intent.createChooser(intent, link.name))
                                }) {
                                    Icon(Icons.Outlined.Share, contentDescription = stringResource(R.string.action_share))
                                }
                                IconButton(onClick = {
                                    scope.launch {
                                        repository.deleteShareLink(link.id)
                                        loadCurrent()
                                    }
                                }) {
                                    Icon(Icons.Outlined.DeleteOutline, contentDescription = stringResource(R.string.action_delete))
                                }
                            }
                        }
                    }
                }
                FileBrowserTab.REMOTE -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    if (mounts.isNotEmpty()) {
                        item { LanStashSectionHeader(title = stringResource(R.string.files_mounts_title)) }
                        items(mounts, key = { it.mountPoint }) { mount ->
                            LanStashCard(
                                modifier = Modifier.fillMaxWidth(),
                                onClick = {
                                    activeTab = FileBrowserTab.BROWSE
                                    currentPath = mount.mountPoint
                                },
                            ) {
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.SpaceBetween,
                                    verticalAlignment = Alignment.CenterVertically,
                                ) {
                                    Column(modifier = Modifier.weight(1f)) {
                                        Text(text = mount.mountPoint, style = MaterialTheme.typography.titleSmall)
                                        Text(text = "${mount.protocol.uppercase()} · ${mount.remotePath}", style = MaterialTheme.typography.bodySmall)
                                    }
                                    TextButton(onClick = {
                                        scope.launch {
                                            repository.unmount(mount.mountPoint)
                                            loadCurrent()
                                        }
                                    }) {
                                        Text(text = stringResource(R.string.files_unmount))
                                    }
                                }
                            }
                        }
                    }
                    if (vfsProfiles.isNotEmpty()) {
                        item { LanStashSectionHeader(title = stringResource(R.string.files_vfs_title)) }
                        items(vfsProfiles, key = { it.id }) { vfs ->
                            LanStashCard(
                                modifier = Modifier.fillMaxWidth(),
                                onClick = {
                                    vfs.uri?.let { uri ->
                                        activeTab = FileBrowserTab.BROWSE
                                        currentPath = uri
                                    }
                                },
                            ) {
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.SpaceBetween,
                                    verticalAlignment = Alignment.CenterVertically,
                                ) {
                                    Column(modifier = Modifier.weight(1f)) {
                                        Text(text = vfs.alias, style = MaterialTheme.typography.titleSmall)
                                        Text(text = "${vfs.protocolName} · ${vfs.hostname}", style = MaterialTheme.typography.bodySmall)
                                    }
                                    OutlinedButton(
                                        onClick = {
                                            scope.launch {
                                                repository.setVfsConnection(vfs.id, connect = !vfs.isConnected)
                                                loadCurrent()
                                            }
                                        },
                                        shape = RoundedCornerShape(10.dp),
                                    ) {
                                        Text(
                                            text = if (vfs.isConnected) {
                                                stringResource(R.string.action_disconnect)
                                            } else {
                                                stringResource(R.string.auth_connect)
                                            },
                                        )
                                    }
                                }
                            }
                        }
                    }
                }
                FileBrowserTab.SETTINGS -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(12.dp),
                ) {
                    fsSettings?.let { current ->
                        item {
                            LanStashSectionHeader(title = stringResource(R.string.files_settings_title))
                            Spacer(modifier = Modifier.height(6.dp))
                            LanStashCard(modifier = Modifier.fillMaxWidth()) {
                                SettingToggleRow(
                                    label = stringResource(R.string.files_setting_sharing),
                                    checked = current.sharingAllow,
                                    onCheckedChange = { checked ->
                                        val updated = current.copy(sharingAllow = checked)
                                        fsSettings = updated
                                        scope.launch { repository.updateSettings(updated) }
                                    },
                                )
                                SettingToggleRow(
                                    label = stringResource(R.string.files_setting_file_request),
                                    checked = current.fileRequestAllow,
                                    onCheckedChange = { checked ->
                                        val updated = current.copy(fileRequestAllow = checked)
                                        fsSettings = updated
                                        scope.launch { repository.updateSettings(updated) }
                                    },
                                )
                                SettingToggleRow(
                                    label = stringResource(R.string.files_setting_bandwidth),
                                    checked = current.bandwidthEnable,
                                    onCheckedChange = { checked ->
                                        val updated = current.copy(bandwidthEnable = checked)
                                        fsSettings = updated
                                        scope.launch { repository.updateSettings(updated) }
                                    },
                                )
                                SettingToggleRow(
                                    label = stringResource(R.string.files_setting_transfer_log),
                                    checked = current.transferLogEnable,
                                    onCheckedChange = { checked ->
                                        val updated = current.copy(transferLogEnable = checked)
                                        fsSettings = updated
                                        scope.launch { repository.updateSettings(updated) }
                                    },
                                )
                            }
                        }
                    }
                    if (backgroundTasks.isNotEmpty()) {
                        item { LanStashSectionHeader(title = stringResource(R.string.files_bg_tasks_title)) }
                        items(backgroundTasks, key = { it.taskId }) { task ->
                            LanStashCard(modifier = Modifier.fillMaxWidth()) {
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.SpaceBetween,
                                    verticalAlignment = Alignment.CenterVertically,
                                ) {
                                    Column(modifier = Modifier.weight(1f)) {
                                        Text(text = task.method, style = MaterialTheme.typography.titleSmall)
                                        Text(text = "${(task.progress * 100).toInt()}%", style = MaterialTheme.typography.bodySmall)
                                    }
                                    TextButton(onClick = {
                                        scope.launch {
                                            repository.stopOrCleanBackgroundTask(task.taskId, clean = task.finished)
                                            loadCurrent()
                                        }
                                    }) {
                                        Text(text = if (task.finished) stringResource(R.string.action_clear) else stringResource(R.string.action_stop))
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }

        if (selectedPaths.isNotEmpty() && activeTab == FileBrowserTab.BROWSE) {
            val selectedItems = items.filter { it.path in selectedPaths }
            Surface(color = LanStashTheme.palette.surface, shadowElevation = 4.dp) {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 16.dp, vertical = 10.dp),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(text = stringResource(R.string.selected_count, selectedItems.size), style = MaterialTheme.typography.titleSmall)
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        IconButton(onClick = {
                            pendingDownloadItems = selectedItems
                            downloadLauncher.launch(if (selectedItems.size == 1) selectedItems.first().name else "archive.zip")
                        }) {
                            Icon(Icons.Outlined.Download, contentDescription = stringResource(R.string.action_download))
                        }
                        IconButton(onClick = {
                            deleteTargets = selectedItems
                        }) {
                            Icon(Icons.Outlined.DeleteOutline, contentDescription = stringResource(R.string.action_delete), tint = MaterialTheme.colorScheme.error)
                        }
                        TextButton(onClick = { selectedPaths = emptySet() }) {
                            Text(text = stringResource(R.string.action_cancel))
                        }
                    }
                }
            }
        }
    }

    contextItem?.let { item ->
        ModalBottomSheet(
            onDismissRequest = { contextItem = null },
            containerColor = LanStashTheme.palette.surface,
            shape = RoundedCornerShape(topStart = 24.dp, topEnd = 24.dp),
        ) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 20.dp, vertical = 8.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                Text(text = item.name, style = MaterialTheme.typography.titleMedium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                if (!item.isDir) {
                    SheetActionRow(Icons.Outlined.Download, stringResource(R.string.action_download)) {
                        contextItem = null
                        pendingDownloadItems = listOf(item)
                        downloadLauncher.launch(item.name)
                    }
                }
                SheetActionRow(Icons.Outlined.Link, stringResource(R.string.files_create_share)) {
                    contextItem = null
                    scope.launch {
                        val res = repository.createShareLink(item.path)
                        if (res is MutationResult.ConfirmedSuccess) {
                            qrShareLink = res.value
                        }
                    }
                }
                SheetActionRow(Icons.Outlined.StarBorder, stringResource(R.string.files_add_favorite)) {
                    contextItem = null
                    scope.launch { repository.setFavorite(item.path, item.name, add = true) }
                }
                SheetActionRow(Icons.Outlined.DriveFileRenameOutline, stringResource(R.string.action_rename)) {
                    contextItem = null
                    renameTarget = item
                }
                if (item.isArchive) {
                    SheetActionRow(Icons.Outlined.Archive, stringResource(R.string.files_browse_archive)) {
                        contextItem = null
                        scope.launch {
                            runCatching { repository.listArchive(item.path) }.onSuccess { entries ->
                                archiveEntries = item to entries
                            }
                        }
                    }
                }
                if (!item.realPath.isNullOrBlank()) {
                    SheetActionRow(Icons.Outlined.Lock, stringResource(R.string.files_permissions)) {
                        contextItem = null
                        scope.launch {
                            runCatching { repository.getPermissions(item.realPath) }.onSuccess {
                                permissionSummary = it
                            }
                        }
                    }
                }
                if (!item.isDir && otherWorkspaces.isNotEmpty()) {
                    SheetActionRow(Icons.Outlined.SwapHoriz, stringResource(R.string.files_cross_nas_copy)) {
                        contextItem = null
                        crossNasTargetItem = item
                    }
                }
                SheetActionRow(Icons.Outlined.DeleteOutline, stringResource(R.string.action_delete), destructive = true) {
                    contextItem = null
                    deleteTargets = listOf(item)
                }
                Spacer(modifier = Modifier.height(16.dp))
            }
        }
    }

    if (createFolderDialog) {
        var folderName by remember { mutableStateOf("") }
        AlertDialog(
            onDismissRequest = { createFolderDialog = false },
            containerColor = LanStashTheme.palette.surface,
            title = { Text(stringResource(R.string.files_new_folder)) },
            text = {
                OutlinedTextField(
                    value = folderName,
                    onValueChange = { folderName = it },
                    label = { Text(stringResource(R.string.files_folder_name)) },
                    singleLine = true,
                    shape = RoundedCornerShape(10.dp),
                )
            },
            confirmButton = {
                Button(onClick = {
                    createFolderDialog = false
                    scope.launch {
                        repository.createFolder(currentPath, folderName)
                        loadCurrent()
                    }
                }) { Text(stringResource(R.string.action_confirm)) }
            },
            dismissButton = { TextButton(onClick = { createFolderDialog = false }) { Text(stringResource(R.string.action_cancel)) } },
        )
    }

    renameTarget?.let { target ->
        var newName by remember(target.path) { mutableStateOf(target.name) }
        AlertDialog(
            onDismissRequest = { renameTarget = null },
            containerColor = LanStashTheme.palette.surface,
            title = { Text(stringResource(R.string.action_rename)) },
            text = {
                OutlinedTextField(
                    value = newName,
                    onValueChange = { newName = it },
                    singleLine = true,
                    shape = RoundedCornerShape(10.dp),
                )
            },
            confirmButton = {
                Button(onClick = {
                    renameTarget = null
                    scope.launch {
                        repository.rename(target.path, newName)
                        loadCurrent()
                    }
                }) { Text(stringResource(R.string.action_save)) }
            },
            dismissButton = { TextButton(onClick = { renameTarget = null }) { Text(stringResource(R.string.action_cancel)) } },
        )
    }

    if (deleteTargets.isNotEmpty()) {
        LanStashDestructiveConfirmDialog(
            title = stringResource(R.string.action_delete),
            message = stringResource(R.string.files_delete_confirm, deleteTargets.size),
            confirmLabel = stringResource(R.string.action_delete),
            onConfirm = {
                val targets = deleteTargets
                deleteTargets = emptyList()
                selectedPaths = emptySet()
                scope.launch {
                    repository.delete(targets.map { it.path })
                    loadCurrent()
                }
            },
            onDismiss = { deleteTargets = emptyList() },
        )
    }

    previewItem?.let { item ->
        FilePreviewDialog(
            item = item,
            repository = repository,
            cacheDir = workspace.cacheDirectories.previews,
            onSaved = { loadCurrent() },
            onDismiss = { previewItem = null },
        )
    }

    qrShareLink?.let { link ->
        ShareQrCodeDialog(url = link.url, title = link.name, onDismiss = { qrShareLink = null })
    }

    permissionSummary?.let { summary ->
        AlertDialog(
            onDismissRequest = { permissionSummary = null },
            containerColor = LanStashTheme.palette.surface,
            title = { Text(stringResource(R.string.files_permissions)) },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    Text(text = summary.ownerName, style = MaterialTheme.typography.titleSmall)
                    summary.rules.take(12).forEach { rule ->
                        Text(
                            text = "${rule.ownerName} (${rule.permissionType})",
                            style = MaterialTheme.typography.bodySmall,
                        )
                    }
                }
            },
            confirmButton = { TextButton(onClick = { permissionSummary = null }) { Text(stringResource(R.string.action_close)) } },
        )
    }

    archiveEntries?.let { (archive, entries) ->
        AlertDialog(
            onDismissRequest = { archiveEntries = null },
            containerColor = LanStashTheme.palette.surface,
            title = { Text(archive.name) },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                    entries.take(20).forEach { entry ->
                        Text(text = entry.path, style = MaterialTheme.typography.bodySmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    }
                }
            },
            confirmButton = {
                Button(onClick = {
                    archiveEntries = null
                    val dest = archive.path.substringBeforeLast('/').ifEmpty { "/" }
                    scope.launch {
                        repository.extract(archive.path, dest, overwrite = false)
                        loadCurrent()
                    }
                }) { Text(stringResource(R.string.files_extract_here)) }
            },
            dismissButton = { TextButton(onClick = { archiveEntries = null }) { Text(stringResource(R.string.action_close)) } },
        )
    }

    crossNasTargetItem?.let { item ->
        var destinationPath by remember { mutableStateOf("/home") }
        AlertDialog(
            onDismissRequest = { crossNasTargetItem = null },
            containerColor = LanStashTheme.palette.surface,
            title = { Text(stringResource(R.string.files_cross_nas_copy)) },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Text(text = item.name, style = MaterialTheme.typography.titleSmall)
                    OutlinedTextField(
                        value = destinationPath,
                        onValueChange = { destinationPath = it },
                        label = { Text(stringResource(R.string.files_destination_path)) },
                        singleLine = true,
                        shape = RoundedCornerShape(10.dp),
                    )
                    otherWorkspaces.forEach { targetWs ->
                        LanStashCard(
                            modifier = Modifier.fillMaxWidth(),
                            onClick = {
                                crossNasTargetItem = null
                                scope.launch {
                                    val taskId = taskCenter.register(
                                        WorkspaceTask(
                                            profileId = workspace.profile.id,
                                            profileName = workspace.profile.name,
                                            kind = WorkspaceTaskKind.CROSS_NAS,
                                            title = item.name,
                                            detail = "${workspace.profile.name} → ${targetWs.profile.name}",
                                            totalBytes = item.size,
                                        ),
                                    )
                                    val result = repository.crossNasCopyFile(
                                        sourceItem = item,
                                        targetWorkspace = targetWs,
                                        targetFolderPath = destinationPath,
                                        overwrite = false,
                                        onProgress = { done, total -> taskCenter.updateProgress(taskId, done, total) },
                                    )
                                    taskCenter.finish(
                                        taskId,
                                        if (result is MutationResult.ConfirmedSuccess) WorkspaceTaskStatus.COMPLETED else WorkspaceTaskStatus.FAILED,
                                    )
                                }
                            },
                        ) {
                            Text(text = "${targetWs.profile.name} (${targetWs.profile.username})", style = MaterialTheme.typography.bodyMedium)
                        }
                    }
                }
            },
            confirmButton = { TextButton(onClick = { crossNasTargetItem = null }) { Text(stringResource(R.string.action_cancel)) } },
        )
    }
}

@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun FileItemRow(
    item: FileItem,
    selected: Boolean,
    selectionMode: Boolean,
    onClick: () -> Unit,
    onLongClick: () -> Unit,
    onMore: () -> Unit,
) {
    LanStashCard(
        selected = selected,
        modifier = Modifier
            .fillMaxWidth()
            .combinedClickable(onClick = onClick, onLongClick = onLongClick),
    ) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            if (selectionMode) {
                Checkbox(checked = selected, onCheckedChange = { onClick() })
            } else {
                Icon(
                    imageVector = fileItemIcon(item),
                    contentDescription = null,
                    tint = if (item.isDir) LanStashTheme.palette.folderIcon else LanStashTheme.palette.accent,
                    modifier = Modifier.size(26.dp),
                )
            }
            Column(modifier = Modifier.weight(1f)) {
                Text(text = item.name, style = MaterialTheme.typography.titleSmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
                if (!item.isDir) {
                    Text(
                        text = formatByteSize(item.size),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
            }
            IconButton(onClick = onMore) {
                Icon(Icons.Outlined.MoreVert, contentDescription = stringResource(R.string.action_more))
            }
        }
    }
}

@Composable
private fun SheetActionRow(
    icon: androidx.compose.ui.graphics.vector.ImageVector,
    label: String,
    destructive: Boolean = false,
    onClick: () -> Unit,
) {
    TextButton(
        onClick = onClick,
        modifier = Modifier.fillMaxWidth(),
    ) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            val color = if (destructive) MaterialTheme.colorScheme.error else MaterialTheme.colorScheme.onSurface
            Icon(icon, contentDescription = null, tint = color)
            Text(text = label, color = color, style = MaterialTheme.typography.bodyLarge)
        }
    }
}

@Composable
private fun SettingToggleRow(
    label: String,
    checked: Boolean,
    onCheckedChange: (Boolean) -> Unit,
) {
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .padding(vertical = 4.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.SpaceBetween,
    ) {
        Text(text = label, style = MaterialTheme.typography.bodyMedium)
        Switch(checked = checked, onCheckedChange = onCheckedChange)
    }
}

private fun fileItemIcon(item: FileItem) = when {
    item.isDir -> Icons.Outlined.Folder
    item.isImage -> Icons.Outlined.Image
    item.isVideo -> Icons.Outlined.Movie
    item.isArchive -> Icons.Outlined.Archive
    else -> Icons.Outlined.Description
}

@Composable
private fun fileTabLabel(tab: FileBrowserTab): String = when (tab) {
    FileBrowserTab.BROWSE -> stringResource(R.string.files_tab_browse)
    FileBrowserTab.FAVORITES -> stringResource(R.string.files_tab_favorites)
    FileBrowserTab.SHARES -> stringResource(R.string.files_tab_shares)
    FileBrowserTab.REMOTE -> stringResource(R.string.files_tab_remote)
    FileBrowserTab.SETTINGS -> stringResource(R.string.files_tab_settings)
}
