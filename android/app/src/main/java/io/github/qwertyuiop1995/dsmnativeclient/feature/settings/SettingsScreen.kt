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
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.outlined.Logout
import androidx.compose.material.icons.outlined.Add
import androidx.compose.material.icons.outlined.ArrowDownward
import androidx.compose.material.icons.outlined.ArrowUpward
import androidx.compose.material.icons.outlined.ChatBubbleOutline
import androidx.compose.material.icons.outlined.Check
import androidx.compose.material.icons.outlined.ChevronRight
import androidx.compose.material.icons.outlined.CleaningServices
import androidx.compose.material.icons.outlined.Computer
import androidx.compose.material.icons.outlined.DataSaverOn
import androidx.compose.material.icons.outlined.Dns
import androidx.compose.material.icons.outlined.Download
import androidx.compose.material.icons.outlined.Folder
import androidx.compose.material.icons.outlined.Info
import androidx.compose.material.icons.outlined.Inventory2
import androidx.compose.material.icons.outlined.Language
import androidx.compose.material.icons.outlined.Lock
import androidx.compose.material.icons.outlined.Palette
import androidx.compose.material.icons.outlined.PhotoLibrary
import androidx.compose.material.icons.outlined.RemoveCircleOutline
import androidx.compose.material.icons.outlined.Security
import androidx.compose.material.icons.outlined.Settings
import androidx.compose.material.icons.outlined.Storage
import androidx.compose.material.icons.outlined.SystemUpdate
import androidx.compose.material.icons.outlined.Tune
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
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
import androidx.compose.material3.TextButton
import androidx.compose.material3.rememberModalBottomSheetState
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
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashPillBadge
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashSectionHeader
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashStatusBanner
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LocalToastController
import io.github.qwertyuiop1995.dsmnativeclient.core.model.WorkspaceSection
import io.github.qwertyuiop1995.dsmnativeclient.core.network.NetworkTransferGuard
import io.github.qwertyuiop1995.dsmnativeclient.core.network.NetworkTransportState
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.core.update.AppUpdateErrorKind
import io.github.qwertyuiop1995.dsmnativeclient.core.update.AppUpdateManager
import io.github.qwertyuiop1995.dsmnativeclient.core.update.AppUpdateStatus
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.ui.formatByteSize
import io.github.qwertyuiop1995.dsmnativeclient.feature.shell.connectionRouteLabel
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.FogPalette
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.InkPalette
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashAppearanceMode
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme
import java.io.File
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

@OptIn(ExperimentalMaterial3Api::class)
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
    var confirmCellularUpdateDownload by remember { mutableStateOf(false) }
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
        // 顶部当前设备摘要卡
        if (workspace != null) {
            item {
                val routeLabel = connectionRouteLabel(workspace.route)
                val detailLine = listOfNotNull(
                    workspace.profile.username.takeUnless { it.equals(workspace.profile.name, ignoreCase = true) },
                    routeLabel,
                ).joinToString(" · ")
                LanStashCard(
                    modifier = Modifier.fillMaxWidth(),
                    contentPadding = PaddingValues(16.dp),
                ) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(14.dp),
                    ) {
                        Surface(
                            shape = RoundedCornerShape(14.dp),
                            color = LanStashTheme.palette.accent.copy(alpha = 0.14f),
                            modifier = Modifier.size(48.dp),
                        ) {
                            Box(contentAlignment = Alignment.Center) {
                                Icon(
                                    imageVector = Icons.Outlined.Dns,
                                    contentDescription = null,
                                    tint = LanStashTheme.palette.accent,
                                    modifier = Modifier.size(24.dp),
                                )
                            }
                        }
                        Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(3.dp)) {
                            Row(
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(6.dp),
                            ) {
                                Text(
                                    text = workspace.profile.name,
                                    style = MaterialTheme.typography.titleMedium,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis,
                                    modifier = Modifier.weight(1f, fill = false),
                                )
                                LanStashPillBadge(
                                    label = stringResource(R.string.shell_connected_count_badge, connectedCount.coerceAtLeast(1)),
                                    color = Color(0xFF1E8E4E).copy(alpha = 0.15f),
                                    textColor = Color(0xFF1F7A44),
                                )
                            }
                            Text(
                                text = detailLine,
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                            )
                        }
                        TextButton(onClick = onManageDevices) {
                            Text(stringResource(R.string.settings_manage_devices))
                        }
                    }
                }
            }
        }

        // 分组一：外观与导航（收拢至分组列表，点击展开简洁底部面板）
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
                        valueText = "${primaryTabs.size} / ${minOf(4, allowedModules.size)}",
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

    // 外观选择底部面板
    if (showAppearanceSheet) {
        val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)
        ModalBottomSheet(
            sheetState = sheetState,
            onDismissRequest = { showAppearanceSheet = false },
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
                Text(
                    text = stringResource(R.string.settings_appearance_title),
                    style = MaterialTheme.typography.titleMedium,
                )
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
    }

    // 语言选择底部面板
    if (showLanguageSheet) {
        val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)
        ModalBottomSheet(
            sheetState = sheetState,
            onDismissRequest = { showLanguageSheet = false },
            containerColor = LanStashTheme.palette.surface,
            shape = RoundedCornerShape(topStart = 24.dp, topEnd = 24.dp),
        ) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 20.dp)
                    .padding(bottom = 28.dp),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                Text(
                    text = stringResource(R.string.settings_language_title),
                    style = MaterialTheme.typography.titleMedium,
                )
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

    // 应用在线升级底部面板
    if (showUpdateSheet) {
        val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)
        ModalBottomSheet(
            sheetState = sheetState,
            onDismissRequest = { showUpdateSheet = false },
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
                    Column {
                        Text(text = stringResource(R.string.update_sheet_title), style = MaterialTheme.typography.titleMedium)
                        Text(
                            text = stringResource(R.string.update_current_version, updateState.currentVersion),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                    if (updateState.status != AppUpdateStatus.CHECKING && updateState.status != AppUpdateStatus.DOWNLOADING) {
                        TextButton(
                            onClick = { AppUpdateManager.checkForUpdates(silent = false) },
                        ) {
                            Text(stringResource(R.string.update_recheck))
                        }
                    }
                }

                when (updateState.status) {
                    AppUpdateStatus.IDLE,
                    AppUpdateStatus.CHECKING -> {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(vertical = 18.dp),
                            horizontalArrangement = Arrangement.Center,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            CircularProgressIndicator(
                                modifier = Modifier.size(20.dp),
                                strokeWidth = 2.2.dp,
                                color = LanStashTheme.palette.accent,
                            )
                            Spacer(modifier = Modifier.width(10.dp))
                            Text(
                                text = stringResource(R.string.update_checking),
                                style = MaterialTheme.typography.bodyMedium,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                    }
                    AppUpdateStatus.UP_TO_DATE -> {
                        LanStashCard(modifier = Modifier.fillMaxWidth()) {
                            Text(
                                text = stringResource(R.string.update_up_to_date_title),
                                style = MaterialTheme.typography.titleSmall,
                                color = Color(0xFF1F7A44),
                            )
                            Spacer(modifier = Modifier.height(4.dp))
                            Text(
                                text = stringResource(R.string.update_up_to_date_desc, updateState.currentVersion),
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                    }
                    AppUpdateStatus.ERROR -> {
                        val errText = when (updateState.errorKind) {
                            AppUpdateErrorKind.CHECKSUM_MISMATCH -> stringResource(R.string.update_error_checksum)
                            AppUpdateErrorKind.DOWNLOAD_FAILED -> stringResource(R.string.update_error_download)
                            AppUpdateErrorKind.INSTALL_LAUNCH_FAILED -> stringResource(R.string.update_error_install)
                            else -> stringResource(R.string.update_error_network)
                        }
                        LanStashStatusBanner(message = errText, isError = true)
                        Button(
                            onClick = {
                                if (updateState.availableRelease != null && updateState.errorKind != AppUpdateErrorKind.NETWORK) {
                                    AppUpdateManager.downloadAndInstall(context)
                                } else {
                                    AppUpdateManager.checkForUpdates(silent = false)
                                }
                            },
                            shape = RoundedCornerShape(12.dp),
                            modifier = Modifier.fillMaxWidth(),
                        ) {
                            Text(stringResource(R.string.action_retry))
                        }
                    }
                    AppUpdateStatus.AVAILABLE,
                    AppUpdateStatus.DOWNLOADING,
                    AppUpdateStatus.READY_TO_INSTALL,
                    AppUpdateStatus.INSTALL_PERMISSION_REQUIRED -> {
                        val release = updateState.availableRelease
                        if (release != null) {
                            LanStashCard(modifier = Modifier.fillMaxWidth()) {
                                Row(
                                    verticalAlignment = Alignment.CenterVertically,
                                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                                ) {
                                    Text(
                                        text = "v${release.versionName}",
                                        style = MaterialTheme.typography.titleMedium,
                                    )
                                    if (release.apkSizeBytes > 0L) {
                                        LanStashPillBadge(label = formatByteSize(release.apkSizeBytes))
                                    }
                                }
                                if (release.releaseNotes.isNotBlank()) {
                                    Spacer(modifier = Modifier.height(8.dp))
                                    HorizontalDivider(color = LanStashTheme.palette.separator.copy(alpha = 0.6f))
                                    Spacer(modifier = Modifier.height(8.dp))
                                    Text(
                                        text = release.releaseNotes,
                                        style = MaterialTheme.typography.bodySmall,
                                        color = MaterialTheme.colorScheme.onSurface,
                                    )
                                }
                            }

                            if (updateState.status == AppUpdateStatus.DOWNLOADING) {
                                Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                                    val progress = updateState.downloadProgress
                                    if (progress != null) {
                                        LinearProgressIndicator(
                                            progress = { progress },
                                            modifier = Modifier
                                                .fillMaxWidth()
                                                .height(6.dp)
                                                .clip(RoundedCornerShape(3.dp)),
                                            color = LanStashTheme.palette.accent,
                                            trackColor = LanStashTheme.palette.glassTint,
                                        )
                                        Text(
                                            text = stringResource(
                                                R.string.update_downloading_progress,
                                                formatByteSize(updateState.downloadedBytes),
                                                formatByteSize(updateState.totalBytes),
                                                (progress * 100f).toInt(),
                                            ),
                                            style = MaterialTheme.typography.bodySmall,
                                            color = LanStashTheme.palette.accent,
                                        )
                                    } else {
                                        LinearProgressIndicator(
                                            modifier = Modifier
                                                .fillMaxWidth()
                                                .height(6.dp)
                                                .clip(RoundedCornerShape(3.dp)),
                                            color = LanStashTheme.palette.accent,
                                            trackColor = LanStashTheme.palette.glassTint,
                                        )
                                        Text(
                                            text = stringResource(R.string.update_downloading),
                                            style = MaterialTheme.typography.bodySmall,
                                            color = LanStashTheme.palette.accent,
                                        )
                                    }
                                }
                            } else if (updateState.status == AppUpdateStatus.INSTALL_PERMISSION_REQUIRED) {
                                LanStashStatusBanner(message = stringResource(R.string.update_install_permission_hint))
                                Button(
                                    onClick = { AppUpdateManager.launchPendingInstall(context) },
                                    shape = RoundedCornerShape(12.dp),
                                    modifier = Modifier.fillMaxWidth(),
                                ) {
                                    Text(stringResource(R.string.update_install_now))
                                }
                            } else if (updateState.status == AppUpdateStatus.READY_TO_INSTALL) {
                                Button(
                                    onClick = { AppUpdateManager.launchPendingInstall(context) },
                                    shape = RoundedCornerShape(12.dp),
                                    modifier = Modifier.fillMaxWidth(),
                                ) {
                                    Text(stringResource(R.string.update_install_now))
                                }
                            } else {
                                Button(
                                    onClick = {
                                        val net = NetworkTransferGuard.currentTransportState(context)
                                        if (settings.cellularDataWarningEnabled &&
                                            (net == NetworkTransportState.CELLULAR || net == NetworkTransportState.WIFI_METERED)
                                        ) {
                                            confirmCellularUpdateDownload = true
                                        } else {
                                            AppUpdateManager.downloadAndInstall(context)
                                        }
                                    },
                                    shape = RoundedCornerShape(12.dp),
                                    modifier = Modifier.fillMaxWidth(),
                                ) {
                                    Text(stringResource(R.string.update_download_install))
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    if (confirmCellularUpdateDownload) {
        val apkSize = updateState.availableRelease?.apkSizeBytes ?: 0L
        AlertDialog(
            onDismissRequest = { confirmCellularUpdateDownload = false },
            containerColor = LanStashTheme.palette.surface,
            title = { Text(stringResource(R.string.transfer_warn_cellular_title)) },
            text = {
                Text(
                    text = if (apkSize > 0L) {
                        stringResource(R.string.transfer_warn_cellular_single_sized, formatByteSize(apkSize))
                    } else {
                        stringResource(R.string.transfer_warn_cellular_single)
                    },
                    style = MaterialTheme.typography.bodyMedium,
                )
            },
            confirmButton = {
                Button(onClick = {
                    confirmCellularUpdateDownload = false
                    AppUpdateManager.downloadAndInstall(context)
                }) { Text(stringResource(R.string.transfer_warn_continue)) }
            },
            dismissButton = {
                TextButton(onClick = { confirmCellularUpdateDownload = false }) {
                    Text(stringResource(R.string.action_cancel))
                }
            },
        )
    }

    // 关于面板
    if (showAboutSheet) {
        val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)
        ModalBottomSheet(
            sheetState = sheetState,
            onDismissRequest = { showAboutSheet = false },
            containerColor = LanStashTheme.palette.surface,
            shape = RoundedCornerShape(topStart = 24.dp, topEnd = 24.dp),
        ) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 24.dp)
                    .padding(bottom = 32.dp),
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

    // 自定义底部菜单编辑器
    if (showNavEditor && workspace != null) {
        val maxSlots = minOf(4, allowedModules.size)
        var draftTabs by remember(showNavEditor, primaryTabs) { mutableStateOf(primaryTabs) }
        val availableToAdd = allowedModules.filter { it !in draftTabs }

        val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)
        ModalBottomSheet(
            sheetState = sheetState,
            onDismissRequest = { showNavEditor = false },
            containerColor = LanStashTheme.palette.surface,
            shape = RoundedCornerShape(topStart = 24.dp, topEnd = 24.dp),
        ) {
            LazyColumn(
                modifier = Modifier.fillMaxWidth(),
                contentPadding = PaddingValues(horizontal = 20.dp, vertical = 8.dp),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                item {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Column(modifier = Modifier.weight(1f)) {
                            Text(text = stringResource(R.string.settings_nav_customize_title), style = MaterialTheme.typography.titleMedium)
                            Text(
                                text = stringResource(R.string.settings_nav_customize_hint),
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                        TextButton(onClick = {
                            val reset = resolvePrimaryBottomTabs(DEFAULT_BOTTOM_NAV_TABS, allowedModules)
                            draftTabs = reset
                            settingsStore.setBottomNavTabs(reset)
                        }) {
                            Text(stringResource(R.string.settings_nav_reset))
                        }
                    }
                }

                item {
                    Text(
                        text = stringResource(R.string.settings_nav_active_header, draftTabs.size, maxSlots),
                        style = MaterialTheme.typography.labelLarge,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }

                items(draftTabs.size) { index ->
                    val section = draftTabs[index]
                    LanStashCard(
                        modifier = Modifier.fillMaxWidth(),
                        contentPadding = PaddingValues(horizontal = 12.dp, vertical = 8.dp),
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(10.dp),
                        ) {
                            Icon(moduleIcon(section), contentDescription = null, tint = LanStashTheme.palette.accent, modifier = Modifier.size(20.dp))
                            Text(
                                text = moduleTitle(section),
                                style = MaterialTheme.typography.titleSmall,
                                modifier = Modifier.weight(1f),
                            )
                            IconButton(
                                enabled = index > 0,
                                onClick = {
                                    val mutable = draftTabs.toMutableList()
                                    val item = mutable.removeAt(index)
                                    mutable.add(index - 1, item)
                                    draftTabs = mutable
                                    settingsStore.setBottomNavTabs(mutable)
                                },
                                modifier = Modifier.size(34.dp),
                            ) {
                                Icon(Icons.Outlined.ArrowUpward, contentDescription = stringResource(R.string.settings_nav_move_up), modifier = Modifier.size(18.dp))
                            }
                            IconButton(
                                enabled = index < draftTabs.lastIndex,
                                onClick = {
                                    val mutable = draftTabs.toMutableList()
                                    val item = mutable.removeAt(index)
                                    mutable.add(index + 1, item)
                                    draftTabs = mutable
                                    settingsStore.setBottomNavTabs(mutable)
                                },
                                modifier = Modifier.size(34.dp),
                            ) {
                                Icon(Icons.Outlined.ArrowDownward, contentDescription = stringResource(R.string.settings_nav_move_down), modifier = Modifier.size(18.dp))
                            }
                            if (draftTabs.size > 1) {
                                IconButton(
                                    onClick = {
                                        val mutable = draftTabs.toMutableList()
                                        mutable.removeAt(index)
                                        draftTabs = mutable
                                        settingsStore.setBottomNavTabs(mutable)
                                    },
                                    modifier = Modifier.size(34.dp),
                                ) {
                                    Icon(
                                        Icons.Outlined.RemoveCircleOutline,
                                        contentDescription = stringResource(R.string.settings_nav_remove),
                                        tint = MaterialTheme.colorScheme.error,
                                        modifier = Modifier.size(18.dp),
                                    )
                                }
                            }
                        }
                    }
                }

                item {
                    LanStashCard(
                        modifier = Modifier.fillMaxWidth(),
                        contentPadding = PaddingValues(horizontal = 12.dp, vertical = 10.dp),
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(10.dp),
                        ) {
                            Icon(Icons.Outlined.Settings, contentDescription = null, tint = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.size(20.dp))
                            Text(
                                text = stringResource(R.string.nav_settings),
                                style = MaterialTheme.typography.titleSmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                modifier = Modifier.weight(1f),
                            )
                            LanStashPillBadge(label = stringResource(R.string.settings_nav_fixed_last))
                            Icon(Icons.Outlined.Lock, contentDescription = null, tint = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.size(16.dp))
                        }
                    }
                }

                if (availableToAdd.isNotEmpty()) {
                    item {
                        HorizontalDivider(
                            color = LanStashTheme.palette.separator.copy(alpha = 0.6f),
                            modifier = Modifier.padding(vertical = 4.dp),
                        )
                        Text(
                            text = stringResource(R.string.settings_nav_available_header),
                            style = MaterialTheme.typography.labelLarge,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                    items(availableToAdd.size) { idx ->
                        val section = availableToAdd[idx]
                        LanStashCard(
                            modifier = Modifier.fillMaxWidth(),
                            contentPadding = PaddingValues(horizontal = 12.dp, vertical = 10.dp),
                        ) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(10.dp),
                            ) {
                                Icon(moduleIcon(section), contentDescription = null, tint = LanStashTheme.palette.accent, modifier = Modifier.size(20.dp))
                                Column(modifier = Modifier.weight(1f)) {
                                    Text(text = moduleTitle(section), style = MaterialTheme.typography.titleSmall)
                                    Text(
                                        text = moduleDescription(section),
                                        style = MaterialTheme.typography.bodySmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    )
                                }
                                TextButton(
                                    onClick = {
                                        val updated = if (draftTabs.size < maxSlots) {
                                            draftTabs + section
                                        } else {
                                            draftTabs.dropLast(1) + section
                                        }
                                        draftTabs = updated
                                        settingsStore.setBottomNavTabs(updated)
                                    },
                                ) {
                                    Icon(Icons.Outlined.Add, contentDescription = null, modifier = Modifier.size(16.dp))
                                    Spacer(modifier = Modifier.size(4.dp))
                                    Text(
                                        stringResource(
                                            if (draftTabs.size < maxSlots) R.string.settings_nav_add else R.string.settings_nav_replace_last,
                                        ),
                                    )
                                }
                            }
                        }
                    }
                }

                item { Spacer(modifier = Modifier.height(20.dp)) }
            }
        }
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

private fun moduleIcon(section: WorkspaceSection): ImageVector = when (section) {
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
private fun moduleTitle(section: WorkspaceSection): String = when (section) {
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
private fun moduleDescription(section: WorkspaceSection): String = when (section) {
    WorkspaceSection.FILES -> stringResource(R.string.settings_files_desc)
    WorkspaceSection.PHOTOS -> stringResource(R.string.settings_photos_desc)
    WorkspaceSection.CHAT -> stringResource(R.string.settings_chat_desc)
    WorkspaceSection.DOWNLOADS -> stringResource(R.string.settings_downloads_desc)
    WorkspaceSection.CONTAINERS -> stringResource(R.string.settings_containers_desc)
    WorkspaceSection.VMS -> stringResource(R.string.settings_vms_desc)
    WorkspaceSection.NAS_ADMIN -> stringResource(R.string.settings_nas_admin_desc)
    WorkspaceSection.SETTINGS -> ""
}
