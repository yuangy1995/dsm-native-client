package io.github.qwertyuiop1995.dsmnativeclient.feature.containers.ui

import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.DeleteOutline
import androidx.compose.material.icons.outlined.Download
import androidx.compose.material.icons.outlined.Inventory2
import androidx.compose.material.icons.outlined.MoreVert
import androidx.compose.material.icons.outlined.PlayArrow
import androidx.compose.material.icons.outlined.Refresh
import androidx.compose.material.icons.outlined.RestartAlt
import androidx.compose.material.icons.outlined.StopCircle
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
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
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashCard
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDestructiveConfirmDialog
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashPillBadge
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashSearchBar
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashStateContainer
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.ToastFeedbackBridge
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.PageLoadState
import io.github.qwertyuiop1995.dsmnativeclient.core.model.MutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.model.WorkspaceSection
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.core.ui.LocalTabActive
import io.github.qwertyuiop1995.dsmnativeclient.core.ui.TabRefreshPolicy
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.feature.containers.data.*
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.ui.formatByteSize
import io.github.qwertyuiop1995.dsmnativeclient.localization.localize
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme
import kotlinx.coroutines.launch

private enum class ContainersTab { CONTAINERS, IMAGES, NETWORKS, PROJECTS, LOGS }

@Composable
fun ContainersScreen(
    workspace: ConnectedWorkspace,
    modifier: Modifier = Modifier,
) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val repository = remember(workspace.owner) { ContainerRepository(workspace) }
    val actionCompletedLabel = stringResource(R.string.action_completed)
    val operationNotCompletedLabel = stringResource(R.string.operation_not_completed)

    if (!workspace.isModuleAllowed(WorkspaceSection.CONTAINERS)) {
        LanStashStateContainer(
            state = PageLoadState.EMPTY,
            emptyIcon = Icons.Outlined.Inventory2,
            emptyTitle = stringResource(R.string.module_unavailable_title),
            emptyDescription = stringResource(R.string.module_unavailable_containers),
            modifier = modifier,
        ) {}
        return
    }

    val ownerKey = workspace.owner.toString()
    var activeTab by rememberSaveable(ownerKey) { mutableStateOf(ContainersTab.CONTAINERS) }
    var containers by remember(workspace.owner) { mutableStateOf<List<DockerContainerItem>>(emptyList()) }
    var images by remember(workspace.owner) { mutableStateOf<List<DockerImageItem>>(emptyList()) }
    var registryQuery by remember(workspace.owner) { mutableStateOf("") }
    var registryResults by remember(workspace.owner) { mutableStateOf<List<DockerRegistryResult>>(emptyList()) }
    var networks by remember(workspace.owner) { mutableStateOf<List<DockerNetworkItem>>(emptyList()) }
    var projects by remember(workspace.owner) { mutableStateOf<List<DockerProjectItem>>(emptyList()) }
    var logs by remember(workspace.owner) { mutableStateOf<List<String>>(emptyList()) }
    var loading by remember(workspace.owner) { mutableStateOf(true) }
    var errorFailure by remember(workspace.owner) { mutableStateOf<DsmFailure?>(null) }
    var busyContainerId by remember(workspace.owner) { mutableStateOf<String?>(null) }
    var bannerMessage by remember(workspace.owner) { mutableStateOf<String?>(null) }
    var bannerIsError by remember(workspace.owner) { mutableStateOf(false) }
    var deleteContainer by remember { mutableStateOf<DockerContainerItem?>(null) }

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
                    ContainersTab.CONTAINERS -> containers = repository.listContainers()
                    ContainersTab.IMAGES -> images = repository.listImages()
                    ContainersTab.NETWORKS -> networks = repository.listNetworks()
                    ContainersTab.PROJECTS -> projects = repository.listProjects()
                    ContainersTab.LOGS -> logs = repository.listLogs()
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
                FilterChip(selected = activeTab == ContainersTab.CONTAINERS, onClick = { activeTab = ContainersTab.CONTAINERS }, label = { Text(stringResource(R.string.containers_tab_containers)) })
                FilterChip(selected = activeTab == ContainersTab.IMAGES, onClick = { activeTab = ContainersTab.IMAGES }, label = { Text(stringResource(R.string.containers_tab_images)) })
                FilterChip(selected = activeTab == ContainersTab.NETWORKS, onClick = { activeTab = ContainersTab.NETWORKS }, label = { Text(stringResource(R.string.containers_tab_networks)) })
                FilterChip(selected = activeTab == ContainersTab.PROJECTS, onClick = { activeTab = ContainersTab.PROJECTS }, label = { Text(stringResource(R.string.containers_tab_projects)) })
                FilterChip(selected = activeTab == ContainersTab.LOGS, onClick = { activeTab = ContainersTab.LOGS }, label = { Text(stringResource(R.string.containers_tab_logs)) })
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

        if (activeTab == ContainersTab.IMAGES) {
            LanStashSearchBar(
                query = registryQuery,
                onQueryChange = {
                    registryQuery = it
                    if (it.isBlank()) registryResults = emptyList()
                },
                placeholder = stringResource(R.string.containers_search_registry),
                onSubmit = {
                    if (registryQuery.isNotBlank()) {
                        scope.launch {
                            runCatching { repository.searchRegistry(registryQuery) }.onSuccess { registryResults = it }
                        }
                    }
                },
                modifier = Modifier.padding(horizontal = 16.dp, vertical = 6.dp),
            )
        }

        val pageState = when {
            loading -> PageLoadState.LOADING
            errorFailure != null -> PageLoadState.ERROR
            activeTab == ContainersTab.CONTAINERS && containers.isEmpty() -> PageLoadState.EMPTY
            activeTab == ContainersTab.IMAGES && images.isEmpty() && registryResults.isEmpty() -> PageLoadState.EMPTY
            activeTab == ContainersTab.NETWORKS && networks.isEmpty() -> PageLoadState.EMPTY
            activeTab == ContainersTab.PROJECTS && projects.isEmpty() -> PageLoadState.EMPTY
            activeTab == ContainersTab.LOGS && logs.isEmpty() -> PageLoadState.EMPTY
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
                ContainersTab.CONTAINERS -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    items(containers, key = { it.id }) { item ->
                        var menuExpanded by remember(item.id) { mutableStateOf(false) }
                        LanStashCard(modifier = Modifier.fillMaxWidth()) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(3.dp)) {
                                    Text(text = item.name, style = MaterialTheme.typography.titleSmall)
                                    Text(text = item.image, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                                    val statusText = when {
                                        item.isRunning -> stringResource(R.string.status_running)
                                        item.state.equals("stopped", ignoreCase = true) ||
                                            item.state.equals("exited", ignoreCase = true) ||
                                            item.status.equals("stopped", ignoreCase = true) -> stringResource(R.string.status_stopped)
                                        else -> item.status.ifBlank { item.state }
                                    }
                                    LanStashPillBadge(
                                        label = statusText,
                                        color = if (item.isRunning) Color(0xFF1E8E4E).copy(alpha = 0.16f) else LanStashTheme.palette.glassTint,
                                        textColor = if (item.isRunning) Color(0xFF1F7A44) else MaterialTheme.colorScheme.onSurfaceVariant,
                                    )
                                }
                                val isBusy = busyContainerId == item.id
                                Row(verticalAlignment = Alignment.CenterVertically) {
                                    if (isBusy) {
                                        CircularProgressIndicator(
                                            modifier = Modifier
                                                .padding(horizontal = 12.dp)
                                                .size(20.dp),
                                            strokeWidth = 2.dp,
                                            color = LanStashTheme.palette.accent,
                                        )
                                    } else {
                                        IconButton(
                                            enabled = busyContainerId == null,
                                            onClick = {
                                                scope.launch {
                                                    busyContainerId = item.id
                                                    bannerMessage = null
                                                    val res = repository.controlContainer(item.name, if (item.isRunning) "stop" else "start")
                                                    busyContainerId = null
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
                                        ) {
                                            Icon(
                                                imageVector = if (item.isRunning) Icons.Outlined.StopCircle else Icons.Outlined.PlayArrow,
                                                contentDescription = stringResource(if (item.isRunning) R.string.action_stop else R.string.action_start),
                                                tint = if (item.isRunning) MaterialTheme.colorScheme.error else LanStashTheme.palette.accent,
                                            )
                                        }
                                    }
                                    Box {
                                        IconButton(enabled = busyContainerId == null, onClick = { menuExpanded = true }) {
                                            Icon(Icons.Outlined.MoreVert, contentDescription = stringResource(R.string.action_more))
                                        }
                                        DropdownMenu(expanded = menuExpanded, onDismissRequest = { menuExpanded = false }) {
                                            DropdownMenuItem(
                                                text = { Text(stringResource(R.string.action_restart)) },
                                                leadingIcon = { Icon(Icons.Outlined.RestartAlt, contentDescription = null) },
                                                onClick = {
                                                    menuExpanded = false
                                                    scope.launch {
                                                        busyContainerId = item.id
                                                        bannerMessage = null
                                                        val res = repository.controlContainer(item.name, "restart")
                                                        busyContainerId = null
                                                        if (res is MutationResult.ConfirmedFailure) {
                                                            bannerIsError = true
                                                            bannerMessage = res.failure.localize(context).message
                                                        } else {
                                                            bannerIsError = false
                                                            bannerMessage = actionCompletedLabel
                                                        }
                                                        loadCurrent()
                                                    }
                                                },
                                            )
                                            DropdownMenuItem(
                                                text = {
                                                    Text(
                                                        stringResource(R.string.action_delete),
                                                        color = MaterialTheme.colorScheme.error,
                                                    )
                                                },
                                                leadingIcon = {
                                                    Icon(
                                                        Icons.Outlined.DeleteOutline,
                                                        contentDescription = null,
                                                        tint = MaterialTheme.colorScheme.error,
                                                    )
                                                },
                                                onClick = {
                                                    menuExpanded = false
                                                    deleteContainer = item
                                                },
                                            )
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
                ContainersTab.IMAGES -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    if (registryResults.isNotEmpty()) {
                        items(registryResults, key = { it.name }) { repo ->
                            LanStashCard(modifier = Modifier.fillMaxWidth()) {
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.SpaceBetween,
                                    verticalAlignment = Alignment.CenterVertically,
                                ) {
                                    Column(modifier = Modifier.weight(1f)) {
                                        Text(text = repo.name, style = MaterialTheme.typography.titleSmall)
                                        Text(text = repo.description, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                                    }
                                    IconButton(onClick = {
                                        scope.launch {
                                            val tag = runCatching { repository.listRegistryTags(repo.name).firstOrNull() }.getOrNull() ?: return@launch
                                            repository.pullImage(repo.name, tag)
                                            loadCurrent()
                                        }
                                    }) {
                                        Icon(Icons.Outlined.Download, contentDescription = stringResource(R.string.action_download), tint = LanStashTheme.palette.accent)
                                    }
                                }
                            }
                        }
                    } else {
                        items(images, key = { it.id }) { img ->
                            LanStashCard(modifier = Modifier.fillMaxWidth()) {
                                Text(text = img.repository, style = MaterialTheme.typography.titleSmall)
                                Text(
                                    text = "${img.tags.joinToString(", ")} · ${formatByteSize(img.size)}",
                                    style = MaterialTheme.typography.bodySmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                            }
                        }
                    }
                }
                ContainersTab.NETWORKS -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    items(networks, key = { it.id }) { net ->
                        LanStashCard(modifier = Modifier.fillMaxWidth()) {
                            Text(text = net.name, style = MaterialTheme.typography.titleSmall)
                            Text(
                                text = "${net.driver} · ${net.subnet}",
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                    }
                }
                ContainersTab.PROJECTS -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    items(projects, key = { it.id }) { proj ->
                        val projStatus = when (proj.status.lowercase()) {
                            "running" -> stringResource(R.string.status_running)
                            "stopped", "exited" -> stringResource(R.string.status_stopped)
                            else -> proj.status
                        }
                        LanStashCard(modifier = Modifier.fillMaxWidth()) {
                            Text(text = proj.name, style = MaterialTheme.typography.titleSmall)
                            Text(text = projStatus, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        }
                    }
                }
                ContainersTab.LOGS -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    items(logs) { line ->
                        LanStashCard(modifier = Modifier.fillMaxWidth()) {
                            Text(text = line, style = MaterialTheme.typography.bodySmall)
                        }
                    }
                }
            }
        }
    }

    deleteContainer?.let { target ->
        LanStashDestructiveConfirmDialog(
            title = stringResource(R.string.action_delete),
            message = stringResource(R.string.containers_delete_confirm, target.name),
            confirmLabel = stringResource(R.string.action_delete),
            onConfirm = {
                deleteContainer = null
                scope.launch {
                    repository.deleteContainer(target.name)
                    loadCurrent()
                }
            },
            onDismiss = { deleteContainer = null },
        )
    }
}
