package io.github.qwertyuiop1995.dsmnativeclient.feature.nas.ui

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
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.PlayArrow
import androidx.compose.material.icons.outlined.PowerSettingsNew
import androidx.compose.material.icons.outlined.Refresh
import androidx.compose.material.icons.outlined.RestartAlt
import androidx.compose.material.icons.outlined.Stop
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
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
import androidx.compose.ui.unit.dp
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashCard
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDestructiveConfirmDialog
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashPillBadge
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashProgressCard
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashSectionHeader
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashStateContainer
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.PageLoadState
import io.github.qwertyuiop1995.dsmnativeclient.core.model.WorkspaceSection
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.ui.formatByteSize
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data.*
import io.github.qwertyuiop1995.dsmnativeclient.localization.localize
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme
import kotlinx.coroutines.launch

private enum class NasTab { OVERVIEW, STORAGE, PACKAGES, TASKS, USERS, LOGS }

@Composable
fun NasAdminScreen(
    workspace: ConnectedWorkspace,
    modifier: Modifier = Modifier,
) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val repository = remember(workspace.owner) { NasAdminRepository(workspace) }

    if (!workspace.isModuleAllowed(WorkspaceSection.NAS_ADMIN)) {
        LanStashStateContainer(
            state = PageLoadState.EMPTY,
            emptyTitle = stringResource(R.string.module_unavailable_title),
            emptyDescription = stringResource(R.string.module_unavailable_nas_admin),
            modifier = modifier,
        ) {}
        return
    }

    var activeTab by remember(workspace.owner) { mutableStateOf(NasTab.OVERVIEW) }
    var overview by remember(workspace.owner) { mutableStateOf<NasSystemOverview?>(null) }
    var storage by remember(workspace.owner) { mutableStateOf<NasStorageSnapshot?>(null) }
    var packages by remember(workspace.owner) { mutableStateOf<List<NasPackageItem>>(emptyList()) }
    var tasks by remember(workspace.owner) { mutableStateOf<List<NasScheduledTask>>(emptyList()) }
    var users by remember(workspace.owner) { mutableStateOf<List<NasUserItem>>(emptyList()) }
    var connections by remember(workspace.owner) { mutableStateOf<List<NasConnectionItem>>(emptyList()) }
    var logs by remember(workspace.owner) { mutableStateOf<List<NasLogItem>>(emptyList()) }
    var loading by remember(workspace.owner) { mutableStateOf(true) }
    var errorFailure by remember(workspace.owner) { mutableStateOf<DsmFailure?>(null) }

    var pendingPowerReboot by remember { mutableStateOf<Boolean?>(null) }
    var smartDiskCandidate by remember { mutableStateOf<NasDiskItem?>(null) }

    fun loadCurrent() {
        scope.launch {
            loading = true
            errorFailure = null
            try {
                when (activeTab) {
                    NasTab.OVERVIEW -> {
                        overview = repository.getOverview()
                        connections = runCatching { repository.listConnections() }.getOrDefault(emptyList())
                    }
                    NasTab.STORAGE -> storage = repository.getStorageSnapshot()
                    NasTab.PACKAGES -> packages = repository.listPackages()
                    NasTab.TASKS -> tasks = repository.listScheduledTasks()
                    NasTab.USERS -> users = repository.listUsers()
                    NasTab.LOGS -> logs = repository.listSystemLogs()
                }
            } catch (error: DsmFailure) {
                errorFailure = error
            } finally {
                loading = false
            }
        }
    }

    LaunchedEffect(workspace.owner, activeTab) { loadCurrent() }

    Column(modifier = modifier.fillMaxSize()) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .horizontalScroll(rememberScrollState())
                .padding(horizontal = 16.dp, vertical = 8.dp),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            FilterChip(selected = activeTab == NasTab.OVERVIEW, onClick = { activeTab = NasTab.OVERVIEW }, label = { Text(stringResource(R.string.nas_tab_overview)) })
            FilterChip(selected = activeTab == NasTab.STORAGE, onClick = { activeTab = NasTab.STORAGE }, label = { Text(stringResource(R.string.nas_tab_storage)) })
            FilterChip(selected = activeTab == NasTab.PACKAGES, onClick = { activeTab = NasTab.PACKAGES }, label = { Text(stringResource(R.string.nas_tab_packages)) })
            FilterChip(selected = activeTab == NasTab.TASKS, onClick = { activeTab = NasTab.TASKS }, label = { Text(stringResource(R.string.nas_tab_tasks)) })
            FilterChip(selected = activeTab == NasTab.USERS, onClick = { activeTab = NasTab.USERS }, label = { Text(stringResource(R.string.nas_tab_users)) })
            FilterChip(selected = activeTab == NasTab.LOGS, onClick = { activeTab = NasTab.LOGS }, label = { Text(stringResource(R.string.nas_tab_logs)) })
            IconButton(onClick = { loadCurrent() }) {
                Icon(Icons.Outlined.Refresh, contentDescription = stringResource(R.string.action_refresh))
            }
        }

        val pageState = when {
            loading -> PageLoadState.LOADING
            errorFailure != null -> PageLoadState.ERROR
            activeTab == NasTab.OVERVIEW && overview == null -> PageLoadState.EMPTY
            activeTab == NasTab.STORAGE && storage == null -> PageLoadState.EMPTY
            activeTab == NasTab.PACKAGES && packages.isEmpty() -> PageLoadState.EMPTY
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
            onRetry = { loadCurrent() },
        ) {
            when (activeTab) {
                NasTab.OVERVIEW -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(12.dp),
                ) {
                    overview?.let { info ->
                        item {
                            LanStashCard(modifier = Modifier.fillMaxWidth()) {
                                Text(text = info.model.ifBlank { workspace.profile.name }, style = MaterialTheme.typography.titleMedium)
                                Spacer(modifier = Modifier.height(4.dp))
                                Text(text = info.firmwareVersion, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                                Spacer(modifier = Modifier.height(10.dp))
                                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                    info.cpuUsagePercent?.let { LanStashPillBadge(label = "CPU $it%") }
                                    info.memoryUsagePercent?.let { LanStashPillBadge(label = "RAM $it%") }
                                    info.temperatureCelsius?.let { LanStashPillBadge(label = "${it}°C") }
                                }
                            }
                        }
                        item {
                            LanStashSectionHeader(title = stringResource(R.string.nas_power_title))
                            Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                                OutlinedButton(
                                    onClick = { pendingPowerReboot = true },
                                    shape = RoundedCornerShape(10.dp),
                                ) {
                                    Icon(Icons.Outlined.RestartAlt, contentDescription = null)
                                    Text(stringResource(R.string.nas_reboot))
                                }
                                OutlinedButton(
                                    onClick = { pendingPowerReboot = false },
                                    shape = RoundedCornerShape(10.dp),
                                    colors = ButtonDefaults.outlinedButtonColors(contentColor = MaterialTheme.colorScheme.error),
                                ) {
                                    Icon(Icons.Outlined.PowerSettingsNew, contentDescription = null)
                                    Text(stringResource(R.string.nas_shutdown))
                                }
                            }
                        }
                    }
                    if (connections.isNotEmpty()) {
                        item { LanStashSectionHeader(title = stringResource(R.string.nas_connections_title)) }
                        items(connections) { conn ->
                            LanStashCard(modifier = Modifier.fillMaxWidth()) {
                                Text(text = "${conn.who} · ${conn.type}", style = MaterialTheme.typography.titleSmall)
                                Text(text = "${conn.from} ${conn.descr}", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                            }
                        }
                    }
                }
                NasTab.STORAGE -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    storage?.let { snap ->
                        if (snap.volumes.isNotEmpty()) {
                            item { LanStashSectionHeader(title = stringResource(R.string.nas_volumes_title)) }
                            items(snap.volumes, key = { it.id }) { vol ->
                                LanStashProgressCard(
                                    title = vol.id,
                                    subtitle = "${vol.status} · ${formatByteSize(vol.usedBytes)} / ${formatByteSize(vol.totalBytes)}",
                                    progress = vol.usageFraction,
                                )
                            }
                        }
                        if (snap.disks.isNotEmpty()) {
                            item { LanStashSectionHeader(title = stringResource(R.string.nas_disks_title)) }
                            items(snap.disks, key = { it.id }) { disk ->
                                LanStashCard(modifier = Modifier.fillMaxWidth()) {
                                    Row(
                                        modifier = Modifier.fillMaxWidth(),
                                        horizontalArrangement = Arrangement.SpaceBetween,
                                        verticalAlignment = Alignment.CenterVertically,
                                    ) {
                                        Column(modifier = Modifier.weight(1f)) {
                                            Text(text = "${disk.name} · ${disk.model}", style = MaterialTheme.typography.titleSmall)
                                            Text(
                                                text = "${formatByteSize(disk.sizeBytes)} · ${disk.smartStatus} · ${disk.temperatureCelsius ?: "-"}°C",
                                                style = MaterialTheme.typography.bodySmall,
                                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                            )
                                        }
                                        OutlinedButton(onClick = { smartDiskCandidate = disk }, shape = RoundedCornerShape(10.dp)) {
                                            Text(stringResource(R.string.nas_smart_quick))
                                        }
                                    }
                                }
                            }
                        }
                        if (snap.externalDevices.isNotEmpty()) {
                            item { LanStashSectionHeader(title = stringResource(R.string.nas_external_devices_title)) }
                            items(snap.externalDevices) { ext ->
                                LanStashCard(modifier = Modifier.fillMaxWidth()) {
                                    Text(text = "${ext.name} (${ext.busType})", style = MaterialTheme.typography.titleSmall)
                                    Text(text = ext.status, style = MaterialTheme.typography.bodySmall)
                                }
                            }
                        }
                    }
                }
                NasTab.PACKAGES -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    items(packages, key = { it.id }) { pkg ->
                        LanStashCard(modifier = Modifier.fillMaxWidth()) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Column(modifier = Modifier.weight(1f)) {
                                    Text(text = pkg.name, style = MaterialTheme.typography.titleSmall)
                                    Text(
                                        text = "${pkg.version} · ${pkg.status}",
                                        style = MaterialTheme.typography.bodySmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    )
                                }
                                if (pkg.startable) {
                                    IconButton(onClick = {
                                        scope.launch {
                                            repository.controlPackage(pkg.id, start = !pkg.isRunning)
                                            loadCurrent()
                                        }
                                    }) {
                                        Icon(
                                            imageVector = if (pkg.isRunning) Icons.Outlined.Stop else Icons.Outlined.PlayArrow,
                                            contentDescription = stringResource(if (pkg.isRunning) R.string.action_stop else R.string.action_start),
                                            tint = LanStashTheme.palette.accent,
                                        )
                                    }
                                }
                            }
                        }
                    }
                }
                NasTab.TASKS -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    items(tasks, key = { it.id }) { task ->
                        LanStashCard(modifier = Modifier.fillMaxWidth()) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Column(modifier = Modifier.weight(1f)) {
                                    Text(text = task.name, style = MaterialTheme.typography.titleSmall)
                                    Text(text = task.owner, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                                }
                                if (task.canRun) {
                                    IconButton(onClick = { scope.launch { repository.runScheduledTask(task.id) } }) {
                                        Icon(Icons.Outlined.PlayArrow, contentDescription = stringResource(R.string.action_start), tint = LanStashTheme.palette.accent)
                                    }
                                }
                            }
                        }
                    }
                }
                NasTab.USERS -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    items(users, key = { it.name }) { user ->
                        LanStashCard(modifier = Modifier.fillMaxWidth()) {
                            Text(text = user.name, style = MaterialTheme.typography.titleSmall)
                            if (user.description.isNotBlank() || user.email.isNotBlank()) {
                                Text(
                                    text = listOf(user.description, user.email).filter(String::isNotBlank).joinToString(" · "),
                                    style = MaterialTheme.typography.bodySmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                            }
                        }
                    }
                }
                NasTab.LOGS -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    items(logs) { log ->
                        LanStashCard(modifier = Modifier.fillMaxWidth()) {
                            Text(text = "${log.time} · ${log.level} · ${log.who}", style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                            Text(text = log.description, style = MaterialTheme.typography.bodySmall)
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

    smartDiskCandidate?.let { disk ->
        LanStashDestructiveConfirmDialog(
            title = stringResource(R.string.nas_smart_quick),
            message = stringResource(R.string.nas_smart_confirm, disk.name),
            confirmLabel = stringResource(R.string.action_start),
            onConfirm = {
                smartDiskCandidate = null
                scope.launch { repository.runSmartTest(disk.device, "quick") }
            },
            onDismiss = { smartDiskCandidate = null },
        )
    }
}
