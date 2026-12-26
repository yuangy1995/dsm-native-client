package io.github.qwertyuiop1995.dsmnativeclient.feature.nas.ui

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.net.Uri
import android.provider.OpenableColumns
import android.util.LruCache
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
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
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Check
import androidx.compose.material.icons.outlined.Close
import androidx.compose.material.icons.outlined.CloudDownload
import androidx.compose.material.icons.outlined.DeleteOutline
import androidx.compose.material.icons.outlined.ExpandMore
import androidx.compose.material.icons.outlined.Extension
import androidx.compose.material.icons.outlined.Inventory2
import androidx.compose.material.icons.outlined.PlayArrow
import androidx.compose.material.icons.outlined.Public
import androidx.compose.material.icons.outlined.Search
import androidx.compose.material.icons.outlined.StopCircle
import androidx.compose.material.icons.outlined.Storefront
import androidx.compose.material.icons.outlined.SystemUpdateAlt
import androidx.compose.material.icons.outlined.UploadFile
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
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
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashCard
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDestructiveConfirmDialog
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDropdownItem
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDropdownMenu
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashModalDialog
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashPillBadge
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashSearchBar
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashStateContainer
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.PageLoadState
import io.github.qwertyuiop1995.dsmnativeclient.core.model.MutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTaskCenter
import io.github.qwertyuiop1995.dsmnativeclient.core.ui.LocalTabActive
import io.github.qwertyuiop1995.dsmnativeclient.core.ui.resolveDisplayFilename
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.ui.formatByteSize
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data.NasAdminRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data.NasPackageCatalogItem
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data.NasPackageCatalogSnapshot
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data.NasPackageItem
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data.PackageInstallPhase
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data.PackageOpProgress
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data.PackageOperationManager
import io.github.qwertyuiop1995.dsmnativeclient.localization.localize
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import kotlinx.coroutines.withContext

private enum class PackageSubTab { INSTALLED, UPDATES, STORE, COMMUNITY, SOURCES }

private data class PendingSpkUpload(
    val uri: Uri,
    val filename: String,
    val sizeBytes: Long,
)

private fun resolveUriFileSize(context: Context, uri: Uri): Long {
    val resolver = context.contentResolver
    val fdLength = runCatching {
        resolver.openAssetFileDescriptor(uri, "r")?.use { it.length }
    }.getOrNull()?.takeIf { it > 0L }
    if (fdLength != null) return fdLength
    return runCatching {
        resolver.query(uri, arrayOf(OpenableColumns.SIZE), null, null, null)?.use { cursor ->
            if (cursor.moveToFirst()) {
                val idx = cursor.getColumnIndex(OpenableColumns.SIZE)
                if (idx >= 0 && !cursor.isNull(idx)) cursor.getLong(idx) else -1L
            } else {
                -1L
            }
        }
    }.getOrNull()?.takeIf { it > 0L } ?: -1L
}

private val PkgHealthyBg = Color(0xFF1E8E4E).copy(alpha = 0.16f)
private val PkgHealthyText = Color(0xFF1F7A44)
private val PkgUpdateBg = Color(0xFF0A84FF).copy(alpha = 0.16f)
private val PkgUpdateText = Color(0xFF0A66C2)

@Composable
internal fun NasPackagesTab(
    ownerKey: String,
    workspace: ConnectedWorkspace,
    packages: List<NasPackageItem>,
    catalog: NasPackageCatalogSnapshot?,
    catalogLoading: Boolean,
    repository: NasAdminRepository,
    taskCenter: WorkspaceTaskCenter? = null,
    onRequestCatalog: () -> Unit,
    onRefreshAll: () -> Unit,
    onBanner: (message: String, isError: Boolean) -> Unit,
    modifier: Modifier = Modifier,
) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val completedLabel = stringResource(R.string.action_completed)
    val notCompletedLabel = stringResource(R.string.operation_not_completed)
    val unconfirmedLabel = stringResource(R.string.common_mutation_unconfirmed)
    val invalidSpkFileLabel = stringResource(R.string.pkg_manual_invalid_file)
    val invalidSpkSizeLabel = stringResource(R.string.pkg_manual_invalid_size)

    val allPackageOps by PackageOperationManager.operations.collectAsState()
    val profileOps = remember(allPackageOps, workspace.profile.id) {
        allPackageOps.values
            .filter { it.profileId == workspace.profile.id }
            .sortedByDescending { it.updatedAtMillis }
    }
    val opsByPkgId = remember(profileOps) { profileOps.associateBy { it.packageId } }

    var subTab by rememberSaveable(ownerKey) { mutableStateOf(PackageSubTab.INSTALLED) }
    var showSubTabMenu by remember { mutableStateOf(false) }
    var showSearchBar by rememberSaveable(ownerKey) { mutableStateOf(false) }
    var searchQuery by rememberSaveable(ownerKey) { mutableStateOf("") }
    var busyPkgId by remember(ownerKey) { mutableStateOf<String?>(null) }
    var selectedInstalled by remember { mutableStateOf<NasPackageItem?>(null) }
    var selectedCatalog by remember { mutableStateOf<NasPackageCatalogItem?>(null) }
    var uninstallCandidate by remember { mutableStateOf<NasPackageItem?>(null) }
    var installCandidate by remember { mutableStateOf<NasPackageCatalogItem?>(null) }
    var spkCandidate by remember { mutableStateOf<PendingSpkUpload?>(null) }
    var activeSpkUpload by remember(ownerKey) { mutableStateOf<PendingSpkUpload?>(null) }
    val spkUploadGuard = remember(ownerKey) { ExclusiveSubmissionGuard() }

    val spkPicker = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri == null) return@rememberLauncherForActivityResult
        val filename = resolveDisplayFilename(context, uri, fallback = "")
        val sizeBytes = resolveUriFileSize(context, uri)
        when (validateSpkFileSelection(filename, sizeBytes)) {
            SpkValidationError.INVALID_EXTENSION -> onBanner(invalidSpkFileLabel, true)
            SpkValidationError.INVALID_SIZE -> onBanner(invalidSpkSizeLabel, true)
            null -> spkCandidate = PendingSpkUpload(uri = uri, filename = filename, sizeBytes = sizeBytes)
        }
    }

    val iconCache = remember(ownerKey) { LruCache<String, Bitmap>(128) }
    val iconSemaphore = remember(ownerKey) { Semaphore(4) }

    LaunchedEffect(ownerKey) {
        if (catalog == null && !catalogLoading) {
            onRequestCatalog()
        }
    }

    val catalogById = remember(catalog) { catalog?.items.orEmpty().associateBy { it.id } }
    val installedById = remember(packages) { packages.associateBy { it.id } }
    val updatableCatalogItems = remember(packages, catalog) {
        val fromCatalog = catalog?.items.orEmpty().filter { it.isUpdateAvailable }
        val ids = fromCatalog.map { it.id }.toSet()
        val fromInstalled = packages
            .filter { it.isUpgradeAvailable && it.id !in ids }
            .map { pkg ->
                NasPackageCatalogItem(
                    id = pkg.id,
                    name = pkg.name,
                    version = pkg.upgradeVersion ?: pkg.version,
                    description = pkg.description,
                    isOfficial = pkg.upgradeIsOfficial,
                    isBeta = pkg.upgradeIsBeta,
                    sizeBytes = pkg.upgradeSizeBytes,
                    installedVersion = pkg.version,
                    isUpdateAvailable = true,
                    isQuickInstall = pkg.upgradeIsQuick,
                    link = pkg.upgradeLink,
                    md5 = pkg.upgradeMd5,
                    installTypeInt = pkg.upgradeTypeInt,
                )
            }
        (fromCatalog + fromInstalled).sortedBy { it.name.lowercase() }
    }
    val updateCount = updatableCatalogItems.size

    fun reportResult(result: MutationResult<Unit>, refresh: Boolean = true) {
        when (result) {
            is MutationResult.ConfirmedSuccess -> onBanner(completedLabel, false)
            is MutationResult.ConfirmedFailure -> onBanner(result.failure.localize(context).message, true)
            is MutationResult.PermissionDenied -> onBanner(result.failure.localize(context).message, true)
            is MutationResult.Unsupported -> onBanner(result.failure.localize(context).message, true)
            else -> onBanner(notCompletedLabel, true)
        }
        if (refresh) onRefreshAll()
    }

    fun triggerControl(pkg: NasPackageItem) {
        scope.launch {
            busyPkgId = pkg.id
            val res = repository.controlPackage(pkg.id, start = !pkg.isRunning, dsmApps = pkg.dsmApps)
            busyPkgId = null
            selectedInstalled = null
            reportResult(res)
        }
    }

    fun triggerInstallOrUpgrade(entry: NasPackageCatalogItem) {
        selectedCatalog = null
        selectedInstalled = null
        PackageOperationManager.startInstallOrUpgrade(
            context = context,
            workspace = workspace,
            entry = entry,
            taskCenter = taskCenter,
        )
    }

    val isTabActive = LocalTabActive.current
    BackHandler(enabled = isTabActive && (showSearchBar || searchQuery.isNotBlank())) {
        showSearchBar = false
        searchQuery = ""
    }

    val installedLabel = stringResource(R.string.pkg_tab_installed, packages.size)
    val updatesLabel = if (updateCount > 0) {
        stringResource(R.string.pkg_tab_updates_count, updateCount)
    } else {
        stringResource(R.string.pkg_tab_updates)
    }
    val officialStoreLabel = stringResource(R.string.pkg_tab_official_store)
    val communityStoreLabel = stringResource(R.string.pkg_tab_community_store)
    val sourcesLabel = stringResource(R.string.pkg_tab_sources)
    val subTabLabel: (PackageSubTab) -> String = { tab ->
        when (tab) {
            PackageSubTab.INSTALLED -> installedLabel
            PackageSubTab.UPDATES -> updatesLabel
            PackageSubTab.STORE -> officialStoreLabel
            PackageSubTab.COMMUNITY -> communityStoreLabel
            PackageSubTab.SOURCES -> sourcesLabel
        }
    }
    val subTabIcon = { tab: PackageSubTab ->
        when (tab) {
            PackageSubTab.INSTALLED -> Icons.Outlined.Inventory2
            PackageSubTab.UPDATES -> Icons.Outlined.SystemUpdateAlt
            PackageSubTab.STORE -> Icons.Outlined.Storefront
            PackageSubTab.COMMUNITY -> Icons.Outlined.Extension
            PackageSubTab.SOURCES -> Icons.Outlined.Public
        }
    }

    Column(modifier = modifier.fillMaxSize()) {
        // 紧凑二级工具栏：左侧下拉选择套件分类，右侧放大镜按需展开搜索栏。
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 16.dp, vertical = 6.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.SpaceBetween,
        ) {
            Box(modifier = Modifier.weight(1f, fill = false)) {
                Surface(
                    shape = RoundedCornerShape(10.dp),
                    color = LanStashTheme.palette.glassTint,
                    modifier = Modifier
                        .clip(RoundedCornerShape(10.dp))
                        .clickable { showSubTabMenu = true },
                ) {
                    Row(
                        modifier = Modifier.padding(horizontal = 12.dp, vertical = 7.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        Icon(
                            imageVector = subTabIcon(subTab),
                            contentDescription = null,
                            tint = LanStashTheme.palette.accent,
                            modifier = Modifier.size(16.dp),
                        )
                        Text(
                            text = subTabLabel(subTab),
                            style = MaterialTheme.typography.labelLarge,
                            color = MaterialTheme.colorScheme.onSurface,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                            modifier = Modifier.weight(1f, fill = false),
                        )
                        if (subTab != PackageSubTab.UPDATES && updateCount > 0) {
                            LanStashPillBadge(
                                label = updateCount.toString(),
                                color = PkgUpdateBg,
                                textColor = PkgUpdateText,
                            )
                        }
                        Icon(
                            imageVector = Icons.Outlined.ExpandMore,
                            contentDescription = null,
                            tint = MaterialTheme.colorScheme.onSurfaceVariant,
                            modifier = Modifier.size(16.dp),
                        )
                    }
                }
                LanStashDropdownMenu(expanded = showSubTabMenu, onDismissRequest = { showSubTabMenu = false }) {
                    PackageSubTab.entries.forEach { tab ->
                        LanStashDropdownItem(
                            text = subTabLabel(tab),
                            icon = subTabIcon(tab),
                            selected = subTab == tab,
                            onClick = {
                                subTab = tab
                                showSubTabMenu = false
                                if (tab == PackageSubTab.SOURCES) {
                                    showSearchBar = false
                                    searchQuery = ""
                                }
                            },
                        )
                    }
                }
            }

            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                Surface(
                    shape = RoundedCornerShape(10.dp),
                    color = LanStashTheme.palette.glassTint,
                    modifier = Modifier
                        .clip(RoundedCornerShape(10.dp))
                        .clickable(enabled = activeSpkUpload == null) {
                            spkPicker.launch(arrayOf("*/*"))
                        },
                ) {
                    Row(
                        modifier = Modifier.padding(horizontal = 10.dp, vertical = 7.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(5.dp),
                    ) {
                        Icon(
                            imageVector = Icons.Outlined.UploadFile,
                            contentDescription = null,
                            tint = if (activeSpkUpload == null) {
                                LanStashTheme.palette.accent
                            } else {
                                MaterialTheme.colorScheme.onSurfaceVariant
                            },
                            modifier = Modifier.size(16.dp),
                        )
                        Text(
                            text = stringResource(R.string.pkg_manual_install),
                            style = MaterialTheme.typography.labelLarge,
                            color = if (activeSpkUpload == null) {
                                MaterialTheme.colorScheme.onSurface
                            } else {
                                MaterialTheme.colorScheme.onSurfaceVariant
                            },
                            maxLines = 1,
                        )
                    }
                }
                if (subTab != PackageSubTab.SOURCES) {
                    IconButton(
                        onClick = {
                            if (showSearchBar || searchQuery.isNotBlank()) {
                                showSearchBar = false
                                searchQuery = ""
                            } else {
                                showSearchBar = true
                            }
                        },
                        modifier = Modifier.size(36.dp),
                    ) {
                        Icon(
                            imageVector = Icons.Outlined.Search,
                            contentDescription = stringResource(R.string.pkg_search_hint),
                            tint = if (showSearchBar || searchQuery.isNotBlank()) {
                                LanStashTheme.palette.accent
                            } else {
                                MaterialTheme.colorScheme.onSurface
                            },
                            modifier = Modifier.size(20.dp),
                        )
                    }
                }
            }
        }

        if (subTab != PackageSubTab.SOURCES && (showSearchBar || searchQuery.isNotBlank())) {
            LanStashSearchBar(
                query = searchQuery,
                onQueryChange = { searchQuery = it },
                placeholder = stringResource(R.string.pkg_search_hint),
                onSubmit = {},
                modifier = Modifier.padding(horizontal = 16.dp, vertical = 4.dp),
            )
        }

        activeSpkUpload?.let { uploading ->
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 16.dp, vertical = 4.dp),
            ) {
                LanStashCard(
                    modifier = Modifier.fillMaxWidth(),
                    contentPadding = PaddingValues(horizontal = 12.dp, vertical = 10.dp),
                ) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                            Text(
                                text = uploading.filename,
                                style = MaterialTheme.typography.titleSmall,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                            )
                            Text(
                                text = "${stringResource(R.string.pkg_manual_uploading)} · ${formatByteSize(uploading.sizeBytes)}",
                                style = MaterialTheme.typography.bodySmall,
                                color = LanStashTheme.palette.accent,
                            )
                        }
                    }
                    Spacer(modifier = Modifier.height(6.dp))
                    LinearProgressIndicator(
                        modifier = Modifier
                            .fillMaxWidth()
                            .height(5.dp)
                            .clip(RoundedCornerShape(3.dp)),
                        color = LanStashTheme.palette.accent,
                        trackColor = LanStashTheme.palette.glassTint,
                    )
                }
            }
        }

        // 后台持续执行的套件升级/安装进度卡片（切页后仍完整保留状态与实时进度）
        if (profileOps.isNotEmpty()) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 16.dp, vertical = 4.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                profileOps.forEach { op ->
                    PackageOpBannerCard(
                        op = op,
                        onDismiss = {
                            PackageOperationManager.dismissResult(workspace.profile.id, op.packageId)
                        },
                    )
                }
            }
        }

        val query = searchQuery.trim()
        val filteredInstalled = remember(packages, query) {
            if (query.isEmpty()) {
                packages
            } else {
                packages.filter { it.name.contains(query, ignoreCase = true) || it.description.contains(query, ignoreCase = true) }
            }
        }
        val filteredUpdates = remember(updatableCatalogItems, query) {
            if (query.isEmpty()) {
                updatableCatalogItems
            } else {
                updatableCatalogItems.filter { it.name.contains(query, ignoreCase = true) }
            }
        }
        val filteredOfficial = remember(catalog, query) {
            val list = catalog?.items.orEmpty().filter { it.isOfficial }
            if (query.isEmpty()) list else list.filter { it.name.contains(query, ignoreCase = true) || it.description.contains(query, ignoreCase = true) }
        }
        val filteredCommunity = remember(catalog, query) {
            val list = catalog?.items.orEmpty().filter { !it.isOfficial }
            if (query.isEmpty()) list else list.filter { it.name.contains(query, ignoreCase = true) || it.description.contains(query, ignoreCase = true) }
        }

        val subPageState = when {
            subTab != PackageSubTab.INSTALLED && catalogLoading && catalog == null -> PageLoadState.LOADING
            subTab == PackageSubTab.INSTALLED && filteredInstalled.isEmpty() -> if (query.isNotEmpty()) PageLoadState.FILTERED_EMPTY else PageLoadState.EMPTY
            subTab == PackageSubTab.UPDATES && filteredUpdates.isEmpty() -> PageLoadState.EMPTY
            subTab == PackageSubTab.STORE && filteredOfficial.isEmpty() -> if (query.isNotEmpty()) PageLoadState.FILTERED_EMPTY else PageLoadState.EMPTY
            subTab == PackageSubTab.COMMUNITY && filteredCommunity.isEmpty() -> if (query.isNotEmpty()) PageLoadState.FILTERED_EMPTY else PageLoadState.EMPTY
            subTab == PackageSubTab.SOURCES && catalog?.feeds.orEmpty().isEmpty() -> PageLoadState.EMPTY
            else -> PageLoadState.CONTENT
        }

        LanStashStateContainer(
            state = subPageState,
            modifier = Modifier.weight(1f),
            emptyIcon = if (subTab == PackageSubTab.SOURCES) Icons.Outlined.Public else Icons.Outlined.Extension,
            emptyTitle = when (subTab) {
                PackageSubTab.UPDATES -> stringResource(R.string.pkg_no_updates_title)
                PackageSubTab.COMMUNITY -> stringResource(R.string.pkg_no_community_title)
                PackageSubTab.SOURCES -> stringResource(R.string.pkg_no_sources_title)
                else -> stringResource(R.string.state_empty_title)
            },
            emptyDescription = when (subTab) {
                PackageSubTab.UPDATES -> stringResource(R.string.pkg_no_updates_desc)
                PackageSubTab.COMMUNITY -> stringResource(R.string.pkg_no_community_desc)
                PackageSubTab.SOURCES -> stringResource(R.string.pkg_no_sources_desc)
                else -> stringResource(R.string.state_empty_description)
            },
            onRetry = onRequestCatalog,
            onClearFilter = { searchQuery = "" },
        ) {
            when (subTab) {
                PackageSubTab.INSTALLED -> LazyColumn(
                    contentPadding = PaddingValues(horizontal = 16.dp, vertical = 8.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    items(filteredInstalled, key = { it.id }) { pkg ->
                        val activeOp = opsByPkgId[pkg.id]?.takeIf { it.isActive }
                        val isBusy = busyPkgId == pkg.id
                        val upgradeEntry = catalogById[pkg.id]?.takeIf { it.isUpdateAvailable }
                        val hasUpdate = pkg.isUpgradeAvailable || upgradeEntry != null
                        val statusLabel = when (pkg.status.lowercase()) {
                            "running", "active" -> stringResource(R.string.status_running)
                            "stop", "stopped", "inactive" -> stringResource(R.string.status_stopped)
                            "starting" -> stringResource(R.string.status_starting)
                            "stopping" -> stringResource(R.string.status_stopping)
                            else -> pkg.status.ifBlank { stringResource(R.string.status_stopped) }
                        }
                        LanStashCard(
                            modifier = Modifier.fillMaxWidth(),
                            contentPadding = PaddingValues(horizontal = 12.dp, vertical = 10.dp),
                            onClick = { selectedInstalled = pkg },
                        ) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(12.dp),
                            ) {
                                PackageLogoAvatar(
                                    packageId = pkg.id,
                                    version = pkg.version,
                                    name = pkg.name,
                                    repository = repository,
                                    iconCache = iconCache,
                                    semaphore = iconSemaphore,
                                    size = 42.dp,
                                )
                                Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(3.dp)) {
                                    Row(
                                        verticalAlignment = Alignment.CenterVertically,
                                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                                    ) {
                                        Text(
                                            text = pkg.name,
                                            style = MaterialTheme.typography.titleSmall,
                                            maxLines = 1,
                                            overflow = TextOverflow.Ellipsis,
                                            modifier = Modifier.weight(1f, fill = false),
                                        )
                                        if (activeOp != null) {
                                            LanStashPillBadge(
                                                label = packageOpShortBadge(activeOp),
                                                color = PkgUpdateBg,
                                                textColor = PkgUpdateText,
                                            )
                                        } else {
                                            LanStashPillBadge(
                                                label = statusLabel,
                                                color = if (pkg.isRunning) PkgHealthyBg else LanStashTheme.palette.glassTint,
                                                textColor = if (pkg.isRunning) PkgHealthyText else MaterialTheme.colorScheme.onSurfaceVariant,
                                            )
                                            if (hasUpdate) {
                                                LanStashPillBadge(
                                                    label = stringResource(R.string.pkg_update_badge),
                                                    color = PkgUpdateBg,
                                                    textColor = PkgUpdateText,
                                                )
                                            }
                                        }
                                    }
                                    Text(
                                        text = if (activeOp != null) {
                                            packageOpPhaseLabel(activeOp)
                                        } else {
                                            pkg.version
                                        },
                                        style = MaterialTheme.typography.bodySmall,
                                        color = if (activeOp != null) LanStashTheme.palette.accent else MaterialTheme.colorScheme.onSurfaceVariant,
                                        maxLines = 1,
                                    )
                                }
                                if (activeOp != null) {
                                    CircularProgressIndicator(
                                        modifier = Modifier.padding(horizontal = 10.dp).size(18.dp),
                                        strokeWidth = 2.dp,
                                        color = LanStashTheme.palette.accent,
                                    )
                                } else if (isBusy) {
                                    CircularProgressIndicator(
                                        modifier = Modifier.padding(horizontal = 10.dp).size(20.dp),
                                        strokeWidth = 2.dp,
                                        color = LanStashTheme.palette.accent,
                                    )
                                } else if (pkg.startable) {
                                    IconButton(
                                        enabled = busyPkgId == null,
                                        onClick = { triggerControl(pkg) },
                                    ) {
                                        Icon(
                                            imageVector = if (pkg.isRunning) Icons.Outlined.StopCircle else Icons.Outlined.PlayArrow,
                                            contentDescription = stringResource(if (pkg.isRunning) R.string.action_stop else R.string.action_start),
                                            tint = if (pkg.isRunning) MaterialTheme.colorScheme.error else LanStashTheme.palette.accent,
                                        )
                                    }
                                }
                            }
                            if (activeOp != null) {
                                Spacer(modifier = Modifier.height(8.dp))
                                PackageOpProgressBar(op = activeOp)
                            }
                        }
                    }
                }

                PackageSubTab.UPDATES,
                PackageSubTab.STORE,
                PackageSubTab.COMMUNITY -> {
                    val list = when (subTab) {
                        PackageSubTab.UPDATES -> filteredUpdates
                        PackageSubTab.STORE -> filteredOfficial
                        else -> filteredCommunity
                    }
                    LazyColumn(
                        contentPadding = PaddingValues(horizontal = 16.dp, vertical = 8.dp),
                        verticalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        items(list, key = { "${it.id}_${it.isOfficial}" }) { entry ->
                            val activeOp = opsByPkgId[entry.id]?.takeIf { it.isActive }
                            val isBusy = busyPkgId == entry.id
                            LanStashCard(
                                modifier = Modifier.fillMaxWidth(),
                                contentPadding = PaddingValues(horizontal = 12.dp, vertical = 10.dp),
                                onClick = { selectedCatalog = entry },
                            ) {
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    verticalAlignment = Alignment.CenterVertically,
                                    horizontalArrangement = Arrangement.spacedBy(12.dp),
                                ) {
                                    PackageLogoAvatar(
                                        packageId = entry.id,
                                        version = entry.installedVersion ?: entry.version,
                                        name = entry.name,
                                        repository = repository,
                                        iconCache = iconCache,
                                        semaphore = iconSemaphore,
                                        size = 42.dp,
                                    )
                                    Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(3.dp)) {
                                        Row(
                                            verticalAlignment = Alignment.CenterVertically,
                                            horizontalArrangement = Arrangement.spacedBy(6.dp),
                                        ) {
                                            Text(
                                                text = entry.name,
                                                style = MaterialTheme.typography.titleSmall,
                                                maxLines = 1,
                                                overflow = TextOverflow.Ellipsis,
                                                modifier = Modifier.weight(1f, fill = false),
                                            )
                                            if (!entry.isOfficial) {
                                                LanStashPillBadge(label = stringResource(R.string.pkg_source_third_party))
                                            }
                                        }
                                        val meta = buildList {
                                            if (entry.isUpdateAvailable && !entry.installedVersion.isNullOrBlank()) {
                                                add("${entry.installedVersion} → ${entry.version}")
                                            } else if (entry.version.isNotBlank()) {
                                                add(entry.version)
                                            }
                                            entry.sizeBytes?.takeIf { it > 0 }?.let { add(formatByteSize(it)) }
                                        }.joinToString(" · ")
                                        if (meta.isNotBlank()) {
                                            Text(
                                                text = meta,
                                                style = MaterialTheme.typography.bodySmall,
                                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                                maxLines = 1,
                                            )
                                        }
                                        if (activeOp != null) {
                                            Text(
                                                text = packageOpPhaseLabel(activeOp),
                                                style = MaterialTheme.typography.bodySmall,
                                                color = LanStashTheme.palette.accent,
                                                maxLines = 1,
                                            )
                                        } else if (entry.description.isNotBlank()) {
                                            Text(
                                                text = entry.description,
                                                style = MaterialTheme.typography.bodySmall,
                                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                                maxLines = 1,
                                                overflow = TextOverflow.Ellipsis,
                                            )
                                        }
                                    }
                                    if (activeOp != null) {
                                        LanStashPillBadge(
                                            label = packageOpShortBadge(activeOp),
                                            color = PkgUpdateBg,
                                            textColor = PkgUpdateText,
                                        )
                                    } else if (isBusy) {
                                        CircularProgressIndicator(
                                            modifier = Modifier.padding(horizontal = 10.dp).size(20.dp),
                                            strokeWidth = 2.dp,
                                            color = LanStashTheme.palette.accent,
                                        )
                                    } else if (entry.isUpdateAvailable) {
                                        Button(
                                            enabled = busyPkgId == null,
                                            onClick = { installCandidate = entry },
                                            shape = RoundedCornerShape(10.dp),
                                            contentPadding = PaddingValues(horizontal = 12.dp, vertical = 6.dp),
                                        ) {
                                            Text(stringResource(R.string.pkg_action_upgrade))
                                        }
                                    } else if (!entry.isInstalled) {
                                        OutlinedButton(
                                            enabled = busyPkgId == null,
                                            onClick = { installCandidate = entry },
                                            shape = RoundedCornerShape(10.dp),
                                            contentPadding = PaddingValues(horizontal = 12.dp, vertical = 6.dp),
                                        ) {
                                            Text(stringResource(R.string.pkg_action_install))
                                        }
                                    } else {
                                        LanStashPillBadge(
                                            label = stringResource(R.string.pkg_status_installed),
                                            color = PkgHealthyBg,
                                            textColor = PkgHealthyText,
                                        )
                                    }
                                }
                                if (activeOp != null) {
                                    Spacer(modifier = Modifier.height(8.dp))
                                    PackageOpProgressBar(op = activeOp)
                                }
                            }
                        }
                    }
                }

                PackageSubTab.SOURCES -> LazyColumn(
                    contentPadding = PaddingValues(horizontal = 16.dp, vertical = 8.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    items(catalog?.feeds.orEmpty(), key = { it.url }) { feed ->
                        LanStashCard(
                            modifier = Modifier.fillMaxWidth(),
                            contentPadding = PaddingValues(horizontal = 14.dp, vertical = 12.dp),
                            onClick = { subTab = PackageSubTab.COMMUNITY },
                        ) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(12.dp),
                            ) {
                                Box(
                                    modifier = Modifier
                                        .size(38.dp)
                                        .clip(RoundedCornerShape(10.dp))
                                        .background(LanStashTheme.palette.glassTint),
                                    contentAlignment = Alignment.Center,
                                ) {
                                    Icon(Icons.Outlined.Public, contentDescription = null, tint = LanStashTheme.palette.accent)
                                }
                                Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                                    Text(text = feed.name, style = MaterialTheme.typography.titleSmall)
                                    Text(
                                        text = feed.url,
                                        style = MaterialTheme.typography.bodySmall,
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

    // 已安装套件详情弹窗
    selectedInstalled?.let { pkg ->
        val catalogMatch = catalogById[pkg.id]
        val upgradeEntry = catalogMatch?.takeIf { it.isUpdateAvailable } ?: pkg.takeIf { it.isUpgradeAvailable }?.let {
            NasPackageCatalogItem(
                id = it.id,
                name = it.name,
                version = it.upgradeVersion ?: it.version,
                description = it.description,
                isOfficial = it.upgradeIsOfficial,
                isBeta = it.upgradeIsBeta,
                sizeBytes = it.upgradeSizeBytes,
                installedVersion = it.version,
                isUpdateAvailable = true,
                isQuickInstall = it.upgradeIsQuick,
                link = it.upgradeLink,
                md5 = it.upgradeMd5,
                installTypeInt = it.upgradeTypeInt,
            )
        }
        LanStashModalDialog(
            onDismiss = { selectedInstalled = null },
            title = pkg.name,
            subtitle = stringResource(R.string.pkg_detail_version, pkg.version),
            headerLeading = {
                PackageLogoAvatar(
                    packageId = pkg.id,
                    version = pkg.version,
                    name = pkg.name,
                    repository = repository,
                    iconCache = iconCache,
                    semaphore = iconSemaphore,
                    size = 44.dp,
                )
            },
        ) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                catalogMatch?.publisher?.takeIf(String::isNotBlank)?.let { pub ->
                    Text(
                        text = stringResource(R.string.pkg_detail_publisher, pub),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
                if (pkg.description.isNotBlank()) {
                    HorizontalDivider(color = LanStashTheme.palette.separator.copy(alpha = 0.6f))
                    Text(
                        text = pkg.description,
                        style = MaterialTheme.typography.bodyMedium,
                        color = MaterialTheme.colorScheme.onSurface,
                    )
                }
                val detailOp = opsByPkgId[pkg.id]?.takeIf { it.isActive }
                if (detailOp != null) {
                    PackageOpBannerCard(
                        op = detailOp,
                        onDismiss = {},
                    )
                }
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    if (upgradeEntry != null && detailOp == null) {
                        Button(
                            enabled = busyPkgId == null,
                            onClick = {
                                selectedInstalled = null
                                installCandidate = upgradeEntry
                            },
                            shape = RoundedCornerShape(10.dp),
                            modifier = Modifier.weight(1f),
                        ) {
                            Icon(Icons.Outlined.SystemUpdateAlt, contentDescription = null, modifier = Modifier.size(18.dp))
                            Spacer(modifier = Modifier.size(6.dp))
                            Text(stringResource(R.string.pkg_action_upgrade))
                        }
                    }
                    if (pkg.startable && detailOp == null) {
                        OutlinedButton(
                            enabled = busyPkgId == null,
                            onClick = { triggerControl(pkg) },
                            shape = RoundedCornerShape(10.dp),
                            modifier = Modifier.weight(1f),
                        ) {
                            Icon(
                                imageVector = if (pkg.isRunning) Icons.Outlined.StopCircle else Icons.Outlined.PlayArrow,
                                contentDescription = null,
                                modifier = Modifier.size(18.dp),
                            )
                            Spacer(modifier = Modifier.size(6.dp))
                            Text(stringResource(if (pkg.isRunning) R.string.action_stop else R.string.action_start))
                        }
                    }
                    if (pkg.canUninstall && detailOp == null) {
                        OutlinedButton(
                            enabled = busyPkgId == null,
                            onClick = {
                                selectedInstalled = null
                                uninstallCandidate = pkg
                            },
                            shape = RoundedCornerShape(10.dp),
                            colors = ButtonDefaults.outlinedButtonColors(contentColor = MaterialTheme.colorScheme.error),
                        ) {
                            Icon(Icons.Outlined.DeleteOutline, contentDescription = null, modifier = Modifier.size(18.dp))
                            Spacer(modifier = Modifier.size(4.dp))
                            Text(stringResource(R.string.pkg_action_uninstall))
                        }
                    }
                }
                Spacer(modifier = Modifier.height(16.dp))
            }
        }
    }

    // 套件商店详情弹窗
    selectedCatalog?.let { entry ->
        val installedMatch = installedById[entry.id]
        val verText = if (entry.isUpdateAvailable && !entry.installedVersion.isNullOrBlank()) {
            "${entry.installedVersion} → ${entry.version}"
        } else {
            entry.version
        }
        LanStashModalDialog(
            onDismiss = { selectedCatalog = null },
            title = entry.name,
            subtitle = stringResource(R.string.pkg_detail_version, verText),
            headerLeading = {
                PackageLogoAvatar(
                    packageId = entry.id,
                    version = entry.installedVersion ?: entry.version,
                    name = entry.name,
                    repository = repository,
                    iconCache = iconCache,
                    semaphore = iconSemaphore,
                    size = 44.dp,
                )
            },
        ) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    LanStashPillBadge(
                        label = stringResource(if (entry.isOfficial) R.string.pkg_source_official else R.string.pkg_source_third_party),
                    )
                    entry.sizeBytes?.takeIf { it > 0 }?.let { sz ->
                        LanStashPillBadge(label = formatByteSize(sz))
                    }
                }
                if (entry.publisher.isNotBlank()) {
                    Text(
                        text = stringResource(R.string.pkg_detail_publisher, entry.publisher),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
                if (entry.description.isNotBlank()) {
                    HorizontalDivider(color = LanStashTheme.palette.separator.copy(alpha = 0.6f))
                    Text(text = entry.description, style = MaterialTheme.typography.bodyMedium)
                }
                val catalogOp = opsByPkgId[entry.id]?.takeIf { it.isActive }
                if (catalogOp != null) {
                    PackageOpBannerCard(
                        op = catalogOp,
                        onDismiss = {},
                    )
                }
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    if ((entry.isUpdateAvailable || !entry.isInstalled) && catalogOp == null) {
                        Button(
                            enabled = busyPkgId == null,
                            onClick = {
                                selectedCatalog = null
                                installCandidate = entry
                            },
                            shape = RoundedCornerShape(10.dp),
                            modifier = Modifier.weight(1f),
                        ) {
                            Icon(
                                imageVector = if (entry.isUpdateAvailable) Icons.Outlined.SystemUpdateAlt else Icons.Outlined.CloudDownload,
                                contentDescription = null,
                                modifier = Modifier.size(18.dp),
                            )
                            Spacer(modifier = Modifier.size(6.dp))
                            Text(
                                stringResource(
                                    if (entry.isUpdateAvailable) R.string.pkg_action_upgrade else R.string.pkg_action_install,
                                ),
                            )
                        }
                    }
                    if (installedMatch != null && installedMatch.canUninstall && catalogOp == null) {
                        OutlinedButton(
                            enabled = busyPkgId == null,
                            onClick = {
                                selectedCatalog = null
                                uninstallCandidate = installedMatch
                            },
                            shape = RoundedCornerShape(10.dp),
                            colors = ButtonDefaults.outlinedButtonColors(contentColor = MaterialTheme.colorScheme.error),
                        ) {
                            Icon(Icons.Outlined.DeleteOutline, contentDescription = null, modifier = Modifier.size(18.dp))
                            Spacer(modifier = Modifier.size(4.dp))
                            Text(stringResource(R.string.pkg_action_uninstall))
                        }
                    }
                }
                Spacer(modifier = Modifier.height(16.dp))
            }
        }
    }

    uninstallCandidate?.let { pkg ->
        LanStashDestructiveConfirmDialog(
            title = stringResource(R.string.pkg_action_uninstall),
            message = stringResource(R.string.pkg_uninstall_confirm, pkg.name),
            confirmLabel = stringResource(R.string.pkg_action_uninstall),
            onConfirm = {
                uninstallCandidate = null
                scope.launch {
                    busyPkgId = pkg.id
                    val res = repository.uninstallPackage(pkg)
                    busyPkgId = null
                    reportResult(res)
                }
            },
            onDismiss = { uninstallCandidate = null },
        )
    }

    spkCandidate?.let { candidate ->
        val uploadSuccessMessage = stringResource(R.string.pkg_manual_upload_success, candidate.filename)
        LanStashDestructiveConfirmDialog(
            title = stringResource(R.string.pkg_manual_install),
            message = stringResource(
                R.string.pkg_manual_install_confirm,
                candidate.filename,
                formatByteSize(candidate.sizeBytes),
            ),
            confirmLabel = stringResource(R.string.pkg_manual_install_action),
            onConfirm = {
                // 使用原子互斥保护防止重复提交同一 SPK 上传。
                if (!spkUploadGuard.tryAcquire()) return@LanStashDestructiveConfirmDialog
                spkCandidate = null
                activeSpkUpload = candidate
                scope.launch {
                    try {
                        val resolver = context.contentResolver
                        val result = repository.uploadSpkPackage(candidate.sizeBytes) {
                            resolver.openInputStream(candidate.uri)
                                ?: throw java.io.IOException("Package stream unavailable")
                        }
                        when (result) {
                            is MutationResult.ConfirmedSuccess -> {
                                onBanner(uploadSuccessMessage, false)
                                onRefreshAll()
                            }
                            is MutationResult.SubmittedButUnverified -> {
                                onBanner(unconfirmedLabel, true)
                                onRefreshAll()
                            }
                            is MutationResult.ConfirmedFailure -> onBanner(result.failure.localize(context).message, true)
                            is MutationResult.PermissionDenied -> onBanner(result.failure.localize(context).message, true)
                            is MutationResult.Unsupported -> onBanner(result.failure.localize(context).message, true)
                            else -> onBanner(notCompletedLabel, true)
                        }
                    } catch (cancelled: CancellationException) {
                        throw cancelled
                    } catch (_: Exception) {
                        onBanner(invalidSpkSizeLabel, true)
                    } finally {
                        activeSpkUpload = null
                        spkUploadGuard.release()
                    }
                }
            },
            onDismiss = { spkCandidate = null },
        )
    }

    installCandidate?.let { entry ->
        val isUpgrade = entry.isInstalled
        LanStashDestructiveConfirmDialog(
            title = stringResource(if (isUpgrade) R.string.pkg_action_upgrade else R.string.pkg_action_install),
            message = stringResource(
                if (isUpgrade) R.string.pkg_upgrade_confirm else R.string.pkg_install_confirm,
                entry.name,
                entry.version,
            ),
            confirmLabel = stringResource(if (isUpgrade) R.string.pkg_action_upgrade else R.string.pkg_action_install),
            onConfirm = {
                installCandidate = null
                triggerInstallOrUpgrade(entry)
            },
            onDismiss = { installCandidate = null },
        )
    }
}

@Composable
private fun packageOpPhaseLabel(op: PackageOpProgress): String {
    val base = when (op.phase) {
        PackageInstallPhase.CHECKING -> stringResource(R.string.pkg_phase_checking)
        PackageInstallPhase.DOWNLOADING -> stringResource(R.string.pkg_phase_downloading)
        PackageInstallPhase.INSTALLING -> stringResource(R.string.pkg_phase_installing)
        PackageInstallPhase.VERIFYING -> stringResource(R.string.pkg_phase_verifying)
        PackageInstallPhase.COMPLETED -> stringResource(
            if (op.isUpgrade) R.string.pkg_phase_completed_upgrade else R.string.pkg_phase_completed_install,
        )
        PackageInstallPhase.FAILED -> stringResource(R.string.pkg_phase_failed)
    }
    val pct = op.progress?.takeIf { op.isActive }?.let { (it * 100f).toInt().coerceIn(0, 100) }
    return if (pct != null) "$base · $pct%" else base
}

@Composable
private fun packageOpShortBadge(op: PackageOpProgress): String {
    val base = stringResource(
        if (op.isUpgrade) R.string.pkg_op_upgrading_short else R.string.pkg_op_installing_short,
    )
    val pct = op.progress?.let { (it * 100f).toInt().coerceIn(0, 100) }
    return if (pct != null) "$base $pct%" else base
}

@Composable
private fun PackageOpProgressBar(op: PackageOpProgress) {
    val barColor = when (op.phase) {
        PackageInstallPhase.COMPLETED -> PkgHealthyText
        PackageInstallPhase.FAILED -> MaterialTheme.colorScheme.error
        else -> LanStashTheme.palette.accent
    }
    val frac = op.progress
    if (frac != null) {
        LinearProgressIndicator(
            progress = { frac.coerceIn(0f, 1f) },
            modifier = Modifier
                .fillMaxWidth()
                .height(5.dp)
                .clip(RoundedCornerShape(3.dp)),
            color = barColor,
            trackColor = LanStashTheme.palette.glassTint,
        )
    } else if (op.isActive) {
        LinearProgressIndicator(
            modifier = Modifier
                .fillMaxWidth()
                .height(5.dp)
                .clip(RoundedCornerShape(3.dp)),
            color = barColor,
            trackColor = LanStashTheme.palette.glassTint,
        )
    }
}

@Composable
private fun PackageOpBannerCard(
    op: PackageOpProgress,
    onDismiss: () -> Unit,
) {
    LanStashCard(
        modifier = Modifier.fillMaxWidth(),
        contentPadding = PaddingValues(horizontal = 12.dp, vertical = 10.dp),
    ) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.SpaceBetween,
        ) {
            Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    Text(
                        text = op.packageName,
                        style = MaterialTheme.typography.titleSmall,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                        modifier = Modifier.weight(1f, fill = false),
                    )
                    if (op.isActive) {
                        LanStashPillBadge(
                            label = packageOpShortBadge(op),
                            color = PkgUpdateBg,
                            textColor = PkgUpdateText,
                        )
                    } else if (op.phase == PackageInstallPhase.COMPLETED) {
                        LanStashPillBadge(
                            label = stringResource(
                                if (op.isUpgrade) R.string.pkg_phase_completed_upgrade else R.string.pkg_phase_completed_install,
                            ),
                            color = PkgHealthyBg,
                            textColor = PkgHealthyText,
                        )
                    }
                }
                val subtitleText = when {
                    op.phase == PackageInstallPhase.FAILED && !op.errorMessage.isNullOrBlank() -> op.errorMessage
                    op.phase == PackageInstallPhase.COMPLETED && op.targetVersion.isNotBlank() ->
                        stringResource(R.string.pkg_detail_version, op.targetVersion)
                    else -> packageOpPhaseLabel(op)
                }
                Text(
                    text = subtitleText,
                    style = MaterialTheme.typography.bodySmall,
                    color = when (op.phase) {
                        PackageInstallPhase.FAILED -> MaterialTheme.colorScheme.error
                        PackageInstallPhase.COMPLETED -> MaterialTheme.colorScheme.onSurfaceVariant
                        else -> LanStashTheme.palette.accent
                    },
                )
            }
            if (!op.isActive) {
                IconButton(
                    onClick = onDismiss,
                    modifier = Modifier.size(30.dp),
                ) {
                    Icon(
                        imageVector = Icons.Outlined.Close,
                        contentDescription = stringResource(R.string.action_close),
                        modifier = Modifier.size(18.dp),
                    )
                }
            }
        }
        Spacer(modifier = Modifier.height(6.dp))
        PackageOpProgressBar(op = op)
        if (op.isActive) {
            Spacer(modifier = Modifier.height(4.dp))
            Text(
                text = stringResource(R.string.pkg_op_background_hint),
                style = MaterialTheme.typography.labelSmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
    }
}

@Composable
private fun PackageLogoAvatar(
    packageId: String,
    version: String,
    name: String,
    repository: NasAdminRepository,
    iconCache: LruCache<String, Bitmap>,
    semaphore: Semaphore,
    size: Dp,
) {
    val cacheKey = "$packageId|$version"
    var bitmap by remember(cacheKey) { mutableStateOf(iconCache.get(cacheKey)) }
    LaunchedEffect(cacheKey) {
        if (bitmap != null) return@LaunchedEffect
        val loaded = semaphore.withPermit {
            val bytes = repository.getPackageIcon(packageId, version) ?: return@withPermit null
            withContext(Dispatchers.Default) { BitmapFactory.decodeByteArray(bytes, 0, bytes.size) }
        }
        if (loaded != null) {
            iconCache.put(cacheKey, loaded)
            bitmap = loaded
        }
    }
    if (bitmap != null) {
        Image(
            bitmap = bitmap!!.asImageBitmap(),
            contentDescription = name,
            contentScale = ContentScale.Fit,
            modifier = Modifier
                .size(size)
                .clip(RoundedCornerShape(10.dp)),
        )
    } else {
        val letter = name.firstOrNull()?.uppercaseChar()?.toString() ?: "P"
        Box(
            modifier = Modifier
                .size(size)
                .clip(RoundedCornerShape(10.dp))
                .background(LanStashTheme.palette.glassTint),
            contentAlignment = Alignment.Center,
        ) {
            Text(
                text = letter,
                style = MaterialTheme.typography.titleMedium,
                color = LanStashTheme.palette.accent,
            )
        }
    }
}
