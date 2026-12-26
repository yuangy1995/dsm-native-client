package io.github.qwertyuiop1995.dsmnativeclient.feature.files.ui

import android.content.Intent
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.util.LruCache
import android.widget.Toast
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.combinedClickable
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
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.GridItemSpan
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.outlined.DriveFileMove
import androidx.compose.material.icons.automirrored.outlined.List
import androidx.compose.material.icons.automirrored.outlined.Sort
import androidx.compose.material.icons.outlined.Add
import androidx.compose.material.icons.outlined.Archive
import androidx.compose.material.icons.outlined.ArrowUpward
import androidx.compose.material.icons.outlined.Check
import androidx.compose.material.icons.outlined.ChevronRight
import androidx.compose.material.icons.outlined.Cloud
import androidx.compose.material.icons.outlined.CloudUpload
import androidx.compose.material.icons.outlined.ContentCopy
import androidx.compose.material.icons.outlined.CreateNewFolder
import androidx.compose.material.icons.outlined.DeleteOutline
import androidx.compose.material.icons.outlined.Description
import androidx.compose.material.icons.outlined.Download
import androidx.compose.material.icons.outlined.DriveFileRenameOutline
import androidx.compose.material.icons.outlined.ExpandMore
import androidx.compose.material.icons.outlined.Folder
import androidx.compose.material.icons.outlined.FolderOpen
import androidx.compose.material.icons.outlined.GridView
import androidx.compose.material.icons.outlined.Image
import androidx.compose.material.icons.outlined.Info
import androidx.compose.material.icons.outlined.Link
import androidx.compose.material.icons.outlined.Lock
import androidx.compose.material.icons.outlined.MoreVert
import androidx.compose.material.icons.outlined.Movie
import androidx.compose.material.icons.outlined.QrCode
import androidx.compose.material.icons.outlined.Refresh
import androidx.compose.material.icons.outlined.RestoreFromTrash
import androidx.compose.material.icons.outlined.Search
import androidx.compose.material.icons.outlined.Settings
import androidx.compose.material.icons.outlined.Share
import androidx.compose.material.icons.outlined.Star
import androidx.compose.material.icons.outlined.StarBorder
import androidx.compose.material.icons.outlined.SwapHoriz
import androidx.compose.material.icons.outlined.ViewModule
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Checkbox
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FloatingActionButton
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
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
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalResources
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashCard
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDestructiveConfirmDialog
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDialogTextField
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDropdownItem
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDropdownMenu
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashModalDialog
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashPillBadge
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashSearchBar
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashSectionHeader
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashStateContainer
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.ToastFeedbackBridge
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.PageLoadState
import io.github.qwertyuiop1995.dsmnativeclient.core.model.MutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.model.WorkspaceSection
import io.github.qwertyuiop1995.dsmnativeclient.core.network.NetworkTransferGuard
import io.github.qwertyuiop1995.dsmnativeclient.core.network.TransferNetworkAdvice
import io.github.qwertyuiop1995.dsmnativeclient.core.network.TransferNetworkWarningKind
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.TransferCoordinator
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTask
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTaskCenter
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTaskKind
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTaskStatus
import io.github.qwertyuiop1995.dsmnativeclient.core.ui.LocalTabActive
import io.github.qwertyuiop1995.dsmnativeclient.core.ui.NasFolderPickerDialog
import io.github.qwertyuiop1995.dsmnativeclient.core.ui.TabRefreshPolicy
import io.github.qwertyuiop1995.dsmnativeclient.core.ui.resolveDisplayFilename
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.domain.NasProfile
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.data.FileStationRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.model.*
import io.github.qwertyuiop1995.dsmnativeclient.feature.settings.AppSettingsStore
import io.github.qwertyuiop1995.dsmnativeclient.localization.localize
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import kotlinx.coroutines.withContext

@OptIn(ExperimentalFoundationApi::class)
@Composable
fun FilesScreen(
    workspace: ConnectedWorkspace,
    otherWorkspaces: List<ConnectedWorkspace>,
    taskCenter: WorkspaceTaskCenter,
    modifier: Modifier = Modifier,
    transferCoordinator: TransferCoordinator? = null,
    settingsStore: AppSettingsStore? = null,
    savedProfiles: List<NasProfile> = emptyList(),
    connectedWorkspaces: Map<String, ConnectedWorkspace> = (listOf(workspace) + otherWorkspaces).associateBy { it.profile.id },
    onConnectProfile: (suspend (NasProfile) -> ConnectedWorkspace?)? = null,
) {
    val context = LocalContext.current
    val resources = LocalResources.current
    val scope = rememberCoroutineScope()
    val repository = remember(workspace.owner) { FileStationRepository(workspace) }
    val appSettings = settingsStore?.state?.collectAsState()?.value
    val actionCompletedLabel = stringResource(R.string.action_completed)
    val actionSavedLabel = stringResource(R.string.action_saved)
    val operationNotCompletedLabel = stringResource(R.string.operation_not_completed)
    val addedToTasksLabel = stringResource(R.string.tasks_added_feedback)

    if (!workspace.isModuleAllowed(WorkspaceSection.FILES)) {
        LanStashStateContainer(
            state = PageLoadState.EMPTY,
            emptyTitle = stringResource(R.string.module_unavailable_title),
            emptyDescription = stringResource(R.string.module_unavailable_files),
            modifier = modifier,
        ) {}
        return
    }

    val ownerKey = workspace.owner.toString()
    var activeTab by rememberSaveable(ownerKey) { mutableStateOf(FileBrowserTab.BROWSE) }
    var currentPath by rememberSaveable(ownerKey) { mutableStateOf("") }
    var items by remember(workspace.owner) { mutableStateOf<List<FileItem>>(emptyList()) }
    var favorites by remember(workspace.owner) { mutableStateOf<List<FileFavorite>>(emptyList()) }
    var shareLinks by remember(workspace.owner) { mutableStateOf<List<FileShareLink>>(emptyList()) }
    var mounts by remember(workspace.owner) { mutableStateOf<List<FileMountEntry>>(emptyList()) }
    var vfsProfiles by remember(workspace.owner) { mutableStateOf<List<FileVfsProfile>>(emptyList()) }
    var backgroundTasks by remember(workspace.owner) { mutableStateOf<List<FileBackgroundTask>>(emptyList()) }
    var fsSettings by remember(workspace.owner) { mutableStateOf<FileStationSettings?>(null) }
    var bandwidthRulesState by remember(workspace.owner) {
        mutableStateOf<ReadOnlySettingsSection<List<FileBandwidthRule>>>(ReadOnlySettingsSection.Loading)
    }
    var shareThemeState by remember(workspace.owner) {
        mutableStateOf<ReadOnlySettingsSection<FileShareTheme>>(ReadOnlySettingsSection.Loading)
    }

    var loading by remember(workspace.owner) { mutableStateOf(true) }
    var errorFailure by remember(workspace.owner) { mutableStateOf<DsmFailure?>(null) }
    var bannerMessage by remember(workspace.owner) { mutableStateOf<String?>(null) }
    var bannerIsError by remember(workspace.owner) { mutableStateOf(false) }
    var busyVfsId by remember(workspace.owner) { mutableStateOf<String?>(null) }
    var searchQuery by rememberSaveable(ownerKey) { mutableStateOf("") }
    var searchContentEnabled by rememberSaveable(ownerKey) { mutableStateOf(false) }
    var isSearchActive by rememberSaveable(ownerKey) { mutableStateOf(false) }
    var localSortField by rememberSaveable(ownerKey) { mutableStateOf(FileSortField.NAME) }
    var localSortAscending by rememberSaveable(ownerKey) { mutableStateOf(true) }
    var localViewMode by rememberSaveable(ownerKey) { mutableStateOf(FileViewMode.LIST) }
    var localGridColumns by rememberSaveable(ownerKey) { mutableStateOf(3) }
    val sortField = appSettings?.fileSortField ?: localSortField
    val sortAscending = appSettings?.fileSortAscending ?: localSortAscending
    val viewMode = appSettings?.fileViewMode ?: localViewMode
    val gridColumns = appSettings?.fileGridColumns ?: localGridColumns
    var selectedPaths by remember(workspace.owner) { mutableStateOf<Set<String>>(emptySet()) }

    val thumbCache = remember(workspace.owner) { LruCache<String, Bitmap>(96) }
    val folderCache = remember(workspace.owner) { mutableMapOf<String, List<FileItem>>() }
    val thumbFallbackSemaphore = remember(workspace.owner) { Semaphore(2) }
    var loadJob by remember(workspace.owner) { mutableStateOf<Job?>(null) }
    var vfsLoadedOnce by remember(workspace.owner) { mutableStateOf(false) }
    var contextItem by remember { mutableStateOf<FileItem?>(null) }
    var previewItem by remember { mutableStateOf<FileItem?>(null) }
    var detailsItem by remember { mutableStateOf<FileItem?>(null) }
    var createFolderDialog by remember { mutableStateOf(false) }
    var renameTarget by remember { mutableStateOf<FileItem?>(null) }
    var deleteTargets by remember { mutableStateOf<List<FileItem>>(emptyList()) }
    var copyMoveTargets by remember { mutableStateOf<Pair<List<FileItem>, Boolean>?>(null) }
    var extractArchiveTarget by remember { mutableStateOf<FileItem?>(null) }
    var permissionSummary by remember { mutableStateOf<FilePermissionSummary?>(null) }
    var archiveEntries by remember { mutableStateOf<Pair<FileItem, List<ArchiveEntry>>?>(null) }
    var qrShareLink by remember { mutableStateOf<FileShareLink?>(null) }
    var pendingDownloadItems by remember { mutableStateOf<List<FileItem>>(emptyList()) }
    var pendingNetworkWarning by remember { mutableStateOf<Pair<TransferNetworkAdvice, () -> Unit>?>(null) }
    var showSortMenu by remember { mutableStateOf(false) }
    var showGridSizeMenu by remember { mutableStateOf(false) }
    var showTabMenu by remember { mutableStateOf(false) }
    var showSearchInput by rememberSaveable(ownerKey) { mutableStateOf(false) }
    var showFabMenu by remember { mutableStateOf(false) }

    ToastFeedbackBridge(
        message = bannerMessage,
        isError = bannerIsError,
        onConsumed = { bannerMessage = null },
    )

    val isTabActive = LocalTabActive.current
    var lastLoadedAtMillis by remember(workspace.owner) { mutableStateOf(0L) }
    var wasTabActive by remember(workspace.owner) { mutableStateOf(true) }

    fun loadCurrent(forceSpinner: Boolean = false, silent: Boolean = false) {
        loadJob?.cancel()
        loadJob = scope.launch {
            val cacheKey = "${currentPath}|${sortField.name}|$sortAscending"
            val isPlainBrowse = activeTab == FileBrowserTab.BROWSE && !(isSearchActive && searchQuery.isNotBlank())
            val cached = if (isPlainBrowse) folderCache[cacheKey] else null
            if (silent) {
                // 后台静默保鲜：保持当前画面与列表不动，不闪烁全屏加载圈。
            } else if (cached != null && !forceSpinner) {
                items = cached
                loading = false
            } else {
                loading = true
            }
            if (!silent) errorFailure = null
            try {
                when (activeTab) {
                    FileBrowserTab.BROWSE -> {
                        if (isSearchActive && searchQuery.isNotBlank()) {
                            val roots = if (currentPath.isEmpty()) listOf("/") else listOf(currentPath)
                            val result = repository.search(roots, searchQuery.trim(), searchContent = searchContentEnabled)
                            items = result.items
                        } else {
                            if (currentPath.isEmpty() && !vfsLoadedOnce) {
                                vfsLoadedOnce = true
                                // 异步后台加载远程挂载配置，绝不阻塞共享文件夹列表首屏渲染。
                                scope.launch {
                                    vfsProfiles = runCatching { repository.listVfsProfiles() }.getOrDefault(vfsProfiles)
                                }
                            }
                            val page = if (currentPath.isEmpty()) {
                                repository.listShares(ascending = sortAscending)
                            } else {
                                repository.listFolder(currentPath, sortBy = sortField, ascending = sortAscending)
                            }
                            items = page.items
                            folderCache[cacheKey] = page.items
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
                        // 限速规则与分享页外观为可选管理员只读配置，失败时优雅降级，不阻断常规开关读写。
                        val userRules = runCatching { repository.listBandwidthRules("local_user") }
                        val groupRules = runCatching { repository.listBandwidthRules("local_group") }
                        bandwidthRulesState = if (userRules.isSuccess || groupRules.isSuccess) {
                            val combined = (userRules.getOrDefault(emptyList()) + groupRules.getOrDefault(emptyList()))
                                .distinctBy { "${it.ownerType}:${it.name}" }
                            ReadOnlySettingsSection.Available(combined)
                        } else {
                            ReadOnlySettingsSection.Unavailable
                        }
                        shareThemeState = runCatching { repository.getShareTheme() }
                            .fold(
                                onSuccess = { ReadOnlySettingsSection.Available(it) },
                                onFailure = { ReadOnlySettingsSection.Unavailable },
                            )
                    }
                }
            } catch (cancelled: CancellationException) {
                throw cancelled
            } catch (error: DsmFailure) {
                if (!silent && cached == null) errorFailure = error
            } finally {
                loading = false
                lastLoadedAtMillis = System.currentTimeMillis()
            }
        }
    }

    LaunchedEffect(isTabActive) {
        if (isTabActive && !wasTabActive && TabRefreshPolicy.shouldSilentRefresh(lastLoadedAtMillis)) {
            loadCurrent(forceSpinner = false, silent = true)
        }
        wasTabActive = isTabActive
    }

    LaunchedEffect(workspace.owner, transferCoordinator) {
        transferCoordinator?.registerFolderRefreshListener(workspace.profile.id) {
            scope.launch { loadCurrent(forceSpinner = false) }
        }
    }

    LaunchedEffect(workspace.owner, activeTab, currentPath, sortField, sortAscending, isSearchActive) {
        selectedPaths = emptySet()
        loadCurrent()
    }

    // 文件页层级返回拦截：多选 -> 搜索 -> 上一级目录 -> 浏览标签页
    val canHandleFilesBack = selectedPaths.isNotEmpty() ||
        showSearchInput ||
        isSearchActive ||
        searchQuery.isNotBlank() ||
        (activeTab == FileBrowserTab.BROWSE && currentPath.isNotEmpty()) ||
        activeTab != FileBrowserTab.BROWSE
    BackHandler(enabled = isTabActive && canHandleFilesBack) {
        when {
            selectedPaths.isNotEmpty() -> selectedPaths = emptySet()
            showSearchInput || isSearchActive || searchQuery.isNotBlank() -> {
                searchQuery = ""
                isSearchActive = false
                showSearchInput = false
            }
            activeTab == FileBrowserTab.BROWSE && currentPath.isNotEmpty() -> {
                currentPath = parentPathFor(currentPath, vfsProfiles)
                selectedPaths = emptySet()
            }
            activeTab != FileBrowserTab.BROWSE -> {
                activeTab = FileBrowserTab.BROWSE
                selectedPaths = emptySet()
            }
        }
    }

    val offlineBannerLabel = stringResource(R.string.transfer_network_offline_message)

    fun runWithNetworkGuard(
        isCrossNas: Boolean,
        totalBytes: Long,
        itemCount: Int,
        targetWorkspace: ConnectedWorkspace? = null,
        proceed: () -> Unit,
    ) {
        val advice = NetworkTransferGuard.evaluateTransferAdvice(
            networkState = NetworkTransferGuard.currentTransportState(context),
            isCrossNas = isCrossNas,
            totalBytes = totalBytes,
            itemCount = itemCount,
            sourceRoute = workspace.route,
            targetRoute = targetWorkspace?.route,
            cellularWarningEnabled = appSettings?.cellularDataWarningEnabled ?: true,
        )
        when {
            advice.isBlocked -> {
                bannerIsError = true
                bannerMessage = offlineBannerLabel
            }
            advice.requiresConfirmation -> {
                pendingNetworkWarning = advice to proceed
            }
            else -> proceed()
        }
    }

    val uploadLauncher = rememberLauncherForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { uris ->
        if (uris.isEmpty() || currentPath.isEmpty()) return@rememberLauncherForActivityResult
        val estimatedUploadBytes = uris.sumOf { uri ->
            runCatching {
                context.contentResolver.openAssetFileDescriptor(uri, "r")?.use { it.length }?.takeIf { it > 0L }
            }.getOrNull() ?: 0L
        }
        val startUpload: () -> Unit = {
            if (transferCoordinator != null) {
                transferCoordinator.enqueueUploads(
                    workspace = workspace,
                    uris = uris,
                    destinationFolder = currentPath,
                )
                Toast.makeText(context, addedToTasksLabel, Toast.LENGTH_SHORT).show()
            } else {
                uris.forEach { uri ->
                    scope.launch {
                        val resolver = context.contentResolver
                        val name = resolveDisplayFilename(context, uri, fallback = "upload.bin")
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
        }
        runWithNetworkGuard(
            isCrossNas = false,
            totalBytes = estimatedUploadBytes,
            itemCount = uris.size,
            proceed = startUpload,
        )
    }

    val downloadLauncher = rememberLauncherForActivityResult(ActivityResultContracts.CreateDocument("*/*")) { uri ->
        val targets = pendingDownloadItems
        pendingDownloadItems = emptyList()
        if (uri == null || targets.isEmpty()) return@rememberLauncherForActivityResult
        val estimatedDownloadBytes = targets.sumOf { it.size.coerceAtLeast(0L) }
        val startDownload: () -> Unit = {
            if (transferCoordinator != null) {
                transferCoordinator.enqueueDownload(
                    workspace = workspace,
                    items = targets,
                    destinationUri = uri,
                )
                Toast.makeText(context, addedToTasksLabel, Toast.LENGTH_SHORT).show()
            } else {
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
        }
        runWithNetworkGuard(
            isCrossNas = false,
            totalBytes = estimatedDownloadBytes,
            itemCount = targets.size,
            proceed = startDownload,
        )
    }

    Box(modifier = modifier.fillMaxSize()) {
        Column(modifier = Modifier.fillMaxSize()) {
            // 紧凑单行顶栏：左侧下拉切换浏览/收藏/分享/挂载/管理，右侧放常用操作图标，大幅释放文件展示空间。
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 12.dp, vertical = 4.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.SpaceBetween,
            ) {
                Box {
                    Surface(
                        shape = RoundedCornerShape(10.dp),
                        color = LanStashTheme.palette.glassTint,
                        modifier = Modifier
                            .clip(RoundedCornerShape(10.dp))
                            .clickable { showTabMenu = true },
                    ) {
                        Row(
                            modifier = Modifier.padding(horizontal = 10.dp, vertical = 6.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(4.dp),
                        ) {
                            Icon(
                                imageVector = fileTabIcon(activeTab),
                                contentDescription = null,
                                tint = LanStashTheme.palette.accent,
                                modifier = Modifier.size(16.dp),
                            )
                            Text(
                                text = fileTabLabel(activeTab),
                                style = MaterialTheme.typography.labelLarge,
                                color = MaterialTheme.colorScheme.onSurface,
                            )
                            Icon(
                                imageVector = Icons.Outlined.ExpandMore,
                                contentDescription = null,
                                tint = MaterialTheme.colorScheme.onSurfaceVariant,
                                modifier = Modifier.size(16.dp),
                            )
                        }
                    }
                    LanStashDropdownMenu(expanded = showTabMenu, onDismissRequest = { showTabMenu = false }) {
                        FileBrowserTab.entries.forEach { tab ->
                            LanStashDropdownItem(
                                text = fileTabLabel(tab),
                                icon = fileTabIcon(tab),
                                selected = activeTab == tab,
                                onClick = {
                                    activeTab = tab
                                    selectedPaths = emptySet()
                                    showTabMenu = false
                                },
                            )
                        }
                    }
                }

                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(2.dp),
                ) {
                    if (activeTab == FileBrowserTab.BROWSE) {
                        IconButton(
                            onClick = {
                                if (showSearchInput || isSearchActive) {
                                    showSearchInput = false
                                    searchQuery = ""
                                    isSearchActive = false
                                } else {
                                    showSearchInput = true
                                }
                            },
                            modifier = Modifier.size(36.dp),
                        ) {
                            Icon(
                                imageVector = Icons.Outlined.Search,
                                contentDescription = stringResource(R.string.files_search_hint),
                                tint = if (showSearchInput || isSearchActive) {
                                    LanStashTheme.palette.accent
                                } else {
                                    MaterialTheme.colorScheme.onSurface
                                },
                                modifier = Modifier.size(20.dp),
                            )
                        }
                        Box {
                            IconButton(
                                onClick = { showSortMenu = true },
                                modifier = Modifier.size(36.dp),
                            ) {
                                Icon(
                                    imageVector = Icons.AutoMirrored.Outlined.Sort,
                                    contentDescription = stringResource(R.string.files_sort),
                                    modifier = Modifier.size(20.dp),
                                )
                            }
                            LanStashDropdownMenu(expanded = showSortMenu, onDismissRequest = { showSortMenu = false }) {
                                FileSortField.entries.forEach { field ->
                                    LanStashDropdownItem(
                                        text = fileSortLabel(field),
                                        selected = sortField == field,
                                        onClick = {
                                            val nextField = field
                                            val nextAsc = if (sortField == field) !sortAscending else true
                                            if (settingsStore != null) {
                                                settingsStore.setFileSort(nextField, nextAsc)
                                            } else {
                                                localSortField = nextField
                                                localSortAscending = nextAsc
                                            }
                                            showSortMenu = false
                                        },
                                    )
                                }
                            }
                        }
                        Box {
                            IconButton(
                                onClick = { showGridSizeMenu = true },
                                modifier = Modifier.size(36.dp),
                            ) {
                                Icon(
                                    imageVector = if (viewMode == FileViewMode.LIST) {
                                        Icons.AutoMirrored.Outlined.List
                                    } else {
                                        Icons.Outlined.GridView
                                    },
                                    contentDescription = stringResource(R.string.files_toggle_view),
                                    modifier = Modifier.size(20.dp),
                                )
                            }
                            LanStashDropdownMenu(expanded = showGridSizeMenu, onDismissRequest = { showGridSizeMenu = false }) {
                                LanStashDropdownItem(
                                    text = stringResource(R.string.files_view_list),
                                    icon = Icons.AutoMirrored.Outlined.List,
                                    selected = viewMode == FileViewMode.LIST,
                                    onClick = {
                                        if (settingsStore != null) {
                                            settingsStore.setFileViewMode(FileViewMode.LIST)
                                        } else {
                                            localViewMode = FileViewMode.LIST
                                        }
                                        showGridSizeMenu = false
                                    },
                                )
                                HorizontalDivider(
                                    color = LanStashTheme.palette.separator.copy(alpha = 0.7f),
                                    modifier = Modifier.padding(horizontal = 12.dp, vertical = 4.dp),
                                )
                                listOf(
                                    2 to R.string.files_grid_size_large,
                                    3 to R.string.files_grid_size_medium,
                                    4 to R.string.files_grid_size_small,
                                ).forEach { (cols, labelRes) ->
                                    val isSelected = viewMode == FileViewMode.GRID && gridColumns == cols
                                    LanStashDropdownItem(
                                        text = stringResource(labelRes),
                                        icon = Icons.Outlined.ViewModule,
                                        selected = isSelected,
                                        onClick = {
                                            if (settingsStore != null) {
                                                settingsStore.setFileViewMode(FileViewMode.GRID)
                                                settingsStore.setFileGridColumns(cols)
                                            } else {
                                                localViewMode = FileViewMode.GRID
                                                localGridColumns = cols
                                            }
                                            showGridSizeMenu = false
                                        },
                                    )
                                }
                            }
                        }
                    }
                    IconButton(
                        onClick = { loadCurrent(forceSpinner = false) },
                        modifier = Modifier.size(36.dp),
                    ) {
                        Icon(
                            imageVector = Icons.Outlined.Refresh,
                            contentDescription = stringResource(R.string.action_refresh),
                            modifier = Modifier.size(20.dp),
                        )
                    }
                }
            }

            if (activeTab == FileBrowserTab.BROWSE) {
                if (showSearchInput || isSearchActive || searchQuery.isNotEmpty()) {
                    Column(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(horizontal = 16.dp, vertical = 4.dp),
                        verticalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        LanStashSearchBar(
                            query = searchQuery,
                            onQueryChange = {
                                searchQuery = it
                                if (it.isBlank()) isSearchActive = false
                            },
                            placeholder = stringResource(R.string.files_search_hint),
                            onSubmit = { isSearchActive = searchQuery.isNotBlank() },
                            modifier = Modifier.fillMaxWidth(),
                        )
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            FilterChip(
                                selected = searchContentEnabled,
                                onClick = { searchContentEnabled = !searchContentEnabled },
                                label = { Text(stringResource(R.string.files_content_search)) },
                            )
                        }
                    }
                }

                // 仅在子目录中展示超紧凑单行路径条，根目录不额外占位。
                if (currentPath.isNotEmpty()) {
                    val breadcrumbScrollState = rememberScrollState()
                    val breadcrumbs = remember(currentPath, vfsProfiles) {
                        parseFileBreadcrumbs(currentPath, vfsProfiles)
                    }
                    LaunchedEffect(currentPath) {
                        breadcrumbScrollState.animateScrollTo(breadcrumbScrollState.maxValue)
                    }
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(horizontal = 12.dp, vertical = 2.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(4.dp),
                    ) {
                        IconButton(
                            onClick = {
                                currentPath = parentPathFor(currentPath, vfsProfiles)
                                isSearchActive = false
                                bannerMessage = null
                            },
                            modifier = Modifier.size(30.dp),
                        ) {
                            Icon(
                                imageVector = Icons.Outlined.ArrowUpward,
                                contentDescription = stringResource(R.string.files_up),
                                tint = LanStashTheme.palette.accent,
                                modifier = Modifier.size(18.dp),
                            )
                        }
                        Row(
                            modifier = Modifier
                                .weight(1f)
                                .horizontalScroll(breadcrumbScrollState),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(4.dp),
                        ) {
                            Text(
                                text = stringResource(R.string.files_root),
                                color = LanStashTheme.palette.accent,
                                style = MaterialTheme.typography.labelMedium,
                                modifier = Modifier
                                    .clip(RoundedCornerShape(6.dp))
                                    .clickable {
                                        currentPath = ""
                                        isSearchActive = false
                                        bannerMessage = null
                                    }
                                    .padding(horizontal = 4.dp, vertical = 4.dp),
                            )
                            breadcrumbs.forEachIndexed { index, crumb ->
                                val isCurrent = index == breadcrumbs.lastIndex
                                Text(
                                    text = "›",
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    style = MaterialTheme.typography.labelMedium,
                                )
                                Text(
                                    text = crumb.label,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis,
                                    color = if (isCurrent) MaterialTheme.colorScheme.onSurface else LanStashTheme.palette.accent,
                                    style = if (isCurrent) MaterialTheme.typography.labelLarge else MaterialTheme.typography.labelMedium,
                                    modifier = Modifier
                                        .clip(RoundedCornerShape(6.dp))
                                        .clickable {
                                            currentPath = crumb.targetPath
                                            isSearchActive = false
                                            bannerMessage = null
                                        }
                                        .padding(horizontal = 4.dp, vertical = 4.dp),
                                )
                            }
                        }
                    }
                }
            }

        val connectedRootVfs = remember(vfsProfiles, currentPath, isSearchActive) {
            if (currentPath.isEmpty() && !isSearchActive) {
                vfsProfiles.filter { it.isConnected && !it.uri.isNullOrBlank() }
            } else {
                emptyList()
            }
        }

        val pageState = when {
            loading -> PageLoadState.LOADING
            errorFailure != null -> PageLoadState.ERROR
            activeTab == FileBrowserTab.BROWSE && items.isEmpty() && connectedRootVfs.isEmpty() ->
                if (isSearchActive) PageLoadState.FILTERED_EMPTY else PageLoadState.EMPTY
            activeTab == FileBrowserTab.FAVORITES && favorites.isEmpty() -> PageLoadState.EMPTY
            activeTab == FileBrowserTab.SHARES && shareLinks.isEmpty() -> PageLoadState.EMPTY
            activeTab == FileBrowserTab.REMOTE && mounts.isEmpty() && vfsProfiles.isEmpty() -> PageLoadState.EMPTY
            else -> PageLoadState.CONTENT
        }

        LanStashStateContainer(
            state = pageState,
            modifier = Modifier.weight(1f),
            emptyIcon = when (activeTab) {
                FileBrowserTab.FAVORITES -> Icons.Outlined.StarBorder
                FileBrowserTab.SHARES -> Icons.Outlined.Link
                else -> Icons.Outlined.Folder
            },
            emptyTitle = when (activeTab) {
                FileBrowserTab.FAVORITES -> stringResource(R.string.files_favorites_empty_title)
                else -> stringResource(R.string.state_empty_title)
            },
            emptyDescription = when (activeTab) {
                FileBrowserTab.FAVORITES -> stringResource(R.string.files_favorites_empty_desc)
                else -> stringResource(R.string.state_empty_description)
            },
            errorTitle = errorFailure?.localize(context)?.message ?: stringResource(R.string.state_error_title),
            errorDescription = errorFailure?.localize(context)?.recovery,
            onRetry = { loadCurrent() },
            onClearFilter = { searchQuery = ""; isSearchActive = false },
        ) {
            when (activeTab) {
                FileBrowserTab.BROWSE -> {
                    if (viewMode == FileViewMode.LIST) {
                        LazyColumn(
                            contentPadding = PaddingValues(
                                start = 14.dp,
                                top = 6.dp,
                                end = 14.dp,
                                bottom = if (currentPath.isNotEmpty()) 84.dp else 12.dp,
                            ),
                            verticalArrangement = Arrangement.spacedBy(6.dp),
                        ) {
                            items(items, key = { it.path }) { item ->
                                val isSelected = item.path in selectedPaths
                                FileItemRow(
                                    item = item,
                                    repository = repository,
                                    thumbCache = thumbCache,
                                    downloadSemaphore = thumbFallbackSemaphore,
                                    selected = isSelected,
                                    selectionMode = selectedPaths.isNotEmpty(),
                                    onClick = {
                                        if (selectedPaths.isNotEmpty()) {
                                            selectedPaths = if (isSelected) selectedPaths - item.path else selectedPaths + item.path
                                        } else if (item.isDir) {
                                            currentPath = item.path
                                            isSearchActive = false
                                            bannerMessage = null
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
                            if (connectedRootVfs.isNotEmpty()) {
                                item(key = "root_vfs_header") {
                                    Spacer(modifier = Modifier.height(6.dp))
                                    LanStashSectionHeader(title = stringResource(R.string.files_vfs_title))
                                }
                                items(connectedRootVfs, key = { "vfs_${it.id}" }) { vfs ->
                                    LanStashCard(
                                        modifier = Modifier.fillMaxWidth(),
                                        contentPadding = PaddingValues(horizontal = 12.dp, vertical = 10.dp),
                                        onClick = {
                                            vfs.uri?.let { uri ->
                                                currentPath = uri
                                                isSearchActive = false
                                                bannerMessage = null
                                            }
                                        },
                                    ) {
                                        Row(
                                            modifier = Modifier.fillMaxWidth(),
                                            verticalAlignment = Alignment.CenterVertically,
                                            horizontalArrangement = Arrangement.spacedBy(12.dp),
                                        ) {
                                            Icon(
                                                imageVector = Icons.Outlined.Cloud,
                                                contentDescription = null,
                                                tint = LanStashTheme.palette.accent,
                                                modifier = Modifier.size(32.dp),
                                            )
                                            Column(modifier = Modifier.weight(1f)) {
                                                Text(text = vfs.alias, style = MaterialTheme.typography.titleSmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
                                                Text(
                                                    text = "${vfs.protocolName} · ${vfs.hostname}",
                                                    style = MaterialTheme.typography.bodySmall,
                                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                                    maxLines = 1,
                                                    overflow = TextOverflow.Ellipsis,
                                                )
                                            }
                                            LanStashPillBadge(
                                                label = stringResource(R.string.files_vfs_connected),
                                                color = Color(0xFF1E8E4E).copy(alpha = 0.16f),
                                                textColor = Color(0xFF1F7A44),
                                            )
                                        }
                                    }
                                }
                            }
                        }
                    } else {
                        val cardPadding = when (gridColumns) {
                            2 -> 10.dp
                            4 -> 5.dp
                            else -> 7.dp
                        }
                        val previewHeight = when (gridColumns) {
                            2 -> 104.dp
                            4 -> 60.dp
                            else -> 78.dp
                        }
                        val iconSize = when (gridColumns) {
                            2 -> 42.dp
                            4 -> 26.dp
                            else -> 34.dp
                        }
                        val menuBadgeSize = when (gridColumns) {
                            2 -> 24.dp
                            4 -> 18.dp
                            else -> 20.dp
                        }
                        val menuIconSize = when (gridColumns) {
                            2 -> 15.dp
                            4 -> 12.dp
                            else -> 13.dp
                        }
                        val menuInset = when (gridColumns) {
                            2 -> 5.dp
                            4 -> 3.dp
                            else -> 4.dp
                        }
                        val moreActionLabel = stringResource(R.string.action_more)
                        val nameStyle = if (gridColumns >= 4) {
                            MaterialTheme.typography.labelMedium
                        } else {
                            MaterialTheme.typography.labelLarge
                        }
                        LazyVerticalGrid(
                            columns = GridCells.Fixed(gridColumns),
                            contentPadding = PaddingValues(
                                start = 12.dp,
                                top = 6.dp,
                                end = 12.dp,
                                bottom = if (currentPath.isNotEmpty()) 84.dp else 12.dp,
                            ),
                            horizontalArrangement = Arrangement.spacedBy(8.dp),
                            verticalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            items(items, key = { it.path }) { item ->
                                val isSelected = item.path in selectedPaths
                                val isSelectionMode = selectedPaths.isNotEmpty()
                                val hasMediaPreview = !item.isDir && (item.isImage || item.isVideo)
                                LanStashCard(
                                    selected = isSelected,
                                    contentPadding = PaddingValues(cardPadding),
                                    modifier = Modifier.combinedClickable(
                                        onClick = {
                                            if (isSelectionMode) {
                                                selectedPaths = if (isSelected) selectedPaths - item.path else selectedPaths + item.path
                                            } else if (item.isDir) {
                                                currentPath = item.path
                                                isSearchActive = false
                                                bannerMessage = null
                                            } else {
                                                previewItem = item
                                            }
                                        },
                                        onLongClick = {
                                            selectedPaths = if (isSelected) selectedPaths - item.path else selectedPaths + item.path
                                        },
                                    ),
                                ) {
                                    Box(modifier = Modifier.fillMaxWidth()) {
                                        Column(
                                            modifier = Modifier.fillMaxWidth(),
                                            horizontalAlignment = Alignment.CenterHorizontally,
                                        ) {
                                            Box(
                                                modifier = Modifier
                                                    .fillMaxWidth()
                                                    .height(previewHeight)
                                                    .clip(RoundedCornerShape(8.dp)),
                                            ) {
                                                FileItemThumbnailOrIcon(
                                                    item = item,
                                                    repository = repository,
                                                    thumbCache = thumbCache,
                                                    downloadSemaphore = thumbFallbackSemaphore,
                                                    isGrid = true,
                                                    gridIconSize = iconSize,
                                                    modifier = Modifier.fillMaxSize(),
                                                )
                                                if (hasMediaPreview && !isSelectionMode) {
                                                    // 不使用 IconButton（会强制撑大到 48dp 深色圆遮挡图片），改用按列数自适应的小巧柔和角标。
                                                    Box(
                                                        modifier = Modifier
                                                            .align(Alignment.TopEnd)
                                                            .padding(menuInset)
                                                            .size(menuBadgeSize)
                                                            .clip(CircleShape)
                                                            .background(Color.Black.copy(alpha = 0.28f))
                                                            .clickable(
                                                                role = Role.Button,
                                                                onClickLabel = moreActionLabel,
                                                                onClick = { contextItem = item },
                                                            ),
                                                        contentAlignment = Alignment.Center,
                                                    ) {
                                                        Icon(
                                                            imageVector = Icons.Outlined.MoreVert,
                                                            contentDescription = moreActionLabel,
                                                            tint = Color.White.copy(alpha = 0.94f),
                                                            modifier = Modifier.size(menuIconSize),
                                                        )
                                                    }
                                                }
                                            }
                                            Spacer(modifier = Modifier.height(6.dp))
                                            Text(
                                                text = item.name,
                                                style = nameStyle,
                                                textAlign = TextAlign.Center,
                                                maxLines = if (gridColumns >= 4) 1 else 2,
                                                overflow = TextOverflow.Ellipsis,
                                                modifier = Modifier.fillMaxWidth(),
                                            )
                                            if (!item.isDir && gridColumns <= 3) {
                                                Text(
                                                    text = formatByteSize(item.size),
                                                    style = MaterialTheme.typography.labelSmall,
                                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                                    maxLines = 1,
                                                )
                                            }
                                        }
                                        if (isSelectionMode) {
                                            Box(
                                                modifier = Modifier
                                                    .align(Alignment.TopEnd)
                                                    .padding(2.dp)
                                                    .size(22.dp)
                                                    .clip(CircleShape)
                                                    .background(
                                                        if (isSelected) LanStashTheme.palette.accent else LanStashTheme.palette.surface.copy(alpha = 0.9f),
                                                    )
                                                    .border(
                                                        width = 1.5.dp,
                                                        color = if (isSelected) LanStashTheme.palette.accent else LanStashTheme.palette.edge,
                                                        shape = CircleShape,
                                                    ),
                                                contentAlignment = Alignment.Center,
                                            ) {
                                                if (isSelected) {
                                                    Icon(
                                                        imageVector = Icons.Outlined.Check,
                                                        contentDescription = null,
                                                        tint = Color.White,
                                                        modifier = Modifier.size(14.dp),
                                                    )
                                                }
                                            }
                                        } else if (!hasMediaPreview) {
                                            Box(
                                                modifier = Modifier
                                                    .align(Alignment.TopEnd)
                                                    .size(menuBadgeSize)
                                                    .clip(CircleShape)
                                                    .clickable(
                                                        role = Role.Button,
                                                        onClickLabel = moreActionLabel,
                                                        onClick = { contextItem = item },
                                                    ),
                                                contentAlignment = Alignment.Center,
                                            ) {
                                                Icon(
                                                    imageVector = Icons.Outlined.MoreVert,
                                                    contentDescription = moreActionLabel,
                                                    tint = MaterialTheme.colorScheme.onSurfaceVariant.copy(alpha = 0.72f),
                                                    modifier = Modifier.size(menuIconSize),
                                                )
                                            }
                                        }
                                    }
                                }
                            }
                            if (connectedRootVfs.isNotEmpty()) {
                                item(
                                    key = "root_vfs_grid_header",
                                    span = { GridItemSpan(maxLineSpan) },
                                ) {
                                    LanStashSectionHeader(
                                        title = stringResource(R.string.files_vfs_title),
                                        modifier = Modifier.padding(top = 6.dp),
                                    )
                                }
                                items(connectedRootVfs, key = { "vfs_grid_${it.id}" }) { vfs ->
                                    LanStashCard(
                                        contentPadding = PaddingValues(cardPadding),
                                        onClick = {
                                            vfs.uri?.let { uri ->
                                                currentPath = uri
                                                isSearchActive = false
                                                bannerMessage = null
                                            }
                                        },
                                    ) {
                                        Column(
                                            modifier = Modifier.fillMaxWidth(),
                                            horizontalAlignment = Alignment.CenterHorizontally,
                                            verticalArrangement = Arrangement.spacedBy(4.dp),
                                        ) {
                                            Box(
                                                modifier = Modifier
                                                    .fillMaxWidth()
                                                    .height(previewHeight),
                                                contentAlignment = Alignment.Center,
                                            ) {
                                                Icon(
                                                    imageVector = Icons.Outlined.Cloud,
                                                    contentDescription = null,
                                                    tint = LanStashTheme.palette.accent,
                                                    modifier = Modifier.size(iconSize),
                                                )
                                            }
                                            Text(
                                                text = vfs.alias,
                                                style = nameStyle,
                                                textAlign = TextAlign.Center,
                                                maxLines = 1,
                                                overflow = TextOverflow.Ellipsis,
                                            )
                                            if (gridColumns <= 3) {
                                                Text(
                                                    text = vfs.protocolName,
                                                    style = MaterialTheme.typography.labelSmall,
                                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                                    maxLines = 1,
                                                    overflow = TextOverflow.Ellipsis,
                                                )
                                            }
                                        }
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
                                val parentDir = link.path.substringBeforeLast('/').ifBlank { "/" }
                                Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(3.dp)) {
                                    Text(text = link.name, style = MaterialTheme.typography.titleSmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
                                    Text(
                                        text = parentDir,
                                        style = MaterialTheme.typography.bodySmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                        maxLines = 1,
                                        overflow = TextOverflow.Ellipsis,
                                    )
                                    Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                        if (link.hasPassword) {
                                            LanStashPillBadge(label = stringResource(R.string.files_password_protected))
                                        }
                                        link.dateExpired?.let { exp ->
                                            LanStashPillBadge(label = stringResource(R.string.files_share_expires, exp))
                                        }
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
                                    Icon(
                                        Icons.Outlined.DeleteOutline,
                                        contentDescription = stringResource(R.string.action_delete),
                                        tint = MaterialTheme.colorScheme.error,
                                    )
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
                            val isBusy = busyVfsId == vfs.id
                            LanStashCard(
                                modifier = Modifier.fillMaxWidth(),
                                contentPadding = PaddingValues(14.dp),
                                onClick = if (vfs.isConnected && !vfs.uri.isNullOrBlank()) {
                                    {
                                        activeTab = FileBrowserTab.BROWSE
                                        currentPath = vfs.uri
                                        isSearchActive = false
                                        bannerMessage = null
                                    }
                                } else {
                                    null
                                },
                            ) {
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.SpaceBetween,
                                    verticalAlignment = Alignment.CenterVertically,
                                ) {
                                    Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(3.dp)) {
                                        Row(
                                            verticalAlignment = Alignment.CenterVertically,
                                            horizontalArrangement = Arrangement.spacedBy(8.dp),
                                        ) {
                                            Text(
                                                text = vfs.alias,
                                                style = MaterialTheme.typography.titleSmall,
                                                maxLines = 1,
                                                overflow = TextOverflow.Ellipsis,
                                                modifier = Modifier.weight(1f, fill = false),
                                            )
                                            if (vfs.isConnected) {
                                                LanStashPillBadge(
                                                    label = stringResource(R.string.files_vfs_connected),
                                                    color = Color(0xFF1E8E4E).copy(alpha = 0.16f),
                                                    textColor = Color(0xFF1F7A44),
                                                )
                                            }
                                        }
                                        Text(
                                            text = "${vfs.protocolName} · ${vfs.hostname}",
                                            style = MaterialTheme.typography.bodySmall,
                                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                                            maxLines = 1,
                                            overflow = TextOverflow.Ellipsis,
                                        )
                                    }
                                }
                                Spacer(modifier = Modifier.height(10.dp))
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                                    verticalAlignment = Alignment.CenterVertically,
                                ) {
                                    if (vfs.isConnected) {
                                        Button(
                                            enabled = !isBusy && !vfs.uri.isNullOrBlank(),
                                            onClick = {
                                                vfs.uri?.let { uri ->
                                                    activeTab = FileBrowserTab.BROWSE
                                                    currentPath = uri
                                                    isSearchActive = false
                                                    bannerMessage = null
                                                }
                                            },
                                            shape = RoundedCornerShape(10.dp),
                                            modifier = Modifier.weight(1f),
                                        ) {
                                            Icon(Icons.Outlined.FolderOpen, contentDescription = null, modifier = Modifier.size(17.dp))
                                            Spacer(modifier = Modifier.size(6.dp))
                                            Text(text = stringResource(R.string.files_vfs_browse))
                                        }
                                        OutlinedButton(
                                            enabled = busyVfsId == null,
                                            onClick = {
                                                scope.launch {
                                                    busyVfsId = vfs.id
                                                    bannerMessage = null
                                                    val res = repository.setVfsConnection(vfs.id, connect = false)
                                                    val refreshed = runCatching { repository.listVfsProfiles() }.getOrNull()
                                                    if (refreshed != null) vfsProfiles = refreshed
                                                    busyVfsId = null
                                                    when (res) {
                                                        is MutationResult.ConfirmedSuccess -> {
                                                            bannerIsError = false
                                                            bannerMessage = resources.getString(R.string.files_vfs_disconnect_success, vfs.alias)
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
                                                }
                                            },
                                            shape = RoundedCornerShape(10.dp),
                                        ) {
                                            if (isBusy) {
                                                CircularProgressIndicator(modifier = Modifier.size(16.dp), strokeWidth = 2.dp)
                                                Spacer(modifier = Modifier.size(6.dp))
                                                Text(text = stringResource(R.string.files_vfs_disconnecting))
                                            } else {
                                                Text(text = stringResource(R.string.action_disconnect))
                                            }
                                        }
                                    } else {
                                        Button(
                                            enabled = busyVfsId == null,
                                            onClick = {
                                                scope.launch {
                                                    busyVfsId = vfs.id
                                                    bannerMessage = null
                                                    val res = repository.setVfsConnection(vfs.id, connect = true)
                                                    val refreshed = runCatching { repository.listVfsProfiles() }.getOrNull()
                                                    if (refreshed != null) vfsProfiles = refreshed
                                                    busyVfsId = null
                                                    when (res) {
                                                        is MutationResult.ConfirmedSuccess -> {
                                                            bannerIsError = false
                                                            bannerMessage = resources.getString(R.string.files_vfs_connect_success, vfs.alias)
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
                                                }
                                            },
                                            shape = RoundedCornerShape(10.dp),
                                            modifier = Modifier.fillMaxWidth(),
                                        ) {
                                            if (isBusy) {
                                                CircularProgressIndicator(
                                                    modifier = Modifier.size(16.dp),
                                                    strokeWidth = 2.dp,
                                                    color = LanStashTheme.palette.accent,
                                                )
                                                Spacer(modifier = Modifier.size(8.dp))
                                                Text(text = stringResource(R.string.files_vfs_connecting))
                                            } else {
                                                Text(text = stringResource(R.string.auth_connect))
                                            }
                                        }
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
                                fun applyFsSetting(updated: FileStationSettings) {
                                    val previous = current
                                    fsSettings = updated
                                    scope.launch {
                                        val res = repository.updateSettings(updated, baseline = previous)
                                        when (res) {
                                            is MutationResult.ConfirmedSuccess -> {
                                                bannerIsError = false
                                                bannerMessage = actionSavedLabel
                                            }
                                            is MutationResult.ConfirmedFailure -> {
                                                fsSettings = previous
                                                bannerIsError = true
                                                bannerMessage = res.failure.localize(context).message
                                            }
                                            is MutationResult.PermissionDenied -> {
                                                fsSettings = previous
                                                bannerIsError = true
                                                bannerMessage = res.failure.localize(context).message
                                            }
                                            is MutationResult.Unsupported -> {
                                                fsSettings = previous
                                                bannerIsError = true
                                                bannerMessage = res.failure.localize(context).message
                                            }
                                            else -> {
                                                fsSettings = previous
                                                bannerIsError = true
                                                bannerMessage = operationNotCompletedLabel
                                            }
                                        }
                                    }
                                }
                                SettingToggleRow(
                                    label = stringResource(R.string.files_setting_sharing),
                                    checked = current.sharingAllow,
                                    onCheckedChange = { checked ->
                                        applyFsSetting(
                                            current.copy(
                                                sharingAllow = checked,
                                                sharingAllowMode = if (checked) "everyone" else "admin",
                                            ),
                                        )
                                    },
                                )
                                HorizontalDivider(color = LanStashTheme.palette.separator.copy(alpha = 0.6f))
                                SettingToggleRow(
                                    label = stringResource(R.string.files_setting_file_request),
                                    checked = current.fileRequestAllow,
                                    onCheckedChange = { checked ->
                                        applyFsSetting(
                                            current.copy(
                                                fileRequestAllow = checked,
                                                fileRequestAllowMode = if (checked) "everyone" else "admin",
                                            ),
                                        )
                                    },
                                )
                                HorizontalDivider(color = LanStashTheme.palette.separator.copy(alpha = 0.6f))
                                SettingToggleRow(
                                    label = stringResource(R.string.files_setting_bandwidth),
                                    checked = current.bandwidthEnable,
                                    onCheckedChange = { checked ->
                                        applyFsSetting(
                                            current.copy(
                                                bandwidthEnable = checked,
                                                bandwidthMode = if (checked) "bandwidth_enable" else "bandwidth_disable",
                                            ),
                                        )
                                    },
                                )
                                HorizontalDivider(color = LanStashTheme.palette.separator.copy(alpha = 0.6f))
                                SettingToggleRow(
                                    label = stringResource(R.string.files_setting_transfer_log),
                                    checked = current.transferLogEnable,
                                    onCheckedChange = { checked -> applyFsSetting(current.copy(transferLogEnable = checked)) },
                                )
                            }
                        }
                    }
                    if (fsSettings == null &&
                        bandwidthRulesState is ReadOnlySettingsSection.Unavailable &&
                        shareThemeState is ReadOnlySettingsSection.Unavailable &&
                        backgroundTasks.isEmpty()
                    ) {
                        item {
                            LanStashCard(modifier = Modifier.fillMaxWidth()) {
                                Text(
                                    text = stringResource(R.string.files_settings_unavailable),
                                    style = MaterialTheme.typography.bodyMedium,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                            }
                        }
                    } else {
                        item {
                            LanStashSectionHeader(
                                title = stringResource(R.string.files_bandwidth_rules_title),
                                action = { LanStashPillBadge(label = stringResource(R.string.common_read_only)) },
                            )
                            Spacer(modifier = Modifier.height(6.dp))
                            FileBandwidthRulesCard(state = bandwidthRulesState)
                        }
                        item {
                            LanStashSectionHeader(
                                title = stringResource(R.string.files_share_theme_title),
                                action = { LanStashPillBadge(label = stringResource(R.string.common_read_only)) },
                            )
                            Spacer(modifier = Modifier.height(6.dp))
                            FileShareThemeCard(state = shareThemeState)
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
                                            repository.stopOrCleanBackgroundTask(
                                                taskId = task.taskId,
                                                clean = task.finished,
                                                taskApi = task.api,
                                            )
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
            if (selectedItems.isNotEmpty()) {
                val allSelected = items.isNotEmpty() && selectedItems.size == items.size
                Surface(
                    color = LanStashTheme.palette.surface,
                    tonalElevation = 0.dp,
                    shadowElevation = 8.dp,
                ) {
                    Column(modifier = Modifier.fillMaxWidth()) {
                        HorizontalDivider(color = LanStashTheme.palette.separator)
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(horizontal = 14.dp, vertical = 6.dp),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Row(
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(8.dp),
                            ) {
                                Surface(
                                    shape = RoundedCornerShape(10.dp),
                                    color = LanStashTheme.palette.accent.copy(alpha = 0.12f),
                                    modifier = Modifier
                                        .clip(RoundedCornerShape(10.dp))
                                        .clickable {
                                            selectedPaths = if (allSelected) {
                                                emptySet()
                                            } else {
                                                items.map { it.path }.toSet()
                                            }
                                        },
                                ) {
                                    Text(
                                        text = stringResource(if (allSelected) R.string.files_deselect_all else R.string.files_select_all),
                                        style = MaterialTheme.typography.labelMedium,
                                        color = LanStashTheme.palette.accent,
                                        modifier = Modifier.padding(horizontal = 10.dp, vertical = 5.dp),
                                    )
                                }
                                Text(
                                    text = stringResource(R.string.selected_count, selectedItems.size),
                                    style = MaterialTheme.typography.titleSmall,
                                )
                            }
                            TextButton(
                                onClick = { selectedPaths = emptySet() },
                                contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp),
                            ) {
                                Text(text = stringResource(R.string.action_cancel))
                            }
                        }
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(horizontal = 8.dp)
                                .padding(bottom = 8.dp),
                            horizontalArrangement = Arrangement.SpaceEvenly,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            BatchActionTile(
                                icon = Icons.Outlined.ContentCopy,
                                label = stringResource(R.string.files_action_copy_short),
                                modifier = Modifier.weight(1f),
                                onClick = {
                                    copyMoveTargets = selectedItems to false
                                    selectedPaths = emptySet()
                                },
                            )
                            BatchActionTile(
                                icon = Icons.AutoMirrored.Outlined.DriveFileMove,
                                label = stringResource(R.string.files_action_move_short),
                                modifier = Modifier.weight(1f),
                                onClick = {
                                    copyMoveTargets = selectedItems to true
                                    selectedPaths = emptySet()
                                },
                            )
                            if (currentPath.isNotEmpty()) {
                                BatchActionTile(
                                    icon = Icons.Outlined.Archive,
                                    label = stringResource(R.string.files_action_compress_short),
                                    modifier = Modifier.weight(1f),
                                    onClick = {
                                        val targets = selectedItems
                                        selectedPaths = emptySet()
                                        val baseName = if (targets.size == 1) targets.first().name else "archive_${targets.size}"
                                        val destZip = "${currentPath.trimEnd('/')}/$baseName.zip"
                                        scope.launch {
                                            val res = repository.compress(targets.map { it.path }, destZip)
                                            when (res) {
                                                is MutationResult.ConfirmedSuccess -> {
                                                    bannerIsError = false
                                                    bannerMessage = actionCompletedLabel
                                                }
                                                else -> {
                                                    bannerIsError = true
                                                    bannerMessage = operationNotCompletedLabel
                                                }
                                            }
                                            loadCurrent(forceSpinner = false)
                                        }
                                    },
                                )
                            }
                            BatchActionTile(
                                icon = Icons.Outlined.Download,
                                label = stringResource(R.string.action_download),
                                modifier = Modifier.weight(1f),
                                onClick = {
                                    val targets = selectedItems
                                    selectedPaths = emptySet()
                                    pendingDownloadItems = targets
                                    downloadLauncher.launch(if (targets.size == 1) targets.first().name else "archive.zip")
                                },
                            )
                            BatchActionTile(
                                icon = Icons.Outlined.DeleteOutline,
                                label = stringResource(R.string.action_delete),
                                destructive = true,
                                modifier = Modifier.weight(1f),
                                onClick = {
                                    deleteTargets = selectedItems
                                },
                            )
                        }
                    }
                }
            }
        }
        }
        // 子目录右下角悬浮操作按钮：收纳上传与新建文件夹，不再占据顶部空间。
        if (activeTab == FileBrowserTab.BROWSE && currentPath.isNotEmpty() && selectedPaths.isEmpty()) {
            Box(
                modifier = Modifier
                    .align(Alignment.BottomEnd)
                    .padding(16.dp),
            ) {
                FloatingActionButton(
                    onClick = { showFabMenu = true },
                    containerColor = LanStashTheme.palette.accent,
                    contentColor = Color.White,
                    shape = CircleShape,
                ) {
                    Icon(
                        imageVector = Icons.Outlined.Add,
                        contentDescription = stringResource(R.string.files_upload),
                    )
                }
                LanStashDropdownMenu(expanded = showFabMenu, onDismissRequest = { showFabMenu = false }) {
                    LanStashDropdownItem(
                        text = stringResource(R.string.files_upload),
                        icon = Icons.Outlined.CloudUpload,
                        onClick = {
                            showFabMenu = false
                            uploadLauncher.launch(arrayOf("*/*"))
                        },
                    )
                    LanStashDropdownItem(
                        text = stringResource(R.string.files_new_folder),
                        icon = Icons.Outlined.CreateNewFolder,
                        onClick = {
                            showFabMenu = false
                            createFolderDialog = true
                        },
                    )
                }
            }
        }
    }

    contextItem?.let { item ->
        val subtitleText = if (item.isDir) {
            stringResource(R.string.files_folder_label)
        } else {
            formatByteSize(item.size)
        }
        val secondaryActions = buildList<Triple<androidx.compose.ui.graphics.vector.ImageVector, String, () -> Unit>> {
            add(
                Triple(Icons.Outlined.Info, stringResource(R.string.files_details)) {
                    contextItem = null
                    detailsItem = item
                },
            )
            if (item.isRecycleEntry) {
                add(
                    Triple(Icons.Outlined.RestoreFromTrash, stringResource(R.string.files_restore_recycle)) {
                        contextItem = null
                        val originalDir = item.path.substringBefore("/#recycle").ifEmpty { "/" }
                        scope.launch {
                            repository.copyMove(
                                paths = listOf(item.path),
                                destinationFolder = originalDir,
                                removeSource = true,
                                overwrite = false,
                                isRecycleRestore = true,
                            )
                            loadCurrent()
                        }
                    },
                )
            }
            add(
                Triple(Icons.Outlined.Link, stringResource(R.string.files_create_share)) {
                    contextItem = null
                    scope.launch {
                        val res = repository.createShareLink(item.path)
                        if (res is MutationResult.ConfirmedSuccess) {
                            qrShareLink = res.value
                        }
                    }
                },
            )
            add(
                Triple(Icons.Outlined.StarBorder, stringResource(R.string.files_add_favorite)) {
                    contextItem = null
                    scope.launch {
                        repository.setFavorite(item.path, item.name, add = true)
                        bannerIsError = false
                        bannerMessage = actionCompletedLabel
                    }
                },
            )
            if (item.isArchive) {
                add(
                    Triple(Icons.Outlined.Archive, stringResource(R.string.files_browse_archive)) {
                        contextItem = null
                        scope.launch {
                            runCatching { repository.listArchive(item.path) }.onSuccess { entries ->
                                archiveEntries = item to entries
                            }
                        }
                    },
                )
            } else if (currentPath.isNotEmpty()) {
                add(
                    Triple(Icons.Outlined.Archive, stringResource(R.string.files_compress_zip)) {
                        contextItem = null
                        val destZip = "${currentPath.trimEnd('/')}/${item.name}.zip"
                        scope.launch {
                            repository.compress(listOf(item.path), destZip)
                            loadCurrent()
                        }
                    },
                )
            }
            if (!item.realPath.isNullOrBlank()) {
                add(
                    Triple(Icons.Outlined.Lock, stringResource(R.string.files_permissions)) {
                        contextItem = null
                        scope.launch {
                            runCatching { repository.getPermissions(item.realPath) }.onSuccess {
                                permissionSummary = it
                            }
                        }
                    },
                )
            }
        }

        LanStashModalDialog(
            onDismiss = { contextItem = null },
            title = item.name,
            subtitle = subtitleText,
            headerLeading = {
                Surface(
                    shape = RoundedCornerShape(12.dp),
                    color = if (item.isDir) {
                        LanStashTheme.palette.folderIcon.copy(alpha = 0.12f)
                    } else {
                        LanStashTheme.palette.accent.copy(alpha = 0.12f)
                    },
                    modifier = Modifier.size(40.dp),
                ) {
                    Box(contentAlignment = Alignment.Center) {
                        Icon(
                            imageVector = fileItemIcon(item),
                            contentDescription = null,
                            tint = if (item.isDir) LanStashTheme.palette.folderIcon else LanStashTheme.palette.accent,
                            modifier = Modifier.size(22.dp),
                        )
                    }
                }
            },
        ) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                // 高频核心操作横排快捷卡片（下载 / 复制 / 移动 / 重命名）
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    if (!item.isDir) {
                        QuickMenuTile(
                            icon = Icons.Outlined.Download,
                            label = stringResource(R.string.action_download),
                            modifier = Modifier.weight(1f),
                            onClick = {
                                contextItem = null
                                pendingDownloadItems = listOf(item)
                                downloadLauncher.launch(item.name)
                            },
                        )
                    }
                    QuickMenuTile(
                        icon = Icons.Outlined.ContentCopy,
                        label = stringResource(R.string.files_action_copy_short),
                        modifier = Modifier.weight(1f),
                        onClick = {
                            contextItem = null
                            copyMoveTargets = listOf(item) to false
                        },
                    )
                    QuickMenuTile(
                        icon = Icons.AutoMirrored.Outlined.DriveFileMove,
                        label = stringResource(R.string.files_action_move_short),
                        modifier = Modifier.weight(1f),
                        onClick = {
                            contextItem = null
                            copyMoveTargets = listOf(item) to true
                        },
                    )
                    QuickMenuTile(
                        icon = Icons.Outlined.DriveFileRenameOutline,
                        label = stringResource(R.string.action_rename),
                        modifier = Modifier.weight(1f),
                        onClick = {
                            contextItem = null
                            renameTarget = item
                        },
                    )
                }

                // 次级功能收拢至一张精致分组卡片，层次清晰不冗长
                Surface(
                    shape = RoundedCornerShape(16.dp),
                    color = LanStashTheme.palette.card,
                    border = BorderStroke(1.dp, LanStashTheme.palette.edge.copy(alpha = 0.6f)),
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Column(modifier = Modifier.fillMaxWidth()) {
                        secondaryActions.forEachIndexed { idx, (icon, label, action) ->
                            SheetActionRow(icon = icon, label = label, onClick = action)
                            if (idx < secondaryActions.lastIndex) {
                                HorizontalDivider(
                                    color = LanStashTheme.palette.separator,
                                    modifier = Modifier.padding(horizontal = 14.dp),
                                )
                            }
                        }
                    }
                }

                // 危险删除独立淡红按钮区，防误触
                Surface(
                    shape = RoundedCornerShape(14.dp),
                    color = MaterialTheme.colorScheme.error.copy(alpha = 0.09f),
                    modifier = Modifier
                        .fillMaxWidth()
                        .clip(RoundedCornerShape(14.dp))
                        .clickable {
                            contextItem = null
                            deleteTargets = listOf(item)
                        },
                ) {
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(vertical = 12.dp),
                        horizontalArrangement = Arrangement.Center,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Icon(
                            imageVector = Icons.Outlined.DeleteOutline,
                            contentDescription = null,
                            tint = MaterialTheme.colorScheme.error,
                            modifier = Modifier.size(18.dp),
                        )
                        Spacer(modifier = Modifier.size(6.dp))
                        Text(
                            text = stringResource(R.string.action_delete),
                            style = MaterialTheme.typography.titleSmall,
                            color = MaterialTheme.colorScheme.error,
                        )
                    }
                }
            }
        }
    }

    if (createFolderDialog) {
        var folderName by remember { mutableStateOf("") }
        LanStashModalDialog(
            onDismiss = { createFolderDialog = false },
            title = stringResource(R.string.files_new_folder),
        ) {
            LanStashDialogTextField(
                value = folderName,
                onValueChange = { folderName = it },
                placeholder = stringResource(R.string.files_folder_name),
                leadingIcon = Icons.Outlined.CreateNewFolder,
            )
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                OutlinedButton(
                    onClick = { createFolderDialog = false },
                    shape = RoundedCornerShape(12.dp),
                    modifier = Modifier.weight(1f).height(44.dp),
                ) { Text(stringResource(R.string.action_cancel)) }
                Button(
                    enabled = folderName.isNotBlank(),
                    onClick = {
                        createFolderDialog = false
                        scope.launch {
                            repository.createFolder(currentPath, folderName)
                            loadCurrent()
                        }
                    },
                    shape = RoundedCornerShape(12.dp),
                    modifier = Modifier.weight(1.4f).height(44.dp),
                ) { Text(stringResource(R.string.action_confirm)) }
            }
        }
    }

    renameTarget?.let { target ->
        var newName by remember(target.path) { mutableStateOf(target.name) }
        LanStashModalDialog(
            onDismiss = { renameTarget = null },
            title = stringResource(R.string.action_rename),
        ) {
            LanStashDialogTextField(
                value = newName,
                onValueChange = { newName = it },
                leadingIcon = Icons.Outlined.DriveFileRenameOutline,
            )
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                OutlinedButton(
                    onClick = { renameTarget = null },
                    shape = RoundedCornerShape(12.dp),
                    modifier = Modifier.weight(1f).height(44.dp),
                ) { Text(stringResource(R.string.action_cancel)) }
                Button(
                    enabled = newName.isNotBlank(),
                    onClick = {
                        renameTarget = null
                        scope.launch {
                            repository.rename(target.path, newName)
                            loadCurrent()
                        }
                    },
                    shape = RoundedCornerShape(12.dp),
                    modifier = Modifier.weight(1.4f).height(44.dp),
                ) { Text(stringResource(R.string.action_save)) }
            }
        }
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
            workspace = workspace,
            repository = repository,
            cacheDir = workspace.cacheDirectories.previews,
            siblingItems = items,
            onDownload = { target ->
                pendingDownloadItems = listOf(target)
                downloadLauncher.launch(target.name)
            },
            onSaved = { loadCurrent() },
            onDismiss = { previewItem = null },
        )
    }

    detailsItem?.let { item ->
        FileDetailsDialog(
            item = item,
            repository = repository,
            onDismiss = { detailsItem = null },
        )
    }

    copyMoveTargets?.let { (targets, removeSource) ->
        val allPickerProfiles = remember(savedProfiles, connectedWorkspaces, workspace.profile) {
            if (removeSource) {
                emptyList()
            } else {
                val base = (listOf(workspace.profile) + savedProfiles + connectedWorkspaces.values.map { it.profile })
                    .distinctBy { it.id }
                // 排序：当前 NAS 置顶，其次已在线 NAS，最后未登录的已保存 NAS。
                val current = base.filter { it.id == workspace.profile.id }
                val online = base.filter { it.id != workspace.profile.id && connectedWorkspaces.containsKey(it.id) }
                val offline = base.filter { it.id != workspace.profile.id && !connectedWorkspaces.containsKey(it.id) }
                current + online + offline
            }
        }
        val hasCopyableFiles = targets.any { !it.isDir }
        val crossNasUnsupportedHint = if (!removeSource && !hasCopyableFiles) {
            stringResource(R.string.folder_picker_cross_nas_files_only)
        } else {
            null
        }
        NasFolderPickerDialog(
            workspace = workspace,
            title = stringResource(if (removeSource) R.string.files_move_to else R.string.files_copy_to),
            initialPath = currentPath,
            availableProfiles = allPickerProfiles,
            connectedWorkspaces = connectedWorkspaces,
            onConnectProfile = onConnectProfile,
            crossNasBlockedMessage = crossNasUnsupportedHint,
            confirmLabel = stringResource(if (removeSource) R.string.folder_picker_choose_here else R.string.folder_picker_copy_here),
            onSelectWithWorkspace = { targetWs, destPath ->
                copyMoveTargets = null
                if (targetWs.profile.id == workspace.profile.id || removeSource) {
                    scope.launch {
                        repository.copyMove(
                            paths = targets.map { it.path },
                            destinationFolder = destPath,
                            removeSource = removeSource,
                            overwrite = false,
                        )
                        loadCurrent()
                    }
                } else {
                    val filesToCopy = targets.filter { !it.isDir }
                    if (filesToCopy.isEmpty()) return@NasFolderPickerDialog
                    val totalCopyBytes = filesToCopy.sumOf { it.size.coerceAtLeast(0L) }
                    val startCopy: () -> Unit = {
                        if (transferCoordinator != null) {
                            transferCoordinator.enqueueCrossNasCopies(
                                sourceWorkspace = workspace,
                                targetWorkspace = targetWs,
                                sourceItems = filesToCopy,
                                targetFolderPath = destPath,
                            )
                            Toast.makeText(context, addedToTasksLabel, Toast.LENGTH_SHORT).show()
                        } else {
                            filesToCopy.forEach { item ->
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
                                        targetFolderPath = destPath,
                                        overwrite = false,
                                        onProgress = { done, total -> taskCenter.updateProgress(taskId, done, total) },
                                    )
                                    taskCenter.finish(
                                        taskId,
                                        if (result is MutationResult.ConfirmedSuccess) WorkspaceTaskStatus.COMPLETED else WorkspaceTaskStatus.FAILED,
                                    )
                                }
                            }
                        }
                    }
                    runWithNetworkGuard(
                        isCrossNas = true,
                        totalBytes = totalCopyBytes,
                        itemCount = filesToCopy.size,
                        targetWorkspace = targetWs,
                        proceed = startCopy,
                    )
                }
            },
            onDismiss = { copyMoveTargets = null },
        )
    }

    extractArchiveTarget?.let { archive ->
        NasFolderPickerDialog(
            workspace = workspace,
            title = stringResource(R.string.files_extract_to),
            initialPath = archive.path.substringBeforeLast('/'),
            onSelect = { destPath ->
                extractArchiveTarget = null
                scope.launch {
                    repository.extract(archive.path, destPath, overwrite = false)
                    loadCurrent()
                }
            },
            onDismiss = { extractArchiveTarget = null },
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
                    extractArchiveTarget = archive
                }) { Text(stringResource(R.string.files_extract_to)) }
            },
            dismissButton = { TextButton(onClick = { archiveEntries = null }) { Text(stringResource(R.string.action_close)) } },
        )
    }

    pendingNetworkWarning?.let { (advice, proceed) ->
        val sizeText = if (advice.estimatedBytes > 0L) formatByteSize(advice.estimatedBytes) else ""
        val (titleText, bodyText) = when (advice.kind) {
            TransferNetworkWarningKind.CELLULAR_CROSS_NAS -> stringResource(R.string.transfer_warn_cellular_title) to
                if (sizeText.isNotEmpty()) {
                    stringResource(R.string.transfer_warn_cellular_cross_nas_sized, advice.itemCount, sizeText)
                } else {
                    stringResource(R.string.transfer_warn_cellular_cross_nas, advice.itemCount)
                }
            TransferNetworkWarningKind.CELLULAR_TRANSFER -> stringResource(R.string.transfer_warn_cellular_title) to
                if (sizeText.isNotEmpty()) {
                    stringResource(R.string.transfer_warn_cellular_single_sized, sizeText)
                } else {
                    stringResource(R.string.transfer_warn_cellular_single)
                }
            TransferNetworkWarningKind.METERED_WIFI -> stringResource(R.string.transfer_warn_metered_title) to
                if (sizeText.isNotEmpty()) {
                    stringResource(R.string.transfer_warn_metered_sized, sizeText)
                } else {
                    stringResource(R.string.transfer_warn_metered)
                }
            TransferNetworkWarningKind.RELAY_SLOW -> stringResource(R.string.transfer_warn_relay_title) to
                stringResource(R.string.transfer_warn_relay_cross_nas)
            else -> "" to ""
        }
        AlertDialog(
            onDismissRequest = { pendingNetworkWarning = null },
            containerColor = LanStashTheme.palette.surface,
            title = { Text(titleText) },
            text = { Text(bodyText, style = MaterialTheme.typography.bodyMedium) },
            confirmButton = {
                Button(onClick = {
                    val action = proceed
                    pendingNetworkWarning = null
                    action()
                }) {
                    Text(stringResource(R.string.transfer_warn_continue))
                }
            },
            dismissButton = {
                TextButton(onClick = { pendingNetworkWarning = null }) {
                    Text(stringResource(R.string.action_cancel))
                }
            },
        )
    }
}

@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun FileItemRow(
    item: FileItem,
    repository: FileStationRepository,
    thumbCache: LruCache<String, Bitmap>,
    downloadSemaphore: Semaphore,
    selected: Boolean,
    selectionMode: Boolean,
    onClick: () -> Unit,
    onLongClick: () -> Unit,
    onMore: () -> Unit,
) {
    LanStashCard(
        selected = selected,
        contentPadding = PaddingValues(horizontal = 12.dp, vertical = 6.dp),
        modifier = Modifier
            .fillMaxWidth()
            .combinedClickable(onClick = onClick, onLongClick = onLongClick),
    ) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            if (selectionMode) {
                Checkbox(checked = selected, onCheckedChange = { onClick() })
            } else {
                FileItemThumbnailOrIcon(
                    item = item,
                    repository = repository,
                    thumbCache = thumbCache,
                    downloadSemaphore = downloadSemaphore,
                    modifier = Modifier.size(34.dp),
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
            if (!selectionMode) {
                IconButton(onClick = onMore) {
                    Icon(Icons.Outlined.MoreVert, contentDescription = stringResource(R.string.action_more))
                }
            }
        }
    }
}

@Composable
private fun FileItemThumbnailOrIcon(
    item: FileItem,
    repository: FileStationRepository,
    thumbCache: LruCache<String, Bitmap>,
    downloadSemaphore: Semaphore,
    modifier: Modifier = Modifier,
    isGrid: Boolean = false,
    gridIconSize: androidx.compose.ui.unit.Dp = 36.dp,
) {
    val canThumb = !item.isDir && (item.isImage || item.isVideo)
    var bitmap by remember(item.path) { mutableStateOf(if (canThumb) thumbCache.get(item.path) else null) }
    LaunchedEffect(item.path, canThumb) {
        if (!canThumb || bitmap != null) return@LaunchedEffect
        // 统一限制缩略图与原图回退并发，避免大图目录抢占目录列表请求通道。
        val loaded = downloadSemaphore.withPermit {
            runCatching {
                val bytes = repository.getThumbnail(item.path, size = "small")
                withContext(Dispatchers.Default) { BitmapFactory.decodeByteArray(bytes, 0, bytes.size) }
            }.getOrNull() ?: if (item.isImage && item.size in 1L..(12L * 1024L * 1024L)) {
                runCatching {
                    val raw = repository.readPreviewBytes(item.path, maxBytes = 12L * 1024L * 1024L)
                    withContext(Dispatchers.Default) { decodeSampledBitmap(raw, maxDimension = 320) }
                }.getOrNull()
            } else {
                null
            }
        }
        if (loaded != null) {
            thumbCache.put(item.path, loaded)
            bitmap = loaded
        }
    }
    if (bitmap != null) {
        Image(
            bitmap = bitmap!!.asImageBitmap(),
            contentDescription = item.name,
            contentScale = ContentScale.Crop,
            modifier = modifier.clip(RoundedCornerShape(if (isGrid) 8.dp else 6.dp)),
        )
    } else if (isGrid) {
        Box(
            modifier = if (item.isDir) {
                modifier
            } else {
                modifier
                    .clip(RoundedCornerShape(8.dp))
                    .background(LanStashTheme.palette.glassTint)
            },
            contentAlignment = Alignment.Center,
        ) {
            Icon(
                imageVector = fileItemIcon(item),
                contentDescription = null,
                tint = if (item.isDir) LanStashTheme.palette.folderIcon else LanStashTheme.palette.accent,
                modifier = Modifier.size(gridIconSize),
            )
        }
    } else {
        Icon(
            imageVector = fileItemIcon(item),
            contentDescription = null,
            tint = if (item.isDir) LanStashTheme.palette.folderIcon else LanStashTheme.palette.accent,
            modifier = modifier,
        )
    }
}

private data class FileBreadcrumb(
    val label: String,
    val targetPath: String,
)

private fun resolveVfsRoot(path: String, vfsProfiles: List<FileVfsProfile>): Pair<String, String>? {
    if (!path.contains("://")) return null
    val matched = vfsProfiles.firstOrNull { vfs ->
        val root = vfs.uri?.trimEnd('/') ?: return@firstOrNull false
        path == root || path.startsWith("$root/")
    }
    if (matched != null) {
        val root = matched.uri!!.trimEnd('/')
        return root to matched.alias.ifBlank { matched.hostname.ifBlank { root } }
    }
    val scheme = path.substringBefore("://")
    val afterScheme = path.substringAfter("://")
    val authority = afterScheme.substringBefore('/')
    return "$scheme://$authority" to authority
}

private fun parseFileBreadcrumbs(path: String, vfsProfiles: List<FileVfsProfile>): List<FileBreadcrumb> {
    if (path.isBlank()) return emptyList()
    val vfs = resolveVfsRoot(path, vfsProfiles)
    if (vfs != null) {
        val (rootUri, rootLabel) = vfs
        val relative = path.removePrefix(rootUri).split('/').filter { it.isNotBlank() }
        return buildList {
            add(FileBreadcrumb(label = rootLabel, targetPath = rootUri))
            relative.forEachIndexed { index, segment ->
                add(
                    FileBreadcrumb(
                        label = segment,
                        targetPath = "$rootUri/${relative.take(index + 1).joinToString("/")}",
                    ),
                )
            }
        }
    }
    val segments = path.split('/').filter { it.isNotBlank() }
    return segments.mapIndexed { index, segment ->
        FileBreadcrumb(
            label = segment,
            targetPath = "/" + segments.take(index + 1).joinToString("/"),
        )
    }
}

private fun parentPathFor(path: String, vfsProfiles: List<FileVfsProfile>): String {
    if (path.isBlank()) return ""
    val vfs = resolveVfsRoot(path, vfsProfiles)
    if (vfs != null) {
        val rootUri = vfs.first
        val trimmed = path.trimEnd('/')
        if (trimmed == rootUri) return ""
        val parent = trimmed.substringBeforeLast('/')
        return if (parent.length < rootUri.length) rootUri else parent
    }
    val parent = path.trimEnd('/').substringBeforeLast('/')
    return if (parent == path) "" else parent
}

@Composable
private fun fileSortLabel(field: FileSortField): String = when (field) {
    FileSortField.NAME -> stringResource(R.string.files_sort_name)
    FileSortField.MODIFIED -> stringResource(R.string.files_sort_modified)
    FileSortField.SIZE -> stringResource(R.string.files_sort_size)
    FileSortField.TYPE -> stringResource(R.string.files_sort_type)
}

@Composable
private fun QuickMenuTile(
    icon: androidx.compose.ui.graphics.vector.ImageVector,
    label: String,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
) {
    Surface(
        shape = RoundedCornerShape(14.dp),
        color = LanStashTheme.palette.card,
        border = BorderStroke(1.dp, LanStashTheme.palette.edge.copy(alpha = 0.6f)),
        modifier = modifier
            .clip(RoundedCornerShape(14.dp))
            .clickable(onClick = onClick),
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(vertical = 11.dp, horizontal = 4.dp),
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.spacedBy(5.dp),
        ) {
            Icon(
                imageVector = icon,
                contentDescription = null,
                tint = LanStashTheme.palette.accent,
                modifier = Modifier.size(20.dp),
            )
            Text(
                text = label,
                style = MaterialTheme.typography.labelMedium,
                color = MaterialTheme.colorScheme.onSurface,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
        }
    }
}

@Composable
private fun BatchActionTile(
    icon: androidx.compose.ui.graphics.vector.ImageVector,
    label: String,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    destructive: Boolean = false,
) {
    val tint = if (destructive) MaterialTheme.colorScheme.error else MaterialTheme.colorScheme.onSurface
    Column(
        modifier = modifier
            .clip(RoundedCornerShape(12.dp))
            .clickable(onClick = onClick)
            .padding(vertical = 6.dp, horizontal = 4.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(3.dp),
    ) {
        Icon(
            imageVector = icon,
            contentDescription = label,
            tint = if (destructive) MaterialTheme.colorScheme.error else LanStashTheme.palette.accent,
            modifier = Modifier.size(20.dp),
        )
        Text(
            text = label,
            style = MaterialTheme.typography.labelSmall,
            color = tint,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
        )
    }
}

@Composable
private fun SheetActionRow(
    icon: androidx.compose.ui.graphics.vector.ImageVector,
    label: String,
    destructive: Boolean = false,
    onClick: () -> Unit,
) {
    val contentColor = if (destructive) MaterialTheme.colorScheme.error else MaterialTheme.colorScheme.onSurface
    val iconTint = if (destructive) MaterialTheme.colorScheme.error else MaterialTheme.colorScheme.onSurfaceVariant
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .clickable(onClick = onClick)
            .padding(horizontal = 14.dp, vertical = 12.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        Icon(
            imageVector = icon,
            contentDescription = null,
            tint = iconTint,
            modifier = Modifier.size(19.dp),
        )
        Text(
            text = label,
            color = contentColor,
            style = MaterialTheme.typography.bodyMedium,
            modifier = Modifier.weight(1f),
        )
        Icon(
            imageVector = Icons.Outlined.ChevronRight,
            contentDescription = null,
            tint = MaterialTheme.colorScheme.onSurfaceVariant.copy(alpha = 0.5f),
            modifier = Modifier.size(16.dp),
        )
    }
}

@Composable
private fun FileBandwidthRulesCard(
    state: ReadOnlySettingsSection<List<FileBandwidthRule>>,
) {
    LanStashCard(modifier = Modifier.fillMaxWidth()) {
        when (state) {
            ReadOnlySettingsSection.Loading -> {
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    CircularProgressIndicator(modifier = Modifier.size(16.dp), strokeWidth = 2.dp)
                    Text(
                        text = stringResource(R.string.state_loading),
                        style = MaterialTheme.typography.bodyMedium,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
            }
            ReadOnlySettingsSection.Unavailable -> {
                Text(
                    text = stringResource(R.string.files_bandwidth_rules_unavailable),
                    style = MaterialTheme.typography.bodyMedium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
            is ReadOnlySettingsSection.Available -> {
                if (state.value.isEmpty()) {
                    Text(
                        text = stringResource(R.string.files_bandwidth_rules_empty),
                        style = MaterialTheme.typography.bodyMedium,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                } else {
                    Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                        state.value.forEachIndexed { idx, rule ->
                            if (idx > 0) {
                                HorizontalDivider(color = LanStashTheme.palette.separator.copy(alpha = 0.6f))
                            }
                            val ownerLabel = when (classifyBandwidthOwner(rule.ownerType)) {
                                BandwidthOwnerDisplay.USER -> stringResource(R.string.files_bandwidth_owner_user)
                                BandwidthOwnerDisplay.GROUP -> stringResource(R.string.files_bandwidth_owner_group)
                                BandwidthOwnerDisplay.OTHER -> stringResource(R.string.files_bandwidth_owner_other)
                            }
                            val policyKind = classifyBandwidthPolicy(rule.policy)
                            val policyLabel = when (policyKind) {
                                BandwidthPolicyDisplay.ENABLED -> stringResource(R.string.files_bandwidth_policy_enabled)
                                BandwidthPolicyDisplay.DISABLED -> stringResource(R.string.files_bandwidth_policy_disabled)
                                BandwidthPolicyDisplay.SCHEDULED -> stringResource(R.string.files_bandwidth_policy_scheduled)
                                BandwidthPolicyDisplay.INHERITED -> stringResource(R.string.files_bandwidth_policy_inherited)
                                BandwidthPolicyDisplay.CUSTOM -> stringResource(R.string.files_bandwidth_policy_custom)
                            }
                            Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.SpaceBetween,
                                    verticalAlignment = Alignment.CenterVertically,
                                ) {
                                    Row(
                                        modifier = Modifier.weight(1f),
                                        verticalAlignment = Alignment.CenterVertically,
                                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                                    ) {
                                        Text(
                                            text = rule.name,
                                            style = MaterialTheme.typography.titleSmall,
                                            maxLines = 1,
                                            overflow = TextOverflow.Ellipsis,
                                            modifier = Modifier.weight(1f, fill = false),
                                        )
                                        LanStashPillBadge(label = ownerLabel)
                                    }
                                    LanStashPillBadge(
                                        label = policyLabel,
                                        color = if (policyKind == BandwidthPolicyDisplay.ENABLED || policyKind == BandwidthPolicyDisplay.SCHEDULED) {
                                            LanStashTheme.palette.glassTint
                                        } else {
                                            LanStashTheme.palette.card
                                        },
                                        textColor = if (policyKind == BandwidthPolicyDisplay.ENABLED || policyKind == BandwidthPolicyDisplay.SCHEDULED) {
                                            LanStashTheme.palette.accent
                                        } else {
                                            MaterialTheme.colorScheme.onSurfaceVariant
                                        },
                                    )
                                }
                                if (policyKind != BandwidthPolicyDisplay.DISABLED && policyKind != BandwidthPolicyDisplay.INHERITED) {
                                    val uploadText = if (rule.uploadLimit1 <= 0L) {
                                        stringResource(R.string.common_unlimited)
                                    } else {
                                        stringResource(R.string.common_speed_kbps, rule.uploadLimit1)
                                    }
                                    val downloadText = if (rule.downloadLimit1 <= 0L) {
                                        stringResource(R.string.common_unlimited)
                                    } else {
                                        stringResource(R.string.common_speed_kbps, rule.downloadLimit1)
                                    }
                                    Text(
                                        text = stringResource(R.string.files_bandwidth_limits_detail, uploadText, downloadText),
                                        style = MaterialTheme.typography.bodySmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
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

@Composable
private fun FileShareThemeCard(
    state: ReadOnlySettingsSection<FileShareTheme>,
) {
    LanStashCard(modifier = Modifier.fillMaxWidth()) {
        when (state) {
            ReadOnlySettingsSection.Loading -> {
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    CircularProgressIndicator(modifier = Modifier.size(16.dp), strokeWidth = 2.dp)
                    Text(
                        text = stringResource(R.string.state_loading),
                        style = MaterialTheme.typography.bodyMedium,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
            }
            ReadOnlySettingsSection.Unavailable -> {
                Text(
                    text = stringResource(R.string.files_share_theme_unavailable),
                    style = MaterialTheme.typography.bodyMedium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
            is ReadOnlySettingsSection.Available -> {
                val theme = state.value
                val parsedColor = remember(theme.backgroundColor) { parseHexColorArgbOrNull(theme.backgroundColor) }
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    ReadOnlySettingValueRow(
                        label = stringResource(R.string.files_share_theme_logo),
                        value = stringResource(if (theme.enableLogoCustomize) R.string.common_enabled else R.string.common_default),
                    )
                    HorizontalDivider(color = LanStashTheme.palette.separator.copy(alpha = 0.6f))
                    ReadOnlySettingValueRow(
                        label = stringResource(R.string.files_share_theme_background),
                        value = stringResource(if (theme.enableBackgroundCustomize) R.string.common_enabled else R.string.common_default),
                    )
                    HorizontalDivider(color = LanStashTheme.palette.separator.copy(alpha = 0.6f))
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(vertical = 2.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.SpaceBetween,
                    ) {
                        Text(
                            text = stringResource(R.string.files_share_theme_bg_color),
                            style = MaterialTheme.typography.bodyMedium,
                        )
                        Row(
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            if (parsedColor != null) {
                                Box(
                                    modifier = Modifier
                                        .size(16.dp)
                                        .clip(CircleShape)
                                        .background(Color(parsedColor))
                                        .border(1.dp, LanStashTheme.palette.separator, CircleShape),
                                )
                            }
                            Text(
                                text = theme.backgroundColor.trim().ifBlank { stringResource(R.string.common_default) },
                                style = MaterialTheme.typography.bodyMedium,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                    }
                    HorizontalDivider(color = LanStashTheme.palette.separator.copy(alpha = 0.6f))
                    ReadOnlySettingValueRow(
                        label = stringResource(R.string.files_share_theme_footer),
                        value = theme.footerMessage.trim().ifBlank { stringResource(R.string.common_not_set) },
                    )
                }
            }
        }
    }
}

@Composable
private fun ReadOnlySettingValueRow(
    label: String,
    value: String,
) {
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .padding(vertical = 2.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.SpaceBetween,
    ) {
        Text(
            text = label,
            style = MaterialTheme.typography.bodyMedium,
        )
        Spacer(modifier = Modifier.size(12.dp))
        Text(
            text = value,
            style = MaterialTheme.typography.bodyMedium,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
            maxLines = 2,
            overflow = TextOverflow.Ellipsis,
            textAlign = TextAlign.End,
            modifier = Modifier.weight(1f, fill = false),
        )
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

private fun fileTabIcon(tab: FileBrowserTab) = when (tab) {
    FileBrowserTab.BROWSE -> Icons.Outlined.Folder
    FileBrowserTab.FAVORITES -> Icons.Outlined.StarBorder
    FileBrowserTab.SHARES -> Icons.Outlined.Link
    FileBrowserTab.REMOTE -> Icons.Outlined.Cloud
    FileBrowserTab.SETTINGS -> Icons.Outlined.Settings
}
