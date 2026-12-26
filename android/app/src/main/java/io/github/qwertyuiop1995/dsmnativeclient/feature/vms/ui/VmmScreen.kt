package io.github.qwertyuiop1995.dsmnativeclient.feature.vms.ui

import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Close
import androidx.compose.material.icons.outlined.Computer
import androidx.compose.material.icons.outlined.DeleteOutline
import androidx.compose.material.icons.outlined.DesktopAccessDisabled
import androidx.compose.material.icons.outlined.MoreVert
import androidx.compose.material.icons.outlined.PlayArrow
import androidx.compose.material.icons.outlined.PowerSettingsNew
import androidx.compose.material.icons.outlined.Refresh
import androidx.compose.material.icons.outlined.RestartAlt
import androidx.compose.material.icons.outlined.Terminal
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashCard
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDestructiveConfirmDialog
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDropdownItem
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDropdownMenu
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashPillBadge
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashStateContainer
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.PageLoadState
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.ToastFeedbackBridge
import io.github.qwertyuiop1995.dsmnativeclient.core.model.MutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.model.WorkspaceSection
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.core.ui.LocalTabActive
import io.github.qwertyuiop1995.dsmnativeclient.core.ui.TabRefreshPolicy
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.feature.vms.console.VmmConsoleConnectionState
import io.github.qwertyuiop1995.dsmnativeclient.feature.vms.console.VmmConsoleController
import io.github.qwertyuiop1995.dsmnativeclient.feature.vms.console.VmmConsoleShortcut
import io.github.qwertyuiop1995.dsmnativeclient.feature.vms.console.VmmConsoleView
import io.github.qwertyuiop1995.dsmnativeclient.feature.vms.data.*
import io.github.qwertyuiop1995.dsmnativeclient.localization.localize
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme
import kotlinx.coroutines.CancellationException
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
    val actionCompletedLabel = stringResource(R.string.action_completed)
    val operationNotCompletedLabel = stringResource(R.string.operation_not_completed)

    if (!workspace.isModuleAllowed(WorkspaceSection.VMS)) {
        LanStashStateContainer(
            state = PageLoadState.EMPTY,
            emptyIcon = Icons.Outlined.Computer,
            emptyTitle = stringResource(R.string.module_unavailable_title),
            emptyDescription = stringResource(R.string.module_unavailable_vms),
            modifier = modifier,
        ) {}
        return
    }

    val ownerKey = workspace.owner.toString()
    var activeTab by rememberSaveable(ownerKey) { mutableStateOf(VmmTab.GUESTS) }
    var guests by remember(workspace.owner) { mutableStateOf<List<VmmGuestItem>>(emptyList()) }
    var networks by remember(workspace.owner) { mutableStateOf<List<VmmNetworkItem>>(emptyList()) }
    var images by remember(workspace.owner) { mutableStateOf<List<VmmImageItem>>(emptyList()) }
    var loading by remember(workspace.owner) { mutableStateOf(true) }
    var errorFailure by remember(workspace.owner) { mutableStateOf<DsmFailure?>(null) }
    var busyVmId by remember(workspace.owner) { mutableStateOf<String?>(null) }
    var bannerMessage by remember(workspace.owner) { mutableStateOf<String?>(null) }
    var bannerIsError by remember(workspace.owner) { mutableStateOf(false) }

    var deleteGuest by remember { mutableStateOf<VmmGuestItem?>(null) }
    var consoleGuest by remember { mutableStateOf<VmmGuestItem?>(null) }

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
                    VmmTab.GUESTS -> guests = repository.listGuests()
                    VmmTab.NETWORKS -> networks = repository.listNetworks()
                    VmmTab.IMAGES -> images = repository.listImages()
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
                FilterChip(selected = activeTab == VmmTab.GUESTS, onClick = { activeTab = VmmTab.GUESTS }, label = { Text(stringResource(R.string.vms_tab_guests)) })
                FilterChip(selected = activeTab == VmmTab.NETWORKS, onClick = { activeTab = VmmTab.NETWORKS }, label = { Text(stringResource(R.string.vms_tab_networks)) })
                FilterChip(selected = activeTab == VmmTab.IMAGES, onClick = { activeTab = VmmTab.IMAGES }, label = { Text(stringResource(R.string.vms_tab_images)) })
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
                        var menuExpanded by remember(vm.id) { mutableStateOf(false) }
                        val ramLabel = if (vm.vramSizeMb >= 1024L && vm.vramSizeMb % 1024L == 0L) {
                            "${vm.vramSizeMb / 1024L} GB"
                        } else if (vm.vramSizeMb >= 1024L) {
                            String.format("%.1f GB", vm.vramSizeMb / 1024.0)
                        } else {
                            "${vm.vramSizeMb} MB"
                        }
                        val statusLabel = when (vm.status.lowercase()) {
                            "running" -> stringResource(R.string.status_running)
                            "shutdown", "stopped" -> stringResource(R.string.status_stopped)
                            "paused", "suspended" -> stringResource(R.string.downloads_status_paused)
                            else -> vm.status
                        }
                        LanStashCard(modifier = Modifier.fillMaxWidth()) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                                    Text(text = vm.name, style = MaterialTheme.typography.titleSmall)
                                    Text(
                                        text = "${vm.vcpuCount} vCPU · $ramLabel",
                                        style = MaterialTheme.typography.bodySmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    )
                                    LanStashPillBadge(
                                        label = statusLabel,
                                        color = if (vm.isRunning) Color(0xFF1E8E4E).copy(alpha = 0.16f) else LanStashTheme.palette.glassTint,
                                        textColor = if (vm.isRunning) Color(0xFF1F7A44) else MaterialTheme.colorScheme.onSurfaceVariant,
                                    )
                                }
                                val isBusy = busyVmId == vm.id
                                fun runVmPower(action: String) {
                                    scope.launch {
                                        busyVmId = vm.id
                                        bannerMessage = null
                                        val res = repository.powerAction(vm.id, action)
                                        busyVmId = null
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
                                }
                                Row(verticalAlignment = Alignment.CenterVertically) {
                                    if (isBusy) {
                                        CircularProgressIndicator(
                                            modifier = Modifier
                                                .padding(horizontal = 12.dp)
                                                .size(20.dp),
                                            strokeWidth = 2.dp,
                                            color = LanStashTheme.palette.accent,
                                        )
                                    } else if (vm.isRunning && repository.supportsConsole()) {
                                        IconButton(onClick = { consoleGuest = vm }) {
                                            Icon(Icons.Outlined.Terminal, contentDescription = stringResource(R.string.vms_console), tint = LanStashTheme.palette.accent)
                                        }
                                    } else if (!vm.isRunning) {
                                        IconButton(enabled = busyVmId == null, onClick = { runVmPower("poweron") }) {
                                            Icon(Icons.Outlined.PlayArrow, contentDescription = stringResource(R.string.action_start), tint = LanStashTheme.palette.accent)
                                        }
                                    }
                                    Box {
                                        IconButton(enabled = busyVmId == null, onClick = { menuExpanded = true }) {
                                            Icon(Icons.Outlined.MoreVert, contentDescription = stringResource(R.string.action_more))
                                        }
                                        LanStashDropdownMenu(expanded = menuExpanded, onDismissRequest = { menuExpanded = false }) {
                                            if (vm.isRunning) {
                                                LanStashDropdownItem(
                                                    text = stringResource(R.string.action_restart),
                                                    icon = Icons.Outlined.RestartAlt,
                                                    onClick = {
                                                        menuExpanded = false
                                                        runVmPower("reboot")
                                                    },
                                                )
                                                LanStashDropdownItem(
                                                    text = stringResource(R.string.nas_shutdown),
                                                    icon = Icons.Outlined.PowerSettingsNew,
                                                    onClick = {
                                                        menuExpanded = false
                                                        runVmPower("shutdown")
                                                    },
                                                )
                                            }
                                            LanStashDropdownItem(
                                                text = stringResource(R.string.action_delete),
                                                icon = Icons.Outlined.DeleteOutline,
                                                destructive = true,
                                                onClick = {
                                                    menuExpanded = false
                                                    deleteGuest = vm
                                                },
                                            )
                                        }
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
        VmmConsoleOverlay(
            vm = vm,
            repository = repository,
            onDismiss = { consoleGuest = null },
        )
    }
}

/** 隔离控制台全屏弹窗：独立受控显示层 + 快捷键栏，网页零凭据隔离。 */
@Composable
private fun VmmConsoleOverlay(
    vm: VmmGuestItem,
    repository: VmmRepository,
    onDismiss: () -> Unit,
) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val shortcutFailedLabel = stringResource(R.string.vms_console_shortcut_failed)
    val trackpadOnLabel = stringResource(R.string.vms_console_trackpad_on)
    val trackpadOffLabel = stringResource(R.string.vms_console_trackpad_off)

    var trackpadMode by rememberSaveable(vm.id) { mutableStateOf(true) }
    var reconnectToken by remember { mutableIntStateOf(0) }
    var preparing by remember { mutableStateOf(true) }
    var prepFailure by remember { mutableStateOf<DsmFailure?>(null) }
    var session by remember { mutableStateOf<VmmConsoleSession?>(null) }
    var feedbackMessage by remember { mutableStateOf<String?>(null) }
    var feedbackIsError by remember { mutableStateOf(false) }

    val activeController = remember(session?.id) {
        session?.let { VmmConsoleController(session = it, coroutineScope = scope) }
    }

    LaunchedEffect(vm.id, reconnectToken) {
        session?.transport?.close()
        session = null
        preparing = true
        prepFailure = null
        try {
            session = repository.openConsole(vm)
        } catch (error: CancellationException) {
            throw error
        } catch (error: DsmFailure) {
            prepFailure = error
        } finally {
            preparing = false
        }
    }

    DisposableEffect(Unit) {
        onDispose {
            activeController?.close()
            session?.transport?.close()
        }
    }

    Dialog(
        onDismissRequest = {
            activeController?.close()
            onDismiss()
        },
        properties = DialogProperties(usePlatformDefaultWidth = false, decorFitsSystemWindows = false),
    ) {
        Surface(modifier = Modifier.fillMaxSize(), color = LanStashTheme.palette.previewCanvas) {
            Column(modifier = Modifier.fillMaxSize().navigationBarsPadding()) {
                Surface(color = LanStashTheme.palette.surface) {
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .statusBarsPadding()
                            .padding(horizontal = 12.dp, vertical = 10.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.SpaceBetween,
                    ) {
                        IconButton(onClick = {
                            activeController?.close()
                            onDismiss()
                        }) {
                            Icon(Icons.Outlined.Close, contentDescription = stringResource(R.string.action_close))
                        }
                        Text(text = vm.name, style = MaterialTheme.typography.titleMedium, modifier = Modifier.weight(1f))
                        FilterChip(
                            selected = trackpadMode,
                            onClick = {
                                trackpadMode = !trackpadMode
                                feedbackIsError = false
                                feedbackMessage = if (trackpadMode) trackpadOnLabel else trackpadOffLabel
                            },
                            label = { Text(stringResource(R.string.vms_console_trackpad)) },
                        )
                    }
                }

                ToastFeedbackBridge(
                    message = feedbackMessage,
                    isError = feedbackIsError,
                    onConsumed = { feedbackMessage = null },
                )

                Box(
                    modifier = Modifier
                        .weight(1f)
                        .fillMaxWidth(),
                ) {
                    when {
                        preparing -> {
                            Column(
                                modifier = Modifier
                                    .fillMaxSize()
                                    .padding(24.dp),
                                verticalArrangement = Arrangement.spacedBy(12.dp, Alignment.CenterVertically),
                                horizontalAlignment = Alignment.CenterHorizontally,
                            ) {
                                CircularProgressIndicator(
                                    modifier = Modifier.size(32.dp),
                                    color = LanStashTheme.palette.accent,
                                )
                                Text(
                                    text = stringResource(R.string.vms_console_connecting),
                                    style = MaterialTheme.typography.bodyMedium,
                                    color = MaterialTheme.colorScheme.onSurface,
                                    textAlign = TextAlign.Center,
                                )
                            }
                        }
                        prepFailure != null -> {
                            val localized = prepFailure!!.localize(context)
                            Column(
                                modifier = Modifier
                                    .fillMaxSize()
                                    .padding(24.dp),
                                verticalArrangement = Arrangement.spacedBy(12.dp, Alignment.CenterVertically),
                                horizontalAlignment = Alignment.CenterHorizontally,
                            ) {
                                Icon(
                                    imageVector = Icons.Outlined.DesktopAccessDisabled,
                                    contentDescription = null,
                                    modifier = Modifier.size(40.dp),
                                    tint = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                                Text(
                                    text = localized.message,
                                    style = MaterialTheme.typography.titleSmall,
                                    color = MaterialTheme.colorScheme.onSurface,
                                    textAlign = TextAlign.Center,
                                )
                                Text(
                                    text = localized.recovery,
                                    style = MaterialTheme.typography.bodySmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    textAlign = TextAlign.Center,
                                )
                                Button(onClick = { reconnectToken++ }) {
                                    Text(text = stringResource(R.string.vms_console_reconnect))
                                }
                            }
                        }
                        activeController != null -> {
                            key(activeController.session.id) {
                                VmmConsoleView(
                                    controller = activeController,
                                    onReconnect = {
                                        activeController.close()
                                        reconnectToken++
                                    },
                                    modifier = Modifier.fillMaxSize(),
                                )
                            }
                        }
                    }
                }

                Surface(color = LanStashTheme.palette.surface) {
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .horizontalScroll(rememberScrollState())
                            .padding(horizontal = 12.dp, vertical = 10.dp),
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        val isConnected = activeController?.state == VmmConsoleConnectionState.CONNECTED
                        VmmConsoleShortcut.entries.forEach { shortcut ->
                            OutlinedButton(
                                enabled = isConnected,
                                onClick = {
                                    val sent = activeController?.sendShortcut(shortcut) == true
                                    if (!sent) {
                                        feedbackIsError = true
                                        feedbackMessage = shortcutFailedLabel
                                    }
                                },
                                shape = RoundedCornerShape(10.dp),
                            ) {
                                Text(text = shortcut.label)
                            }
                        }
                    }
                }
            }
        }
    }
}
