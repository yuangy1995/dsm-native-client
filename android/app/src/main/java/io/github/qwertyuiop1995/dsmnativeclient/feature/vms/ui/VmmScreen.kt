package io.github.qwertyuiop1995.dsmnativeclient.feature.vms.ui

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
import androidx.compose.material.icons.outlined.Close
import androidx.compose.material.icons.outlined.DeleteOutline
import androidx.compose.material.icons.outlined.PlayArrow
import androidx.compose.material.icons.outlined.PowerSettingsNew
import androidx.compose.material.icons.outlined.Refresh
import androidx.compose.material.icons.outlined.RestartAlt
import androidx.compose.material.icons.outlined.Terminal
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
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
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashCard
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDestructiveConfirmDialog
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashPillBadge
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashStateContainer
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.PageLoadState
import io.github.qwertyuiop1995.dsmnativeclient.core.model.WorkspaceSection
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.feature.vms.data.*
import io.github.qwertyuiop1995.dsmnativeclient.localization.localize
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme
import kotlinx.coroutines.launch

private enum class VmmTab { GUESTS, NETWORKS, IMAGES }

@Composable
fun VmmScreen(
    workspace: ConnectedWorkspace,
    modifier: Modifier = Modifier,
) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val repository = remember(workspace.owner) { VmmRepository(workspace) }

    if (!workspace.isModuleAllowed(WorkspaceSection.VMS)) {
        LanStashStateContainer(
            state = PageLoadState.EMPTY,
            emptyTitle = stringResource(R.string.module_unavailable_title),
            emptyDescription = stringResource(R.string.module_unavailable_vms),
            modifier = modifier,
        ) {}
        return
    }

    var activeTab by remember(workspace.owner) { mutableStateOf(VmmTab.GUESTS) }
    var guests by remember(workspace.owner) { mutableStateOf<List<VmmGuestItem>>(emptyList()) }
    var networks by remember(workspace.owner) { mutableStateOf<List<VmmNetworkItem>>(emptyList()) }
    var images by remember(workspace.owner) { mutableStateOf<List<VmmImageItem>>(emptyList()) }
    var loading by remember(workspace.owner) { mutableStateOf(true) }
    var errorFailure by remember(workspace.owner) { mutableStateOf<DsmFailure?>(null) }

    var deleteGuest by remember { mutableStateOf<VmmGuestItem?>(null) }
    var consoleGuest by remember { mutableStateOf<VmmGuestItem?>(null) }

    fun loadCurrent() {
        scope.launch {
            loading = true
            errorFailure = null
            try {
                when (activeTab) {
                    VmmTab.GUESTS -> guests = repository.listGuests()
                    VmmTab.NETWORKS -> networks = repository.listNetworks()
                    VmmTab.IMAGES -> images = repository.listImages()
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
            FilterChip(selected = activeTab == VmmTab.GUESTS, onClick = { activeTab = VmmTab.GUESTS }, label = { Text(stringResource(R.string.vms_tab_guests)) })
            FilterChip(selected = activeTab == VmmTab.NETWORKS, onClick = { activeTab = VmmTab.NETWORKS }, label = { Text(stringResource(R.string.vms_tab_networks)) })
            FilterChip(selected = activeTab == VmmTab.IMAGES, onClick = { activeTab = VmmTab.IMAGES }, label = { Text(stringResource(R.string.vms_tab_images)) })
            IconButton(onClick = { loadCurrent() }) {
                Icon(Icons.Outlined.Refresh, contentDescription = stringResource(R.string.action_refresh))
            }
        }

        val pageState = when {
            loading -> PageLoadState.LOADING
            errorFailure != null -> PageLoadState.ERROR
            activeTab == VmmTab.GUESTS && guests.isEmpty() -> PageLoadState.EMPTY
            activeTab == VmmTab.NETWORKS && networks.isEmpty() -> PageLoadState.EMPTY
            activeTab == VmmTab.IMAGES && images.isEmpty() -> PageLoadState.EMPTY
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
                VmmTab.GUESTS -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    items(guests, key = { it.id }) { vm ->
                        LanStashCard(modifier = Modifier.fillMaxWidth()) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                                    Text(text = vm.name, style = MaterialTheme.typography.titleSmall)
                                    Text(
                                        text = "${vm.vcpuCount} vCPU · ${vm.vramSizeMb} MB",
                                        style = MaterialTheme.typography.bodySmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    )
                                    LanStashPillBadge(label = vm.status)
                                }
                                Row {
                                    IconButton(onClick = {
                                        scope.launch {
                                            repository.powerAction(vm.id, if (vm.isRunning) "shutdown" else "poweron")
                                            loadCurrent()
                                        }
                                    }) {
                                        Icon(
                                            imageVector = if (vm.isRunning) Icons.Outlined.PowerSettingsNew else Icons.Outlined.PlayArrow,
                                            contentDescription = stringResource(if (vm.isRunning) R.string.nas_shutdown else R.string.action_start),
                                        )
                                    }
                                    IconButton(onClick = {
                                        scope.launch {
                                            repository.powerAction(vm.id, "reboot")
                                            loadCurrent()
                                        }
                                    }) {
                                        Icon(Icons.Outlined.RestartAlt, contentDescription = stringResource(R.string.action_restart))
                                    }
                                    if (vm.isRunning) {
                                        IconButton(onClick = { consoleGuest = vm }) {
                                            Icon(Icons.Outlined.Terminal, contentDescription = stringResource(R.string.vms_console), tint = LanStashTheme.palette.accent)
                                        }
                                    }
                                    IconButton(onClick = { deleteGuest = vm }) {
                                        Icon(Icons.Outlined.DeleteOutline, contentDescription = stringResource(R.string.action_delete), tint = MaterialTheme.colorScheme.error)
                                    }
                                }
                            }
                        }
                    }
                }
                VmmTab.NETWORKS -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    items(networks, key = { it.id }) { net ->
                        LanStashCard(modifier = Modifier.fillMaxWidth()) {
                            Text(text = net.name, style = MaterialTheme.typography.titleSmall)
                        }
                    }
                }
                VmmTab.IMAGES -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    items(images, key = { it.id }) { img ->
                        LanStashCard(modifier = Modifier.fillMaxWidth()) {
                            Text(text = img.name, style = MaterialTheme.typography.titleSmall)
                            Text(text = img.type, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        }
                    }
                }
            }
        }
    }

    deleteGuest?.let { vm ->
        LanStashDestructiveConfirmDialog(
            title = stringResource(R.string.action_delete),
            message = stringResource(R.string.vms_delete_confirm, vm.name),
            confirmLabel = stringResource(R.string.action_delete),
            onConfirm = {
                deleteGuest = null
                scope.launch {
                    repository.deleteGuest(vm.id)
                    loadCurrent()
                }
            },
            onDismiss = { deleteGuest = null },
        )
    }

    consoleGuest?.let { vm ->
        VmmConsoleOverlay(vm = vm, onDismiss = { consoleGuest = null })
    }
}

/** 移动端受限控制台视图：独立预览画布 + 移动端快捷组合键栏，网页零凭据隔离。 */
@Composable
private fun VmmConsoleOverlay(
    vm: VmmGuestItem,
    onDismiss: () -> Unit,
) {
    var trackpadMode by remember { mutableStateOf(true) }
    Dialog(onDismissRequest = onDismiss, properties = DialogProperties(usePlatformDefaultWidth = false)) {
        Surface(modifier = Modifier.fillMaxSize(), color = LanStashTheme.palette.previewCanvas) {
            Column(modifier = Modifier.fillMaxSize()) {
                Surface(color = LanStashTheme.palette.surface) {
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(horizontal = 12.dp, vertical = 10.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.SpaceBetween,
                    ) {
                        IconButton(onClick = onDismiss) {
                            Icon(Icons.Outlined.Close, contentDescription = stringResource(R.string.action_close))
                        }
                        Text(text = vm.name, style = MaterialTheme.typography.titleMedium, modifier = Modifier.weight(1f))
                        FilterChip(
                            selected = trackpadMode,
                            onClick = { trackpadMode = !trackpadMode },
                            label = { Text(stringResource(R.string.vms_console_trackpad)) },
                        )
                    }
                }
                Column(
                    modifier = Modifier
                        .weight(1f)
                        .fillMaxWidth()
                        .padding(24.dp),
                    verticalArrangement = Arrangement.Center,
                    horizontalAlignment = Alignment.CenterHorizontally,
                ) {
                    Text(
                        text = stringResource(R.string.vms_console_ready, vm.name),
                        style = MaterialTheme.typography.titleMedium,
                        color = MaterialTheme.colorScheme.onSurface,
                    )
                    Spacer(modifier = Modifier.height(8.dp))
                    Text(
                        text = stringResource(R.string.vms_console_hint),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
                Surface(color = LanStashTheme.palette.surface) {
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .horizontalScroll(rememberScrollState())
                            .padding(horizontal = 12.dp, vertical = 10.dp),
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        listOf("Esc", "Tab", "Ctrl+Alt+Del", "Win").forEach { keyLabel ->
                            OutlinedButton(onClick = {}, shape = RoundedCornerShape(10.dp)) {
                                Text(text = keyLabel)
                            }
                        }
                    }
                }
            }
        }
    }
}
