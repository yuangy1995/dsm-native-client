package io.github.qwertyuiop1995.dsmnativeclient.feature.shell

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Add
import androidx.compose.material.icons.outlined.Check
import androidx.compose.material.icons.outlined.ChatBubbleOutline
import androidx.compose.material.icons.outlined.Close
import androidx.compose.material.icons.outlined.Computer
import androidx.compose.material.icons.outlined.Dns
import androidx.compose.material.icons.outlined.Download
import androidx.compose.material.icons.outlined.ExpandMore
import androidx.compose.material.icons.outlined.Folder
import androidx.compose.material.icons.outlined.GridView
import androidx.compose.material.icons.outlined.Inventory2
import androidx.compose.material.icons.outlined.PhotoLibrary
import androidx.compose.material.icons.outlined.Settings
import androidx.compose.material.icons.outlined.Storage
import androidx.compose.material.icons.outlined.SyncAlt
import androidx.compose.material3.Badge
import androidx.compose.material3.BadgedBox
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.NavigationRail
import androidx.compose.material3.NavigationRailItem
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashCard
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashPillBadge
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashProgressCard
import io.github.qwertyuiop1995.dsmnativeclient.core.model.WorkspaceSection
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.core.session.SessionManager
import io.github.qwertyuiop1995.dsmnativeclient.core.session.SessionUiState
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTaskStatus
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme
import kotlinx.coroutines.launch

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun AdaptiveShellScreen(
    sessionManager: SessionManager,
    uiState: SessionUiState,
    workspace: ConnectedWorkspace,
    renderSection: @Composable (WorkspaceSection, ConnectedWorkspace) -> Unit,
) {
    val tasks by sessionManager.taskCenter.tasks.collectAsState()
    val workspaceTasks = tasks.filter { it.profileId == workspace.profile.id }
    val activeTaskCount = workspaceTasks.count { it.isActive }
    val scope = rememberCoroutineScope()

    var showNasSwitcher by remember { mutableStateOf(false) }
    var showTaskCenter by remember { mutableStateOf(false) }
    var showMoreModules by remember { mutableStateOf(false) }

    BoxWithConstraints(
        modifier = Modifier
            .fillMaxSize()
            .background(LanStashTheme.palette.glassTint),
    ) {
        val isExpanded = maxWidth >= 600.dp
        if (isExpanded) {
            Row(
                modifier = Modifier
                    .fillMaxSize()
                    .statusBarsPadding(),
            ) {
                NavigationRail(
                    containerColor = LanStashTheme.palette.glassTint,
                    header = {
                        Column(
                            horizontalAlignment = Alignment.CenterHorizontally,
                            verticalArrangement = Arrangement.spacedBy(8.dp),
                            modifier = Modifier.padding(vertical = 8.dp),
                        ) {
                            Image(
                                painter = painterResource(R.drawable.brand_logo),
                                contentDescription = stringResource(R.string.app_name),
                                modifier = Modifier
                                    .size(36.dp)
                                    .clip(RoundedCornerShape(10.dp))
                                    .clickable { showNasSwitcher = true },
                            )
                            IconButton(onClick = { showTaskCenter = true }) {
                                BadgedBox(
                                    badge = {
                                        if (activeTaskCount > 0) {
                                            Badge { Text(activeTaskCount.toString()) }
                                        }
                                    },
                                ) {
                                    Icon(
                                        imageVector = Icons.Outlined.SyncAlt,
                                        contentDescription = stringResource(R.string.nav_tasks),
                                    )
                                }
                            }
                        }
                    },
                ) {
                    WorkspaceSection.entries.forEach { section ->
                        NavigationRailItem(
                            selected = uiState.selectedSection == section,
                            onClick = { sessionManager.selectSection(section) },
                            icon = { Icon(sectionIcon(section), contentDescription = sectionTitle(section)) },
                            label = { Text(sectionTitle(section), maxLines = 1, overflow = TextOverflow.Ellipsis) },
                        )
                    }
                }
                Surface(
                    modifier = Modifier
                        .weight(1f)
                        .fillMaxHeight()
                        .padding(top = 8.dp, end = 12.dp, bottom = 12.dp),
                    shape = RoundedCornerShape(16.dp),
                    color = LanStashTheme.palette.content,
                    border = BorderStroke(1.dp, LanStashTheme.palette.edge),
                ) {
                    Column(modifier = Modifier.fillMaxSize()) {
                        TopWorkspaceHeader(
                            workspace = workspace,
                            activeTaskCount = activeTaskCount,
                            onOpenNasSwitcher = { showNasSwitcher = true },
                            onOpenTasks = { showTaskCenter = true },
                        )
                        HorizontalDivider(color = LanStashTheme.palette.separator)
                        Box(modifier = Modifier.weight(1f)) {
                            renderSection(uiState.selectedSection, workspace)
                        }
                    }
                }
            }
        } else {
            val primaryTabs = listOf(
                WorkspaceSection.FILES,
                WorkspaceSection.PHOTOS,
                WorkspaceSection.CHAT,
                WorkspaceSection.DOWNLOADS,
            )
            val isMoreSelected = uiState.selectedSection !in primaryTabs
            Scaffold(
                containerColor = LanStashTheme.palette.content,
                topBar = {
                    Surface(
                        color = LanStashTheme.palette.surface,
                        modifier = Modifier.statusBarsPadding(),
                    ) {
                        Column {
                            TopWorkspaceHeader(
                                workspace = workspace,
                                activeTaskCount = activeTaskCount,
                                onOpenNasSwitcher = { showNasSwitcher = true },
                                onOpenTasks = { showTaskCenter = true },
                            )
                            HorizontalDivider(color = LanStashTheme.palette.separator)
                        }
                    }
                },
                bottomBar = {
                    NavigationBar(containerColor = LanStashTheme.palette.surface) {
                        primaryTabs.forEach { section ->
                            NavigationBarItem(
                                selected = uiState.selectedSection == section,
                                onClick = { sessionManager.selectSection(section) },
                                icon = { Icon(sectionIcon(section), contentDescription = sectionTitle(section)) },
                                label = { Text(sectionTitle(section), maxLines = 1, overflow = TextOverflow.Ellipsis) },
                            )
                        }
                        NavigationBarItem(
                            selected = isMoreSelected,
                            onClick = { showMoreModules = true },
                            icon = { Icon(Icons.Outlined.GridView, contentDescription = stringResource(R.string.nav_more)) },
                            label = { Text(stringResource(R.string.nav_more), maxLines = 1, overflow = TextOverflow.Ellipsis) },
                        )
                    }
                },
            ) { innerPadding ->
                Box(
                    modifier = Modifier
                        .fillMaxSize()
                        .padding(innerPadding),
                ) {
                    renderSection(uiState.selectedSection, workspace)
                }
            }
        }
    }

    if (showMoreModules) {
        val secondarySections = listOf(
            WorkspaceSection.CONTAINERS,
            WorkspaceSection.VMS,
            WorkspaceSection.NAS_ADMIN,
            WorkspaceSection.SETTINGS,
        )
        ModalBottomSheet(
            onDismissRequest = { showMoreModules = false },
            containerColor = LanStashTheme.palette.surface,
            shape = RoundedCornerShape(topStart = 24.dp, topEnd = 24.dp),
        ) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 20.dp, vertical = 8.dp),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                Text(text = stringResource(R.string.nav_all_modules), style = MaterialTheme.typography.titleMedium)
                secondarySections.forEach { section ->
                    LanStashCard(
                        modifier = Modifier.fillMaxWidth(),
                        selected = uiState.selectedSection == section,
                        onClick = {
                            showMoreModules = false
                            sessionManager.selectSection(section)
                        },
                    ) {
                        Row(
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(12.dp),
                        ) {
                            Icon(sectionIcon(section), contentDescription = null, tint = LanStashTheme.palette.accent)
                            Text(text = sectionTitle(section), style = MaterialTheme.typography.bodyLarge)
                        }
                    }
                }
                Spacer(modifier = Modifier.height(16.dp))
            }
        }
    }

    if (showNasSwitcher) {
        ModalBottomSheet(
            onDismissRequest = { showNasSwitcher = false },
            containerColor = LanStashTheme.palette.surface,
            shape = RoundedCornerShape(topStart = 24.dp, topEnd = 24.dp),
        ) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 20.dp, vertical = 8.dp),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(text = stringResource(R.string.shell_switch_nas), style = MaterialTheme.typography.titleMedium)
                    TextButton(
                        onClick = {
                            showNasSwitcher = false
                            sessionManager.openAddNasForm()
                        },
                    ) {
                        Icon(Icons.Outlined.Add, contentDescription = null, modifier = Modifier.size(18.dp))
                        Text(text = stringResource(R.string.auth_add_nas))
                    }
                }
                uiState.profiles.forEach { profile ->
                    val connected = uiState.workspaces.containsKey(profile.id)
                    LanStashCard(
                        modifier = Modifier.fillMaxWidth(),
                        selected = profile.id == workspace.profile.id,
                        onClick = {
                            showNasSwitcher = false
                            if (connected) {
                                sessionManager.switchToConnectedProfile(profile.id)
                            } else {
                                scope.launch { sessionManager.restoreSavedConnection(profile) }
                            }
                        },
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.SpaceBetween,
                        ) {
                            Column(modifier = Modifier.weight(1f)) {
                                Text(text = profile.name, style = MaterialTheme.typography.titleSmall)
                                Text(
                                    text = "${profile.username} · ${profile.address}",
                                    style = MaterialTheme.typography.bodySmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                            }
                            if (profile.id == workspace.profile.id) {
                                Icon(Icons.Outlined.Check, contentDescription = null, tint = LanStashTheme.palette.accent)
                            } else if (connected) {
                                LanStashPillBadge(label = stringResource(R.string.shell_connected))
                            }
                        }
                    }
                }
                Spacer(modifier = Modifier.height(16.dp))
            }
        }
    }

    if (showTaskCenter) {
        ModalBottomSheet(
            onDismissRequest = { showTaskCenter = false },
            containerColor = LanStashTheme.palette.surface,
            shape = RoundedCornerShape(topStart = 24.dp, topEnd = 24.dp),
        ) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 20.dp, vertical = 8.dp),
                verticalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(text = stringResource(R.string.nav_tasks), style = MaterialTheme.typography.titleMedium)
                    if (workspaceTasks.any { !it.isActive }) {
                        TextButton(onClick = { sessionManager.taskCenter.clearFinished(workspace.profile.id) }) {
                            Text(text = stringResource(R.string.tasks_clear_finished))
                        }
                    }
                }
                if (workspaceTasks.isEmpty()) {
                    Text(
                        text = stringResource(R.string.tasks_empty),
                        style = MaterialTheme.typography.bodyMedium,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                        modifier = Modifier.padding(vertical = 20.dp),
                    )
                } else {
                    LazyColumn(
                        contentPadding = PaddingValues(bottom = 24.dp),
                        verticalArrangement = Arrangement.spacedBy(10.dp),
                    ) {
                        items(workspaceTasks, key = { it.id }) { task ->
                            LanStashProgressCard(
                                title = task.title,
                                subtitle = "${taskStatusLabel(task.status)} · ${task.detail}",
                                progress = if (task.isActive) task.progress else if (task.status == WorkspaceTaskStatus.COMPLETED) 1f else 0f,
                                trailing = if (task.isActive) {
                                    {
                                        IconButton(onClick = { sessionManager.taskCenter.cancel(task.id) }) {
                                            Icon(
                                                imageVector = Icons.Outlined.Close,
                                                contentDescription = stringResource(R.string.action_cancel),
                                            )
                                        }
                                    }
                                } else {
                                    null
                                },
                            )
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun TopWorkspaceHeader(
    workspace: ConnectedWorkspace,
    activeTaskCount: Int,
    onOpenNasSwitcher: () -> Unit,
    onOpenTasks: () -> Unit,
) {
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .padding(horizontal = 16.dp, vertical = 10.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.SpaceBetween,
    ) {
        Surface(
            modifier = Modifier
                .clip(RoundedCornerShape(12.dp))
                .clickable(onClick = onOpenNasSwitcher),
            shape = RoundedCornerShape(12.dp),
            color = LanStashTheme.palette.glassTint,
        ) {
            Row(
                modifier = Modifier.padding(horizontal = 12.dp, vertical = 8.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                Icon(
                    imageVector = Icons.Outlined.Dns,
                    contentDescription = null,
                    tint = LanStashTheme.palette.accent,
                    modifier = Modifier.size(18.dp),
                )
                Column {
                    Text(
                        text = workspace.profile.name,
                        style = MaterialTheme.typography.titleSmall,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                    Text(
                        text = workspace.profile.username,
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                }
                Icon(
                    imageVector = Icons.Outlined.ExpandMore,
                    contentDescription = stringResource(R.string.shell_switch_nas),
                    modifier = Modifier.size(18.dp),
                )
            }
        }
        IconButton(onClick = onOpenTasks) {
            BadgedBox(
                badge = {
                    if (activeTaskCount > 0) {
                        Badge { Text(activeTaskCount.toString()) }
                    }
                },
            ) {
                Icon(
                    imageVector = Icons.Outlined.SyncAlt,
                    contentDescription = stringResource(R.string.nav_tasks),
                )
            }
        }
    }
}

@Composable
private fun sectionTitle(section: WorkspaceSection): String = when (section) {
    WorkspaceSection.FILES -> stringResource(R.string.nav_files)
    WorkspaceSection.PHOTOS -> stringResource(R.string.nav_photos)
    WorkspaceSection.CHAT -> stringResource(R.string.nav_chat)
    WorkspaceSection.DOWNLOADS -> stringResource(R.string.nav_downloads)
    WorkspaceSection.CONTAINERS -> stringResource(R.string.nav_containers)
    WorkspaceSection.VMS -> stringResource(R.string.nav_vms)
    WorkspaceSection.NAS_ADMIN -> stringResource(R.string.nav_nas_admin)
    WorkspaceSection.SETTINGS -> stringResource(R.string.nav_settings)
}

private fun sectionIcon(section: WorkspaceSection): ImageVector = when (section) {
    WorkspaceSection.FILES -> Icons.Outlined.Folder
    WorkspaceSection.PHOTOS -> Icons.Outlined.PhotoLibrary
    WorkspaceSection.CHAT -> Icons.Outlined.ChatBubbleOutline
    WorkspaceSection.DOWNLOADS -> Icons.Outlined.Download
    WorkspaceSection.CONTAINERS -> Icons.Outlined.Inventory2
    WorkspaceSection.VMS -> Icons.Outlined.Computer
    WorkspaceSection.NAS_ADMIN -> Icons.Outlined.Storage
    WorkspaceSection.SETTINGS -> Icons.Outlined.Settings
}

@Composable
private fun taskStatusLabel(status: WorkspaceTaskStatus): String = when (status) {
    WorkspaceTaskStatus.RUNNING -> stringResource(R.string.task_status_running)
    WorkspaceTaskStatus.COMPLETED -> stringResource(R.string.task_status_completed)
    WorkspaceTaskStatus.FAILED -> stringResource(R.string.task_status_failed)
    WorkspaceTaskStatus.CANCELLED -> stringResource(R.string.task_status_cancelled)
    WorkspaceTaskStatus.UNVERIFIED -> stringResource(R.string.task_status_unverified)
}
