package io.github.qwertyuiop1995.dsmnativeclient.feature.shell

import android.app.Activity
import android.content.Context
import android.content.ContextWrapper
import android.widget.Toast
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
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
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.outlined.ArrowBack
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
import androidx.compose.material.icons.outlined.LinkOff
import androidx.compose.material.icons.outlined.PhotoLibrary
import androidx.compose.material.icons.outlined.Settings
import androidx.compose.material.icons.outlined.Storage
import androidx.compose.material.icons.outlined.SwapVert
import androidx.compose.material.icons.outlined.Tune
import androidx.compose.material3.Badge
import androidx.compose.material3.BadgedBox
import androidx.compose.material3.CircularProgressIndicator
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
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashCard
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashPillBadge
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashProgressCard
import io.github.qwertyuiop1995.dsmnativeclient.core.model.ConnectionRoute
import io.github.qwertyuiop1995.dsmnativeclient.core.model.WorkspaceSection
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.core.session.SessionManager
import io.github.qwertyuiop1995.dsmnativeclient.core.session.SessionUiState
import io.github.qwertyuiop1995.dsmnativeclient.core.update.AppUpdateManager
import io.github.qwertyuiop1995.dsmnativeclient.feature.settings.AppSettingsStore
import io.github.qwertyuiop1995.dsmnativeclient.feature.settings.CONFIGURABLE_WORKSPACE_SECTIONS
import io.github.qwertyuiop1995.dsmnativeclient.feature.settings.DEFAULT_BOTTOM_NAV_TABS
import io.github.qwertyuiop1995.dsmnativeclient.feature.settings.resolvePrimaryBottomTabs
import io.github.qwertyuiop1995.dsmnativeclient.feature.tasks.ui.TaskCenterScreen
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme
import kotlinx.coroutines.launch

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun AdaptiveShellScreen(
    sessionManager: SessionManager,
    uiState: SessionUiState,
    workspace: ConnectedWorkspace,
    settingsStore: AppSettingsStore? = null,
    openTaskCenterSignal: Int = 0,
    renderSection: @Composable (WorkspaceSection, ConnectedWorkspace) -> Unit,
) {
    val context = LocalContext.current
    val activity = remember(context) { context.findActivity() }
    val exitBackPrompt = stringResource(R.string.back_press_again_to_exit)
    val tasks by sessionManager.taskCenter.tasks.collectAsState()
    val updateState by AppUpdateManager.state.collectAsState()
    val appSettings = settingsStore?.state?.collectAsState()?.value
    val workspaceTasks = tasks.filter { it.profileId == workspace.profile.id }
    val activeTaskCount = workspaceTasks.count { it.isActive }
    val scope = rememberCoroutineScope()

    var showNasSwitcher by remember { mutableStateOf(false) }
    var showModuleLauncher by remember { mutableStateOf(false) }
    var showTaskCenter by remember { mutableStateOf(false) }
    var lastBackPressMillis by remember { mutableLongStateOf(0L) }

    LaunchedEffect(openTaskCenterSignal) {
        if (openTaskCenterSignal > 0) {
            showTaskCenter = true
        }
    }

    val allowedModules = remember(workspace) {
        CONFIGURABLE_WORKSPACE_SECTIONS.filter { workspace.isModuleAllowed(it) }
    }
    val preferredTabs = appSettings?.bottomNavTabs ?: DEFAULT_BOTTOM_NAV_TABS
    val primaryTabs = remember(preferredTabs, allowedModules) {
        resolvePrimaryBottomTabs(preferredTabs, allowedModules)
    }
    val overflowSections = remember(allowedModules, primaryTabs) {
        allowedModules.filter { it !in primaryTabs }.toSet()
    }
    val homeSection = primaryTabs.firstOrNull() ?: WorkspaceSection.FILES

    BoxWithConstraints(
        modifier = Modifier
            .fillMaxSize()
            .background(LanStashTheme.palette.glassTint),
    ) {
        val isExpanded = maxWidth >= 600.dp
        val isCompactSettingsSubSection = !isExpanded && uiState.selectedSection in overflowSections
        // 最外层返回拦截：先逐级退回，已在主标签根页时提示“再按一次返回桌面”。
        BackHandler(enabled = !showTaskCenter && !showNasSwitcher && !showModuleLauncher) {
            when {
                uiState.selectedSection != homeSection -> sessionManager.selectSection(homeSection)
                else -> {
                    val now = System.currentTimeMillis()
                    if (now - lastBackPressMillis <= 2000L) {
                        activity?.moveTaskToBack(true)
                    } else {
                        lastBackPressMillis = now
                        Toast.makeText(context, exitBackPrompt, Toast.LENGTH_SHORT).show()
                    }
                }
            }
        }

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
                                        imageVector = Icons.Outlined.SwapVert,
                                        contentDescription = stringResource(R.string.nav_tasks),
                                    )
                                }
                            }
                        }
                    },
                ) {
                    val railSections = (primaryTabs + overflowSections + WorkspaceSection.SETTINGS).distinct()
                    railSections.forEach { section ->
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
                            route = workspace.route,
                            connectedCount = uiState.workspaces.size,
                            currentSection = uiState.selectedSection,
                            isOverflowSection = false,
                            showModuleLauncherButton = false,
                            activeTaskCount = activeTaskCount,
                            onNavigateBack = null,
                            onOpenNasSwitcher = { showNasSwitcher = true },
                            onOpenModuleLauncher = { showModuleLauncher = true },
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
            val isSettingsSelected = uiState.selectedSection == WorkspaceSection.SETTINGS
            Scaffold(
                containerColor = LanStashTheme.palette.content,
                topBar = {
                    Surface(color = LanStashTheme.palette.surface) {
                        Column(modifier = Modifier.statusBarsPadding()) {
                            TopWorkspaceHeader(
                                workspace = workspace,
                                route = workspace.route,
                                connectedCount = uiState.workspaces.size,
                                currentSection = uiState.selectedSection,
                                isOverflowSection = isCompactSettingsSubSection,
                                showModuleLauncherButton = allowedModules.size > 1,
                                activeTaskCount = activeTaskCount,
                                onNavigateBack = null,
                                onOpenNasSwitcher = { showNasSwitcher = true },
                                onOpenModuleLauncher = { showModuleLauncher = true },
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
                            selected = isSettingsSelected,
                            onClick = { sessionManager.selectSection(WorkspaceSection.SETTINGS) },
                            icon = {
                                BadgedBox(
                                    badge = {
                                        if (updateState.hasAvailableUpdate) {
                                            Badge()
                                        }
                                    },
                                ) {
                                    Icon(Icons.Outlined.Settings, contentDescription = stringResource(R.string.nav_settings))
                                }
                            },
                            label = { Text(stringResource(R.string.nav_settings), maxLines = 1, overflow = TextOverflow.Ellipsis) },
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

    if (showModuleLauncher) {
        val launcherSheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)
        ModalBottomSheet(
            sheetState = launcherSheetState,
            onDismissRequest = { showModuleLauncher = false },
            containerColor = LanStashTheme.palette.surface,
            shape = RoundedCornerShape(topStart = 24.dp, topEnd = 24.dp),
        ) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 20.dp)
                    .padding(bottom = 28.dp),
                verticalArrangement = Arrangement.spacedBy(14.dp),
            ) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Column {
                        Text(
                            text = stringResource(R.string.shell_module_switcher_title),
                            style = MaterialTheme.typography.titleMedium,
                        )
                        Text(
                            text = stringResource(R.string.shell_module_switcher_subtitle, allowedModules.size),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                    TextButton(
                        onClick = {
                            showModuleLauncher = false
                            sessionManager.selectSection(WorkspaceSection.SETTINGS)
                        },
                    ) {
                        Icon(Icons.Outlined.Tune, contentDescription = null, modifier = Modifier.size(16.dp))
                        Spacer(modifier = Modifier.size(4.dp))
                        Text(text = stringResource(R.string.shell_customize_bar_short))
                    }
                }

                // 3 列苹果风功能宫格：一键直达当前 NAS 已授权的所有模块，无需绕路设置页。
                allowedModules.chunked(3).forEach { rowModules ->
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(10.dp),
                    ) {
                        rowModules.forEach { section ->
                            val isSelected = uiState.selectedSection == section
                            val tintColor = sectionAccentColor(section)
                            Surface(
                                shape = RoundedCornerShape(16.dp),
                                color = if (isSelected) {
                                    LanStashTheme.palette.accent.copy(alpha = 0.10f)
                                } else {
                                    LanStashTheme.palette.card
                                },
                                border = BorderStroke(
                                    width = if (isSelected) 1.5.dp else 1.dp,
                                    color = if (isSelected) LanStashTheme.palette.accent else LanStashTheme.palette.edge,
                                ),
                                modifier = Modifier
                                    .weight(1f)
                                    .clip(RoundedCornerShape(16.dp))
                                    .clickable {
                                        showModuleLauncher = false
                                        sessionManager.selectSection(section)
                                    },
                            ) {
                                Column(
                                    modifier = Modifier
                                        .fillMaxWidth()
                                        .padding(vertical = 14.dp, horizontal = 8.dp),
                                    horizontalAlignment = Alignment.CenterHorizontally,
                                    verticalArrangement = Arrangement.spacedBy(8.dp),
                                ) {
                                    Surface(
                                        shape = RoundedCornerShape(14.dp),
                                        color = tintColor.copy(alpha = 0.14f),
                                        modifier = Modifier.size(44.dp),
                                    ) {
                                        Box(contentAlignment = Alignment.Center) {
                                            Icon(
                                                imageVector = sectionIcon(section),
                                                contentDescription = null,
                                                tint = tintColor,
                                                modifier = Modifier.size(22.dp),
                                            )
                                        }
                                    }
                                    Text(
                                        text = sectionTitle(section),
                                        style = MaterialTheme.typography.labelLarge,
                                        color = if (isSelected) LanStashTheme.palette.accent else MaterialTheme.colorScheme.onSurface,
                                        maxLines = 1,
                                        overflow = TextOverflow.Ellipsis,
                                    )
                                }
                            }
                        }
                        repeat(3 - rowModules.size) {
                            Spacer(modifier = Modifier.weight(1f))
                        }
                    }
                }
            }
        }
    }

    if (showNasSwitcher) {
        val switcherSheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)
        ModalBottomSheet(
            sheetState = switcherSheetState,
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
                    Row(
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        Text(text = stringResource(R.string.shell_switch_nas), style = MaterialTheme.typography.titleMedium)
                        LanStashPillBadge(
                            label = stringResource(R.string.shell_connected_count_badge, uiState.workspaces.size),
                            color = Color(0xFF1E8E4E).copy(alpha = 0.15f),
                            textColor = Color(0xFF1F7A44),
                        )
                    }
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
                Text(
                    text = stringResource(
                        if (uiState.workspaces.size > 1) {
                            R.string.shell_multi_nas_active_hint
                        } else {
                            R.string.shell_multi_nas_connect_hint
                        },
                    ),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                uiState.profiles.forEach { profile ->
                    val connectedWs = uiState.workspaces[profile.id]
                    val isCurrent = profile.id == workspace.profile.id
                    val isConnectingThis = uiState.isConnecting && uiState.connectingProfileId == profile.id
                    LanStashCard(
                        modifier = Modifier.fillMaxWidth(),
                        selected = isCurrent || isConnectingThis,
                        onClick = {
                            if (isCurrent) {
                                showNasSwitcher = false
                            } else if (connectedWs != null) {
                                showNasSwitcher = false
                                sessionManager.switchToConnectedProfile(profile.id)
                            } else if (!uiState.isConnecting) {
                                scope.launch {
                                    sessionManager.restoreSavedConnection(profile, allowSavedPasswordFallback = true)
                                }
                            }
                        },
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(10.dp),
                        ) {
                            Surface(
                                shape = RoundedCornerShape(10.dp),
                                color = if (connectedWs != null) {
                                    Color(0xFF1E8E4E).copy(alpha = 0.12f)
                                } else {
                                    LanStashTheme.palette.glassTint
                                },
                                modifier = Modifier.size(38.dp),
                            ) {
                                Box(contentAlignment = Alignment.Center) {
                                    if (isConnectingThis) {
                                        CircularProgressIndicator(
                                            modifier = Modifier.size(18.dp),
                                            strokeWidth = 2.dp,
                                            color = LanStashTheme.palette.accent,
                                        )
                                    } else {
                                        Icon(
                                            imageVector = Icons.Outlined.Dns,
                                            contentDescription = null,
                                            tint = if (connectedWs != null) Color(0xFF1F7A44) else LanStashTheme.palette.accent,
                                            modifier = Modifier.size(18.dp),
                                        )
                                    }
                                }
                            }
                            val switcherSubtitle = buildList {
                                profile.username.takeUnless { it.equals(profile.name, ignoreCase = true) }?.let(::add)
                                if (connectedWs != null) {
                                    add(connectionRouteLabel(connectedWs.route))
                                } else {
                                    profile.address.takeUnless { it.equals(profile.name, ignoreCase = true) || it.equals(profile.username, ignoreCase = true) }?.let(::add)
                                }
                            }.joinToString(" · ").ifBlank { profile.address }
                            Column(modifier = Modifier.weight(1f)) {
                                Text(text = profile.name, style = MaterialTheme.typography.titleSmall)
                                Text(
                                    text = if (isConnectingThis) {
                                        stringResource(R.string.auth_connecting_short)
                                    } else {
                                        switcherSubtitle
                                    },
                                    style = MaterialTheme.typography.bodySmall,
                                    color = if (isConnectingThis) LanStashTheme.palette.accent else MaterialTheme.colorScheme.onSurfaceVariant,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis,
                                )
                            }
                            when {
                                isCurrent -> Icon(
                                    Icons.Outlined.Check,
                                    contentDescription = null,
                                    tint = LanStashTheme.palette.accent,
                                )
                                connectedWs != null -> Row(
                                    verticalAlignment = Alignment.CenterVertically,
                                    horizontalArrangement = Arrangement.spacedBy(4.dp),
                                ) {
                                    LanStashPillBadge(
                                        label = stringResource(R.string.shell_connected),
                                        color = Color(0xFF1E8E4E).copy(alpha = 0.15f),
                                        textColor = Color(0xFF1F7A44),
                                    )
                                    IconButton(
                                        onClick = {
                                            scope.launch { sessionManager.disconnectWorkspace(profile.id) }
                                        },
                                        modifier = Modifier.size(32.dp),
                                    ) {
                                        Icon(
                                            imageVector = Icons.Outlined.LinkOff,
                                            contentDescription = stringResource(R.string.action_disconnect),
                                            tint = MaterialTheme.colorScheme.onSurfaceVariant,
                                            modifier = Modifier.size(17.dp),
                                        )
                                    }
                                }
                                !isConnectingThis -> LanStashPillBadge(
                                    label = stringResource(R.string.auth_connect),
                                    color = LanStashTheme.palette.accent.copy(alpha = 0.14f),
                                    textColor = LanStashTheme.palette.accent,
                                )
                            }
                        }
                    }
                }
                Spacer(modifier = Modifier.height(16.dp))
            }
        }
    }

    if (showTaskCenter) {
        TaskCenterScreen(
            profileId = workspace.profile.id,
            taskCenter = sessionManager.taskCenter,
            onBack = { showTaskCenter = false },
            modifier = Modifier.fillMaxSize(),
        )
    }
}

private tailrec fun Context.findActivity(): Activity? = when (this) {
    is Activity -> this
    is ContextWrapper -> baseContext.findActivity()
    else -> null
}

@Composable
private fun TopWorkspaceHeader(
    workspace: ConnectedWorkspace,
    route: ConnectionRoute,
    connectedCount: Int,
    currentSection: WorkspaceSection,
    isOverflowSection: Boolean,
    showModuleLauncherButton: Boolean,
    activeTaskCount: Int,
    onNavigateBack: (() -> Unit)?,
    onOpenNasSwitcher: () -> Unit,
    onOpenModuleLauncher: () -> Unit,
    onOpenTasks: () -> Unit,
) {
    val routeLabel = connectionRouteLabel(route)
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .padding(horizontal = 16.dp, vertical = 10.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.SpaceBetween,
    ) {
        if (onNavigateBack != null) {
            Row(
                modifier = Modifier.weight(1f),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(4.dp),
            ) {
                IconButton(onClick = onNavigateBack) {
                    Icon(
                        imageVector = Icons.AutoMirrored.Outlined.ArrowBack,
                        contentDescription = stringResource(R.string.action_back),
                    )
                }
                Text(
                    text = sectionTitle(currentSection),
                    style = MaterialTheme.typography.titleMedium,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
        } else {
            Row(
                modifier = Modifier.weight(1f),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                Surface(
                    modifier = Modifier
                        .clip(RoundedCornerShape(12.dp))
                        .clickable(onClick = onOpenNasSwitcher),
                    shape = RoundedCornerShape(12.dp),
                    color = LanStashTheme.palette.glassTint,
                ) {
                    Row(
                        modifier = Modifier.padding(horizontal = 12.dp, vertical = 7.dp),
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
                            Row(
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(5.dp),
                            ) {
                                Text(
                                    text = workspace.profile.name,
                                    style = MaterialTheme.typography.titleSmall,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis,
                                )
                                if (connectedCount > 1) {
                                    LanStashPillBadge(
                                        label = stringResource(R.string.shell_multi_nas_short_badge, connectedCount),
                                        color = Color(0xFF1E8E4E).copy(alpha = 0.16f),
                                        textColor = Color(0xFF1F7A44),
                                    )
                                }
                            }
                            Row(
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(5.dp),
                            ) {
                                Box(
                                    modifier = Modifier
                                        .size(6.dp)
                                        .clip(CircleShape)
                                        .background(Color(0xFF2E9E5B)),
                                )
                                Text(
                                    text = if (isOverflowSection) {
                                        "${sectionTitle(currentSection)} · $routeLabel"
                                    } else {
                                        routeLabel
                                    },
                                    style = MaterialTheme.typography.labelSmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis,
                                )
                            }
                        }
                        Icon(
                            imageVector = Icons.Outlined.ExpandMore,
                            contentDescription = stringResource(R.string.shell_switch_nas),
                            modifier = Modifier.size(18.dp),
                        )
                    }
                }
            }
        }
        Row(
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(4.dp),
        ) {
            if (showModuleLauncherButton) {
                IconButton(onClick = onOpenModuleLauncher) {
                    Surface(
                        shape = CircleShape,
                        color = if (isOverflowSection) {
                            LanStashTheme.palette.accent.copy(alpha = 0.16f)
                        } else {
                            LanStashTheme.palette.glassTint
                        },
                        modifier = Modifier.size(36.dp),
                    ) {
                        Box(contentAlignment = Alignment.Center) {
                            Icon(
                                imageVector = Icons.Outlined.GridView,
                                contentDescription = stringResource(R.string.shell_module_switcher_title),
                                tint = if (isOverflowSection) {
                                    LanStashTheme.palette.accent
                                } else {
                                    MaterialTheme.colorScheme.onSurface
                                },
                                modifier = Modifier.size(19.dp),
                            )
                        }
                    }
                }
            }
            Box(
                modifier = Modifier.size(44.dp),
                contentAlignment = Alignment.Center,
            ) {
                Surface(
                    shape = CircleShape,
                    color = if (activeTaskCount > 0) {
                        LanStashTheme.palette.accent.copy(alpha = 0.14f)
                    } else {
                        LanStashTheme.palette.glassTint
                    },
                    modifier = Modifier
                        .size(36.dp)
                        .clip(CircleShape)
                        .clickable(onClick = onOpenTasks),
                ) {
                    Box(contentAlignment = Alignment.Center) {
                        Icon(
                            imageVector = Icons.Outlined.SwapVert,
                            contentDescription = stringResource(R.string.nav_tasks),
                            tint = if (activeTaskCount > 0) {
                                LanStashTheme.palette.accent
                            } else {
                                MaterialTheme.colorScheme.onSurface
                            },
                            modifier = Modifier.size(20.dp),
                        )
                    }
                }
                if (activeTaskCount > 0) {
                    val badgeLabel = if (activeTaskCount > 99) "99+" else activeTaskCount.toString()
                    Box(
                        modifier = Modifier
                            .align(Alignment.TopEnd)
                            .height(18.dp)
                            .widthIn(min = 18.dp)
                            .clip(RoundedCornerShape(9.dp))
                            .background(MaterialTheme.colorScheme.error)
                            .border(1.5.dp, LanStashTheme.palette.surface, RoundedCornerShape(9.dp))
                            .padding(horizontal = 4.dp),
                        contentAlignment = Alignment.Center,
                    ) {
                        Text(
                            text = badgeLabel,
                            style = MaterialTheme.typography.labelSmall,
                            color = MaterialTheme.colorScheme.onError,
                            maxLines = 1,
                        )
                    }
                }
            }
        }
    }
}

@Composable
fun connectionRouteLabel(route: ConnectionRoute): String = when (route) {
    ConnectionRoute.LOCAL_DIRECT,
    ConnectionRoute.QUICK_CONNECT_LAN -> stringResource(R.string.route_local_direct)
    ConnectionRoute.EXTERNAL_DIRECT,
    ConnectionRoute.QUICK_CONNECT_WAN -> stringResource(R.string.route_external_direct)
    ConnectionRoute.QUICK_CONNECT_RELAY -> stringResource(R.string.route_qc_relay)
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

private fun sectionAccentColor(section: WorkspaceSection): Color = when (section) {
    WorkspaceSection.FILES -> Color(0xFF0A84FF)
    WorkspaceSection.PHOTOS -> Color(0xFFFF4F79)
    WorkspaceSection.CHAT -> Color(0xFF1E8E4E)
    WorkspaceSection.DOWNLOADS -> Color(0xFF5856D6)
    WorkspaceSection.CONTAINERS -> Color(0xFF00A8B5)
    WorkspaceSection.VMS -> Color(0xFF8B5CF6)
    WorkspaceSection.NAS_ADMIN -> Color(0xFFD9820B)
    WorkspaceSection.SETTINGS -> Color(0xFF64748B)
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
