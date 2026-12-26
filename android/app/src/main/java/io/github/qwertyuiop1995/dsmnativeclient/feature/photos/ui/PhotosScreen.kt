package io.github.qwertyuiop1995.dsmnativeclient.feature.photos.ui

import android.app.Activity
import android.app.DatePickerDialog
import android.app.TimePickerDialog
import android.content.ContentValues
import android.content.Context
import android.content.ContextWrapper
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.os.Build
import android.os.Environment
import android.provider.MediaStore
import android.util.LruCache
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.calculatePan
import androidx.compose.foundation.gestures.calculateZoom
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.displayCutoutPadding
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.GridItemSpan
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.pager.HorizontalPager
import androidx.compose.foundation.pager.rememberPagerState
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.outlined.ArrowBack
import androidx.compose.material.icons.automirrored.outlined.RotateRight
import androidx.compose.material.icons.outlined.Add
import androidx.compose.material.icons.outlined.CalendarToday
import androidx.compose.material.icons.outlined.Category
import androidx.compose.material.icons.outlined.Check
import androidx.compose.material.icons.outlined.ChevronRight
import androidx.compose.material.icons.outlined.Close
import androidx.compose.material.icons.outlined.CloudUpload
import androidx.compose.material.icons.outlined.DeleteOutline
import androidx.compose.material.icons.outlined.Download
import androidx.compose.material.icons.outlined.Folder
import androidx.compose.material.icons.outlined.GridView
import androidx.compose.material.icons.outlined.Info
import androidx.compose.material.icons.outlined.MoreVert
import androidx.compose.material.icons.outlined.MotionPhotosOn
import androidx.compose.material.icons.outlined.Person
import androidx.compose.material.icons.outlined.Photo
import androidx.compose.material.icons.outlined.PhotoAlbum
import androidx.compose.material.icons.outlined.PlayArrow
import androidx.compose.material.icons.outlined.Refresh
import androidx.compose.material.icons.outlined.Schedule
import androidx.compose.material.icons.outlined.Search
import androidx.compose.material.icons.outlined.Share
import androidx.compose.material.icons.outlined.Star
import androidx.compose.material.icons.outlined.StarBorder
import androidx.compose.material.icons.outlined.Stop
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.PathEffect
import androidx.compose.ui.graphics.Shadow
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import androidx.compose.ui.window.DialogWindowProvider
import androidx.core.view.WindowCompat
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashCard
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDestructiveConfirmDialog
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDialogTextField
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDropdownItem
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDropdownMenu
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashModalDialog
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashPillBadge
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashSearchBar
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashStateContainer
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashStatusBanner
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LocalToastController
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.PageLoadState
import io.github.qwertyuiop1995.dsmnativeclient.core.media.DsmVideoPlayerView
import io.github.qwertyuiop1995.dsmnativeclient.core.media.DsmVideoQualityOption
import io.github.qwertyuiop1995.dsmnativeclient.core.media.DsmVideoStreamSpec
import io.github.qwertyuiop1995.dsmnativeclient.core.media.formatDurationMs
import io.github.qwertyuiop1995.dsmnativeclient.core.model.MutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.model.WorkspaceSection
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTask
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTaskCenter
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTaskKind
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTaskStatus
import io.github.qwertyuiop1995.dsmnativeclient.core.ui.LocalTabActive
import io.github.qwertyuiop1995.dsmnativeclient.core.ui.TabRefreshPolicy
import io.github.qwertyuiop1995.dsmnativeclient.core.ui.resolveDisplayFilename
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.ui.formatByteSize
import io.github.qwertyuiop1995.dsmnativeclient.feature.photos.data.SynologyPhotosRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.photos.model.*
import io.github.qwertyuiop1995.dsmnativeclient.feature.settings.AppSettingsStore
import io.github.qwertyuiop1995.dsmnativeclient.localization.localize
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme
import java.text.DateFormat
import java.util.Date
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

private const val PHOTOS_PAGE_SIZE = 100

@Composable
fun PhotosScreen(
    workspace: ConnectedWorkspace,
    taskCenter: WorkspaceTaskCenter,
    modifier: Modifier = Modifier,
    settingsStore: AppSettingsStore? = null,
) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val repository = remember(workspace.owner) { SynologyPhotosRepository(workspace) }
    val thumbCache = remember(workspace.owner) { LruCache<String, Bitmap>(200) }
    val appSettings = settingsStore?.state?.collectAsState()?.value

    DisposableEffect(workspace.owner) {
        onDispose { thumbCache.evictAll() }
    }

    if (!workspace.isModuleAllowed(WorkspaceSection.PHOTOS)) {
        LanStashStateContainer(
            state = PageLoadState.EMPTY,
            emptyIcon = Icons.Outlined.Photo,
            emptyTitle = stringResource(R.string.module_unavailable_title),
            emptyDescription = stringResource(R.string.module_unavailable_photos),
            modifier = modifier,
        ) {}
        return
    }

    val ownerKey = workspace.owner.toString()
    var capabilitySummary by remember(workspace.owner) { mutableStateOf<PhotosCapabilitySummary?>(null) }
    var activeSpace by rememberSaveable(ownerKey) { mutableStateOf(PhotoSpace.PERSONAL) }
    var activeTab by rememberSaveable(ownerKey) { mutableStateOf(PhotosTab.TIMELINE) }
    var showSearchBar by rememberSaveable(ownerKey) { mutableStateOf(false) }
    var searchQuery by rememberSaveable(ownerKey) { mutableStateOf("") }
    var localGridColumns by rememberSaveable(ownerKey) { mutableIntStateOf(3) }
    val gridColumns = appSettings?.photosGridColumns ?: localGridColumns

    var items by remember(workspace.owner) { mutableStateOf<List<PhotoItem>>(emptyList()) }
    var hasMoreItems by remember(workspace.owner) { mutableStateOf(false) }
    var loadingMore by remember(workspace.owner) { mutableStateOf(false) }
    var folders by remember(workspace.owner) { mutableStateOf<List<PhotoFolder>>(emptyList()) }
    var albums by remember(workspace.owner) { mutableStateOf<List<PhotoAlbum>>(emptyList()) }
    var people by remember(workspace.owner) { mutableStateOf<List<PhotoPerson>>(emptyList()) }
    var concepts by remember(workspace.owner) { mutableStateOf<List<PhotoConcept>>(emptyList()) }
    var requests by remember(workspace.owner) { mutableStateOf<List<PhotoRequestItem>>(emptyList()) }
    var selectedFolder by remember(workspace.owner) { mutableStateOf<PhotoFolder?>(null) }
    var selectedAlbum by remember(workspace.owner) { mutableStateOf<PhotoAlbum?>(null) }
    var selectedPerson by remember(workspace.owner) { mutableStateOf<PhotoPerson?>(null) }
    var selectedConcept by remember(workspace.owner) { mutableStateOf<PhotoConcept?>(null) }

    var loading by remember(workspace.owner) { mutableStateOf(true) }
    var errorFailure by remember(workspace.owner) { mutableStateOf<DsmFailure?>(null) }
    var previewIndex by remember { mutableStateOf<Int?>(null) }
    var deleteCandidate by remember { mutableStateOf<PhotoItem?>(null) }
    var deleteAlbumCandidate by remember { mutableStateOf<PhotoAlbum?>(null) }
    var deletingAlbumId by remember(workspace.owner) { mutableStateOf<Int?>(null) }
    var showCreateAlbumDialog by remember { mutableStateOf(false) }
    var pendingSavePhoto by remember { mutableStateOf<PhotoItem?>(null) }

    fun clearScopeFilters() {
        selectedFolder = null
        selectedAlbum = null
        selectedPerson = null
        selectedConcept = null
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
                if (capabilitySummary == null) {
                    val summary = repository.probeAvailability()
                    capabilitySummary = summary
                    if (!summary.personalAvailable && summary.sharedAvailable) {
                        activeSpace = PhotoSpace.SHARED
                    }
                }
                when (activeTab) {
                    PhotosTab.TIMELINE -> {
                        val page = repository.listItems(
                            space = activeSpace,
                            offset = 0,
                            limit = PHOTOS_PAGE_SIZE,
                            folderId = selectedFolder?.id,
                            albumId = selectedAlbum?.id,
                            personId = selectedPerson?.id,
                            conceptId = selectedConcept?.id,
                            keyword = searchQuery.takeIf { it.isNotBlank() },
                        )
                        items = page
                        hasMoreItems = page.size >= PHOTOS_PAGE_SIZE
                    }
                    PhotosTab.FOLDERS -> folders = repository.listFolders(activeSpace)
                    PhotosTab.ALBUMS -> albums = repository.listAlbums()
                    PhotosTab.PEOPLE -> people = repository.listPeople(activeSpace)
                    PhotosTab.CONCEPTS -> concepts = repository.listConcepts(activeSpace)
                    PhotosTab.SHARING -> requests = runCatching { repository.listPhotoRequests() }.getOrDefault(emptyList())
                }
            } catch (error: DsmFailure) {
                if (!silent) errorFailure = error
            } finally {
                loading = false
                lastLoadedAtMillis = System.currentTimeMillis()
            }
        }
    }

    LaunchedEffect(isTabActive) {
        if (isTabActive && !wasTabActive && TabRefreshPolicy.shouldSilentRefresh(lastLoadedAtMillis)) {
            loadCurrent(silent = true)
        }
        wasTabActive = isTabActive
    }

    val toast = LocalToastController.current
    val actionCompletedLabel = stringResource(R.string.action_completed)
    val actionSavedLabel = stringResource(R.string.action_saved)
    val operationNotCompletedLabel = stringResource(R.string.operation_not_completed)
    val unconfirmedLabel = stringResource(R.string.common_mutation_unconfirmed)
    val noAlbumsLabel = stringResource(R.string.photos_no_albums_to_add)
    var selectedPhotoKeys by remember(workspace.owner) { mutableStateOf<Set<String>>(emptySet()) }
    var batchDeleteTargets by remember { mutableStateOf<List<PhotoItem>>(emptyList()) }
    var batchAlbumTargets by remember { mutableStateOf<List<PhotoItem>>(emptyList()) }
    var showGridSizeMenu by remember { mutableStateOf(false) }

    val hasInnerBackTarget = selectedPhotoKeys.isNotEmpty() ||
        selectedFolder != null ||
        selectedAlbum != null ||
        selectedPerson != null ||
        selectedConcept != null ||
        showSearchBar ||
        searchQuery.isNotBlank() ||
        activeTab != PhotosTab.TIMELINE
    BackHandler(enabled = isTabActive && hasInnerBackTarget) {
        when {
            selectedPhotoKeys.isNotEmpty() -> selectedPhotoKeys = emptySet()
            showSearchBar || searchQuery.isNotBlank() -> {
                val hadQuery = searchQuery.isNotBlank()
                showSearchBar = false
                searchQuery = ""
                if (hadQuery) loadCurrent()
            }
            selectedFolder != null -> {
                selectedFolder = null
                activeTab = PhotosTab.FOLDERS
            }
            selectedAlbum != null -> {
                selectedAlbum = null
                activeTab = PhotosTab.ALBUMS
            }
            selectedPerson != null -> {
                selectedPerson = null
                activeTab = PhotosTab.PEOPLE
            }
            selectedConcept != null -> {
                selectedConcept = null
                activeTab = PhotosTab.CONCEPTS
            }
            activeTab != PhotosTab.TIMELINE -> activeTab = PhotosTab.TIMELINE
        }
    }

    fun loadNextPage() {
        if (loadingMore || !hasMoreItems || activeTab != PhotosTab.TIMELINE) return
        scope.launch {
            loadingMore = true
            runCatching {
                repository.listItems(
                    space = activeSpace,
                    offset = items.size,
                    limit = PHOTOS_PAGE_SIZE,
                    folderId = selectedFolder?.id,
                    albumId = selectedAlbum?.id,
                    personId = selectedPerson?.id,
                    conceptId = selectedConcept?.id,
                    keyword = searchQuery.takeIf { it.isNotBlank() },
                )
            }.onSuccess { next ->
                val seen = items.mapTo(HashSet()) { "${it.space.name}:${it.unitId}" }
                val fresh = next.filter { seen.add("${it.space.name}:${it.unitId}") }
                items = items + fresh
                hasMoreItems = next.size >= PHOTOS_PAGE_SIZE
            }
            loadingMore = false
        }
    }

    LaunchedEffect(
        workspace.owner,
        activeSpace,
        activeTab,
        selectedFolder?.id,
        selectedAlbum?.id,
        selectedPerson?.id,
        selectedConcept?.id,
    ) {
        selectedPhotoKeys = emptySet()
        loadCurrent()
    }

    val photoPicker = rememberLauncherForActivityResult(ActivityResultContracts.PickMultipleVisualMedia(20)) { uris ->
        if (uris.isEmpty()) return@rememberLauncherForActivityResult
        uris.forEach { uri ->
            scope.launch {
                val resolver = context.contentResolver
                val name = resolveDisplayFilename(context, uri, fallback = "photo.jpg")
                val length = resolver.openAssetFileDescriptor(uri, "r")?.use { it.length }?.takeIf { it > 0 } ?: 0L
                val taskId = taskCenter.register(
                    WorkspaceTask(
                        profileId = workspace.profile.id,
                        profileName = workspace.profile.name,
                        kind = WorkspaceTaskKind.UPLOAD,
                        title = name,
                        detail = workspace.profile.name,
                        totalBytes = length,
                    ),
                )
                val result = repository.uploadItem(
                    space = activeSpace,
                    filename = name,
                    contentType = resolver.getType(uri),
                    contentLength = length,
                    targetFolderId = selectedFolder?.id,
                    openInputStream = { requireNotNull(resolver.openInputStream(uri)) },
                    onProgress = { done, total -> taskCenter.updateProgress(taskId, done, total) },
                )
                taskCenter.finish(
                    taskId,
                    if (result is MutationResult.ConfirmedSuccess) WorkspaceTaskStatus.COMPLETED else WorkspaceTaskStatus.FAILED,
                )
                loadCurrent()
            }
        }
    }

    val saveOriginalLauncher = rememberLauncherForActivityResult(ActivityResultContracts.CreateDocument("*/*")) { uri ->
        val photo = pendingSavePhoto
        pendingSavePhoto = null
        if (uri == null || photo == null) return@rememberLauncherForActivityResult
        scope.launch {
            val taskId = taskCenter.register(
                WorkspaceTask(
                    profileId = workspace.profile.id,
                    profileName = workspace.profile.name,
                    kind = WorkspaceTaskKind.PHOTO_EXPORT,
                    title = photo.filename,
                    detail = workspace.profile.name,
                    totalBytes = photo.filesize,
                ),
            )
            try {
                context.contentResolver.openOutputStream(uri)?.use { out ->
                    repository.downloadOriginal(photo, out) { done, total ->
                        taskCenter.updateProgress(taskId, done, total)
                    }
                }
                taskCenter.finish(taskId, WorkspaceTaskStatus.COMPLETED)
            } catch (_: Throwable) {
                taskCenter.finish(taskId, WorkspaceTaskStatus.FAILED)
            }
        }
    }

    Column(modifier = modifier.fillMaxSize()) {
        val canSwitchSpace = capabilitySummary?.let { it.personalAvailable && it.sharedAvailable } == true

        // 苹果相册风格简洁一级底线导航栏，把更多垂直空间留给照片内容。
        Surface(color = LanStashTheme.palette.surface) {
            Column(modifier = Modifier.fillMaxWidth()) {
                LazyRow(
                    modifier = Modifier.fillMaxWidth(),
                    contentPadding = PaddingValues(horizontal = 12.dp),
                    horizontalArrangement = Arrangement.spacedBy(4.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    items(PhotosTab.entries) { tab ->
                        val isSelected = activeTab == tab
                        Column(
                            modifier = Modifier
                                .clip(RoundedCornerShape(8.dp))
                                .clickable {
                                    activeTab = tab
                                    if (tab == PhotosTab.TIMELINE) clearScopeFilters()
                                }
                                .padding(horizontal = 12.dp),
                            horizontalAlignment = Alignment.CenterHorizontally,
                        ) {
                            Text(
                                text = photosTabLabel(tab),
                                style = MaterialTheme.typography.titleSmall.copy(
                                    fontWeight = if (isSelected) FontWeight.SemiBold else FontWeight.Normal,
                                ),
                                color = if (isSelected) {
                                    LanStashTheme.palette.accent
                                } else {
                                    MaterialTheme.colorScheme.onSurfaceVariant
                                },
                                maxLines = 1,
                                modifier = Modifier.padding(top = 10.dp, bottom = 8.dp),
                            )
                            Box(
                                modifier = Modifier
                                    .width(22.dp)
                                    .height(2.5.dp)
                                    .clip(RoundedCornerShape(2.dp))
                                    .background(
                                        if (isSelected) LanStashTheme.palette.accent else Color.Transparent,
                                    ),
                            )
                        }
                    }
                }
                HorizontalDivider(color = LanStashTheme.palette.separator.copy(alpha = 0.7f))
            }
        }

        val activeScopeTitle = selectedFolder?.name
            ?: selectedAlbum?.name
            ?: selectedPerson?.let { it.name.ifBlank { stringResource(R.string.photos_unnamed_person) } }
            ?: selectedConcept?.name

        // 紧凑二级工具栏：左侧空间切换胶囊或子范围返回标题，右侧按需搜索、列数密度、上传与刷新。
        if (activeTab == PhotosTab.TIMELINE) {
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 12.dp, vertical = 5.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.SpaceBetween,
            ) {
                Row(
                    modifier = Modifier.weight(1f),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    if (activeScopeTitle != null) {
                        IconButton(
                            onClick = { clearScopeFilters() },
                            modifier = Modifier.size(32.dp),
                        ) {
                            Icon(
                                Icons.AutoMirrored.Outlined.ArrowBack,
                                contentDescription = stringResource(R.string.action_back),
                                modifier = Modifier.size(18.dp),
                            )
                        }
                        Text(
                            text = activeScopeTitle,
                            style = MaterialTheme.typography.titleSmall.copy(fontWeight = FontWeight.SemiBold),
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                        )
                    } else if (canSwitchSpace) {
                        Surface(
                            shape = RoundedCornerShape(999.dp),
                            color = LanStashTheme.palette.glassTint,
                        ) {
                            Row(
                                modifier = Modifier.padding(2.dp),
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                listOf(
                                    PhotoSpace.PERSONAL to stringResource(R.string.photos_my_photos),
                                    PhotoSpace.SHARED to stringResource(R.string.photos_shared_photos),
                                ).forEach { (space, label) ->
                                    val selected = activeSpace == space
                                    Surface(
                                        shape = RoundedCornerShape(999.dp),
                                        color = if (selected) LanStashTheme.palette.surface else Color.Transparent,
                                        shadowElevation = if (selected) 1.dp else 0.dp,
                                        modifier = Modifier
                                            .clip(RoundedCornerShape(999.dp))
                                            .clickable {
                                                if (activeSpace != space) {
                                                    activeSpace = space
                                                    clearScopeFilters()
                                                }
                                            },
                                    ) {
                                        Text(
                                            text = label,
                                            style = MaterialTheme.typography.labelMedium.copy(
                                                fontWeight = if (selected) FontWeight.SemiBold else FontWeight.Normal,
                                            ),
                                            color = if (selected) MaterialTheme.colorScheme.onSurface else MaterialTheme.colorScheme.onSurfaceVariant,
                                            modifier = Modifier.padding(horizontal = 10.dp, vertical = 4.dp),
                                        )
                                    }
                                }
                            }
                        }
                    } else if (items.isNotEmpty()) {
                        Text(
                            text = stringResource(R.string.photos_item_count, items.size),
                            style = MaterialTheme.typography.labelMedium,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                            modifier = Modifier.padding(start = 4.dp),
                        )
                    }
                }

                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(2.dp),
                ) {
                    IconButton(
                        onClick = {
                            if (showSearchBar || searchQuery.isNotBlank()) {
                                val hadQuery = searchQuery.isNotBlank()
                                showSearchBar = false
                                searchQuery = ""
                                if (hadQuery) loadCurrent()
                            } else {
                                showSearchBar = true
                            }
                        },
                        modifier = Modifier.size(34.dp),
                    ) {
                        Icon(
                            imageVector = Icons.Outlined.Search,
                            contentDescription = stringResource(R.string.photos_search_hint),
                            tint = if (showSearchBar || searchQuery.isNotBlank()) {
                                LanStashTheme.palette.accent
                            } else {
                                MaterialTheme.colorScheme.onSurface
                            },
                            modifier = Modifier.size(20.dp),
                        )
                    }
                    Box {
                        IconButton(
                            onClick = { showGridSizeMenu = true },
                            modifier = Modifier.size(34.dp),
                        ) {
                            Icon(
                                imageVector = Icons.Outlined.GridView,
                                contentDescription = stringResource(R.string.photos_grid_size_cd),
                                tint = if (showGridSizeMenu) LanStashTheme.palette.accent else MaterialTheme.colorScheme.onSurface,
                                modifier = Modifier.size(20.dp),
                            )
                        }
                        LanStashDropdownMenu(
                            expanded = showGridSizeMenu,
                            onDismissRequest = { showGridSizeMenu = false },
                        ) {
                            listOf(
                                2 to R.string.photos_grid_2,
                                3 to R.string.photos_grid_3,
                                4 to R.string.photos_grid_4,
                                5 to R.string.photos_grid_5,
                            ).forEach { (cols, labelRes) ->
                                LanStashDropdownItem(
                                    text = stringResource(labelRes),
                                    icon = Icons.Outlined.GridView,
                                    selected = gridColumns == cols,
                                    onClick = {
                                        if (settingsStore != null) {
                                            settingsStore.setPhotosGridColumns(cols)
                                        } else {
                                            localGridColumns = cols
                                        }
                                        showGridSizeMenu = false
                                    },
                                )
                            }
                        }
                    }
                    IconButton(
                        onClick = { photoPicker.launch(PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageAndVideo)) },
                        modifier = Modifier.size(34.dp),
                    ) {
                        Icon(
                            Icons.Outlined.CloudUpload,
                            contentDescription = stringResource(R.string.files_upload),
                            modifier = Modifier.size(20.dp),
                        )
                    }
                    IconButton(
                        onClick = { loadCurrent() },
                        modifier = Modifier.size(34.dp),
                    ) {
                        Icon(
                            Icons.Outlined.Refresh,
                            contentDescription = stringResource(R.string.action_refresh),
                            modifier = Modifier.size(20.dp),
                        )
                    }
                }
            }
            if (showSearchBar || searchQuery.isNotBlank()) {
                LanStashSearchBar(
                    query = searchQuery,
                    onQueryChange = { searchQuery = it },
                    placeholder = stringResource(R.string.photos_search_hint),
                    onSubmit = { loadCurrent() },
                    modifier = Modifier.padding(horizontal = 12.dp, vertical = 4.dp),
                )
            }
        } else if (activeTab == PhotosTab.ALBUMS) {
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 16.dp, vertical = 6.dp),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                OutlinedButton(
                    onClick = { showCreateAlbumDialog = true },
                    shape = RoundedCornerShape(999.dp),
                    contentPadding = PaddingValues(horizontal = 14.dp, vertical = 6.dp),
                ) {
                    Icon(Icons.Outlined.Add, contentDescription = null, modifier = Modifier.size(16.dp))
                    Spacer(modifier = Modifier.size(4.dp))
                    Text(stringResource(R.string.photos_new_album))
                }
                IconButton(
                    onClick = { loadCurrent() },
                    modifier = Modifier.size(36.dp),
                ) {
                    Icon(Icons.Outlined.Refresh, contentDescription = stringResource(R.string.action_refresh))
                }
            }
        } else if (canSwitchSpace && (activeTab == PhotosTab.FOLDERS || activeTab == PhotosTab.PEOPLE || activeTab == PhotosTab.CONCEPTS)) {
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 16.dp, vertical = 6.dp),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Surface(
                    shape = RoundedCornerShape(999.dp),
                    color = LanStashTheme.palette.glassTint,
                ) {
                    Row(modifier = Modifier.padding(2.dp)) {
                        listOf(
                            PhotoSpace.PERSONAL to stringResource(R.string.photos_my_photos),
                            PhotoSpace.SHARED to stringResource(R.string.photos_shared_photos),
                        ).forEach { (space, label) ->
                            val selected = activeSpace == space
                            Surface(
                                shape = RoundedCornerShape(999.dp),
                                color = if (selected) LanStashTheme.palette.surface else Color.Transparent,
                                shadowElevation = if (selected) 1.dp else 0.dp,
                                modifier = Modifier
                                    .clip(RoundedCornerShape(999.dp))
                                    .clickable {
                                        if (activeSpace != space) {
                                            activeSpace = space
                                            clearScopeFilters()
                                        }
                                    },
                            ) {
                                Text(
                                    text = label,
                                    style = MaterialTheme.typography.labelMedium.copy(
                                        fontWeight = if (selected) FontWeight.SemiBold else FontWeight.Normal,
                                    ),
                                    color = if (selected) MaterialTheme.colorScheme.onSurface else MaterialTheme.colorScheme.onSurfaceVariant,
                                    modifier = Modifier.padding(horizontal = 10.dp, vertical = 4.dp),
                                )
                            }
                        }
                    }
                }
                IconButton(onClick = { loadCurrent() }, modifier = Modifier.size(34.dp)) {
                    Icon(Icons.Outlined.Refresh, contentDescription = stringResource(R.string.action_refresh), modifier = Modifier.size(20.dp))
                }
            }
        }

        val pageState = when {
            loading -> PageLoadState.LOADING
            errorFailure != null -> PageLoadState.ERROR
            activeTab == PhotosTab.TIMELINE && items.isEmpty() ->
                if (searchQuery.isNotBlank()) PageLoadState.FILTERED_EMPTY else PageLoadState.EMPTY
            activeTab == PhotosTab.FOLDERS && folders.isEmpty() -> PageLoadState.EMPTY
            activeTab == PhotosTab.ALBUMS && albums.isEmpty() -> PageLoadState.EMPTY
            activeTab == PhotosTab.PEOPLE && people.isEmpty() -> PageLoadState.EMPTY
            activeTab == PhotosTab.CONCEPTS && concepts.isEmpty() -> PageLoadState.EMPTY
            activeTab == PhotosTab.SHARING && requests.isEmpty() -> PageLoadState.EMPTY
            else -> PageLoadState.CONTENT
        }

        LanStashStateContainer(
            state = pageState,
            modifier = Modifier.weight(1f),
            emptyIcon = when (activeTab) {
                PhotosTab.SHARING -> Icons.Outlined.Share
                PhotosTab.PEOPLE -> Icons.Outlined.Person
                PhotosTab.CONCEPTS -> Icons.Outlined.Category
                PhotosTab.ALBUMS -> Icons.Outlined.PhotoAlbum
                PhotosTab.FOLDERS -> Icons.Outlined.Folder
                else -> Icons.Outlined.Photo
            },
            emptyTitle = when (activeTab) {
                PhotosTab.SHARING -> stringResource(R.string.photos_sharing_empty_title)
                PhotosTab.CONCEPTS -> stringResource(R.string.photos_concepts_empty_title)
                else -> stringResource(R.string.state_empty_title)
            },
            emptyDescription = when (activeTab) {
                PhotosTab.SHARING -> stringResource(R.string.photos_sharing_empty_desc)
                PhotosTab.CONCEPTS -> stringResource(R.string.photos_concepts_empty_desc)
                else -> stringResource(R.string.state_empty_description)
            },
            errorTitle = errorFailure?.localize(context)?.message ?: stringResource(R.string.state_error_title),
            errorDescription = errorFailure?.localize(context)?.recovery,
            onRetry = { loadCurrent() },
            onClearFilter = { searchQuery = ""; loadCurrent() },
        ) {
            when (activeTab) {
                PhotosTab.TIMELINE -> {
                    val grouped = remember(items) { groupPhotosByDate(items) }
                    val indexByKey = remember(items) {
                        items.mapIndexed { idx, it -> "${it.space.name}:${it.unitId}" to idx }.toMap()
                    }
                    LazyVerticalGrid(
                        columns = GridCells.Fixed(gridColumns),
                        contentPadding = PaddingValues(horizontal = 2.dp, vertical = 4.dp),
                        horizontalArrangement = Arrangement.spacedBy(2.dp),
                        verticalArrangement = Arrangement.spacedBy(2.dp),
                    ) {
                        grouped.forEach { (dateLabel, groupItems) ->
                            if (dateLabel.isNotBlank()) {
                                item(
                                    key = "header_$dateLabel",
                                    span = { GridItemSpan(maxLineSpan) },
                                ) {
                                    Text(
                                        text = dateLabel,
                                        style = MaterialTheme.typography.titleSmall.copy(fontWeight = FontWeight.SemiBold),
                                        color = MaterialTheme.colorScheme.onSurface,
                                        modifier = Modifier.padding(start = 12.dp, end = 12.dp, top = 14.dp, bottom = 6.dp),
                                    )
                                }
                            }
                            items(groupItems, key = { "${it.space.name}:${it.unitId}" }) { item ->
                                val itemKey = "${item.space.name}:${item.unitId}"
                                val flatIndex = indexByKey[itemKey] ?: 0
                                val isSelectionMode = selectedPhotoKeys.isNotEmpty()
                                val isSelected = itemKey in selectedPhotoKeys
                                if (flatIndex >= items.lastIndex - 12) {
                                    LaunchedEffect(items.size) { loadNextPage() }
                                }
                                PhotoGridTile(
                                    item = item,
                                    gridColumns = gridColumns,
                                    repository = repository,
                                    thumbCache = thumbCache,
                                    selectionMode = isSelectionMode,
                                    selected = isSelected,
                                    onClick = {
                                        if (isSelectionMode) {
                                            selectedPhotoKeys = if (isSelected) selectedPhotoKeys - itemKey else selectedPhotoKeys + itemKey
                                        } else {
                                            previewIndex = flatIndex
                                        }
                                    },
                                    onLongClick = {
                                        selectedPhotoKeys = if (isSelected) selectedPhotoKeys - itemKey else selectedPhotoKeys + itemKey
                                    },
                                )
                            }
                        }
                        if (loadingMore) {
                            item(span = { GridItemSpan(maxLineSpan) }) {
                                Box(
                                    modifier = Modifier
                                        .fillMaxWidth()
                                        .padding(16.dp),
                                    contentAlignment = Alignment.Center,
                                ) {
                                    CircularProgressIndicator(
                                        modifier = Modifier.size(24.dp),
                                        strokeWidth = 2.dp,
                                        color = LanStashTheme.palette.accent,
                                    )
                                }
                            }
                        }
                    }
                }
                PhotosTab.FOLDERS -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    items(folders, key = { it.id }) { folder ->
                        LanStashCard(
                            modifier = Modifier.fillMaxWidth(),
                            contentPadding = PaddingValues(horizontal = 14.dp, vertical = 12.dp),
                            onClick = {
                                clearScopeFilters()
                                selectedFolder = folder
                                activeTab = PhotosTab.TIMELINE
                            },
                        ) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.SpaceBetween,
                            ) {
                                Row(
                                    modifier = Modifier.weight(1f),
                                    verticalAlignment = Alignment.CenterVertically,
                                    horizontalArrangement = Arrangement.spacedBy(12.dp),
                                ) {
                                    Icon(Icons.Outlined.Folder, contentDescription = null, tint = LanStashTheme.palette.folderIcon)
                                    Text(
                                        text = folder.name,
                                        style = MaterialTheme.typography.titleSmall,
                                        maxLines = 1,
                                        overflow = TextOverflow.Ellipsis,
                                    )
                                }
                                Icon(
                                    imageVector = Icons.Outlined.ChevronRight,
                                    contentDescription = null,
                                    tint = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                            }
                        }
                    }
                }
                PhotosTab.ALBUMS -> LazyVerticalGrid(
                    columns = GridCells.Fixed(2),
                    contentPadding = PaddingValues(16.dp),
                    horizontalArrangement = Arrangement.spacedBy(12.dp),
                    verticalArrangement = Arrangement.spacedBy(12.dp),
                ) {
                    items(albums, key = { it.id }) { album ->
                        AlbumGridCard(
                            album = album,
                            repository = repository,
                            thumbCache = thumbCache,
                            canDelete = isDeletableNormalAlbum(album) && deletingAlbumId == null,
                            onDeleteRequest = { deleteAlbumCandidate = album },
                            onClick = {
                                clearScopeFilters()
                                selectedAlbum = album
                                activeTab = PhotosTab.TIMELINE
                            },
                        )
                    }
                }
                PhotosTab.PEOPLE -> LazyVerticalGrid(
                    columns = GridCells.Fixed(3),
                    contentPadding = PaddingValues(16.dp),
                    horizontalArrangement = Arrangement.spacedBy(12.dp),
                    verticalArrangement = Arrangement.spacedBy(16.dp),
                ) {
                    items(people, key = { it.id }) { person ->
                        PersonAvatarTile(
                            person = person,
                            repository = repository,
                            thumbCache = thumbCache,
                            onClick = {
                                clearScopeFilters()
                                selectedPerson = person
                                activeTab = PhotosTab.TIMELINE
                            },
                        )
                    }
                }
                PhotosTab.CONCEPTS -> LazyVerticalGrid(
                    columns = GridCells.Fixed(2),
                    contentPadding = PaddingValues(16.dp),
                    horizontalArrangement = Arrangement.spacedBy(12.dp),
                    verticalArrangement = Arrangement.spacedBy(12.dp),
                ) {
                    items(concepts, key = { "${it.space.name}:${it.id}" }) { concept ->
                        ConceptGridCard(
                            concept = concept,
                            repository = repository,
                            thumbCache = thumbCache,
                            onClick = {
                                clearScopeFilters()
                                selectedConcept = concept
                                activeTab = PhotosTab.TIMELINE
                            },
                        )
                    }
                }
                PhotosTab.SHARING -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    items(requests, key = { it.id }) { req ->
                        LanStashCard(modifier = Modifier.fillMaxWidth()) {
                            Text(text = req.name, style = MaterialTheme.typography.titleSmall)
                        }
                    }
                }
            }
        }

        // 照片多选批量操作栏（长按照片触发，支持全选、批量保存、加入相册与删除）
        if (selectedPhotoKeys.isNotEmpty() && activeTab == PhotosTab.TIMELINE) {
            val selectedItems = items.filter { "${it.space.name}:${it.unitId}" in selectedPhotoKeys }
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
                                            selectedPhotoKeys = if (allSelected) {
                                                emptySet()
                                            } else {
                                                items.map { "${it.space.name}:${it.unitId}" }.toSet()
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
                                onClick = { selectedPhotoKeys = emptySet() },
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
                            PhotoBatchActionTile(
                                icon = Icons.Outlined.Download,
                                label = stringResource(R.string.action_download),
                                modifier = Modifier.weight(1f),
                                onClick = {
                                    val targets = selectedItems
                                    selectedPhotoKeys = emptySet()
                                    if (targets.size == 1) {
                                        pendingSavePhoto = targets.first()
                                        saveOriginalLauncher.launch(targets.first().filename)
                                    } else {
                                        scope.launch {
                                            var savedCount = 0
                                            targets.forEach { target ->
                                                val taskId = taskCenter.register(
                                                    WorkspaceTask(
                                                        profileId = workspace.profile.id,
                                                        profileName = workspace.profile.name,
                                                        kind = WorkspaceTaskKind.PHOTO_EXPORT,
                                                        title = target.filename,
                                                        detail = workspace.profile.name,
                                                        totalBytes = target.filesize.takeIf { it > 0L },
                                                    ),
                                                )
                                                val ok = runCatching {
                                                    savePhotoToMediaStore(context, repository, target) { done, total ->
                                                        taskCenter.updateProgress(taskId, done, total)
                                                    }
                                                }.isSuccess
                                                taskCenter.finish(
                                                    taskId = taskId,
                                                    status = if (ok) WorkspaceTaskStatus.COMPLETED else WorkspaceTaskStatus.FAILED,
                                                )
                                                if (ok) savedCount++
                                            }
                                            if (savedCount > 0) {
                                                toast.showSuccess(context.resources.getString(R.string.photos_batch_saved_toast, savedCount))
                                            } else {
                                                toast.showError(operationNotCompletedLabel)
                                            }
                                        }
                                    }
                                },
                            )
                            PhotoBatchActionTile(
                                icon = Icons.Outlined.PhotoAlbum,
                                label = stringResource(R.string.photos_add_to_album),
                                modifier = Modifier.weight(1f),
                                onClick = {
                                    val targets = selectedItems
                                    scope.launch {
                                        val loaded = albums.ifEmpty {
                                            runCatching { repository.listAlbums() }.getOrDefault(emptyList()).also { albums = it }
                                        }
                                        val editable = loaded.filter { it.type.equals("normal", ignoreCase = true) || it.type.isBlank() }
                                        if (editable.isEmpty()) {
                                            toast.showInfo(noAlbumsLabel)
                                        } else {
                                            batchAlbumTargets = targets
                                        }
                                    }
                                },
                            )
                            PhotoBatchActionTile(
                                icon = Icons.Outlined.DeleteOutline,
                                label = stringResource(R.string.action_delete),
                                destructive = true,
                                modifier = Modifier.weight(1f),
                                onClick = {
                                    batchDeleteTargets = selectedItems
                                },
                            )
                        }
                    }
                }
            }
        }
    }

    fun failureMessageFor(result: MutationResult<Unit>): String = when (result) {
        is MutationResult.PermissionDenied -> result.failure.localize(context).message
        is MutationResult.Unsupported -> result.failure.localize(context).message
        is MutationResult.SubmittedButUnverified -> unconfirmedLabel
        is MutationResult.ConfirmedFailure -> result.failure.localize(context).message
        else -> operationNotCompletedLabel
    }

    previewIndex?.let { index ->
        if (items.isNotEmpty() && index in items.indices) {
            PhotoLightboxDialog(
                items = items,
                initialIndex = index,
                workspace = workspace,
                repository = repository,
                onSaveOriginal = { target ->
                    pendingSavePhoto = target
                    saveOriginalLauncher.launch(target.filename)
                },
                onRotate = { target ->
                    scope.launch {
                        val nextOrientation = when (target.orientation) {
                            1 -> 6
                            6 -> 3
                            3 -> 8
                            else -> 1
                        }
                        val res = repository.updateItemMetadata(target, orientation = nextOrientation)
                        if (classifyPhotoMutationOutcome(res) == PhotoMutationOutcome.SUCCESS) {
                            toast.showSuccess(actionSavedLabel)
                        } else {
                            toast.showError(failureMessageFor(res))
                        }
                        loadCurrent(silent = true)
                    }
                },
                onRate = { target, rating ->
                    scope.launch {
                        val res = repository.updateItemMetadata(target, rating = rating)
                        if (classifyPhotoMutationOutcome(res) != PhotoMutationOutcome.SUCCESS) {
                            toast.showError(failureMessageFor(res))
                        }
                        loadCurrent(silent = true)
                    }
                },
                onUpdateMetadata = { target, payload ->
                    scope.launch {
                        val res = repository.updateItemMetadata(
                            item = target,
                            description = payload.description,
                            absoluteTimeEpochSeconds = payload.absoluteTimeEpochSeconds,
                        )
                        if (classifyPhotoMutationOutcome(res) == PhotoMutationOutcome.SUCCESS) {
                            toast.showSuccess(actionSavedLabel)
                        } else {
                            toast.showError(failureMessageFor(res))
                        }
                        loadCurrent(silent = true)
                    }
                },
                onDelete = { target ->
                    previewIndex = null
                    deleteCandidate = target
                },
                onDismiss = { previewIndex = null },
            )
        }
    }

    deleteAlbumCandidate?.let { album ->
        LanStashDestructiveConfirmDialog(
            title = stringResource(R.string.photos_delete_album),
            message = stringResource(R.string.photos_delete_album_confirm, album.name),
            confirmLabel = stringResource(R.string.action_delete),
            onConfirm = {
                if (deletingAlbumId != null) return@LanStashDestructiveConfirmDialog
                deleteAlbumCandidate = null
                scope.launch {
                    deletingAlbumId = album.id
                    try {
                        val res = repository.deleteAlbum(album.id)
                        when (classifyPhotoMutationOutcome(res)) {
                            PhotoMutationOutcome.SUCCESS -> {
                                albums = albums.filterNot { it.id == album.id }
                                if (selectedAlbum?.id == album.id) {
                                    selectedAlbum = null
                                }
                                toast.showSuccess(actionCompletedLabel)
                            }
                            PhotoMutationOutcome.UNCONFIRMED -> {
                                // SubmittedButUnverified 绝不误报成功，提醒用户并静默刷新真实列表。
                                toast.showError(unconfirmedLabel)
                            }
                            PhotoMutationOutcome.FAILURE -> {
                                toast.showError(failureMessageFor(res))
                            }
                        }
                    } finally {
                        deletingAlbumId = null
                    }
                    loadCurrent(silent = true)
                }
            },
            onDismiss = { deleteAlbumCandidate = null },
        )
    }

    deleteCandidate?.let { target ->
        LanStashDestructiveConfirmDialog(
            title = stringResource(R.string.action_delete),
            message = stringResource(R.string.photos_delete_confirm, target.filename),
            confirmLabel = stringResource(R.string.action_delete),
            onConfirm = {
                deleteCandidate = null
                scope.launch {
                    val res = repository.deleteItems(target.space, listOf(target.id))
                    if (res is MutationResult.ConfirmedSuccess) {
                        items = items.filterNot { it.space == target.space && it.id == target.id }
                        toast.showSuccess(actionCompletedLabel)
                    } else {
                        toast.showError(failureMessageFor(res))
                    }
                    loadCurrent(silent = true)
                }
            },
            onDismiss = { deleteCandidate = null },
        )
    }

    if (batchDeleteTargets.isNotEmpty()) {
        val targets = batchDeleteTargets
        LanStashDestructiveConfirmDialog(
            title = stringResource(R.string.action_delete),
            message = stringResource(R.string.photos_batch_delete_confirm, targets.size),
            confirmLabel = stringResource(R.string.action_delete),
            onConfirm = {
                batchDeleteTargets = emptyList()
                selectedPhotoKeys = emptySet()
                scope.launch {
                    val confirmedIdsBySpace = mutableMapOf<PhotoSpace, MutableSet<Int>>()
                    var firstFailure: MutationResult<Unit>? = null
                    targets.groupBy { it.space }.forEach { (space, group) ->
                        val ids = group.map { it.id }
                        val res = repository.deleteItems(space, ids)
                        if (res is MutationResult.ConfirmedSuccess) {
                            confirmedIdsBySpace.getOrPut(space) { mutableSetOf() }.addAll(ids)
                        } else if (firstFailure == null) {
                            firstFailure = res
                        }
                    }
                    if (confirmedIdsBySpace.isNotEmpty()) {
                        items = items.filterNot { item ->
                            confirmedIdsBySpace[item.space]?.contains(item.id) == true
                        }
                    }
                    val failure = firstFailure
                    if (failure == null) {
                        toast.showSuccess(actionCompletedLabel)
                    } else {
                        toast.showError(failureMessageFor(failure))
                    }
                    loadCurrent(silent = true)
                }
            },
            onDismiss = { batchDeleteTargets = emptyList() },
        )
    }

    if (batchAlbumTargets.isNotEmpty()) {
        val targets = batchAlbumTargets
        val normalAlbums = albums.filter { it.type.equals("normal", ignoreCase = true) || it.type.isBlank() }
        LanStashModalDialog(
            onDismiss = { batchAlbumTargets = emptyList() },
            title = stringResource(R.string.photos_add_to_album),
            subtitle = stringResource(R.string.selected_count, targets.size),
        ) {
            LazyColumn(
                modifier = Modifier.fillMaxWidth(),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                items(normalAlbums, key = { it.id }) { album ->
                    LanStashCard(
                        modifier = Modifier.fillMaxWidth(),
                        contentPadding = PaddingValues(horizontal = 14.dp, vertical = 12.dp),
                        onClick = {
                            batchAlbumTargets = emptyList()
                            selectedPhotoKeys = emptySet()
                            scope.launch {
                                val res = repository.addItemsToAlbum(album.id, targets.map { it.id })
                                if (res is MutationResult.ConfirmedSuccess) {
                                    toast.showSuccess(actionCompletedLabel)
                                } else {
                                    toast.showError(operationNotCompletedLabel)
                                }
                            }
                        },
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(10.dp),
                        ) {
                            Icon(Icons.Outlined.PhotoAlbum, contentDescription = null, tint = LanStashTheme.palette.accent, modifier = Modifier.size(20.dp))
                            Column(modifier = Modifier.weight(1f)) {
                                Text(text = album.name, style = MaterialTheme.typography.titleSmall)
                                Text(
                                    text = stringResource(R.string.photos_item_count, album.itemCount),
                                    style = MaterialTheme.typography.bodySmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                            }
                            Icon(Icons.Outlined.ChevronRight, contentDescription = null, tint = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.size(18.dp))
                        }
                    }
                }
            }
        }
    }

    if (showCreateAlbumDialog) {
        var albumName by remember { mutableStateOf("") }
        LanStashModalDialog(
            onDismiss = { showCreateAlbumDialog = false },
            title = stringResource(R.string.photos_new_album),
        ) {
            LanStashDialogTextField(
                value = albumName,
                onValueChange = { albumName = it },
                placeholder = stringResource(R.string.photos_album_name),
                leadingIcon = Icons.Outlined.PhotoAlbum,
            )
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                OutlinedButton(
                    onClick = { showCreateAlbumDialog = false },
                    shape = RoundedCornerShape(12.dp),
                    modifier = Modifier.weight(1f).height(44.dp),
                ) { Text(stringResource(R.string.action_cancel)) }
                Button(
                    enabled = albumName.isNotBlank(),
                    onClick = {
                        showCreateAlbumDialog = false
                        scope.launch {
                            repository.createNormalAlbum(albumName.trim())
                            loadCurrent()
                        }
                    },
                    shape = RoundedCornerShape(12.dp),
                    modifier = Modifier.weight(1.4f).height(44.dp),
                ) { Text(stringResource(R.string.action_confirm)) }
            }
        }
    }
}

@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun PhotoGridTile(
    item: PhotoItem,
    gridColumns: Int,
    repository: SynologyPhotosRepository,
    thumbCache: LruCache<String, Bitmap>,
    selectionMode: Boolean = false,
    selected: Boolean = false,
    onClick: () -> Unit,
    onLongClick: () -> Unit = {},
) {
    val cacheKey = "${item.space.name}:${item.unitId}:${item.cacheKey.orEmpty()}"
    var thumb by remember(cacheKey) { mutableStateOf(thumbCache.get(cacheKey)) }
    LaunchedEffect(cacheKey) {
        if (thumb != null) return@LaunchedEffect
        val decoded = runCatching {
            val bytes = repository.loadThumbnail(item, size = "m")
            withContext(Dispatchers.Default) { BitmapFactory.decodeByteArray(bytes, 0, bytes.size) }
        }.getOrNull()
        if (decoded != null) {
            thumbCache.put(cacheKey, decoded)
            thumb = decoded
        }
    }
    Box(
        modifier = Modifier
            .aspectRatio(1f)
            .clip(RoundedCornerShape(2.dp))
            .background(LanStashTheme.palette.card)
            .then(
                if (selected) {
                    Modifier.border(2.dp, LanStashTheme.palette.accent, RoundedCornerShape(2.dp))
                } else {
                    Modifier
                },
            )
            .combinedClickable(onClick = onClick, onLongClick = onLongClick),
        contentAlignment = Alignment.Center,
    ) {
        if (thumb != null) {
            Image(
                bitmap = thumb!!.asImageBitmap(),
                contentDescription = item.filename,
                contentScale = ContentScale.Crop,
                modifier = Modifier.fillMaxSize(),
            )
        } else {
            Icon(Icons.Outlined.Photo, contentDescription = null, tint = MaterialTheme.colorScheme.onSurfaceVariant)
        }
        if (selectionMode) {
            Box(
                modifier = Modifier
                    .align(Alignment.TopEnd)
                    .padding(5.dp)
                    .size(22.dp)
                    .clip(CircleShape)
                    .background(if (selected) LanStashTheme.palette.accent else Color.Black.copy(alpha = 0.28f))
                    .border(
                        width = 1.5.dp,
                        color = if (selected) LanStashTheme.palette.accent else Color.White.copy(alpha = 0.92f),
                        shape = CircleShape,
                    ),
                contentAlignment = Alignment.Center,
            ) {
                if (selected) {
                    Icon(
                        imageVector = Icons.Outlined.Check,
                        contentDescription = null,
                        tint = Color.White,
                        modifier = Modifier.size(14.dp),
                    )
                }
            }
        }
        if (item.isVideo) {
            // 苹果相册风格：底部轻柔渐变 + 右下角纯白时长文字，无笨重黑框。
            Box(
                modifier = Modifier
                    .align(Alignment.BottomCenter)
                    .fillMaxWidth()
                    .height(24.dp)
                    .background(
                        Brush.verticalGradient(
                            colors = listOf(Color.Transparent, Color.Black.copy(alpha = 0.52f)),
                        ),
                    ),
            )
            val durationLabel = item.durationMillis
                ?.takeIf { it > 0L }
                ?.let { formatDurationMs(it.coerceAtLeast(1000L).toInt()) }
            if (durationLabel != null) {
                Text(
                    text = durationLabel,
                    color = Color.White,
                    style = MaterialTheme.typography.labelSmall.copy(
                        fontSize = if (gridColumns >= 4) 10.sp else 11.sp,
                        fontWeight = FontWeight.SemiBold,
                        shadow = Shadow(
                            color = Color.Black.copy(alpha = 0.55f),
                            offset = Offset(0f, 1f),
                            blurRadius = 3f,
                        ),
                    ),
                    modifier = Modifier
                        .align(Alignment.BottomEnd)
                        .padding(horizontal = 5.dp, vertical = 3.dp),
                )
            } else {
                Icon(
                    imageVector = Icons.Outlined.PlayArrow,
                    contentDescription = null,
                    tint = Color.White,
                    modifier = Modifier
                        .align(Alignment.BottomEnd)
                        .padding(4.dp)
                        .size(16.dp),
                )
            }
        } else if (item.isLivePhoto) {
            // 苹果相册风格纯图标实况标识（外虚线圆 + 内双同心环，无文字遮挡画面）。
            val liveCd = stringResource(R.string.photos_live_badge)
            val iconDim = when (gridColumns) {
                2 -> 18.dp
                4 -> 14.dp
                else -> 16.dp
            }
            AppleLivePhotoIcon(
                modifier = Modifier
                    .align(Alignment.TopStart)
                    .padding(5.dp)
                    .size(iconDim)
                    .semantics { contentDescription = liveCd },
            )
        }
    }
}

@Composable
private fun AppleLivePhotoIcon(
    modifier: Modifier = Modifier,
    tint: Color = Color.White,
) {
    Canvas(modifier = modifier) {
        val center = Offset(size.width / 2f, size.height / 2f)
        val outerRadius = size.minDimension * 0.45f
        val middleRadius = size.minDimension * 0.28f
        val innerRadius = size.minDimension * 0.13f
        val strokePx = (size.minDimension * 0.085f).coerceAtLeast(1.3f)
        val dashLen = (2.0 * Math.PI * outerRadius / 18.0).toFloat()
        val dashEffect = PathEffect.dashPathEffect(floatArrayOf(dashLen * 0.48f, dashLen * 0.52f), 0f)

        // 柔和底层阴影确保在白色截图与暗色画面上均清晰可辨。
        val shadowColor = Color.Black.copy(alpha = 0.34f)
        drawCircle(
            color = shadowColor,
            radius = outerRadius,
            center = center,
            style = Stroke(width = strokePx * 1.9f, pathEffect = dashEffect),
        )
        drawCircle(
            color = shadowColor,
            radius = middleRadius,
            center = center,
            style = Stroke(width = strokePx * 1.9f),
        )

        drawCircle(
            color = tint,
            radius = outerRadius,
            center = center,
            style = Stroke(width = strokePx, pathEffect = dashEffect),
        )
        drawCircle(
            color = tint,
            radius = middleRadius,
            center = center,
            style = Stroke(width = strokePx),
        )
        drawCircle(
            color = tint,
            radius = innerRadius,
            center = center,
            style = Stroke(width = strokePx),
        )
    }
}

@Composable
private fun AlbumGridCard(
    album: PhotoAlbum,
    repository: SynologyPhotosRepository,
    thumbCache: LruCache<String, Bitmap>,
    canDelete: Boolean,
    onDeleteRequest: () -> Unit,
    onClick: () -> Unit,
) {
    val cacheKey = "album:${album.id}:${album.coverCacheKey.orEmpty()}"
    var cover by remember(cacheKey) { mutableStateOf(thumbCache.get(cacheKey)) }
    var menuExpanded by remember(album.id) { mutableStateOf(false) }
    LaunchedEffect(cacheKey) {
        if (cover != null) return@LaunchedEffect
        val decoded = runCatching {
            val bytes = repository.loadAlbumCover(album) ?: return@runCatching null
            withContext(Dispatchers.Default) { BitmapFactory.decodeByteArray(bytes, 0, bytes.size) }
        }.getOrNull()
        if (decoded != null) {
            thumbCache.put(cacheKey, decoded)
            cover = decoded
        }
    }
    Column(
        modifier = Modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(14.dp))
            .clickable(onClick = onClick),
        verticalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        Box(
            modifier = Modifier
                .fillMaxWidth()
                .aspectRatio(1f)
                .clip(RoundedCornerShape(14.dp))
                .background(LanStashTheme.palette.card)
                .border(1.dp, LanStashTheme.palette.separator.copy(alpha = 0.6f), RoundedCornerShape(14.dp)),
            contentAlignment = Alignment.Center,
        ) {
            if (cover != null) {
                Image(
                    bitmap = cover!!.asImageBitmap(),
                    contentDescription = album.name,
                    contentScale = ContentScale.Crop,
                    modifier = Modifier.fillMaxSize(),
                )
            } else {
                Icon(
                    imageVector = Icons.Outlined.PhotoAlbum,
                    contentDescription = null,
                    tint = LanStashTheme.palette.accent,
                    modifier = Modifier.size(36.dp),
                )
            }
            if (album.shared) {
                Box(modifier = Modifier.align(Alignment.TopEnd).padding(8.dp)) {
                    LanStashPillBadge(
                        label = stringResource(R.string.photos_shared_badge),
                        color = Color.Black.copy(alpha = 0.6f),
                        textColor = Color.White,
                    )
                }
            }
        }
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 2.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.SpaceBetween,
        ) {
            Column(modifier = Modifier.weight(1f)) {
                Text(
                    text = album.name,
                    style = MaterialTheme.typography.titleSmall,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
                Text(
                    text = stringResource(R.string.photos_item_count, album.itemCount),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
            if (canDelete) {
                Box {
                    IconButton(
                        onClick = { menuExpanded = true },
                        modifier = Modifier.size(32.dp),
                    ) {
                        Icon(
                            imageVector = Icons.Outlined.MoreVert,
                            contentDescription = stringResource(R.string.action_more),
                            tint = MaterialTheme.colorScheme.onSurfaceVariant,
                            modifier = Modifier.size(18.dp),
                        )
                    }
                    LanStashDropdownMenu(expanded = menuExpanded, onDismissRequest = { menuExpanded = false }) {
                        LanStashDropdownItem(
                            text = stringResource(R.string.photos_delete_album),
                            icon = Icons.Outlined.DeleteOutline,
                            destructive = true,
                            onClick = {
                                menuExpanded = false
                                onDeleteRequest()
                            },
                        )
                    }
                }
            }
        }
    }
}

@Composable
private fun ConceptGridCard(
    concept: PhotoConcept,
    repository: SynologyPhotosRepository,
    thumbCache: LruCache<String, Bitmap>,
    onClick: () -> Unit,
) {
    val cacheKey = "concept:${concept.space.name}:${concept.id}:${concept.coverCacheKey.orEmpty()}"
    var cover by remember(cacheKey) { mutableStateOf(thumbCache.get(cacheKey)) }
    LaunchedEffect(cacheKey) {
        if (cover != null) return@LaunchedEffect
        val decoded = runCatching {
            val bytes = repository.loadConceptCover(concept) ?: return@runCatching null
            withContext(Dispatchers.Default) { BitmapFactory.decodeByteArray(bytes, 0, bytes.size) }
        }.getOrNull()
        if (decoded != null) {
            thumbCache.put(cacheKey, decoded)
            cover = decoded
        }
    }
    Column(
        modifier = Modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(14.dp))
            .clickable(onClick = onClick),
        verticalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        Box(
            modifier = Modifier
                .fillMaxWidth()
                .aspectRatio(1f)
                .clip(RoundedCornerShape(14.dp))
                .background(LanStashTheme.palette.card)
                .border(1.dp, LanStashTheme.palette.separator.copy(alpha = 0.6f), RoundedCornerShape(14.dp)),
            contentAlignment = Alignment.Center,
        ) {
            if (cover != null) {
                Image(
                    bitmap = cover!!.asImageBitmap(),
                    contentDescription = concept.name,
                    contentScale = ContentScale.Crop,
                    modifier = Modifier.fillMaxSize(),
                )
            } else {
                Icon(
                    imageVector = Icons.Outlined.Category,
                    contentDescription = null,
                    tint = LanStashTheme.palette.accent,
                    modifier = Modifier.size(36.dp),
                )
            }
        }
        Column(modifier = Modifier.padding(horizontal = 2.dp)) {
            Text(
                text = concept.name,
                style = MaterialTheme.typography.titleSmall,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
            Text(
                text = stringResource(R.string.photos_item_count, concept.itemCount),
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
    }
}

@Composable
private fun PersonAvatarTile(
    person: PhotoPerson,
    repository: SynologyPhotosRepository,
    thumbCache: LruCache<String, Bitmap>,
    onClick: () -> Unit,
) {
    val cacheKey = "person:${person.space.name}:${person.id}:${person.coverCacheKey.orEmpty()}"
    var avatar by remember(cacheKey) { mutableStateOf(thumbCache.get(cacheKey)) }
    LaunchedEffect(cacheKey) {
        if (avatar != null) return@LaunchedEffect
        val decoded = runCatching {
            val bytes = repository.loadPersonAvatar(person) ?: return@runCatching null
            withContext(Dispatchers.Default) { BitmapFactory.decodeByteArray(bytes, 0, bytes.size) }
        }.getOrNull()
        if (decoded != null) {
            thumbCache.put(cacheKey, decoded)
            avatar = decoded
        }
    }
    Column(
        modifier = Modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(12.dp))
            .clickable(onClick = onClick)
            .padding(vertical = 4.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        Box(
            modifier = Modifier
                .size(84.dp)
                .clip(CircleShape)
                .background(LanStashTheme.palette.card)
                .border(1.dp, LanStashTheme.palette.separator, CircleShape),
            contentAlignment = Alignment.Center,
        ) {
            if (avatar != null) {
                Image(
                    bitmap = avatar!!.asImageBitmap(),
                    contentDescription = person.name,
                    contentScale = ContentScale.Crop,
                    modifier = Modifier.fillMaxSize(),
                )
            } else {
                Icon(
                    imageVector = Icons.Outlined.Person,
                    contentDescription = null,
                    tint = MaterialTheme.colorScheme.onSurfaceVariant,
                    modifier = Modifier.size(36.dp),
                )
            }
        }
        Text(
            text = person.name.ifBlank { stringResource(R.string.photos_unnamed_person) },
            style = MaterialTheme.typography.labelLarge,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
            textAlign = TextAlign.Center,
        )
        Text(
            text = stringResource(R.string.photos_item_count, person.itemCount),
            style = MaterialTheme.typography.labelSmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
    }
}

/**
 * 全屏沉浸式暗色媒体灯箱：
 * - 纯黑无界画布 + HorizontalPager 丝滑左右滑动切换
 * - 顶部柔和渐变浮层（点击画面自动隐显；播放视频 3.5s 自动淡出）
 * - 静态/实况/视频切换零闪烁，实况胶囊带半透明磨砂与描边高对比可见
 */
@Composable
private fun PhotoLightboxDialog(
    items: List<PhotoItem>,
    initialIndex: Int,
    workspace: ConnectedWorkspace,
    repository: SynologyPhotosRepository,
    onSaveOriginal: (PhotoItem) -> Unit,
    onRotate: (PhotoItem) -> Unit,
    onRate: (PhotoItem, Int) -> Unit,
    onUpdateMetadata: (PhotoItem, PhotoMetadataEditPayload) -> Unit,
    onDelete: (PhotoItem) -> Unit,
    onDismiss: () -> Unit,
) {
    val context = LocalContext.current
    val view = LocalView.current
    val isDarkTheme = LanStashTheme.palette.isDark
    val pagerState = rememberPagerState(
        initialPage = initialIndex.coerceIn(0, items.lastIndex),
        pageCount = { items.size },
    )
    val photo = items[pagerState.currentPage.coerceIn(0, items.lastIndex)]

    var chromeVisible by remember { mutableStateOf(true) }
    var isLandscapeVideo by remember { mutableStateOf(false) }
    var showInfoDialog by remember(photo.unitId) { mutableStateOf(false) }

    // 沉浸灯箱期间始终使用浅色状态栏文字，关闭后恢复原主题状态栏样式。
    DisposableEffect(Unit) {
        var ctx = view.context
        while (ctx is ContextWrapper && ctx !is Activity) ctx = ctx.baseContext
        val window = (ctx as? Activity)?.window
        val controller = window?.let { WindowCompat.getInsetsController(it, view) }
        controller?.isAppearanceLightStatusBars = false
        controller?.isAppearanceLightNavigationBars = false
        onDispose {
            controller?.isAppearanceLightStatusBars = !isDarkTheme
            controller?.isAppearanceLightNavigationBars = !isDarkTheme
        }
    }

    // 视频页显示控制栏 3.5 秒后自动淡出，还原无遮挡观影体验。
    LaunchedEffect(photo.unitId, chromeVisible, photo.isVideo) {
        if (photo.isVideo && chromeVisible && !showInfoDialog) {
            delay(3500)
            chromeVisible = false
        }
    }

    Dialog(
        onDismissRequest = onDismiss,
        properties = DialogProperties(
            usePlatformDefaultWidth = false,
            decorFitsSystemWindows = false,
        ),
    ) {
        // Dialog 拥有独立 Window，必须直接对 DialogWindowProvider.window 设置浅色状态栏文字。
        val dialogView = LocalView.current
        SideEffect {
            val dialogWindow = (dialogView.parent as? DialogWindowProvider)?.window ?: return@SideEffect
            val controller = WindowCompat.getInsetsController(dialogWindow, dialogView)
            controller.isAppearanceLightStatusBars = false
            controller.isAppearanceLightNavigationBars = false
        }
        Box(
            modifier = Modifier
                .fillMaxSize()
                .background(Color.Black),
        ) {
            HorizontalPager(
                state = pagerState,
                modifier = Modifier.fillMaxSize(),
                userScrollEnabled = !isLandscapeVideo,
                key = { idx -> "${items[idx].space.name}:${items[idx].unitId}" },
            ) { page ->
                val pagePhoto = items[page]
                val isCurrentPage = page == pagerState.currentPage
                PhotoLightboxPage(
                    photo = pagePhoto,
                    isCurrentPage = isCurrentPage,
                    chromeVisible = chromeVisible,
                    workspace = workspace,
                    repository = repository,
                    onToggleChrome = { chromeVisible = !chromeVisible },
                    onLandscapeChanged = { landscape -> isLandscapeVideo = landscape },
                )
            }

            // 顶部沉浸渐变栏
            AnimatedVisibility(
                visible = chromeVisible,
                enter = fadeIn(),
                exit = fadeOut(),
                modifier = Modifier
                    .align(Alignment.TopCenter)
                    .fillMaxWidth(),
            ) {
                Box(
                    modifier = Modifier
                        .fillMaxWidth()
                        .background(
                            Brush.verticalGradient(
                                colors = listOf(Color.Black.copy(alpha = 0.78f), Color.Transparent),
                            ),
                        )
                        .statusBarsPadding()
                        .then(if (isLandscapeVideo) Modifier.displayCutoutPadding() else Modifier)
                        .padding(horizontal = 8.dp, vertical = 8.dp),
                ) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        IconButton(onClick = onDismiss) {
                            Icon(Icons.Outlined.Close, contentDescription = stringResource(R.string.action_close), tint = Color.White)
                        }
                        Column(modifier = Modifier.weight(1f)) {
                            Text(
                                text = photo.filename,
                                style = MaterialTheme.typography.titleSmall,
                                color = Color.White,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                            )
                            if (!isLandscapeVideo) {
                                Text(
                                    text = "${pagerState.currentPage + 1} / ${items.size}",
                                    style = MaterialTheme.typography.labelSmall,
                                    color = Color.White.copy(alpha = 0.72f),
                                )
                            }
                        }
                        if (!isLandscapeVideo) {
                            IconButton(onClick = { showInfoDialog = true }) {
                                Icon(Icons.Outlined.Info, contentDescription = stringResource(R.string.photos_info_title), tint = Color.White)
                            }
                            if (!photo.isVideo && !photo.isLivePhoto) {
                                IconButton(onClick = { onRotate(photo) }) {
                                    Icon(Icons.AutoMirrored.Outlined.RotateRight, contentDescription = stringResource(R.string.photos_rotate), tint = Color.White)
                                }
                            }
                            IconButton(onClick = { onSaveOriginal(photo) }) {
                                Icon(Icons.Outlined.Download, contentDescription = stringResource(R.string.action_download), tint = Color.White)
                            }
                            IconButton(onClick = { onDelete(photo) }) {
                                Icon(
                                    Icons.Outlined.DeleteOutline,
                                    contentDescription = stringResource(R.string.action_delete),
                                    tint = Color(0xFFFF6B6B),
                                )
                            }
                        }
                    }
                }
            }
        }
    }

    if (showInfoDialog) {
        PhotoInfoDialog(
            photo = photo,
            onRate = { newRating -> onRate(photo, newRating) },
            onSaveMetadata = { payload ->
                showInfoDialog = false
                if (payload.hasChanges) {
                    onUpdateMetadata(photo, payload)
                }
            },
            onDismiss = { showInfoDialog = false },
        )
    }
}

@Composable
private fun PhotoLightboxPage(
    photo: PhotoItem,
    isCurrentPage: Boolean,
    chromeVisible: Boolean,
    workspace: ConnectedWorkspace,
    repository: SynologyPhotosRepository,
    onToggleChrome: () -> Unit,
    onLandscapeChanged: (Boolean) -> Unit,
) {
    val context = LocalContext.current
    var image by remember(photo.unitId) { mutableStateOf<Bitmap?>(null) }
    var imageLoading by remember(photo.unitId) { mutableStateOf(true) }
    var scale by remember(photo.unitId) { mutableFloatStateOf(1f) }
    var panOffset by remember(photo.unitId) { mutableStateOf(Offset.Zero) }
    var videoQualities by remember(photo.unitId) { mutableStateOf<List<DsmVideoQualityOption>>(emptyList()) }
    var selectedQualityKey by remember(photo.unitId) { mutableStateOf<String?>(null) }
    var videoSpec by remember(photo.unitId) { mutableStateOf<DsmVideoStreamSpec?>(null) }
    var videoResolving by remember(photo.unitId) { mutableStateOf(false) }
    var videoError by remember(photo.unitId) { mutableStateOf<DsmFailure?>(null) }
    var playingLivePhoto by remember(photo.unitId) { mutableStateOf(false) }

    LaunchedEffect(photo.unitId, isCurrentPage) {
        if (!isCurrentPage) {
            playingLivePhoto = false
            scale = 1f
            panOffset = Offset.Zero
            return@LaunchedEffect
        }
        if (image == null) {
            imageLoading = true
            image = runCatching {
                val bytes = repository.loadThumbnail(photo, size = "xl")
                withContext(Dispatchers.Default) { BitmapFactory.decodeByteArray(bytes, 0, bytes.size) }
            }.getOrNull()
            imageLoading = false
        }
        if (photo.isVideo && videoSpec == null) {
            videoResolving = true
            videoError = null
            try {
                val options = repository.resolveVideoQualities(photo)
                videoQualities = options
                val preferred = options.firstOrNull()
                selectedQualityKey = preferred?.key
                videoSpec = preferred?.spec ?: repository.resolveVideoStream(photo)
            } catch (error: DsmFailure) {
                videoError = error
            } finally {
                videoResolving = false
            }
        }
    }

    LaunchedEffect(photo.unitId, playingLivePhoto) {
        if (photo.isLivePhoto && playingLivePhoto && videoSpec == null) {
            videoResolving = true
            videoError = null
            try {
                videoSpec = repository.resolveVideoStream(photo)
            } catch (error: DsmFailure) {
                videoError = error
                playingLivePhoto = false
            } finally {
                videoResolving = false
            }
        }
    }

    Box(
        modifier = Modifier
            .fillMaxSize()
            .background(Color.Black),
        contentAlignment = Alignment.Center,
    ) {
        when {
            photo.isVideo && isCurrentPage && videoSpec != null -> {
                DsmVideoPlayerView(
                    workspace = workspace,
                    spec = videoSpec!!,
                    modifier = Modifier.fillMaxSize(),
                    autoPlay = true,
                    showControls = true,
                    controlsVisible = chromeVisible,
                    onToggleChrome = onToggleChrome,
                    qualityOptions = videoQualities,
                    selectedQualityKey = selectedQualityKey,
                    onSelectQuality = { option ->
                        selectedQualityKey = option.key
                        videoSpec = option.spec
                    },
                    allowFullscreenToggle = true,
                    onLandscapeChanged = onLandscapeChanged,
                )
            }
            photo.isVideo && videoResolving -> {
                CircularProgressIndicator(color = Color.White, strokeWidth = 2.5.dp)
            }
            photo.isLivePhoto && isCurrentPage && playingLivePhoto && videoSpec != null -> {
                DsmVideoPlayerView(
                    workspace = workspace,
                    spec = videoSpec!!,
                    modifier = Modifier.fillMaxSize(),
                    autoPlay = true,
                    looping = false,
                    showControls = false,
                    allowFullscreenToggle = false,
                    onToggleChrome = onToggleChrome,
                    onCompleted = { playingLivePhoto = false },
                )
            }
            else -> {
                if (image != null) {
                    Image(
                        bitmap = image!!.asImageBitmap(),
                        contentDescription = photo.filename,
                        modifier = Modifier
                            .fillMaxSize()
                            .pointerInput(photo.unitId) {
                                detectTapGestures(
                                    onTap = { onToggleChrome() },
                                    onDoubleTap = {
                                        if (scale > 1.05f) {
                                            scale = 1f
                                            panOffset = Offset.Zero
                                        } else {
                                            scale = 2.5f
                                        }
                                    },
                                )
                            }
                            .pointerInput(photo.unitId) {
                                awaitEachGesture {
                                    awaitFirstDown(requireUnconsumed = false)
                                    do {
                                        val event = awaitPointerEvent()
                                        val zoomChange = event.calculateZoom()
                                        val panChange = event.calculatePan()
                                        if (event.changes.size >= 2 || scale > 1.01f) {
                                            val nextScale = (scale * zoomChange).coerceIn(1f, 5f)
                                            scale = nextScale
                                            if (nextScale > 1.01f) {
                                                panOffset += panChange
                                                event.changes.forEach { it.consume() }
                                            } else {
                                                panOffset = Offset.Zero
                                                if (event.changes.size >= 2) {
                                                    event.changes.forEach { it.consume() }
                                                }
                                            }
                                        }
                                    } while (event.changes.any { it.pressed })
                                }
                            }
                            .graphicsLayer(
                                scaleX = scale,
                                scaleY = scale,
                                translationX = panOffset.x,
                                translationY = panOffset.y,
                            ),
                    )
                } else if (imageLoading) {
                    CircularProgressIndicator(color = Color.White, strokeWidth = 2.5.dp)
                } else {
                    Icon(Icons.Outlined.Photo, contentDescription = null, tint = Color.White.copy(alpha = 0.6f), modifier = Modifier.size(48.dp))
                }
            }
        }

        videoError?.let { failure ->
            val localized = failure.localize(context)
            Box(
                modifier = Modifier
                    .align(Alignment.BottomCenter)
                    .navigationBarsPadding()
                    .fillMaxWidth()
                    .padding(16.dp),
            ) {
                LanStashStatusBanner(
                    message = localized.message,
                    recovery = localized.recovery,
                    isError = true,
                )
            }
        }

        // 高对比度固定样式实况切换胶囊：静止态与播放态样式完全统一，纯黑背景清晰可见。
        if (photo.isLivePhoto) {
            AnimatedVisibility(
                visible = chromeVisible || playingLivePhoto,
                enter = fadeIn(),
                exit = fadeOut(),
                modifier = Modifier
                    .align(Alignment.BottomCenter)
                    .navigationBarsPadding()
                    .padding(bottom = 24.dp),
            ) {
                Surface(
                    shape = RoundedCornerShape(999.dp),
                    color = Color(0xFF1F242B).copy(alpha = 0.85f),
                    border = BorderStroke(1.dp, Color.White.copy(alpha = 0.35f)),
                ) {
                    Row(
                        modifier = Modifier
                            .clickable { playingLivePhoto = !playingLivePhoto }
                            .padding(horizontal = 16.dp, vertical = 9.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        if (videoResolving) {
                            CircularProgressIndicator(
                                modifier = Modifier.size(15.dp),
                                strokeWidth = 2.dp,
                                color = Color.White,
                            )
                        } else {
                            Icon(
                                imageVector = if (playingLivePhoto) Icons.Outlined.Stop else Icons.Outlined.MotionPhotosOn,
                                contentDescription = null,
                                tint = Color.White,
                                modifier = Modifier.size(18.dp),
                            )
                        }
                        Text(
                            text = stringResource(
                                if (playingLivePhoto) R.string.photos_stop_live else R.string.photos_play_live,
                            ),
                            color = Color.White,
                            style = MaterialTheme.typography.labelLarge,
                        )
                    }
                }
            }
        }
    }
}

@Composable
private fun PhotoInfoDialog(
    photo: PhotoItem,
    onRate: (Int) -> Unit,
    onSaveMetadata: (PhotoMetadataEditPayload) -> Unit,
    onDismiss: () -> Unit,
) {
    val context = LocalContext.current
    var description by remember(photo.unitId) { mutableStateOf(photo.description) }
    var rating by remember(photo.unitId) { mutableIntStateOf(photo.rating) }
    val initialEpochSeconds = remember(photo.unitId, photo.takenEpochSeconds) {
        photo.takenEpochSeconds.takeIf { it > 0L } ?: (System.currentTimeMillis() / 1000L)
    }
    var editedDateTime by remember(photo.unitId, photo.takenEpochSeconds) {
        mutableStateOf(epochSecondsToDateTimeParts(initialEpochSeconds))
    }
    var dateTimeEdited by remember(photo.unitId, photo.takenEpochSeconds) { mutableStateOf(false) }
    val resolvedEpochSeconds = remember(editedDateTime) { dateTimePartsToEpochSeconds(editedDateTime) }
    val dateTimeFormatter = remember { DateFormat.getDateTimeInstance(DateFormat.MEDIUM, DateFormat.SHORT) }
    val formattedTakenTime = remember(resolvedEpochSeconds) {
        dateTimeFormatter.format(Date(resolvedEpochSeconds * 1000L))
    }
    val mediaTypeLabel = when {
        photo.isVideo -> stringResource(R.string.photos_type_video)
        photo.isLivePhoto -> stringResource(R.string.photos_type_live)
        else -> stringResource(R.string.photos_type_photo)
    }
    Dialog(onDismissRequest = onDismiss) {
        Surface(
            modifier = Modifier.fillMaxWidth(),
            shape = RoundedCornerShape(20.dp),
            color = LanStashTheme.palette.surface,
            border = BorderStroke(1.dp, LanStashTheme.palette.separator),
        ) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .verticalScroll(rememberScrollState())
                    .padding(20.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                Text(text = stringResource(R.string.photos_info_title), style = MaterialTheme.typography.titleMedium)
                Text(text = photo.filename, style = MaterialTheme.typography.titleSmall)
                Text(
                    text = "$mediaTypeLabel · ${formatByteSize(photo.filesize)}",
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurface,
                )
                if (photo.width > 0 && photo.height > 0) {
                    Text(
                        text = stringResource(R.string.photos_info_resolution, photo.width, photo.height),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
                photo.durationMillis?.takeIf { it > 0L }?.let { millis ->
                    Text(
                        text = stringResource(R.string.photos_info_duration, formatDurationMs(millis.coerceAtLeast(1000L).toInt())),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
                photo.camera?.takeIf(String::isNotBlank)?.let { camera ->
                    Text(
                        text = stringResource(R.string.photos_info_camera, camera),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
                photo.lens?.takeIf(String::isNotBlank)?.let { lens ->
                    Text(
                        text = stringResource(R.string.photos_info_lens, lens),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
                if (photo.tags.isNotEmpty()) {
                    Text(
                        text = photo.tags.joinToString(" · "),
                        style = MaterialTheme.typography.bodySmall,
                        color = LanStashTheme.palette.accent,
                    )
                }
                LanStashCard(
                    modifier = Modifier.fillMaxWidth(),
                    contentPadding = PaddingValues(12.dp),
                ) {
                    Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                        Text(
                            text = stringResource(R.string.photos_taken_time_label),
                            style = MaterialTheme.typography.labelMedium,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                        Text(
                            text = formattedTakenTime,
                            style = MaterialTheme.typography.bodyMedium,
                        )
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            OutlinedButton(
                                onClick = {
                                    DatePickerDialog(
                                        context,
                                        { _, year, monthZeroBased, day ->
                                            editedDateTime = editedDateTime.copy(
                                                year = year,
                                                monthOneBased = monthZeroBased + 1,
                                                dayOfMonth = day,
                                            )
                                            dateTimeEdited = true
                                        },
                                        editedDateTime.year,
                                        editedDateTime.monthOneBased - 1,
                                        editedDateTime.dayOfMonth,
                                    ).show()
                                },
                                shape = RoundedCornerShape(10.dp),
                                contentPadding = PaddingValues(horizontal = 10.dp, vertical = 6.dp),
                                modifier = Modifier.weight(1f),
                            ) {
                                Icon(Icons.Outlined.CalendarToday, contentDescription = null, modifier = Modifier.size(15.dp))
                                Spacer(modifier = Modifier.size(4.dp))
                                Text(
                                    text = stringResource(R.string.photos_edit_date),
                                    style = MaterialTheme.typography.labelMedium,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis,
                                )
                            }
                            OutlinedButton(
                                onClick = {
                                    TimePickerDialog(
                                        context,
                                        { _, hour, minute ->
                                            editedDateTime = editedDateTime.copy(
                                                hourOfDay = hour,
                                                minute = minute,
                                                second = 0,
                                            )
                                            dateTimeEdited = true
                                        },
                                        editedDateTime.hourOfDay,
                                        editedDateTime.minute,
                                        android.text.format.DateFormat.is24HourFormat(context),
                                    ).show()
                                },
                                shape = RoundedCornerShape(10.dp),
                                contentPadding = PaddingValues(horizontal = 10.dp, vertical = 6.dp),
                                modifier = Modifier.weight(1f),
                            ) {
                                Icon(Icons.Outlined.Schedule, contentDescription = null, modifier = Modifier.size(15.dp))
                                Spacer(modifier = Modifier.size(4.dp))
                                Text(
                                    text = stringResource(R.string.photos_edit_time),
                                    style = MaterialTheme.typography.labelMedium,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis,
                                )
                            }
                        }
                    }
                }
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.Start,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    (1..5).forEach { star ->
                        IconButton(
                            onClick = {
                                rating = if (rating == star) 0 else star
                                onRate(rating)
                            },
                            modifier = Modifier.size(36.dp),
                        ) {
                            Icon(
                                imageVector = if (star <= rating) Icons.Outlined.Star else Icons.Outlined.StarBorder,
                                contentDescription = star.toString(),
                                tint = LanStashTheme.palette.accent,
                            )
                        }
                    }
                }
                LanStashDialogTextField(
                    value = description,
                    onValueChange = { description = it },
                    label = stringResource(R.string.photos_description_label),
                    singleLine = false,
                )
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.End,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    TextButton(onClick = onDismiss) {
                        Text(stringResource(R.string.action_cancel))
                    }
                    Spacer(modifier = Modifier.size(8.dp))
                    Button(
                        onClick = {
                            val payload = buildPhotoMetadataEditPayload(
                                original = photo,
                                editedDescription = description,
                                editedEpochSeconds = if (dateTimeEdited) resolvedEpochSeconds else null,
                            )
                            onSaveMetadata(payload)
                        },
                        shape = RoundedCornerShape(10.dp),
                    ) {
                        Text(stringResource(R.string.action_save))
                    }
                }
            }
        }
    }
}

private fun groupPhotosByDate(items: List<PhotoItem>): List<Pair<String, List<PhotoItem>>> {
    val formatter = DateFormat.getDateInstance(DateFormat.MEDIUM)
    val groups = LinkedHashMap<String, MutableList<PhotoItem>>()
    items.forEach { item ->
        val label = if (item.takenEpochSeconds > 0L) {
            formatter.format(Date(item.takenEpochSeconds * 1000L))
        } else {
            ""
        }
        groups.getOrPut(label) { mutableListOf() }.add(item)
    }
    return groups.entries.map { it.key to it.value }
}

@Composable
private fun PhotoBatchActionTile(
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

private suspend fun savePhotoToMediaStore(
    context: Context,
    repository: SynologyPhotosRepository,
    item: PhotoItem,
    onProgress: (Long, Long?) -> Unit,
) = withContext(Dispatchers.IO) {
    val resolver = context.applicationContext.contentResolver
    val isVideo = item.isVideo
    val collection = if (isVideo) {
        MediaStore.Video.Media.EXTERNAL_CONTENT_URI
    } else {
        MediaStore.Images.Media.EXTERNAL_CONTENT_URI
    }
    val relPath = if (isVideo) "${Environment.DIRECTORY_MOVIES}/LanStash" else "${Environment.DIRECTORY_PICTURES}/LanStash"
    val values = ContentValues().apply {
        put(MediaStore.MediaColumns.DISPLAY_NAME, item.filename)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            put(MediaStore.MediaColumns.RELATIVE_PATH, relPath)
            put(MediaStore.MediaColumns.IS_PENDING, 1)
        }
    }
    val uri = resolver.insert(collection, values) ?: error("Cannot create media entry")
    try {
        resolver.openOutputStream(uri)?.use { out ->
            repository.downloadOriginal(item, out, onProgress)
            out.flush()
        } ?: error("Cannot open output stream")
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            values.clear()
            values.put(MediaStore.MediaColumns.IS_PENDING, 0)
            resolver.update(uri, values, null, null)
        }
    } catch (e: Throwable) {
        runCatching { resolver.delete(uri, null, null) }
        throw e
    }
}

@Composable
private fun photosTabLabel(tab: PhotosTab): String = when (tab) {
    PhotosTab.TIMELINE -> stringResource(R.string.photos_tab_timeline)
    PhotosTab.FOLDERS -> stringResource(R.string.photos_tab_folders)
    PhotosTab.ALBUMS -> stringResource(R.string.photos_tab_albums)
    PhotosTab.PEOPLE -> stringResource(R.string.photos_tab_people)
    PhotosTab.CONCEPTS -> stringResource(R.string.photos_tab_concepts)
    PhotosTab.SHARING -> stringResource(R.string.photos_tab_sharing)
}
