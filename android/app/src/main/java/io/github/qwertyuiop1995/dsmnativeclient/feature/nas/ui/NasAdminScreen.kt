package io.github.qwertyuiop1995.dsmnativeclient.feature.nas.ui

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Check
import androidx.compose.material.icons.outlined.ChevronRight
import androidx.compose.material.icons.outlined.ExpandMore
import androidx.compose.material.icons.outlined.HealthAndSafety
import androidx.compose.material.icons.outlined.LinkOff
import androidx.compose.material.icons.outlined.PlayArrow
import androidx.compose.material.icons.outlined.PowerSettingsNew
import androidx.compose.material.icons.outlined.Refresh
import androidx.compose.material.icons.outlined.RestartAlt
import androidx.compose.material.icons.outlined.Schedule
import androidx.compose.material.icons.outlined.Search
import androidx.compose.material.icons.outlined.Storage
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.VerticalDivider
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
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
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashCard
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDestructiveConfirmDialog
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashPillBadge
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashSearchBar
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashSectionHeader
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashStateContainer
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.ToastFeedbackBridge
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.PageLoadState
import io.github.qwertyuiop1995.dsmnativeclient.core.model.MutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.model.WorkspaceSection
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTaskCenter
import io.github.qwertyuiop1995.dsmnativeclient.core.ui.LocalTabActive
import io.github.qwertyuiop1995.dsmnativeclient.core.ui.TabRefreshPolicy
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.ui.formatByteSize
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data.*
import io.github.qwertyuiop1995.dsmnativeclient.localization.localize
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

private enum class NasTab { OVERVIEW, STORAGE, PACKAGES, TASKS, USERS, LOGS }

private val HealthyGreenBg = Color(0xFF1E8E4E).copy(alpha = 0.16f)
private val HealthyGreenText = Color(0xFF1F7A44)
private val WarningAmberBg = Color(0xFFD9820B).copy(alpha = 0.18f)
private val WarningAmberText = Color(0xFFB36200)
private val ErrorRedBg = Color(0xFFD93025).copy(alpha = 0.15f)
private val ErrorRedText = Color(0xFFC5221F)
private val InfoBlueBg = Color(0xFF0A84FF).copy(alpha = 0.15f)
private val InfoBlueText = Color(0xFF0A66C2)

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun NasAdminScreen(
    workspace: ConnectedWorkspace,
    modifier: Modifier = Modifier,
    taskCenter: WorkspaceTaskCenter? = null,
) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val repository = remember(workspace.owner) { NasAdminRepository(workspace) }
    val actionCompletedLabel = stringResource(R.string.action_completed)
    val operationNotCompletedLabel = stringResource(R.string.operation_not_completed)

    if (!workspace.isModuleAllowed(WorkspaceSection.NAS_ADMIN)) {
        LanStashStateContainer(
            state = PageLoadState.EMPTY,
            emptyIcon = Icons.Outlined.Storage,
            emptyTitle = stringResource(R.string.module_unavailable_title),
            emptyDescription = stringResource(R.string.module_unavailable_nas_admin),
            modifier = modifier,
        ) {}
        return
    }

    val ownerKey = workspace.owner.toString()
    var activeTab by rememberSaveable(ownerKey) { mutableStateOf(NasTab.OVERVIEW) }
    var overview by remember(workspace.owner) { mutableStateOf<NasSystemOverview?>(null) }
    var storage by remember(workspace.owner) { mutableStateOf<NasStorageSnapshot?>(null) }
    var packages by remember(workspace.owner) { mutableStateOf<List<NasPackageItem>>(emptyList()) }
    var packagesLoaded by remember(workspace.owner) { mutableStateOf(false) }
    var packageCatalog by remember(workspace.owner) { mutableStateOf<NasPackageCatalogSnapshot?>(null) }
    var catalogLoading by remember(workspace.owner) { mutableStateOf(false) }
    var tasks by remember(workspace.owner) { mutableStateOf<List<NasScheduledTask>>(emptyList()) }
    var users by remember(workspace.owner) { mutableStateOf<List<NasUserItem>>(emptyList()) }
    var connections by remember(workspace.owner) { mutableStateOf<List<NasConnectionItem>>(emptyList()) }
    var logs by remember(workspace.owner) { mutableStateOf<List<NasLogItem>>(emptyList()) }
    var loading by remember(workspace.owner) { mutableStateOf(true) }
    var errorFailure by remember(workspace.owner) { mutableStateOf<DsmFailure?>(null) }
    var busyConnectionKey by remember(workspace.owner) { mutableStateOf<String?>(null) }
    var busyTaskId by remember(workspace.owner) { mutableStateOf<Int?>(null) }
    var bannerMessage by remember(workspace.owner) { mutableStateOf<String?>(null) }
    var bannerIsError by remember(workspace.owner) { mutableStateOf(false) }

    var pendingPowerReboot by remember { mutableStateOf<Boolean?>(null) }
    var selectedDiskDetail by remember { mutableStateOf<NasDiskItem?>(null) }
    var smartTestCandidate by remember { mutableStateOf<Pair<NasDiskItem, String>?>(null) }
    var runTaskCandidate by remember { mutableStateOf<NasScheduledTask?>(null) }
    var kickCandidate by remember { mutableStateOf<NasConnectionItem?>(null) }

    // 日志筛选与按需搜索状态
    var logTimeRange by rememberSaveable(ownerKey) { mutableStateOf(NasLogTimeRange.ALL) }
    var logSeverity by rememberSaveable(ownerKey) { mutableStateOf<NasLogSeverity?>(null) }
    var showLogTimeMenu by remember { mutableStateOf(false) }
    var showLogSearch by rememberSaveable(ownerKey) { mutableStateOf(false) }
    var logSearchQuery by rememberSaveable(ownerKey) { mutableStateOf("") }

    fun hasCachedData(tab: NasTab): Boolean = when (tab) {
        NasTab.OVERVIEW -> overview != null
        NasTab.STORAGE -> storage != null
        NasTab.PACKAGES -> packagesLoaded
        NasTab.TASKS -> tasks.isNotEmpty()
        NasTab.USERS -> users.isNotEmpty()
        NasTab.LOGS -> logs.isNotEmpty()
    }

    fun loadCatalog() {
        if (catalogLoading) return
        scope.launch {
            catalogLoading = true
            runCatching { repository.loadPackageCatalog(packages.takeIf { packagesLoaded }) }
                .onSuccess { packageCatalog = it }
            catalogLoading = false
        }
    }

    val isTabActive = LocalTabActive.current
    var lastLoadedAtMillis by remember(workspace.owner) { mutableStateOf(0L) }
    var wasTabActive by remember(workspace.owner) { mutableStateOf(true) }

    fun loadCurrent(forceSpinner: Boolean = false, silent: Boolean = false) {
        scope.launch {
            val targetTab = activeTab
            if (!silent && (forceSpinner || !hasCachedData(targetTab))) {
                loading = true
            }
            if (!silent) errorFailure = null
            try {
                when (targetTab) {
                    NasTab.OVERVIEW -> {
                        overview = repository.getOverview()
                        connections = runCatching { repository.listConnections() }.getOrDefault(emptyList())
                    }
                    NasTab.STORAGE -> storage = repository.getStorageSnapshot()
                    NasTab.PACKAGES -> {
                        packages = repository.listPackages()
                        packagesLoaded = true
                    }
                    NasTab.TASKS -> tasks = repository.listScheduledTasks()
                    NasTab.USERS -> users = repository.listUsers()
                    NasTab.LOGS -> logs = repository.listSystemLogs()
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
            loadCurrent(forceSpinner = false, silent = true)
        }
        wasTabActive = isTabActive
    }

    LaunchedEffect(workspace.owner) {
        PackageOperationManager.registerRefreshCallback(workspace.profile.id) {
            scope.launch {
                val freshPackages = runCatching { repository.listPackages() }.getOrNull()
                if (freshPackages != null) {
                    packages = freshPackages
                    packagesLoaded = true
                }
                if (packageCatalog != null) {
                    runCatching { repository.loadPackageCatalog(freshPackages ?: packages.takeIf { packagesLoaded }) }
                        .onSuccess { packageCatalog = it }
                }
            }
        }
    }

    BackHandler(enabled = isTabActive && activeTab == NasTab.LOGS && (showLogSearch || logSearchQuery.isNotBlank())) {
        showLogSearch = false
        logSearchQuery = ""
    }

    // 停留在概览页且当前页签处于前台激活态时，每 5 秒静默刷新实时指标（隐藏保活时暂停轮询节省电量与请求）。
    LaunchedEffect(workspace.owner, activeTab, isTabActive) {
        if (!isTabActive || activeTab != NasTab.OVERVIEW) return@LaunchedEffect
        while (true) {
            delay(5_000)
            runCatching { repository.getOverview() }.onSuccess { overview = it }
            runCatching { repository.listConnections() }.onSuccess { connections = it }
        }
    }

    Column(modifier = modifier.fillMaxSize()) {
        // 一级导航：清晰的底线指示 Tab 栏，与下方二级工具栏形成明确视觉层级。
        Surface(color = LanStashTheme.palette.surface) {
            Column(modifier = Modifier.fillMaxWidth()) {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(end = 4.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    LazyRow(
                        modifier = Modifier.weight(1f),
                        contentPadding = PaddingValues(start = 12.dp, end = 12.dp),
                        horizontalArrangement = Arrangement.spacedBy(4.dp),
                    ) {
                        items(NasTab.entries) { tab ->
                            val isSelected = activeTab == tab
                            Column(
                                modifier = Modifier
                                    .clip(RoundedCornerShape(8.dp))
                                    .clickable {
                                        activeTab = tab
                                        bannerMessage = null
                                    }
                                    .padding(horizontal = 12.dp),
                                horizontalAlignment = Alignment.CenterHorizontally,
                            ) {
                                Text(
                                    text = nasTabLabel(tab),
                                    style = MaterialTheme.typography.titleSmall.copy(
                                        fontWeight = if (isSelected) FontWeight.SemiBold else FontWeight.Normal,
                                    ),
                                    color = if (isSelected) {
                                        LanStashTheme.palette.accent
                                    } else {
                                        MaterialTheme.colorScheme.onSurfaceVariant
                                    },
                                    maxLines = 1,
                                    modifier = Modifier.padding(top = 11.dp, bottom = 9.dp),
                                )
                                Box(
                                    modifier = Modifier
                                        .width(24.dp)
                                        .height(3.dp)
                                        .clip(RoundedCornerShape(2.dp))
                                        .background(
                                            if (isSelected) LanStashTheme.palette.accent else Color.Transparent,
                                        ),
                                )
                            }
                        }
                    }
                    VerticalDivider(
                        modifier = Modifier
                            .height(20.dp)
                            .padding(horizontal = 2.dp),
                        color = LanStashTheme.palette.separator,
                    )
                    IconButton(
                        onClick = {
                            loadCurrent(forceSpinner = true)
                            if (activeTab == NasTab.PACKAGES && packageCatalog != null) {
                                loadCatalog()
                            }
                        },
                        modifier = Modifier.size(38.dp),
                    ) {
                        Icon(
                            imageVector = Icons.Outlined.Refresh,
                            contentDescription = stringResource(R.string.action_refresh),
                            modifier = Modifier.size(20.dp),
                        )
                    }
                }
                HorizontalDivider(color = LanStashTheme.palette.separator)
            }
        }

        ToastFeedbackBridge(
            message = bannerMessage,
            isError = bannerIsError,
            onConsumed = { bannerMessage = null },
        )

        val pageState = when {
            loading -> PageLoadState.LOADING
            errorFailure != null -> PageLoadState.ERROR
            activeTab == NasTab.OVERVIEW && overview == null -> PageLoadState.EMPTY
            activeTab == NasTab.STORAGE && storage == null -> PageLoadState.EMPTY
            activeTab == NasTab.PACKAGES && !packagesLoaded -> PageLoadState.EMPTY
            activeTab == NasTab.TASKS && tasks.isEmpty() -> PageLoadState.EMPTY
            activeTab == NasTab.USERS && users.isEmpty() -> PageLoadState.EMPTY
            activeTab == NasTab.LOGS && logs.isEmpty() -> PageLoadState.EMPTY
            else -> PageLoadState.CONTENT
        }

        LanStashStateContainer(
            state = pageState,
            modifier = Modifier.weight(1f),
            errorTitle = errorFailure?.localize(context)?.message ?: stringResource(R.string.state_error_title),
            errorDescription = errorFailure?.localize(context)?.recovery,
            onRetry = { loadCurrent(forceSpinner = true) },
        ) {
            when (activeTab) {
                NasTab.OVERVIEW -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(12.dp),
                ) {
                    overview?.let { info ->
                        item {
                            val totalRamLabel = if (info.ramSizeMb >= 1024 && info.ramSizeMb % 1024 == 0) {
                                "${info.ramSizeMb / 1024} GB"
                            } else if (info.ramSizeMb >= 1024) {
                                String.format("%.1f GB", info.ramSizeMb / 1024.0)
                            } else if (info.ramSizeMb > 0) {
                                "${info.ramSizeMb} MB"
                            } else {
                                ""
                            }
                            val hardwareSpecs = buildList {
                                val cpuText = info.cpuDisplayName
                                if (cpuText.isNotBlank() && info.cpuCores > 0) {
                                    add(stringResource(R.string.nas_hw_cpu_cores, cpuText, info.cpuCores))
                                } else if (info.cpuCores > 0) {
                                    add(stringResource(R.string.nas_hw_cores_only, info.cpuCores))
                                }
                                if (totalRamLabel.isNotBlank()) {
                                    add(stringResource(R.string.nas_hw_ram, totalRamLabel))
                                }
                            }.joinToString(" · ")

                            LanStashCard(modifier = Modifier.fillMaxWidth()) {
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.SpaceBetween,
                                    verticalAlignment = Alignment.CenterVertically,
                                ) {
                                    Text(
                                        text = info.model.ifBlank { workspace.profile.name },
                                        style = MaterialTheme.typography.titleMedium,
                                        modifier = Modifier.weight(1f),
                                    )
                                    info.temperatureCelsius?.let { temp ->
                                        val isWarm = temp >= 60
                                        LanStashPillBadge(
                                            label = "${temp}°C",
                                            color = if (isWarm) WarningAmberBg else HealthyGreenBg,
                                            textColor = if (isWarm) WarningAmberText else HealthyGreenText,
                                        )
                                    }
                                }
                                Spacer(modifier = Modifier.height(4.dp))
                                Text(
                                    text = info.firmwareVersion,
                                    style = MaterialTheme.typography.bodySmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                                if (hardwareSpecs.isNotBlank()) {
                                    Spacer(modifier = Modifier.height(3.dp))
                                    Text(
                                        text = hardwareSpecs,
                                        style = MaterialTheme.typography.bodySmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    )
                                }
                                if (info.uptimeText.isNotBlank()) {
                                    Spacer(modifier = Modifier.height(3.dp))
                                    Text(
                                        text = stringResource(R.string.nas_uptime_label, formatUptimeFriendly(info.uptimeText)),
                                        style = MaterialTheme.typography.bodySmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    )
                                }
                            }
                        }

                        // 2×2 实时性能卡片（处理器 / 内存 / 网络速率 / 硬盘读写）
                        item {
                            Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                                Row(
                                    modifier = Modifier
                                        .fillMaxWidth()
                                        .height(IntrinsicSize.Min),
                                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                                ) {
                                    MetricGaugeCard(
                                        title = stringResource(R.string.nas_metric_cpu),
                                        valueText = "${info.cpuUsagePercent ?: 0}%",
                                        fraction = ((info.cpuUsagePercent ?: 0) / 100f).coerceIn(0f, 1f),
                                        accentColor = if ((info.cpuUsagePercent ?: 0) > 85) MaterialTheme.colorScheme.error else LanStashTheme.palette.accent,
                                        modifier = Modifier
                                            .weight(1f)
                                            .fillMaxHeight(),
                                    )
                                    MetricGaugeCard(
                                        title = stringResource(R.string.nas_metric_memory),
                                        valueText = "${info.memoryUsagePercent ?: 0}%",
                                        fraction = ((info.memoryUsagePercent ?: 0) / 100f).coerceIn(0f, 1f),
                                        accentColor = if ((info.memoryUsagePercent ?: 0) > 85) MaterialTheme.colorScheme.error else Color(0xFF8B5CF6),
                                        subtitle = info.swapUsagePercent?.takeIf { it > 0 }?.let {
                                            stringResource(R.string.nas_metric_swap, it)
                                        },
                                        modifier = Modifier
                                            .weight(1f)
                                            .fillMaxHeight(),
                                    )
                                }
                                Row(
                                    modifier = Modifier
                                        .fillMaxWidth()
                                        .height(IntrinsicSize.Min),
                                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                                ) {
                                    MetricThroughputCard(
                                        title = stringResource(R.string.nas_metric_network),
                                        primaryLine = "↓ ${formatByteSize(info.networkRxBytesPerSec)}/s",
                                        secondaryLine = "↑ ${formatByteSize(info.networkTxBytesPerSec)}/s",
                                        primaryColor = Color(0xFF1F7A44),
                                        modifier = Modifier
                                            .weight(1f)
                                            .fillMaxHeight(),
                                    )
                                    MetricThroughputCard(
                                        title = stringResource(R.string.nas_metric_disk_io),
                                        primaryLine = "${stringResource(R.string.nas_metric_read)} ${formatByteSize(info.diskReadBytesPerSec)}/s",
                                        secondaryLine = "${stringResource(R.string.nas_metric_write)} ${formatByteSize(info.diskWriteBytesPerSec)}/s",
                                        primaryColor = LanStashTheme.palette.accent,
                                        modifier = Modifier
                                            .weight(1f)
                                            .fillMaxHeight(),
                                    )
                                }
                            }
                        }

                        if (info.totalStorageBytes > 0L) {
                            item {
                                val usage = (info.usedStorageBytes.toFloat() / info.totalStorageBytes.toFloat()).coerceIn(0f, 1f)
                                LanStashCard(
                                    modifier = Modifier.fillMaxWidth(),
                                    onClick = { activeTab = NasTab.STORAGE },
                                ) {
                                    Row(
                                        modifier = Modifier.fillMaxWidth(),
                                        horizontalArrangement = Arrangement.SpaceBetween,
                                        verticalAlignment = Alignment.CenterVertically,
                                    ) {
                                        Text(text = stringResource(R.string.nas_tab_storage), style = MaterialTheme.typography.titleSmall)
                                        Text(
                                            text = "${formatByteSize(info.usedStorageBytes)} / ${formatByteSize(info.totalStorageBytes)}",
                                            style = MaterialTheme.typography.bodySmall,
                                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                                        )
                                    }
                                    Spacer(modifier = Modifier.height(8.dp))
                                    LinearProgressIndicator(
                                        progress = { usage },
                                        modifier = Modifier
                                            .fillMaxWidth()
                                            .height(6.dp)
                                            .clip(RoundedCornerShape(3.dp)),
                                        color = if (usage > 0.85f) MaterialTheme.colorScheme.error else LanStashTheme.palette.accent,
                                        trackColor = LanStashTheme.palette.glassTint,
                                    )
                                }
                            }
                        }

                        item {
                            LanStashSectionHeader(title = stringResource(R.string.nas_power_title))
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.spacedBy(10.dp),
                            ) {
                                OutlinedButton(
                                    onClick = { pendingPowerReboot = true },
                                    shape = RoundedCornerShape(10.dp),
                                    modifier = Modifier.weight(1f),
                                ) {
                                    Icon(Icons.Outlined.RestartAlt, contentDescription = null, modifier = Modifier.size(18.dp))
                                    Spacer(modifier = Modifier.size(6.dp))
                                    Text(stringResource(R.string.nas_reboot))
                                }
                                OutlinedButton(
                                    onClick = { pendingPowerReboot = false },
                                    shape = RoundedCornerShape(10.dp),
                                    modifier = Modifier.weight(1f),
                                    colors = ButtonDefaults.outlinedButtonColors(contentColor = MaterialTheme.colorScheme.error),
                                ) {
                                    Icon(Icons.Outlined.PowerSettingsNew, contentDescription = null, modifier = Modifier.size(18.dp))
                                    Spacer(modifier = Modifier.size(6.dp))
                                    Text(stringResource(R.string.nas_shutdown))
                                }
                            }
                        }
                    }

                    if (connections.isNotEmpty()) {
                        item {
                            LanStashSectionHeader(
                                title = stringResource(R.string.nas_connections_count_title, connections.size),
                            )
                        }
                        items(connections, key = { it.stableKey }) { conn ->
                            val isBusy = busyConnectionKey == conn.stableKey
                            LanStashCard(
                                modifier = Modifier.fillMaxWidth(),
                                contentPadding = PaddingValues(horizontal = 14.dp, vertical = 10.dp),
                            ) {
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.SpaceBetween,
                                    verticalAlignment = Alignment.CenterVertically,
                                ) {
                                    Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(3.dp)) {
                                        Row(
                                            verticalAlignment = Alignment.CenterVertically,
                                            horizontalArrangement = Arrangement.spacedBy(6.dp),
                                        ) {
                                            Text(text = conn.who, style = MaterialTheme.typography.titleSmall)
                                            if (conn.type.isNotBlank()) {
                                                LanStashPillBadge(label = conn.type)
                                            }
                                            if (conn.isCurrentConnection) {
                                                LanStashPillBadge(
                                                    label = stringResource(R.string.nas_badge_current),
                                                    color = HealthyGreenBg,
                                                    textColor = HealthyGreenText,
                                                )
                                            }
                                        }
                                        Text(
                                            text = conn.from,
                                            style = MaterialTheme.typography.bodySmall,
                                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                                            maxLines = 1,
                                            overflow = TextOverflow.Ellipsis,
                                        )
                                        if (conn.descr.isNotBlank()) {
                                            Text(
                                                text = conn.descr,
                                                style = MaterialTheme.typography.bodySmall,
                                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                                maxLines = 1,
                                                overflow = TextOverflow.Ellipsis,
                                            )
                                        }
                                    }
                                    if (isBusy) {
                                        CircularProgressIndicator(
                                            modifier = Modifier.padding(horizontal = 10.dp).size(20.dp),
                                            strokeWidth = 2.dp,
                                            color = MaterialTheme.colorScheme.error,
                                        )
                                    } else if (conn.canKick) {
                                        IconButton(
                                            enabled = busyConnectionKey == null,
                                            onClick = { kickCandidate = conn },
                                        ) {
                                            Icon(
                                                imageVector = Icons.Outlined.LinkOff,
                                                contentDescription = stringResource(R.string.nas_kick_connection),
                                                tint = MaterialTheme.colorScheme.error,
                                            )
                                        }
                                    }
                                }
                            }
                        }
                    }
                }

                NasTab.STORAGE -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(12.dp),
                ) {
                    storage?.let { snap ->
                        // 存储总览卡片：总容量、可用空间、健康状态与池/空间/硬盘数量统计
                        val totalCap = snap.volumes.sumOf { it.totalBytes }.takeIf { it > 0L }
                            ?: snap.pools.sumOf { it.totalBytes }
                        val usedCap = snap.volumes.sumOf { it.usedBytes }.takeIf { totalCap > 0L && snap.volumes.isNotEmpty() }
                            ?: snap.pools.sumOf { it.usedBytes }
                        val freeCap = (totalCap - usedCap).coerceAtLeast(0L)
                        val totalUsage = if (totalCap > 0L) (usedCap.toFloat() / totalCap.toFloat()).coerceIn(0f, 1f) else 0f
                        val overallHealthy = isStorageHealthyStatus(snap.overallStatus)

                        item {
                            LanStashCard(
                                modifier = Modifier.fillMaxWidth(),
                                contentPadding = PaddingValues(14.dp),
                            ) {
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.SpaceBetween,
                                    verticalAlignment = Alignment.CenterVertically,
                                ) {
                                    Text(
                                        text = stringResource(R.string.nas_storage_summary_title),
                                        style = MaterialTheme.typography.titleMedium,
                                    )
                                    LanStashPillBadge(
                                        label = localizeStorageStatus(snap.overallStatus),
                                        color = if (overallHealthy) HealthyGreenBg else WarningAmberBg,
                                        textColor = if (overallHealthy) HealthyGreenText else WarningAmberText,
                                    )
                                }
                                if (totalCap > 0L) {
                                    Spacer(modifier = Modifier.height(10.dp))
                                    Row(
                                        modifier = Modifier.fillMaxWidth(),
                                        horizontalArrangement = Arrangement.SpaceBetween,
                                        verticalAlignment = Alignment.Bottom,
                                    ) {
                                        Text(
                                            text = "${formatByteSize(usedCap)} / ${formatByteSize(totalCap)}",
                                            style = MaterialTheme.typography.titleSmall,
                                            color = MaterialTheme.colorScheme.onSurface,
                                        )
                                        Text(
                                            text = stringResource(R.string.nas_storage_free_space, formatByteSize(freeCap)),
                                            style = MaterialTheme.typography.bodySmall,
                                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                                        )
                                    }
                                    Spacer(modifier = Modifier.height(8.dp))
                                    LinearProgressIndicator(
                                        progress = { totalUsage },
                                        modifier = Modifier
                                            .fillMaxWidth()
                                            .height(7.dp)
                                            .clip(RoundedCornerShape(4.dp)),
                                        color = if (totalUsage > 0.85f) MaterialTheme.colorScheme.error else LanStashTheme.palette.accent,
                                        trackColor = LanStashTheme.palette.glassTint,
                                    )
                                }
                                Spacer(modifier = Modifier.height(12.dp))
                                HorizontalDivider(color = LanStashTheme.palette.separator.copy(alpha = 0.6f))
                                Spacer(modifier = Modifier.height(10.dp))
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.SpaceEvenly,
                                ) {
                                    StorageSummaryStat(
                                        count = snap.pools.size.toString(),
                                        label = stringResource(R.string.nas_storage_pools_title),
                                        modifier = Modifier.weight(1f),
                                    )
                                    StorageSummaryStat(
                                        count = snap.volumes.size.toString(),
                                        label = stringResource(R.string.nas_volumes_title),
                                        modifier = Modifier.weight(1f),
                                    )
                                    StorageSummaryStat(
                                        count = snap.disks.size.toString(),
                                        label = stringResource(R.string.nas_disks_title),
                                        modifier = Modifier.weight(1f),
                                    )
                                }
                            }
                        }

                        if (snap.pools.isNotEmpty()) {
                            item { LanStashSectionHeader(title = stringResource(R.string.nas_storage_pools_title)) }
                            items(snap.pools, key = { it.id }) { pool ->
                                val poolHealthy = pool.status.equals("normal", ignoreCase = true)
                                LanStashCard(
                                    modifier = Modifier.fillMaxWidth(),
                                    contentPadding = PaddingValues(14.dp),
                                ) {
                                    Row(
                                        modifier = Modifier.fillMaxWidth(),
                                        horizontalArrangement = Arrangement.SpaceBetween,
                                        verticalAlignment = Alignment.CenterVertically,
                                    ) {
                                        Row(
                                            verticalAlignment = Alignment.CenterVertically,
                                            horizontalArrangement = Arrangement.spacedBy(6.dp),
                                            modifier = Modifier.weight(1f),
                                        ) {
                                            Text(
                                                text = localizePoolName(pool.name.ifBlank { pool.id }),
                                                style = MaterialTheme.typography.titleSmall,
                                            )
                                            if (pool.raidType.isNotBlank()) {
                                                LanStashPillBadge(
                                                    label = formatRaidType(pool.raidType),
                                                    color = InfoBlueBg,
                                                    textColor = InfoBlueText,
                                                )
                                            }
                                        }
                                        LanStashPillBadge(
                                            label = localizeStorageStatus(pool.status),
                                            color = if (poolHealthy) HealthyGreenBg else WarningAmberBg,
                                            textColor = if (poolHealthy) HealthyGreenText else WarningAmberText,
                                        )
                                    }
                                    if (pool.totalBytes > 0L) {
                                        Spacer(modifier = Modifier.height(8.dp))
                                        Row(
                                            modifier = Modifier.fillMaxWidth(),
                                            horizontalArrangement = Arrangement.SpaceBetween,
                                        ) {
                                            Text(
                                                text = stringResource(
                                                    R.string.nas_pool_allocated_space,
                                                    formatByteSize(pool.usedBytes),
                                                    formatByteSize(pool.totalBytes),
                                                ),
                                                style = MaterialTheme.typography.bodySmall,
                                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                            )
                                            Text(
                                                text = "${(pool.usageFraction * 100f).toInt()}%",
                                                style = MaterialTheme.typography.labelMedium,
                                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                            )
                                        }
                                        Spacer(modifier = Modifier.height(6.dp))
                                        LinearProgressIndicator(
                                            progress = { pool.usageFraction },
                                            modifier = Modifier
                                                .fillMaxWidth()
                                                .height(5.dp)
                                                .clip(RoundedCornerShape(3.dp)),
                                            color = LanStashTheme.palette.accent,
                                            trackColor = LanStashTheme.palette.glassTint,
                                        )
                                    }
                                    Spacer(modifier = Modifier.height(8.dp))
                                    Row(
                                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                                        verticalAlignment = Alignment.CenterVertically,
                                    ) {
                                        if (pool.diskIds.isNotEmpty()) {
                                            LanStashPillBadge(
                                                label = stringResource(R.string.nas_pool_drives_count, pool.diskIds.size),
                                            )
                                        }
                                        if (pool.spareDiskIds.isNotEmpty()) {
                                            LanStashPillBadge(
                                                label = stringResource(R.string.nas_pool_spares_count, pool.spareDiskIds.size),
                                            )
                                        }
                                        if (pool.isScrubbing) {
                                            LanStashPillBadge(
                                                label = stringResource(R.string.nas_pool_scrubbing),
                                                color = InfoBlueBg,
                                                textColor = InfoBlueText,
                                            )
                                        }
                                        if (!pool.isWritable) {
                                            LanStashPillBadge(
                                                label = stringResource(R.string.nas_volume_read_only),
                                                color = WarningAmberBg,
                                                textColor = WarningAmberText,
                                            )
                                        }
                                    }
                                }
                            }
                        }

                        if (snap.volumes.isNotEmpty()) {
                            item { LanStashSectionHeader(title = stringResource(R.string.nas_volumes_title)) }
                            items(snap.volumes, key = { it.id }) { vol ->
                                val volTitle = localizeVolumeName(vol.id)
                                val statusText = localizeStorageStatus(vol.status)
                                val isHealthy = vol.status.equals("normal", ignoreCase = true)
                                LanStashCard(
                                    modifier = Modifier.fillMaxWidth(),
                                    contentPadding = PaddingValues(14.dp),
                                ) {
                                    Row(
                                        modifier = Modifier.fillMaxWidth(),
                                        horizontalArrangement = Arrangement.SpaceBetween,
                                        verticalAlignment = Alignment.CenterVertically,
                                    ) {
                                        Row(
                                            verticalAlignment = Alignment.CenterVertically,
                                            horizontalArrangement = Arrangement.spacedBy(6.dp),
                                            modifier = Modifier.weight(1f),
                                        ) {
                                            Text(text = volTitle, style = MaterialTheme.typography.titleSmall)
                                            if (vol.fileSystem.isNotBlank()) {
                                                LanStashPillBadge(label = formatFileSystem(vol.fileSystem))
                                            }
                                            if (vol.isEncrypted) {
                                                LanStashPillBadge(
                                                    label = stringResource(R.string.nas_volume_encrypted),
                                                    color = InfoBlueBg,
                                                    textColor = InfoBlueText,
                                                )
                                            }
                                            if (!vol.isWritable) {
                                                LanStashPillBadge(
                                                    label = stringResource(R.string.nas_volume_read_only),
                                                    color = WarningAmberBg,
                                                    textColor = WarningAmberText,
                                                )
                                            }
                                        }
                                        LanStashPillBadge(
                                            label = statusText,
                                            color = if (isHealthy) HealthyGreenBg else WarningAmberBg,
                                            textColor = if (isHealthy) HealthyGreenText else WarningAmberText,
                                        )
                                    }
                                    Spacer(modifier = Modifier.height(8.dp))
                                    LinearProgressIndicator(
                                        progress = { vol.usageFraction },
                                        modifier = Modifier
                                            .fillMaxWidth()
                                            .height(6.dp)
                                            .clip(RoundedCornerShape(3.dp)),
                                        color = if (vol.usageFraction > 0.85f) MaterialTheme.colorScheme.error else LanStashTheme.palette.accent,
                                        trackColor = LanStashTheme.palette.glassTint,
                                    )
                                    Spacer(modifier = Modifier.height(6.dp))
                                    Row(
                                        modifier = Modifier.fillMaxWidth(),
                                        horizontalArrangement = Arrangement.SpaceBetween,
                                    ) {
                                        Text(
                                            text = "${stringResource(R.string.nas_storage_used_space, formatByteSize(vol.usedBytes))} · ${stringResource(R.string.nas_storage_free_space, formatByteSize(vol.freeBytes))}",
                                            style = MaterialTheme.typography.bodySmall,
                                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                                        )
                                        Text(
                                            text = "${formatByteSize(vol.totalBytes)} (${(vol.usageFraction * 100f).toInt()}%)",
                                            style = MaterialTheme.typography.labelMedium,
                                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                                        )
                                    }
                                }
                            }
                        }

                        if (snap.disks.isNotEmpty()) {
                            item { LanStashSectionHeader(title = stringResource(R.string.nas_disks_title)) }
                            items(snap.disks, key = { it.id }) { disk ->
                                val diskTitle = localizeDriveName(disk.name)
                                val statusText = localizeStorageStatus(disk.smartStatus.ifBlank { disk.status })
                                val isHealthy = disk.smartStatus.equals("normal", ignoreCase = true) ||
                                    disk.status.equals("normal", ignoreCase = true)
                                val temp = disk.temperatureCelsius
                                val tempBg = when {
                                    temp == null -> LanStashTheme.palette.glassTint
                                    temp >= 55 -> ErrorRedBg
                                    temp >= 45 -> WarningAmberBg
                                    else -> HealthyGreenBg
                                }
                                val tempText = when {
                                    temp == null -> MaterialTheme.colorScheme.onSurfaceVariant
                                    temp >= 55 -> ErrorRedText
                                    temp >= 45 -> WarningAmberText
                                    else -> HealthyGreenText
                                }
                                LanStashCard(
                                    modifier = Modifier.fillMaxWidth(),
                                    contentPadding = PaddingValues(horizontal = 14.dp, vertical = 12.dp),
                                    onClick = { selectedDiskDetail = disk },
                                ) {
                                    Row(
                                        modifier = Modifier.fillMaxWidth(),
                                        horizontalArrangement = Arrangement.SpaceBetween,
                                        verticalAlignment = Alignment.CenterVertically,
                                    ) {
                                        Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(5.dp)) {
                                            Row(
                                                verticalAlignment = Alignment.CenterVertically,
                                                horizontalArrangement = Arrangement.spacedBy(6.dp),
                                            ) {
                                                Text(text = diskTitle, style = MaterialTheme.typography.titleSmall)
                                                LanStashPillBadge(
                                                    label = stringResource(
                                                        if (disk.isSsd) R.string.nas_disk_type_ssd else R.string.nas_disk_type_hdd,
                                                    ),
                                                )
                                                LanStashPillBadge(
                                                    label = statusText,
                                                    color = if (isHealthy) HealthyGreenBg else WarningAmberBg,
                                                    textColor = if (isHealthy) HealthyGreenText else WarningAmberText,
                                                )
                                            }
                                            Text(
                                                text = buildList {
                                                    if (disk.model.isNotBlank()) add(disk.model.trim())
                                                    if (disk.sizeBytes > 0L) add(formatByteSize(disk.sizeBytes))
                                                }.joinToString(" · "),
                                                style = MaterialTheme.typography.bodySmall,
                                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                                maxLines = 1,
                                                overflow = TextOverflow.Ellipsis,
                                            )
                                            Row(
                                                horizontalArrangement = Arrangement.spacedBy(6.dp),
                                                verticalAlignment = Alignment.CenterVertically,
                                            ) {
                                                if (temp != null) {
                                                    LanStashPillBadge(
                                                        label = "${temp}°C",
                                                        color = tempBg,
                                                        textColor = tempText,
                                                    )
                                                }
                                                if (disk.diskType.isNotBlank()) {
                                                    LanStashPillBadge(label = disk.diskType.uppercase())
                                                }
                                                disk.badSectorCount?.takeIf { it > 0 }?.let { bad ->
                                                    LanStashPillBadge(
                                                        label = stringResource(R.string.nas_disk_bad_sectors, bad),
                                                        color = ErrorRedBg,
                                                        textColor = ErrorRedText,
                                                    )
                                                }
                                                disk.estimatedLifePercent?.let { life ->
                                                    LanStashPillBadge(
                                                        label = stringResource(R.string.nas_disk_life_remaining, life),
                                                        color = if (life <= 20) WarningAmberBg else HealthyGreenBg,
                                                        textColor = if (life <= 20) WarningAmberText else HealthyGreenText,
                                                    )
                                                }
                                            }
                                        }
                                        Icon(
                                            imageVector = Icons.Outlined.ChevronRight,
                                            contentDescription = stringResource(R.string.nas_disk_detail_title),
                                            tint = MaterialTheme.colorScheme.onSurfaceVariant,
                                            modifier = Modifier.size(20.dp),
                                        )
                                    }
                                }
                            }
                        }

                        if (snap.externalDevices.isNotEmpty()) {
                            item { LanStashSectionHeader(title = stringResource(R.string.nas_external_devices_title)) }
                            items(snap.externalDevices, key = { it.id }) { ext ->
                                LanStashCard(
                                    modifier = Modifier.fillMaxWidth(),
                                    contentPadding = PaddingValues(horizontal = 14.dp, vertical = 12.dp),
                                ) {
                                    Row(
                                        modifier = Modifier.fillMaxWidth(),
                                        horizontalArrangement = Arrangement.SpaceBetween,
                                        verticalAlignment = Alignment.CenterVertically,
                                    ) {
                                        Row(
                                            verticalAlignment = Alignment.CenterVertically,
                                            horizontalArrangement = Arrangement.spacedBy(6.dp),
                                            modifier = Modifier.weight(1f),
                                        ) {
                                            Text(text = ext.name, style = MaterialTheme.typography.titleSmall)
                                            if (ext.busType.isNotBlank()) {
                                                LanStashPillBadge(label = ext.busType.uppercase())
                                            }
                                        }
                                        LanStashPillBadge(label = localizeStorageStatus(ext.status))
                                    }
                                }
                            }
                        }
                    }
                }

                NasTab.PACKAGES -> NasPackagesTab(
                    ownerKey = ownerKey,
                    workspace = workspace,
                    packages = packages,
                    catalog = packageCatalog,
                    catalogLoading = catalogLoading,
                    repository = repository,
                    taskCenter = taskCenter,
                    onRequestCatalog = { loadCatalog() },
                    onRefreshAll = {
                        loadCurrent(forceSpinner = false)
                        if (packageCatalog != null) loadCatalog()
                    },
                    onBanner = { msg, err ->
                        bannerMessage = msg
                        bannerIsError = err
                    },
                )

                NasTab.TASKS -> {
                    val enabledCount = tasks.count { it.enabled }
                    val toggleCd = stringResource(R.string.nas_task_toggle_cd)
                    val enabledToastFmt = stringResource(R.string.nas_task_enabled_toast, "%s")
                    val disabledToastFmt = stringResource(R.string.nas_task_disabled_toast, "%s")
                    LazyColumn(
                        contentPadding = PaddingValues(16.dp),
                        verticalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        item {
                            Text(
                                text = stringResource(R.string.nas_tasks_summary, tasks.size, enabledCount),
                                style = MaterialTheme.typography.labelLarge,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                modifier = Modifier.padding(bottom = 2.dp),
                            )
                        }
                        items(tasks, key = { it.id }) { task ->
                            val isBusy = busyTaskId == task.id
                            val taskTypeLabel = localizeTaskType(task.type)
                            LanStashCard(
                                modifier = Modifier.fillMaxWidth(),
                                contentPadding = PaddingValues(horizontal = 14.dp, vertical = 11.dp),
                            ) {
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.SpaceBetween,
                                    verticalAlignment = Alignment.CenterVertically,
                                ) {
                                    Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                                        Row(
                                            verticalAlignment = Alignment.CenterVertically,
                                            horizontalArrangement = Arrangement.spacedBy(6.dp),
                                        ) {
                                            Text(
                                                text = task.name,
                                                style = MaterialTheme.typography.titleSmall,
                                                maxLines = 1,
                                                overflow = TextOverflow.Ellipsis,
                                                modifier = Modifier.weight(1f, fill = false),
                                            )
                                            LanStashPillBadge(
                                                label = stringResource(if (task.enabled) R.string.status_enabled else R.string.status_disabled),
                                                color = if (task.enabled) HealthyGreenBg else LanStashTheme.palette.glassTint,
                                                textColor = if (task.enabled) HealthyGreenText else MaterialTheme.colorScheme.onSurfaceVariant,
                                            )
                                        }
                                        val metaLine = buildList {
                                            if (task.owner.isNotBlank()) {
                                                add(stringResource(R.string.nas_task_owner_label, task.owner))
                                            }
                                            if (!taskTypeLabel.isNullOrBlank()) {
                                                add(taskTypeLabel)
                                            }
                                        }.joinToString(" · ")
                                        if (metaLine.isNotBlank()) {
                                            Text(
                                                text = metaLine,
                                                style = MaterialTheme.typography.bodySmall,
                                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                                maxLines = 1,
                                                overflow = TextOverflow.Ellipsis,
                                            )
                                        }
                                    }
                                    Row(
                                        verticalAlignment = Alignment.CenterVertically,
                                        horizontalArrangement = Arrangement.spacedBy(2.dp),
                                    ) {
                                        if (task.canRun) {
                                            val isPowerTask = task.type.equals("shutdown", ignoreCase = true) ||
                                                task.type.equals("reboot", ignoreCase = true) ||
                                                task.name.contains("shutdown", ignoreCase = true) ||
                                                task.name.contains("reboot", ignoreCase = true)
                                            IconButton(
                                                enabled = busyTaskId == null,
                                                onClick = { runTaskCandidate = task },
                                            ) {
                                                Icon(
                                                    Icons.Outlined.PlayArrow,
                                                    contentDescription = stringResource(R.string.action_start),
                                                    tint = if (isPowerTask) MaterialTheme.colorScheme.error else LanStashTheme.palette.accent,
                                                )
                                            }
                                        }
                                        if (isBusy) {
                                            CircularProgressIndicator(
                                                modifier = Modifier.padding(horizontal = 12.dp).size(20.dp),
                                                strokeWidth = 2.dp,
                                                color = LanStashTheme.palette.accent,
                                            )
                                        } else {
                                            Switch(
                                                checked = task.enabled,
                                                enabled = busyTaskId == null,
                                                modifier = Modifier.semantics { contentDescription = toggleCd },
                                                onCheckedChange = { targetEnabled ->
                                                    scope.launch {
                                                        busyTaskId = task.id
                                                        val res = repository.setScheduledTaskEnabled(task, targetEnabled)
                                                        busyTaskId = null
                                                        when (res) {
                                                            is MutationResult.ConfirmedSuccess -> {
                                                                bannerIsError = false
                                                                bannerMessage = String.format(
                                                                    if (targetEnabled) enabledToastFmt else disabledToastFmt,
                                                                    task.name,
                                                                )
                                                                runCatching { repository.listScheduledTasks() }.onSuccess { tasks = it }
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
                                            )
                                        }
                                    }
                                }
                            }
                        }
                    }
                }

                NasTab.USERS -> NasUsersTab(
                    currentUsername = workspace.profile.username,
                    users = users,
                    repository = repository,
                    onRefresh = { loadCurrent(forceSpinner = false) },
                    onBanner = { msg, err ->
                        bannerMessage = msg
                        bannerIsError = err
                    },
                )

                NasTab.LOGS -> {
                    val timeFilteredLogs = remember(logs, logTimeRange) {
                        filterNasLogsByTime(logs, logTimeRange)
                    }
                    val errorCount = remember(timeFilteredLogs) { timeFilteredLogs.count { it.severity == NasLogSeverity.ERROR } }
                    val warningCount = remember(timeFilteredLogs) { timeFilteredLogs.count { it.severity == NasLogSeverity.WARNING } }
                    val infoCount = remember(timeFilteredLogs) { timeFilteredLogs.count { it.severity == NasLogSeverity.INFO } }
                    val visibleLogs = remember(logs, logTimeRange, logSeverity, logSearchQuery) {
                        filterNasLogs(logs, logTimeRange, logSeverity, logSearchQuery)
                    }

                    Column(modifier = Modifier.fillMaxSize()) {
                        // 紧凑日志筛选栏：左侧时间范围下拉、中间结果条数、右侧按需展开搜索图标
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(horizontal = 16.dp, vertical = 6.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.SpaceBetween,
                        ) {
                            Row(
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(10.dp),
                            ) {
                                Box {
                                    Surface(
                                        shape = RoundedCornerShape(10.dp),
                                        color = LanStashTheme.palette.glassTint,
                                        modifier = Modifier
                                            .clip(RoundedCornerShape(10.dp))
                                            .clickable { showLogTimeMenu = true },
                                    ) {
                                        Row(
                                            modifier = Modifier.padding(horizontal = 12.dp, vertical = 7.dp),
                                            verticalAlignment = Alignment.CenterVertically,
                                            horizontalArrangement = Arrangement.spacedBy(6.dp),
                                        ) {
                                            Icon(
                                                imageVector = Icons.Outlined.Schedule,
                                                contentDescription = null,
                                                tint = LanStashTheme.palette.accent,
                                                modifier = Modifier.size(16.dp),
                                            )
                                            Text(
                                                text = logTimeRangeLabel(logTimeRange),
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
                                    DropdownMenu(
                                        expanded = showLogTimeMenu,
                                        onDismissRequest = { showLogTimeMenu = false },
                                    ) {
                                        NasLogTimeRange.entries.forEach { range ->
                                            DropdownMenuItem(
                                                text = { Text(logTimeRangeLabel(range)) },
                                                trailingIcon = if (logTimeRange == range) {
                                                    {
                                                        Icon(
                                                            imageVector = Icons.Outlined.Check,
                                                            contentDescription = null,
                                                            tint = LanStashTheme.palette.accent,
                                                        )
                                                    }
                                                } else {
                                                    null
                                                },
                                                onClick = {
                                                    logTimeRange = range
                                                    showLogTimeMenu = false
                                                },
                                            )
                                        }
                                    }
                                }
                                Text(
                                    text = stringResource(R.string.nas_log_count_summary, visibleLogs.size),
                                    style = MaterialTheme.typography.labelMedium,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                            }

                            IconButton(
                                onClick = {
                                    if (showLogSearch || logSearchQuery.isNotBlank()) {
                                        showLogSearch = false
                                        logSearchQuery = ""
                                    } else {
                                        showLogSearch = true
                                    }
                                },
                                modifier = Modifier.size(36.dp),
                            ) {
                                Icon(
                                    imageVector = Icons.Outlined.Search,
                                    contentDescription = stringResource(R.string.nas_log_search_hint),
                                    tint = if (showLogSearch || logSearchQuery.isNotBlank()) {
                                        LanStashTheme.palette.accent
                                    } else {
                                        MaterialTheme.colorScheme.onSurface
                                    },
                                    modifier = Modifier.size(20.dp),
                                )
                            }
                        }

                        if (showLogSearch || logSearchQuery.isNotBlank()) {
                            LanStashSearchBar(
                                query = logSearchQuery,
                                onQueryChange = { logSearchQuery = it },
                                placeholder = stringResource(R.string.nas_log_search_hint),
                                onSubmit = {},
                                modifier = Modifier.padding(horizontal = 16.dp, vertical = 4.dp),
                            )
                        }

                        // 严重程度分类胶囊（含当前时间段实时计数）
                        LazyRow(
                            contentPadding = PaddingValues(horizontal = 16.dp, vertical = 4.dp),
                            horizontalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            item {
                                LogSeverityFilterPill(
                                    label = "${stringResource(R.string.nas_log_severity_all)} (${timeFilteredLogs.size})",
                                    selected = logSeverity == null,
                                    selectedBg = LanStashTheme.palette.accent.copy(alpha = 0.16f),
                                    selectedText = LanStashTheme.palette.accent,
                                    onClick = { logSeverity = null },
                                )
                            }
                            item {
                                LogSeverityFilterPill(
                                    label = "${stringResource(R.string.nas_log_severity_error)} ($errorCount)",
                                    selected = logSeverity == NasLogSeverity.ERROR,
                                    selectedBg = ErrorRedBg,
                                    selectedText = ErrorRedText,
                                    onClick = { logSeverity = NasLogSeverity.ERROR },
                                )
                            }
                            item {
                                LogSeverityFilterPill(
                                    label = "${stringResource(R.string.nas_log_severity_warning)} ($warningCount)",
                                    selected = logSeverity == NasLogSeverity.WARNING,
                                    selectedBg = WarningAmberBg,
                                    selectedText = WarningAmberText,
                                    onClick = { logSeverity = NasLogSeverity.WARNING },
                                )
                            }
                            item {
                                LogSeverityFilterPill(
                                    label = "${stringResource(R.string.nas_log_severity_info)} ($infoCount)",
                                    selected = logSeverity == NasLogSeverity.INFO,
                                    selectedBg = InfoBlueBg,
                                    selectedText = InfoBlueText,
                                    onClick = { logSeverity = NasLogSeverity.INFO },
                                )
                            }
                        }

                        val logListState = if (visibleLogs.isEmpty()) PageLoadState.FILTERED_EMPTY else PageLoadState.CONTENT
                        LanStashStateContainer(
                            state = logListState,
                            modifier = Modifier.weight(1f),
                            onClearFilter = {
                                logTimeRange = NasLogTimeRange.ALL
                                logSeverity = null
                                logSearchQuery = ""
                                showLogSearch = false
                            },
                        ) {
                            LazyColumn(
                                contentPadding = PaddingValues(horizontal = 16.dp, vertical = 8.dp),
                                verticalArrangement = Arrangement.spacedBy(8.dp),
                            ) {
                                items(visibleLogs) { log ->
                                    val (badgeBg, badgeText, badgeLabel) = when (log.severity) {
                                        NasLogSeverity.ERROR -> Triple(
                                            ErrorRedBg,
                                            ErrorRedText,
                                            stringResource(R.string.nas_log_severity_error),
                                        )
                                        NasLogSeverity.WARNING -> Triple(
                                            WarningAmberBg,
                                            WarningAmberText,
                                            stringResource(R.string.nas_log_severity_warning),
                                        )
                                        NasLogSeverity.INFO -> Triple(
                                            InfoBlueBg,
                                            InfoBlueText,
                                            stringResource(R.string.nas_log_severity_info),
                                        )
                                    }
                                    LanStashCard(
                                        modifier = Modifier.fillMaxWidth(),
                                        contentPadding = PaddingValues(horizontal = 14.dp, vertical = 11.dp),
                                    ) {
                                        Row(
                                            modifier = Modifier.fillMaxWidth(),
                                            horizontalArrangement = Arrangement.SpaceBetween,
                                            verticalAlignment = Alignment.CenterVertically,
                                        ) {
                                            Row(
                                                verticalAlignment = Alignment.CenterVertically,
                                                horizontalArrangement = Arrangement.spacedBy(6.dp),
                                            ) {
                                                LanStashPillBadge(
                                                    label = badgeLabel,
                                                    color = badgeBg,
                                                    textColor = badgeText,
                                                )
                                                if (log.who.isNotBlank()) {
                                                    Text(
                                                        text = log.who,
                                                        style = MaterialTheme.typography.labelMedium,
                                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                                        maxLines = 1,
                                                        overflow = TextOverflow.Ellipsis,
                                                    )
                                                }
                                            }
                                            Text(
                                                text = log.time,
                                                style = MaterialTheme.typography.labelSmall,
                                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                            )
                                        }
                                        Spacer(modifier = Modifier.height(6.dp))
                                        Text(
                                            text = log.description,
                                            style = MaterialTheme.typography.bodyMedium,
                                            color = MaterialTheme.colorScheme.onSurface,
                                        )
                                        if (log.source.isNotBlank()) {
                                            Spacer(modifier = Modifier.height(4.dp))
                                            Text(
                                                text = log.source,
                                                style = MaterialTheme.typography.labelSmall,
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
    }

    pendingPowerReboot?.let { isReboot ->
        LanStashDestructiveConfirmDialog(
            title = stringResource(if (isReboot) R.string.nas_reboot else R.string.nas_shutdown),
            message = stringResource(if (isReboot) R.string.nas_reboot_confirm else R.string.nas_shutdown_confirm),
            confirmLabel = stringResource(if (isReboot) R.string.nas_reboot else R.string.nas_shutdown),
            onConfirm = {
                pendingPowerReboot = null
                scope.launch { repository.executePowerAction(reboot = isReboot) }
            },
            onDismiss = { pendingPowerReboot = null },
        )
    }

    // 硬盘详情与健康检测底部面板
    selectedDiskDetail?.let { disk ->
        val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)
        val isHealthy = disk.smartStatus.equals("normal", ignoreCase = true) ||
            disk.status.equals("normal", ignoreCase = true)
        ModalBottomSheet(
            onDismissRequest = { selectedDiskDetail = null },
            sheetState = sheetState,
            containerColor = LanStashTheme.palette.surface,
            shape = RoundedCornerShape(topStart = 24.dp, topEnd = 24.dp),
        ) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .verticalScroll(rememberScrollState())
                    .padding(horizontal = 20.dp)
                    .padding(bottom = 28.dp),
                verticalArrangement = Arrangement.spacedBy(14.dp),
            ) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Row(
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        Text(
                            text = localizeDriveName(disk.name),
                            style = MaterialTheme.typography.titleMedium,
                        )
                        LanStashPillBadge(
                            label = stringResource(if (disk.isSsd) R.string.nas_disk_type_ssd else R.string.nas_disk_type_hdd),
                        )
                    }
                    LanStashPillBadge(
                        label = localizeStorageStatus(disk.smartStatus.ifBlank { disk.status }),
                        color = if (isHealthy) HealthyGreenBg else WarningAmberBg,
                        textColor = if (isHealthy) HealthyGreenText else WarningAmberText,
                    )
                }

                LanStashCard(
                    modifier = Modifier.fillMaxWidth(),
                    contentPadding = PaddingValues(horizontal = 14.dp, vertical = 10.dp),
                ) {
                    val rows = buildList {
                        if (disk.model.isNotBlank()) add(stringResource(R.string.nas_disk_field_model) to disk.model.trim())
                        if (disk.vendor.isNotBlank()) add(stringResource(R.string.nas_disk_field_vendor) to disk.vendor.trim())
                        if (disk.sizeBytes > 0L) add(stringResource(R.string.nas_disk_field_capacity) to formatByteSize(disk.sizeBytes))
                        disk.temperatureCelsius?.let { add(stringResource(R.string.nas_disk_field_temperature) to "${it}°C") }
                        if (disk.diskType.isNotBlank()) add(stringResource(R.string.nas_disk_field_interface) to disk.diskType.uppercase())
                        if (disk.location.isNotBlank()) add(stringResource(R.string.nas_disk_field_location) to disk.location)
                        if (disk.usedBy.isNotBlank()) add(stringResource(R.string.nas_disk_field_allocation) to localizeDiskUsedBy(disk.usedBy))
                        if (disk.serialNumber.isNotBlank()) add(stringResource(R.string.nas_disk_field_serial) to disk.serialNumber)
                        if (disk.firmwareVersion.isNotBlank()) add(stringResource(R.string.nas_disk_field_firmware) to disk.firmwareVersion)
                        disk.badSectorCount?.let { add(stringResource(R.string.nas_disk_field_bad_sectors) to it.toString()) }
                        disk.estimatedLifePercent?.let { add(stringResource(R.string.nas_disk_field_life) to "${it}%") }
                    }
                    rows.forEachIndexed { index, (label, value) ->
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(vertical = 7.dp),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Text(
                                text = label,
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                            Spacer(modifier = Modifier.width(12.dp))
                            Text(
                                text = value,
                                style = MaterialTheme.typography.bodyMedium,
                                color = MaterialTheme.colorScheme.onSurface,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                            )
                        }
                        if (index < rows.lastIndex) {
                            HorizontalDivider(color = LanStashTheme.palette.separator.copy(alpha = 0.5f))
                        }
                    }
                }

                if (disk.supportsSmartTest) {
                    Text(
                        text = stringResource(R.string.nas_disk_health_section),
                        style = MaterialTheme.typography.labelLarge,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(10.dp),
                    ) {
                        Button(
                            onClick = {
                                selectedDiskDetail = null
                                smartTestCandidate = disk to "quick"
                            },
                            shape = RoundedCornerShape(10.dp),
                            modifier = Modifier.weight(1f),
                        ) {
                            Icon(Icons.Outlined.HealthAndSafety, contentDescription = null, modifier = Modifier.size(18.dp))
                            Spacer(modifier = Modifier.width(6.dp))
                            Text(stringResource(R.string.nas_smart_quick))
                        }
                        OutlinedButton(
                            onClick = {
                                selectedDiskDetail = null
                                smartTestCandidate = disk to "extended"
                            },
                            shape = RoundedCornerShape(10.dp),
                            modifier = Modifier.weight(1f),
                        ) {
                            Text(stringResource(R.string.nas_smart_extended))
                        }
                    }
                }
            }
        }
    }

    smartTestCandidate?.let { (disk, testType) ->
        val isExtended = testType.equals("extended", ignoreCase = true)
        LanStashDestructiveConfirmDialog(
            title = stringResource(if (isExtended) R.string.nas_smart_extended else R.string.nas_smart_quick),
            message = stringResource(
                if (isExtended) R.string.nas_smart_extended_confirm else R.string.nas_smart_confirm,
                localizeDriveName(disk.name),
            ),
            confirmLabel = stringResource(R.string.action_start),
            onConfirm = {
                smartTestCandidate = null
                scope.launch {
                    val res = repository.runSmartTest(disk.device, testType)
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
                }
            },
            onDismiss = { smartTestCandidate = null },
        )
    }

    runTaskCandidate?.let { task ->
        LanStashDestructiveConfirmDialog(
            title = stringResource(R.string.nas_task_run_title),
            message = stringResource(R.string.nas_task_run_confirm, task.name),
            confirmLabel = stringResource(R.string.action_start),
            onConfirm = {
                runTaskCandidate = null
                scope.launch {
                    val res = repository.runScheduledTask(task.id)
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
                }
            },
            onDismiss = { runTaskCandidate = null },
        )
    }

    kickCandidate?.let { conn ->
        LanStashDestructiveConfirmDialog(
            title = stringResource(R.string.nas_kick_connection),
            message = stringResource(R.string.nas_kick_connection_confirm, conn.who, conn.from),
            confirmLabel = stringResource(R.string.action_disconnect),
            onConfirm = {
                kickCandidate = null
                scope.launch {
                    busyConnectionKey = conn.stableKey
                    val res = repository.kickConnection(conn)
                    busyConnectionKey = null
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
                    runCatching { repository.listConnections() }.onSuccess { connections = it }
                }
            },
            onDismiss = { kickCandidate = null },
        )
    }
}

@Composable
private fun MetricGaugeCard(
    title: String,
    valueText: String,
    fraction: Float,
    accentColor: Color,
    modifier: Modifier = Modifier,
    subtitle: String? = null,
) {
    LanStashCard(
        modifier = modifier,
        contentPadding = PaddingValues(12.dp),
    ) {
        Text(
            text = title,
            style = MaterialTheme.typography.labelMedium,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
        Spacer(modifier = Modifier.height(4.dp))
        Text(
            text = valueText,
            style = MaterialTheme.typography.titleLarge,
            color = MaterialTheme.colorScheme.onSurface,
        )
        Spacer(modifier = Modifier.height(8.dp))
        LinearProgressIndicator(
            progress = { fraction },
            modifier = Modifier
                .fillMaxWidth()
                .height(5.dp)
                .clip(RoundedCornerShape(3.dp)),
            color = accentColor,
            trackColor = LanStashTheme.palette.glassTint,
        )
        if (!subtitle.isNullOrBlank()) {
            Spacer(modifier = Modifier.height(4.dp))
            Text(
                text = subtitle,
                style = MaterialTheme.typography.labelSmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
    }
}

@Composable
private fun MetricThroughputCard(
    title: String,
    primaryLine: String,
    secondaryLine: String,
    primaryColor: Color,
    modifier: Modifier = Modifier,
) {
    LanStashCard(
        modifier = modifier,
        contentPadding = PaddingValues(12.dp),
    ) {
        Text(
            text = title,
            style = MaterialTheme.typography.labelMedium,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
        Spacer(modifier = Modifier.height(6.dp))
        Text(
            text = primaryLine,
            style = MaterialTheme.typography.titleSmall,
            color = primaryColor,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
        )
        Spacer(modifier = Modifier.height(3.dp))
        Text(
            text = secondaryLine,
            style = MaterialTheme.typography.bodySmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
        )
    }
}

@Composable
private fun StorageSummaryStat(
    count: String,
    label: String,
    modifier: Modifier = Modifier,
) {
    Column(
        modifier = modifier,
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(2.dp),
    ) {
        Text(
            text = count,
            style = MaterialTheme.typography.titleMedium,
            color = MaterialTheme.colorScheme.onSurface,
        )
        Text(
            text = label,
            style = MaterialTheme.typography.labelSmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
    }
}

@Composable
private fun LogSeverityFilterPill(
    label: String,
    selected: Boolean,
    selectedBg: Color,
    selectedText: Color,
    onClick: () -> Unit,
) {
    Surface(
        shape = RoundedCornerShape(999.dp),
        color = if (selected) selectedBg else LanStashTheme.palette.glassTint,
        modifier = Modifier
            .clip(RoundedCornerShape(999.dp))
            .clickable(onClick = onClick),
    ) {
        Text(
            text = label,
            style = MaterialTheme.typography.labelMedium.copy(
                fontWeight = if (selected) FontWeight.SemiBold else FontWeight.Normal,
            ),
            color = if (selected) selectedText else MaterialTheme.colorScheme.onSurfaceVariant,
            modifier = Modifier.padding(horizontal = 12.dp, vertical = 6.dp),
        )
    }
}

@Composable
private fun logTimeRangeLabel(range: NasLogTimeRange): String = when (range) {
    NasLogTimeRange.ALL -> stringResource(R.string.nas_log_time_all)
    NasLogTimeRange.TODAY -> stringResource(R.string.nas_log_time_today)
    NasLogTimeRange.LAST_7_DAYS -> stringResource(R.string.nas_log_time_7d)
    NasLogTimeRange.LAST_30_DAYS -> stringResource(R.string.nas_log_time_30d)
}

@Composable
private fun localizePoolName(rawId: String): String {
    val match = Regex("^(?:reuse|pool|storage_pool)[_\\s]*(\\d+)$", RegexOption.IGNORE_CASE).matchEntire(rawId.trim())
    return if (match != null) {
        stringResource(R.string.nas_pool_numbered, match.groupValues[1])
    } else {
        rawId
    }
}

@Composable
private fun formatRaidType(raw: String): String = when (raw.lowercase().trim()) {
    "shr_1", "shr" -> "SHR"
    "shr_2" -> "SHR-2"
    "raid_0", "raid0" -> "RAID 0"
    "raid_1", "raid1" -> "RAID 1"
    "raid_5", "raid5" -> "RAID 5"
    "raid_6", "raid6" -> "RAID 6"
    "raid_10", "raid10" -> "RAID 10"
    "raid_f1" -> "RAID F1"
    "basic", "single" -> stringResource(R.string.nas_raid_single)
    "jbod" -> "JBOD"
    else -> raw.replace('_', ' ').uppercase()
}

private fun formatFileSystem(raw: String): String = when (raw.lowercase().trim()) {
    "btrfs" -> "Btrfs"
    "ext4" -> "EXT4"
    "ext3" -> "EXT3"
    else -> raw.uppercase()
}

@Composable
private fun localizeDiskUsedBy(raw: String): String {
    val lower = raw.lowercase().trim()
    return when {
        lower == "unused" || lower == "uninitialized" -> stringResource(R.string.nas_disk_used_unused)
        lower.contains("spare") -> stringResource(R.string.nas_disk_used_hot_spare)
        lower.contains("cache") -> stringResource(R.string.nas_disk_used_ssd_cache)
        else -> localizePoolName(raw)
    }
}

@Composable
private fun localizeTaskType(raw: String): String? = when (raw.lowercase().trim()) {
    "script" -> stringResource(R.string.nas_task_type_script)
    "recycle" -> stringResource(R.string.nas_task_type_recycle)
    "service" -> stringResource(R.string.nas_task_type_service)
    "beep" -> stringResource(R.string.nas_task_type_beep)
    "shutdown", "reboot", "power" -> stringResource(R.string.nas_task_type_power)
    else -> null
}

@Composable
private fun nasTabLabel(tab: NasTab): String = when (tab) {
    NasTab.OVERVIEW -> stringResource(R.string.nas_tab_overview)
    NasTab.STORAGE -> stringResource(R.string.nas_tab_storage)
    NasTab.PACKAGES -> stringResource(R.string.nas_tab_packages)
    NasTab.TASKS -> stringResource(R.string.nas_tab_tasks)
    NasTab.USERS -> stringResource(R.string.nas_tab_users)
    NasTab.LOGS -> stringResource(R.string.nas_tab_logs)
}

@Composable
private fun localizeVolumeName(rawId: String): String {
    val match = Regex("^volume_(\\d+)$", RegexOption.IGNORE_CASE).matchEntire(rawId.trim())
    return if (match != null) {
        stringResource(R.string.nas_volume_numbered, match.groupValues[1])
    } else {
        rawId
    }
}

@Composable
private fun localizeDriveName(rawName: String): String {
    val match = Regex("^Drive\\s*(\\d+)$", RegexOption.IGNORE_CASE).matchEntire(rawName.trim())
    return if (match != null) {
        stringResource(R.string.nas_drive_numbered, match.groupValues[1])
    } else {
        rawName
    }
}

private fun isStorageHealthyStatus(raw: String): Boolean {
    val norm = raw.lowercase().trim()
    return norm.isBlank() ||
        norm == "normal" ||
        norm == "healthy" ||
        norm == "status_level_normal" ||
        norm.endsWith("_normal")
}

@Composable
private fun localizeStorageStatus(raw: String): String {
    val norm = raw.lowercase().trim()
    return when {
        norm.isBlank() || norm == "normal" || norm == "healthy" || norm.endsWith("_normal") ->
            stringResource(R.string.status_healthy)
        norm == "warning" || norm == "degraded" || norm == "attention" || norm.endsWith("_warning") ->
            stringResource(R.string.status_warning)
        norm == "crashed" || norm == "error" || norm == "failing" || norm == "danger" ||
            norm.endsWith("_danger") || norm.endsWith("_error") ->
            stringResource(R.string.status_abnormal)
        norm == "initializing" || norm == "expanding" || norm == "repairing" || norm == "rebuilding" ->
            stringResource(R.string.status_processing)
        else -> stringResource(R.string.status_healthy)
    }
}

@Composable
private fun formatUptimeFriendly(raw: String): String {
    val parts = raw.trim().split(":")
    if (parts.size == 3) {
        val totalHours = parts[0].toIntOrNull()
        val minutes = parts[1].toIntOrNull()
        if (totalHours != null && minutes != null) {
            val days = totalHours / 24
            val remHours = totalHours % 24
            return if (days > 0) {
                stringResource(R.string.nas_uptime_days_hours, days, remHours)
            } else {
                stringResource(R.string.nas_uptime_hours_minutes, remHours, minutes)
            }
        }
    }
    return raw
}
