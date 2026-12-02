package io.github.qwertyuiop1995.dsmnativeclient.feature.photos.ui

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectTransformGestures
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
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
import androidx.compose.material.icons.outlined.Add
import androidx.compose.material.icons.outlined.Close
import androidx.compose.material.icons.outlined.CloudUpload
import androidx.compose.material.icons.outlined.DeleteOutline
import androidx.compose.material.icons.outlined.Download
import androidx.compose.material.icons.outlined.Folder
import androidx.compose.material.icons.outlined.Photo
import androidx.compose.material.icons.outlined.PhotoAlbum
import androidx.compose.material.icons.outlined.PlayCircleOutline
import androidx.compose.material.icons.outlined.Refresh
import androidx.compose.material.icons.outlined.RotateRight
import androidx.compose.material.icons.outlined.Star
import androidx.compose.material.icons.outlined.StarBorder
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashCard
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDestructiveConfirmDialog
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashPillBadge
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashSearchBar
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashStateContainer
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.PageLoadState
import io.github.qwertyuiop1995.dsmnativeclient.core.model.MutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.model.WorkspaceSection
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTask
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTaskCenter
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTaskKind
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTaskStatus
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.feature.photos.data.SynologyPhotosRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.photos.model.*
import io.github.qwertyuiop1995.dsmnativeclient.localization.localize
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

@Composable
fun PhotosScreen(
    workspace: ConnectedWorkspace,
    taskCenter: WorkspaceTaskCenter,
    modifier: Modifier = Modifier,
) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val repository = remember(workspace.owner) { SynologyPhotosRepository(workspace) }

    if (!workspace.isModuleAllowed(WorkspaceSection.PHOTOS)) {
        LanStashStateContainer(
            state = PageLoadState.EMPTY,
            emptyTitle = stringResource(R.string.module_unavailable_title),
            emptyDescription = stringResource(R.string.module_unavailable_photos),
            modifier = modifier,
        ) {}
        return
    }

    var capabilitySummary by remember(workspace.owner) { mutableStateOf<PhotosCapabilitySummary?>(null) }
    var activeSpace by remember(workspace.owner) { mutableStateOf(PhotoSpace.PERSONAL) }
    var activeTab by remember(workspace.owner) { mutableStateOf(PhotosTab.TIMELINE) }
    var searchQuery by remember(workspace.owner) { mutableStateOf("") }
    var gridColumns by remember { mutableIntStateOf(3) }

    var items by remember(workspace.owner) { mutableStateOf<List<PhotoItem>>(emptyList()) }
    var folders by remember(workspace.owner) { mutableStateOf<List<PhotoFolder>>(emptyList()) }
    var albums by remember(workspace.owner) { mutableStateOf<List<PhotoAlbum>>(emptyList()) }
    var people by remember(workspace.owner) { mutableStateOf<List<PhotoPerson>>(emptyList()) }
    var requests by remember(workspace.owner) { mutableStateOf<List<PhotoRequestItem>>(emptyList()) }
    var selectedFolderId by remember(workspace.owner) { mutableStateOf<Int?>(null) }
    var selectedAlbumId by remember(workspace.owner) { mutableStateOf<Int?>(null) }

    var loading by remember(workspace.owner) { mutableStateOf(true) }
    var errorFailure by remember(workspace.owner) { mutableStateOf<DsmFailure?>(null) }
    var previewPhoto by remember { mutableStateOf<PhotoItem?>(null) }
    var deleteCandidate by remember { mutableStateOf<PhotoItem?>(null) }
    var showCreateAlbumDialog by remember { mutableStateOf(false) }
    var pendingSavePhoto by remember { mutableStateOf<PhotoItem?>(null) }

    fun loadCurrent() {
        scope.launch {
            loading = true
            errorFailure = null
            try {
                if (capabilitySummary == null) {
                    val summary = repository.probeAvailability()
                    capabilitySummary = summary
                    if (!summary.personalAvailable && summary.sharedAvailable) {
                        activeSpace = PhotoSpace.SHARED
                    }
                }
                when (activeTab) {
                    PhotosTab.TIMELINE -> items = repository.listItems(
                        space = activeSpace,
                        folderId = selectedFolderId,
                        albumId = selectedAlbumId,
                        keyword = searchQuery.takeIf { it.isNotBlank() },
                    )
                    PhotosTab.FOLDERS -> folders = repository.listFolders(activeSpace)
                    PhotosTab.ALBUMS -> albums = repository.listAlbums()
                    PhotosTab.PEOPLE -> people = repository.listPeople(activeSpace)
                    PhotosTab.SHARING -> requests = runCatching { repository.listPhotoRequests() }.getOrDefault(emptyList())
                }
            } catch (error: DsmFailure) {
                errorFailure = error
            } finally {
                loading = false
            }
        }
    }

    LaunchedEffect(workspace.owner, activeSpace, activeTab, selectedFolderId, selectedAlbumId) {
        loadCurrent()
    }

    val photoPicker = rememberLauncherForActivityResult(ActivityResultContracts.PickMultipleVisualMedia(20)) { uris ->
        if (uris.isEmpty()) return@rememberLauncherForActivityResult
        uris.forEach { uri ->
            scope.launch {
                val resolver = context.contentResolver
                val name = uri.lastPathSegment?.substringAfterLast('/')?.ifBlank { "photo.jpg" } ?: "photo.jpg"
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
                    targetFolderId = selectedFolderId,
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
        // 仅在同时具备个人与共享照片来源时展示简洁切换器，不常驻重复空间标签。
        val canSwitchSpace = capabilitySummary?.let { it.personalAvailable && it.sharedAvailable } == true
        if (canSwitchSpace) {
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 16.dp, vertical = 6.dp),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                FilterChip(
                    selected = activeSpace == PhotoSpace.PERSONAL,
                    onClick = { activeSpace = PhotoSpace.PERSONAL; selectedFolderId = null; selectedAlbumId = null },
                    label = { Text(stringResource(R.string.photos_my_photos)) },
                )
                FilterChip(
                    selected = activeSpace == PhotoSpace.SHARED,
                    onClick = { activeSpace = PhotoSpace.SHARED; selectedFolderId = null; selectedAlbumId = null },
                    label = { Text(stringResource(R.string.photos_shared_photos)) },
                )
            }
        }

        Row(
            modifier = Modifier
                .fillMaxWidth()
                .horizontalScroll(rememberScrollState())
                .padding(horizontal = 16.dp, vertical = 6.dp),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            PhotosTab.entries.forEach { tab ->
                FilterChip(
                    selected = activeTab == tab,
                    onClick = {
                        activeTab = tab
                        if (tab == PhotosTab.TIMELINE) {
                            selectedFolderId = null
                            selectedAlbumId = null
                        }
                    },
                    label = { Text(photosTabLabel(tab)) },
                )
            }
            OutlinedButton(
                onClick = { photoPicker.launch(PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageAndVideo)) },
                shape = RoundedCornerShape(10.dp),
            ) {
                Icon(Icons.Outlined.CloudUpload, contentDescription = null, modifier = Modifier.size(16.dp))
                Spacer(modifier = Modifier.size(4.dp))
                Text(stringResource(R.string.files_upload))
            }
            if (activeTab == PhotosTab.ALBUMS) {
                OutlinedButton(onClick = { showCreateAlbumDialog = true }, shape = RoundedCornerShape(10.dp)) {
                    Icon(Icons.Outlined.Add, contentDescription = null, modifier = Modifier.size(16.dp))
                    Text(stringResource(R.string.photos_new_album))
                }
            }
        }

        if (activeTab == PhotosTab.TIMELINE) {
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 16.dp, vertical = 4.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                LanStashSearchBar(
                    query = searchQuery,
                    onQueryChange = { searchQuery = it },
                    placeholder = stringResource(R.string.photos_search_hint),
                    onSubmit = { loadCurrent() },
                    modifier = Modifier.weight(1f),
                )
                IconButton(onClick = { gridColumns = if (gridColumns >= 4) 2 else gridColumns + 1 }) {
                    Text(text = "${gridColumns}×", style = MaterialTheme.typography.labelLarge)
                }
                IconButton(onClick = { loadCurrent() }) {
                    Icon(Icons.Outlined.Refresh, contentDescription = stringResource(R.string.action_refresh))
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
            activeTab == PhotosTab.SHARING && requests.isEmpty() -> PageLoadState.EMPTY
            else -> PageLoadState.CONTENT
        }

        LanStashStateContainer(
            state = pageState,
            modifier = Modifier.weight(1f),
            errorTitle = errorFailure?.localize(context)?.message ?: stringResource(R.string.state_error_title),
            errorDescription = errorFailure?.localize(context)?.recovery,
            onRetry = { loadCurrent() },
            onClearFilter = { searchQuery = ""; loadCurrent() },
        ) {
            when (activeTab) {
                PhotosTab.TIMELINE -> LazyVerticalGrid(
                    columns = GridCells.Fixed(gridColumns),
                    contentPadding = PaddingValues(horizontal = 12.dp, vertical = 8.dp),
                    horizontalArrangement = Arrangement.spacedBy(4.dp),
                    verticalArrangement = Arrangement.spacedBy(4.dp),
                ) {
                    items(items, key = { "${it.space.name}:${it.unitId}" }) { item ->
                        PhotoGridTile(
                            item = item,
                            repository = repository,
                            onClick = { previewPhoto = item },
                        )
                    }
                }
                PhotosTab.FOLDERS -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    items(folders, key = { it.id }) { folder ->
                        LanStashCard(
                            modifier = Modifier.fillMaxWidth(),
                            onClick = {
                                selectedFolderId = folder.id
                                selectedAlbumId = null
                                activeTab = PhotosTab.TIMELINE
                            },
                        ) {
                            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                                Icon(Icons.Outlined.Folder, contentDescription = null, tint = LanStashTheme.palette.folderIcon)
                                Text(text = folder.name, style = MaterialTheme.typography.titleSmall)
                            }
                        }
                    }
                }
                PhotosTab.ALBUMS -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    items(albums, key = { it.id }) { album ->
                        LanStashCard(
                            modifier = Modifier.fillMaxWidth(),
                            onClick = {
                                selectedAlbumId = album.id
                                selectedFolderId = null
                                activeTab = PhotosTab.TIMELINE
                            },
                        ) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                                    Icon(Icons.Outlined.PhotoAlbum, contentDescription = null, tint = LanStashTheme.palette.accent)
                                    Column {
                                        Text(text = album.name, style = MaterialTheme.typography.titleSmall)
                                        Text(
                                            text = stringResource(R.string.photos_item_count, album.itemCount),
                                            style = MaterialTheme.typography.bodySmall,
                                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                                        )
                                    }
                                }
                                if (album.shared) {
                                    LanStashPillBadge(label = stringResource(R.string.photos_shared_badge))
                                }
                            }
                        }
                    }
                }
                PhotosTab.PEOPLE -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    items(people, key = { it.id }) { person ->
                        LanStashCard(modifier = Modifier.fillMaxWidth()) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Text(
                                    text = person.name.ifBlank { stringResource(R.string.photos_unnamed_person) },
                                    style = MaterialTheme.typography.titleSmall,
                                )
                                Text(
                                    text = stringResource(R.string.photos_item_count, person.itemCount),
                                    style = MaterialTheme.typography.bodySmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                            }
                        }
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
    }

    previewPhoto?.let { photo ->
        PhotoLightboxDialog(
            photo = photo,
            repository = repository,
            onSaveOriginal = {
                pendingSavePhoto = photo
                saveOriginalLauncher.launch(photo.filename)
            },
            onRotate = {
                scope.launch {
                    val nextOrientation = when (photo.orientation) {
                        1 -> 6
                        6 -> 3
                        3 -> 8
                        else -> 1
                    }
                    repository.updateItemMetadata(photo, orientation = nextOrientation)
                    loadCurrent()
                }
            },
            onRate = { rating ->
                scope.launch {
                    repository.updateItemMetadata(photo, rating = rating)
                    loadCurrent()
                }
            },
            onDelete = {
                previewPhoto = null
                deleteCandidate = photo
            },
            onDismiss = { previewPhoto = null },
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
                    repository.deleteItems(target.space, listOf(target.id))
                    loadCurrent()
                }
            },
            onDismiss = { deleteCandidate = null },
        )
    }

    if (showCreateAlbumDialog) {
        var albumName by remember { mutableStateOf("") }
        AlertDialog(
            onDismissRequest = { showCreateAlbumDialog = false },
            containerColor = LanStashTheme.palette.surface,
            title = { Text(stringResource(R.string.photos_new_album)) },
            text = {
                OutlinedTextField(
                    value = albumName,
                    onValueChange = { albumName = it },
                    label = { Text(stringResource(R.string.photos_album_name)) },
                    singleLine = true,
                    shape = RoundedCornerShape(10.dp),
                )
            },
            confirmButton = {
                Button(onClick = {
                    showCreateAlbumDialog = false
                    scope.launch {
                        repository.createNormalAlbum(albumName.trim())
                        loadCurrent()
                    }
                }) { Text(stringResource(R.string.action_confirm)) }
            },
            dismissButton = { TextButton(onClick = { showCreateAlbumDialog = false }) { Text(stringResource(R.string.action_cancel)) } },
        )
    }
}

@Composable
private fun PhotoGridTile(
    item: PhotoItem,
    repository: SynologyPhotosRepository,
    onClick: () -> Unit,
) {
    var thumb by remember(item.unitId, item.cacheKey) { mutableStateOf<Bitmap?>(null) }
    LaunchedEffect(item.unitId, item.cacheKey) {
        thumb = runCatching {
            val bytes = repository.loadThumbnail(item, size = "m")
            withContext(Dispatchers.Default) { BitmapFactory.decodeByteArray(bytes, 0, bytes.size) }
        }.getOrNull()
    }
    Box(
        modifier = Modifier
            .aspectRatio(1f)
            .clip(RoundedCornerShape(8.dp))
            .background(LanStashTheme.palette.card)
            .clickable(onClick = onClick),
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
        if (item.isVideo || item.isLivePhoto) {
            Box(
                modifier = Modifier
                    .align(Alignment.BottomEnd)
                    .padding(6.dp)
                    .clip(RoundedCornerShape(6.dp))
                    .background(Color.Black.copy(alpha = 0.55f))
                    .padding(horizontal = 5.dp, vertical = 2.dp),
            ) {
                Icon(
                    imageVector = Icons.Outlined.PlayCircleOutline,
                    contentDescription = null,
                    tint = Color.White,
                    modifier = Modifier.size(16.dp),
                )
            }
        }
    }
}

@Composable
private fun PhotoLightboxDialog(
    photo: PhotoItem,
    repository: SynologyPhotosRepository,
    onSaveOriginal: () -> Unit,
    onRotate: () -> Unit,
    onRate: (Int) -> Unit,
    onDelete: () -> Unit,
    onDismiss: () -> Unit,
) {
    var image by remember(photo.unitId) { mutableStateOf<Bitmap?>(null) }
    var scale by remember { mutableFloatStateOf(1f) }
    var rating by remember(photo.unitId) { mutableIntStateOf(photo.rating) }

    LaunchedEffect(photo.unitId) {
        image = runCatching {
            val bytes = repository.loadThumbnail(photo, size = "xl")
            withContext(Dispatchers.Default) { BitmapFactory.decodeByteArray(bytes, 0, bytes.size) }
        }.getOrNull()
    }

    Dialog(onDismissRequest = onDismiss, properties = DialogProperties(usePlatformDefaultWidth = false)) {
        Surface(modifier = Modifier.fillMaxSize(), color = LanStashTheme.palette.previewCanvas) {
            Column(modifier = Modifier.fillMaxSize()) {
                Surface(color = LanStashTheme.palette.surface) {
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(horizontal = 8.dp, vertical = 8.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        IconButton(onClick = onDismiss) {
                            Icon(Icons.Outlined.Close, contentDescription = stringResource(R.string.action_close))
                        }
                        Text(
                            text = photo.filename,
                            style = MaterialTheme.typography.titleSmall,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                            modifier = Modifier.weight(1f),
                        )
                        IconButton(onClick = onRotate) {
                            Icon(Icons.Outlined.RotateRight, contentDescription = stringResource(R.string.photos_rotate))
                        }
                        IconButton(onClick = onSaveOriginal) {
                            Icon(Icons.Outlined.Download, contentDescription = stringResource(R.string.action_download))
                        }
                        IconButton(onClick = onDelete) {
                            Icon(Icons.Outlined.DeleteOutline, contentDescription = stringResource(R.string.action_delete), tint = MaterialTheme.colorScheme.error)
                        }
                    }
                }
                Box(modifier = Modifier.weight(1f).fillMaxWidth(), contentAlignment = Alignment.Center) {
                    if (image != null) {
                        Image(
                            bitmap = image!!.asImageBitmap(),
                            contentDescription = photo.filename,
                            modifier = Modifier
                                .fillMaxSize()
                                .pointerInput(Unit) {
                                    detectTransformGestures { _, _, zoom, _ -> scale = (scale * zoom).coerceIn(1f, 5f) }
                                }
                                .graphicsLayer(scaleX = scale, scaleY = scale),
                        )
                    } else {
                        Icon(Icons.Outlined.Photo, contentDescription = null, modifier = Modifier.size(48.dp))
                    }
                }
                Surface(color = LanStashTheme.palette.surface) {
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(horizontal = 16.dp, vertical = 10.dp),
                        horizontalArrangement = Arrangement.Center,
                    ) {
                        (1..5).forEach { star ->
                            IconButton(onClick = {
                                rating = if (rating == star) 0 else star
                                onRate(rating)
                            }) {
                                Icon(
                                    imageVector = if (star <= rating) Icons.Outlined.Star else Icons.Outlined.StarBorder,
                                    contentDescription = star.toString(),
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

@Composable
private fun photosTabLabel(tab: PhotosTab): String = when (tab) {
    PhotosTab.TIMELINE -> stringResource(R.string.photos_tab_timeline)
    PhotosTab.FOLDERS -> stringResource(R.string.photos_tab_folders)
    PhotosTab.ALBUMS -> stringResource(R.string.photos_tab_albums)
    PhotosTab.PEOPLE -> stringResource(R.string.photos_tab_people)
    PhotosTab.SHARING -> stringResource(R.string.photos_tab_sharing)
}
