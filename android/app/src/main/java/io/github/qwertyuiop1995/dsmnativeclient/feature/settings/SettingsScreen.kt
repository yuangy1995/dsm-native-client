package io.github.qwertyuiop1995.dsmnativeclient.feature.settings

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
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
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.outlined.Logout
import androidx.compose.material.icons.outlined.ChatBubbleOutline
import androidx.compose.material.icons.outlined.Check
import androidx.compose.material.icons.outlined.ChevronRight
import androidx.compose.material.icons.outlined.CleaningServices
import androidx.compose.material.icons.outlined.Computer
import androidx.compose.material.icons.outlined.DataSaverOn
import androidx.compose.material.icons.outlined.Download
import androidx.compose.material.icons.outlined.Folder
import androidx.compose.material.icons.outlined.Info
import androidx.compose.material.icons.outlined.Inventory2
import androidx.compose.material.icons.outlined.Language
import androidx.compose.material.icons.outlined.Palette
import androidx.compose.material.icons.outlined.PhotoLibrary
import androidx.compose.material.icons.outlined.Security
import androidx.compose.material.icons.outlined.Settings
import androidx.compose.material.icons.outlined.Storage
import androidx.compose.material.icons.outlined.SystemUpdate
import androidx.compose.material.icons.outlined.Tune
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashCard
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDestructiveConfirmDialog
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashModalDialog
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashPillBadge
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashSectionHeader
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LocalToastController
import io.github.qwertyuiop1995.dsmnativeclient.core.model.WorkspaceSection
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.core.update.AppUpdateManager
import io.github.qwertyuiop1995.dsmnativeclient.core.update.AppUpdateStatus
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.ui.formatByteSize
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.FogPalette
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.InkPalette
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashAppearanceMode
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme
import java.io.File
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

@Composable
fun SettingsScreen(
    settingsStore: AppSettingsStore,
    workspace: ConnectedWorkspace?,
    onClearCache: () -> Unit,
    onSignOut: () -> Unit,
    modifier: Modifier = Modifier,
    connectedCount: Int = if (workspace != null) 1 else 0,
    onOpenSection: (WorkspaceSection) -> Unit = {},
    onManageDevices: () -> Unit = {},
) {
    val context = LocalContext.current
    val toast = LocalToastController.current
    val cacheClearedLabel = stringResource(R.string.settings_cache_cleared)
    val settings by settingsStore.state.collectAsState()
    val updateState by AppUpdateManager.state.collectAsState()

    var cacheClearTick by remember { mutableIntStateOf(0) }
    var cacheBytes by remember(workspace?.owner) { mutableLongStateOf(0L) }
    var confirmSignOut by remember { mutableStateOf(false) }
    var showAppearanceSheet by remember { mutableStateOf(false) }
    var showLanguageSheet by remember { mutableStateOf(false) }
    var showNavEditor by remember { mutableStateOf(false) }
    var showPermissionsSheet by remember { mutableStateOf(false) }
    var showUpdateSheet by remember { mutableStateOf(false) }
    var showAboutSheet by remember { mutableStateOf(false) }
    var permissionRefreshTick by remember { mutableIntStateOf(0) }

    val lifecycleOwner = LocalLifecycleOwner.current
    DisposableEffect(lifecycleOwner) {
        val observer = LifecycleEventObserver { _, event ->
            if (event == Lifecycle.Event.ON_RESUME) {
                permissionRefreshTick++
            }
        }
        lifecycleOwner.lifecycle.addObserver(observer)
        onDispose { lifecycleOwner.lifecycle.removeObserver(observer) }
    }
    val managedPermissions = remember(permissionRefreshTick, showPermissionsSheet) {
        inspectManagedPermissions(context)
    }
    val grantedPermissionsCount = managedPermissions.count { it.granted }

    LaunchedEffect(workspace?.owner, cacheClearTick) {
        cacheBytes = withContext(Dispatchers.IO) {
            computeDirectorySize(context.cacheDir)
        }
    }

    val allowedModules = remember(workspace) {
        if (workspace == null) {
            emptyList()
        } else {
            CONFIGURABLE_WORKSPACE_SECTIONS.filter { workspace.isModuleAllowed(it) }
        }
    }
    val primaryTabs = remember(settings.bottomNavTabs, allowedModules) {
        resolvePrimaryBottomTabs(settings.bottomNavTabs, allowedModules)
    }

    val appearanceLabel = when (settings.appearanceMode) {
        LanStashAppearanceMode.SYSTEM -> stringResource(R.string.appearance_system)
        LanStashAppearanceMode.FOG -> stringResource(R.string.appearance_fog)
        LanStashAppearanceMode.INK -> stringResource(R.string.appearance_ink)
    }
    val languageLabel = when (settings.language) {
        AppLanguage.SYSTEM -> stringResource(R.string.language_system)
        AppLanguage.SIMPLIFIED_CHINESE -> stringResource(R.string.language_chinese)
        AppLanguage.ENGLISH -> stringResource(R.string.language_english)
    }

    LazyColumn(
        modifier = modifier.fillMaxSize(),
        contentPadding = PaddingValues(horizontal = 16.dp, vertical = 14.dp),
        verticalArrangement = Arrangement.spacedBy(16.dp),
    ) {
        // 分组一：外观与导航（顶栏已展示当前设备与切换入口，此处直接呈现设置分组）
        item {
            LanStashSectionHeader(title = stringResource(R.string.settings_group_display))
            Spacer(modifier = Modifier.height(6.dp))
            SettingsGroupedCard {
                SettingsGroupRow(
                    icon = Icons.Outlined.Palette,
                    iconTint = Color(0xFF8B5CF6),
                    title = stringResource(R.string.settings_appearance_title),
                    valueText = appearanceLabel,
                    onClick = { showAppearanceSheet = true },
                )
                SettingsGroupDivider()
                SettingsGroupRow(
                    icon = Icons.Outlined.Language,
                    iconTint = Color(0xFF0A84FF),
                    title = stringResource(R.string.settings_language_title),
                    valueText = languageLabel,
                    onClick = { showLanguageSheet = true },
                )
                if (workspace != null && allowedModules.size > 1) {
                    SettingsGroupDivider()
                    SettingsGroupRow(
                        icon = Icons.Outlined.Tune,
                        iconTint = Color(0xFF1E8E4E),
                        title = stringResource(R.string.settings_nav_customize_title),
                        valueText = "${primaryTabs.size} / ${maxCustomBottomNavSlots(allowedModules.size)}",
                        onClick = { showNavEditor = true },
                    )
                }
            }
        }

        // 分组二：网络与存储
        item {
            LanStashSectionHeader(title = stringResource(R.string.settings_group_transfer_storage))
            Spacer(modifier = Modifier.height(6.dp))
            SettingsGroupedCard {
                SettingsSwitchRow(
                    icon = Icons.Outlined.DataSaverOn,
                    iconTint = Color(0xFFD9820B),
                    title = stringResource(R.string.settings_cellular_warning_title),
                    subtitle = stringResource(R.string.settings_cellular_warning_desc),
                    checked = settings.cellularDataWarningEnabled,
                    onCheckedChange = { settingsStore.setCellularDataWarningEnabled(it) },
                )
                if (workspace != null) {
                    SettingsGroupDivider()
                    SettingsGroupRow(
                        icon = Icons.Outlined.CleaningServices,
                        iconTint = Color(0xFF00A8B5),
                        title = stringResource(R.string.settings_clear_cache),
                        valueText = formatByteSize(cacheBytes),
                        onClick = {
                            onClearCache()
                            cacheClearTick++
                            toast.showSuccess(cacheClearedLabel)
                        },
                    )
                }
            }
        }

        // 分组三：应用与更新
        item {
            LanStashSectionHeader(title = stringResource(R.string.settings_group_app))
            Spacer(modifier = Modifier.height(6.dp))
            SettingsGroupedCard {
                SettingsGroupRow(
                    icon = Icons.Outlined.Security,
                    iconTint = Color(0xFF1E8E4E),
                    title = stringResource(R.string.permissions_title),
                    valueText = "$grantedPermissionsCount / ${managedPermissions.size}",
                    onClick = { showPermissionsSheet = true },
                )
                SettingsGroupDivider()
                SettingsGroupRow(
                    icon = Icons.Outlined.SystemUpdate,
                    iconTint = Color(0xFF0A84FF),
                    title = stringResource(R.string.update_check_title),
                    valueText = if (updateState.hasAvailableUpdate) null else "v${updateState.currentVersion}",
                    badge = if (updateState.hasAvailableUpdate) {
                        {
                            LanStashPillBadge(
                                label = stringResource(
                                    R.string.update_new_badge,
                                    updateState.availableRelease?.versionName.orEmpty(),
                                ),
                                color = LanStashTheme.palette.accent.copy(alpha = 0.16f),
                                textColor = LanStashTheme.palette.accent,
                            )
                        }
                    } else {
                        null
                    },
                    onClick = {
                        showUpdateSheet = true
                        if (updateState.status == AppUpdateStatus.IDLE ||
                            updateState.status == AppUpdateStatus.UP_TO_DATE ||
                            updateState.status == AppUpdateStatus.ERROR
                        ) {
                            AppUpdateManager.checkForUpdates(silent = false)
                        }
                    },
                )
                SettingsGroupDivider()
                SettingsGroupRow(
                    icon = Icons.Outlined.Info,
                    iconTint = Color(0xFF64748B),
                    title = stringResource(R.string.settings_about_title),
                    valueText = "v${updateState.currentVersion}",
                    onClick = { showAboutSheet = true },
                )
            }
        }

        // 底部独立退出操作卡片
        if (workspace != null) {
            item {
                LanStashCard(
                    modifier = Modifier.fillMaxWidth(),
                    contentPadding = PaddingValues(horizontal = 16.dp, vertical = 14.dp),
                    onClick = { confirmSignOut = true },
                ) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.Center,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Icon(
                            imageVector = Icons.AutoMirrored.Outlined.Logout,
                            contentDescription = null,
                            tint = MaterialTheme.colorScheme.error,
                            modifier = Modifier.size(18.dp),
                        )
                        Spacer(modifier = Modifier.width(8.dp))
                        Text(
                            text = stringResource(R.string.action_sign_out),
                            style = MaterialTheme.typography.titleSmall,
                            color = MaterialTheme.colorScheme.error,
                        )
                    }
                }
            }
        }
    }

    if (showPermissionsSheet) {
        AppPermissionsSheet(
            onDismiss = {
                showPermissionsSheet = false
                permissionRefreshTick++
            },
        )
    }

    // 外观选择弹窗
    if (showAppearanceSheet) {
        LanStashModalDialog(
            onDismiss = { showAppearanceSheet = false },
            title = stringResource(R.string.settings_appearance_title),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                AppearanceOptionCard(
                    title = stringResource(R.string.appearance_system),
                    swatchColor = FogPalette.content,
                    splitDarkColor = InkPalette.content,
                    selected = settings.appearanceMode == LanStashAppearanceMode.SYSTEM,
                    onClick = {
                        settingsStore.setAppearanceMode(LanStashAppearanceMode.SYSTEM)
                        showAppearanceSheet = false
                    },
                    modifier = Modifier.weight(1f),
                )
                AppearanceOptionCard(
                    title = stringResource(R.string.appearance_fog),
                    swatchColor = FogPalette.content,
                    selected = settings.appearanceMode == LanStashAppearanceMode.FOG,
                    onClick = {
                        settingsStore.setAppearanceMode(LanStashAppearanceMode.FOG)
                        showAppearanceSheet = false
                    },
                    modifier = Modifier.weight(1f),
                )
                AppearanceOptionCard(
                    title = stringResource(R.string.appearance_ink),
                    swatchColor = InkPalette.content,
                    selected = settings.appearanceMode == LanStashAppearanceMode.INK,
                    onClick = {
                        settingsStore.setAppearanceMode(LanStashAppearanceMode.INK)
                        showAppearanceSheet = false
                    },
                    modifier = Modifier.weight(1f),
                )
            }
        }
    }

    // 语言选择弹窗
    if (showLanguageSheet) {
        LanStashModalDialog(
            onDismiss = { showLanguageSheet = false },
            title = stringResource(R.string.settings_language_title),
        ) {
            Column(
                modifier = Modifier.fillMaxWidth(),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                LanguageOptionRow(
                    label = stringResource(R.string.language_system),
                    selected = settings.language == AppLanguage.SYSTEM,
                    onClick = {
                        settingsStore.setLanguage(AppLanguage.SYSTEM)
                        showLanguageSheet = false
                    },
                )
                LanguageOptionRow(
                    label = stringResource(R.string.language_chinese),
                    selected = settings.language == AppLanguage.SIMPLIFIED_CHINESE,
                    onClick = {
                        settingsStore.setLanguage(AppLanguage.SIMPLIFIED_CHINESE)
                        showLanguageSheet = false
                    },
                )
                LanguageOptionRow(
                    label = stringResource(R.string.language_english),
                    selected = settings.language == AppLanguage.ENGLISH,
                    onClick = {
                        settingsStore.setLanguage(AppLanguage.ENGLISH)
                        showLanguageSheet = false
                    },
                )
            }
        }
    }

    // 应用在线升级全屏子页面
    if (showUpdateSheet) {
        SoftwareUpdateSubPage(
            cellularWarningEnabled = settings.cellularDataWarningEnabled,
            onBack = { showUpdateSheet = false },
        )
    }

    // 关于弹窗
    if (showAboutSheet) {
        LanStashModalDialog(
            onDismiss = { showAboutSheet = false },
            title = stringResource(R.string.settings_about_title),
        ) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(vertical = 8.dp),
                horizontalAlignment = Alignment.CenterHorizontally,
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                Image(
                    painter = painterResource(R.drawable.brand_logo),
                    contentDescription = stringResource(R.string.app_name),
                    modifier = Modifier
                        .size(64.dp)
                        .clip(RoundedCornerShape(16.dp)),
                )
                Text(text = stringResource(R.string.app_name), style = MaterialTheme.typography.titleLarge)
                Text(
                    text = stringResource(R.string.update_current_version, updateState.currentVersion),
                    style = MaterialTheme.typography.bodyMedium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                Text(
                    text = stringResource(R.string.app_tagline),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
        }
    }

    // 自定义底部菜单全屏子页面
    if (showNavEditor && workspace != null) {
        BottomNavCustomizeSubPage(
            settingsStore = settingsStore,
            allowedModules = allowedModules,
            onBack = { showNavEditor = false },
        )
    }

    if (confirmSignOut && workspace != null) {
        LanStashDestructiveConfirmDialog(
            title = stringResource(R.string.action_sign_out),
            message = stringResource(R.string.settings_sign_out_confirm, workspace.profile.name),
            confirmLabel = stringResource(R.string.action_sign_out),
            onConfirm = {
                confirmSignOut = false
                onSignOut()
            },
            onDismiss = { confirmSignOut = false },
        )
    }
}

@Composable
private fun SettingsGroupedCard(
    content: @Composable () -> Unit,
) {
    LanStashCard(
        modifier = Modifier.fillMaxWidth(),
        contentPadding = PaddingValues(vertical = 2.dp),
    ) {
        Column(modifier = Modifier.fillMaxWidth()) {
            content()
        }
    }
}

@Composable
private fun SettingsGroupDivider() {
    HorizontalDivider(
        color = LanStashTheme.palette.separator.copy(alpha = 0.55f),
        modifier = Modifier.padding(start = 58.dp, end = 14.dp),
    )
}

@Composable
private fun SettingsGroupRow(
    icon: ImageVector,
    iconTint: Color,
    title: String,
    valueText: String? = null,
    badge: (@Composable () -> Unit)? = null,
    onClick: () -> Unit,
) {
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .clickable(onClick = onClick)
            .padding(horizontal = 14.dp, vertical = 13.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        Surface(
            shape = RoundedCornerShape(9.dp),
            color = iconTint.copy(alpha = 0.14f),
            modifier = Modifier.size(32.dp),
        ) {
            Box(contentAlignment = Alignment.Center) {
                Icon(
                    imageVector = icon,
                    contentDescription = null,
                    tint = iconTint,
                    modifier = Modifier.size(18.dp),
                )
            }
        }
        Text(
            text = title,
            style = MaterialTheme.typography.titleSmall.copy(fontWeight = FontWeight.Medium),
            color = MaterialTheme.colorScheme.onSurface,
            modifier = Modifier.weight(1f),
        )
        if (badge != null) {
            badge()
        } else if (!valueText.isNullOrBlank()) {
            Text(
                text = valueText,
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
        }
        Icon(
            imageVector = Icons.Outlined.ChevronRight,
            contentDescription = null,
            tint = MaterialTheme.colorScheme.onSurfaceVariant.copy(alpha = 0.7f),
            modifier = Modifier.size(18.dp),
        )
    }
}

@Composable
private fun SettingsSwitchRow(
    icon: ImageVector,
    iconTint: Color,
    title: String,
    subtitle: String,
    checked: Boolean,
    onCheckedChange: (Boolean) -> Unit,
) {
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .padding(horizontal = 14.dp, vertical = 11.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        Surface(
            shape = RoundedCornerShape(9.dp),
            color = iconTint.copy(alpha = 0.14f),
            modifier = Modifier.size(32.dp),
        ) {
            Box(contentAlignment = Alignment.Center) {
                Icon(
                    imageVector = icon,
                    contentDescription = null,
                    tint = iconTint,
                    modifier = Modifier.size(18.dp),
                )
            }
        }
        Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
            Text(
                text = title,
                style = MaterialTheme.typography.titleSmall.copy(fontWeight = FontWeight.Medium),
                color = MaterialTheme.colorScheme.onSurface,
            )
            Text(
                text = subtitle,
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
        Switch(
            checked = checked,
            onCheckedChange = onCheckedChange,
        )
    }
}

@Composable
private fun AppearanceOptionCard(
    title: String,
    swatchColor: Color,
    selected: Boolean,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    splitDarkColor: Color? = null,
) {
    LanStashCard(
        modifier = modifier,
        selected = selected,
        contentPadding = PaddingValues(12.dp),
        onClick = onClick,
    ) {
        Column(
            modifier = Modifier.fillMaxWidth(),
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            if (splitDarkColor != null) {
                Canvas(
                    modifier = Modifier
                        .size(34.dp)
                        .clip(CircleShape)
                        .border(1.dp, LanStashTheme.palette.edge, CircleShape),
                ) {
                    drawRect(color = swatchColor, size = Size(size.width / 2f, size.height))
                    drawRect(color = splitDarkColor, topLeft = Offset(size.width / 2f, 0f), size = Size(size.width / 2f, size.height))
                }
            } else {
                Box(
                    modifier = Modifier
                        .size(34.dp)
                        .clip(CircleShape)
                        .background(swatchColor)
                        .border(1.dp, LanStashTheme.palette.edge, CircleShape),
                )
            }
            Text(
                text = title,
                style = MaterialTheme.typography.labelLarge,
                color = if (selected) LanStashTheme.palette.accent else MaterialTheme.colorScheme.onSurface,
            )
        }
    }
}

@Composable
private fun LanguageOptionRow(
    label: String,
    selected: Boolean,
    onClick: () -> Unit,
) {
    LanStashCard(
        modifier = Modifier.fillMaxWidth(),
        selected = selected,
        contentPadding = PaddingValues(horizontal = 16.dp, vertical = 14.dp),
        onClick = onClick,
    ) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Text(text = label, style = MaterialTheme.typography.titleSmall)
            if (selected) {
                Icon(
                    imageVector = Icons.Outlined.Check,
                    contentDescription = null,
                    tint = LanStashTheme.palette.accent,
                    modifier = Modifier.size(18.dp),
                )
            }
        }
    }
}

private fun computeDirectorySize(dir: File?): Long {
    if (dir == null || !dir.exists()) return 0L
    var total = 0L
    val stack = ArrayDeque<File>()
    stack.add(dir)
    while (stack.isNotEmpty()) {
        val current = stack.removeLast()
        val children = current.listFiles() ?: continue
        for (child in children) {
            if (child.isDirectory) {
                stack.add(child)
            } else {
                total += child.length()
            }
        }
    }
    return total
}

internal fun moduleIcon(section: WorkspaceSection): ImageVector = when (section) {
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
internal fun moduleTitle(section: WorkspaceSection): String = when (section) {
    WorkspaceSection.FILES -> stringResource(R.string.nav_files)
    WorkspaceSection.PHOTOS -> stringResource(R.string.nav_photos)
    WorkspaceSection.CHAT -> stringResource(R.string.nav_chat)
    WorkspaceSection.DOWNLOADS -> stringResource(R.string.nav_downloads)
    WorkspaceSection.CONTAINERS -> stringResource(R.string.nav_containers)
    WorkspaceSection.VMS -> stringResource(R.string.nav_vms)
    WorkspaceSection.NAS_ADMIN -> stringResource(R.string.nav_nas_admin)
    WorkspaceSection.SETTINGS -> stringResource(R.string.nav_settings)
}

@Composable
internal fun moduleDescription(section: WorkspaceSection): String = when (section) {
    WorkspaceSection.FILES -> stringResource(R.string.settings_files_desc)
    WorkspaceSection.PHOTOS -> stringResource(R.string.settings_photos_desc)
    WorkspaceSection.CHAT -> stringResource(R.string.settings_chat_desc)
    WorkspaceSection.DOWNLOADS -> stringResource(R.string.settings_downloads_desc)
    WorkspaceSection.CONTAINERS -> stringResource(R.string.settings_containers_desc)
    WorkspaceSection.VMS -> stringResource(R.string.settings_vms_desc)
    WorkspaceSection.NAS_ADMIN -> stringResource(R.string.settings_nas_admin_desc)
    WorkspaceSection.SETTINGS -> ""
}
