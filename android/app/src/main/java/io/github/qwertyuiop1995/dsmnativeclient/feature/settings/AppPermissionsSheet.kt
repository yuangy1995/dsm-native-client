package io.github.qwertyuiop1995.dsmnativeclient.feature.settings

import android.Manifest
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.provider.Settings
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Mic
import androidx.compose.material.icons.outlined.Notifications
import androidx.compose.material.icons.outlined.Security
import androidx.compose.material.icons.outlined.Settings
import androidx.compose.material.icons.outlined.Sync
import androidx.compose.material.icons.outlined.SystemUpdate
import androidx.compose.material.icons.outlined.Wifi
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashCard
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashPillBadge
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashSectionHeader
import io.github.qwertyuiop1995.dsmnativeclient.core.notifications.AppNotificationCenter
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme

internal enum class ManagedPermissionId {
    NOTIFICATIONS,
    MICROPHONE,
    INSTALL_UPDATES,
    LOCAL_NETWORK,
}

internal data class ManagedPermissionEntry(
    val id: ManagedPermissionId,
    val granted: Boolean,
    val runtimePermission: String?,
)

internal fun inspectManagedPermissions(context: Context): List<ManagedPermissionEntry> {
    val appContext = context.applicationContext
    val items = mutableListOf<ManagedPermissionEntry>()

    items += ManagedPermissionEntry(
        id = ManagedPermissionId.NOTIFICATIONS,
        granted = AppNotificationCenter.areNotificationsPermitted(appContext),
        runtimePermission = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            Manifest.permission.POST_NOTIFICATIONS
        } else {
            null
        },
    )

    items += ManagedPermissionEntry(
        id = ManagedPermissionId.MICROPHONE,
        granted = ContextCompat.checkSelfPermission(
            appContext,
            Manifest.permission.RECORD_AUDIO,
        ) == PackageManager.PERMISSION_GRANTED,
        runtimePermission = Manifest.permission.RECORD_AUDIO,
    )

    items += ManagedPermissionEntry(
        id = ManagedPermissionId.INSTALL_UPDATES,
        granted = runCatching { appContext.packageManager.canRequestPackageInstalls() }.getOrDefault(false),
        runtimePermission = null,
    )

    if (Build.VERSION.SDK_INT >= 37) {
        items += ManagedPermissionEntry(
            id = ManagedPermissionId.LOCAL_NETWORK,
            granted = ContextCompat.checkSelfPermission(
                appContext,
                Manifest.permission.ACCESS_LOCAL_NETWORK,
            ) == PackageManager.PERMISSION_GRANTED,
            runtimePermission = Manifest.permission.ACCESS_LOCAL_NETWORK,
        )
    }

    return items
}

internal fun openPermissionSystemSettings(context: Context, id: ManagedPermissionId?) {
    val intent = when (id) {
        ManagedPermissionId.NOTIFICATIONS -> Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS).apply {
            putExtra(Settings.EXTRA_APP_PACKAGE, context.packageName)
        }
        ManagedPermissionId.INSTALL_UPDATES -> Intent(
            Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES,
            Uri.parse("package:${context.packageName}"),
        )
        else -> Intent(
            Settings.ACTION_APPLICATION_DETAILS_SETTINGS,
            Uri.parse("package:${context.packageName}"),
        )
    }.apply {
        addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
    }
    runCatching { context.startActivity(intent) }.onFailure {
        val fallback = Intent(
            Settings.ACTION_APPLICATION_DETAILS_SETTINGS,
            Uri.parse("package:${context.packageName}"),
        ).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        runCatching { context.startActivity(fallback) }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun AppPermissionsSheet(
    onDismiss: () -> Unit,
) {
    val context = LocalContext.current
    val lifecycleOwner = LocalLifecycleOwner.current
    var refreshTick by remember { mutableIntStateOf(0) }
    var activeRequestId by remember { mutableStateOf<ManagedPermissionId?>(null) }
    var revokeTarget by remember { mutableStateOf<ManagedPermissionId?>(null) }

    // 每次从系统设置或授权弹窗返回后自动刷新权限状态。
    DisposableEffect(lifecycleOwner) {
        val observer = LifecycleEventObserver { _, event ->
            if (event == Lifecycle.Event.ON_RESUME) {
                refreshTick++
            }
        }
        lifecycleOwner.lifecycle.addObserver(observer)
        onDispose { lifecycleOwner.lifecycle.removeObserver(observer) }
    }

    val runtimePermissionLauncher = rememberLauncherForActivityResult(
        contract = ActivityResultContracts.RequestPermission(),
    ) { granted ->
        val requested = activeRequestId
        activeRequestId = null
        refreshTick++
        // 若用户曾勾选不再询问导致系统未弹出授权框，直接引导前往系统设置页开启。
        if (!granted && requested != null) {
            openPermissionSystemSettings(context, requested)
        }
    }

    val managedEntries = remember(refreshTick) { inspectManagedPermissions(context) }
    val grantedCount = managedEntries.count { it.granted }
    val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)

    ModalBottomSheet(
        sheetState = sheetState,
        onDismissRequest = onDismiss,
        containerColor = LanStashTheme.palette.surface,
        shape = RoundedCornerShape(topStart = 24.dp, topEnd = 24.dp),
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 20.dp)
                .padding(bottom = 32.dp),
            verticalArrangement = Arrangement.spacedBy(16.dp),
        ) {
            // 顶部标题与当前授权概览
            Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                Text(
                    text = stringResource(R.string.permissions_title),
                    style = MaterialTheme.typography.titleLarge,
                )
                Text(
                    text = stringResource(R.string.permissions_subtitle),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }

            LanStashCard(
                modifier = Modifier.fillMaxWidth(),
                contentPadding = PaddingValues(14.dp),
            ) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(12.dp),
                ) {
                    Surface(
                        shape = RoundedCornerShape(12.dp),
                        color = LanStashTheme.palette.accent.copy(alpha = 0.14f),
                        modifier = Modifier.size(40.dp),
                    ) {
                        Box(contentAlignment = Alignment.Center) {
                            Icon(
                                imageVector = Icons.Outlined.Security,
                                contentDescription = null,
                                tint = LanStashTheme.palette.accent,
                                modifier = Modifier.size(22.dp),
                            )
                        }
                    }
                    Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                        Text(
                            text = stringResource(R.string.permissions_summary_count, grantedCount, managedEntries.size),
                            style = MaterialTheme.typography.titleSmall,
                        )
                        Text(
                            text = stringResource(R.string.permissions_summary_hint),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                }
            }

            // 分组一：可主动申请或撤销的权限
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                LanStashSectionHeader(title = stringResource(R.string.permissions_group_manageable))
                managedEntries.forEach { entry ->
                    ManagedPermissionCard(
                        entry = entry,
                        onRequest = {
                            if (entry.runtimePermission != null) {
                                activeRequestId = entry.id
                                runtimePermissionLauncher.launch(entry.runtimePermission)
                            } else {
                                openPermissionSystemSettings(context, entry.id)
                            }
                        },
                        onRevoke = { revokeTarget = entry.id },
                    )
                }
            }

            // 分组二：系统默认授予的基础运行权限（透明说明用途）
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                LanStashSectionHeader(title = stringResource(R.string.permissions_group_basic))
                Surface(
                    shape = RoundedCornerShape(16.dp),
                    color = LanStashTheme.palette.content,
                    tonalElevation = 0.dp,
                ) {
                    Column(modifier = Modifier.fillMaxWidth()) {
                        BasicPermissionRow(
                            icon = Icons.Outlined.Wifi,
                            iconTint = Color(0xFF0A84FF),
                            title = stringResource(R.string.perm_network_title),
                            description = stringResource(R.string.perm_network_desc),
                        )
                        HorizontalDivider(
                            modifier = Modifier.padding(horizontal = 16.dp),
                            color = LanStashTheme.palette.separator,
                        )
                        BasicPermissionRow(
                            icon = Icons.Outlined.Sync,
                            iconTint = Color(0xFF1E8E4E),
                            title = stringResource(R.string.perm_background_transfer_title),
                            description = stringResource(R.string.perm_background_transfer_desc),
                        )
                    }
                }
            }

            OutlinedButton(
                onClick = { openPermissionSystemSettings(context, null) },
                modifier = Modifier.fillMaxWidth(),
                shape = RoundedCornerShape(12.dp),
            ) {
                Icon(
                    imageVector = Icons.Outlined.Settings,
                    contentDescription = null,
                    modifier = Modifier.size(18.dp),
                )
                Spacer(modifier = Modifier.width(6.dp))
                Text(stringResource(R.string.permissions_open_system_settings))
            }
        }
    }

    val pendingRevoke = revokeTarget
    if (pendingRevoke != null) {
        val permName = managedPermissionTitle(pendingRevoke)
        AlertDialog(
            onDismissRequest = { revokeTarget = null },
            title = { Text(stringResource(R.string.permissions_revoke_dialog_title, permName)) },
            text = { Text(stringResource(R.string.permissions_revoke_dialog_body)) },
            confirmButton = {
                Button(
                    onClick = {
                        revokeTarget = null
                        openPermissionSystemSettings(context, pendingRevoke)
                    },
                ) {
                    Text(stringResource(R.string.permissions_go_to_close))
                }
            },
            dismissButton = {
                TextButton(onClick = { revokeTarget = null }) {
                    Text(stringResource(R.string.action_cancel))
                }
            },
        )
    }
}

@Composable
private fun ManagedPermissionCard(
    entry: ManagedPermissionEntry,
    onRequest: () -> Unit,
    onRevoke: () -> Unit,
) {
    val (icon, iconTint) = when (entry.id) {
        ManagedPermissionId.NOTIFICATIONS -> Icons.Outlined.Notifications to Color(0xFFFF6B35)
        ManagedPermissionId.MICROPHONE -> Icons.Outlined.Mic to Color(0xFF8B5CF6)
        ManagedPermissionId.INSTALL_UPDATES -> Icons.Outlined.SystemUpdate to Color(0xFF0A84FF)
        ManagedPermissionId.LOCAL_NETWORK -> Icons.Outlined.Wifi to Color(0xFF1E8E4E)
    }
    val title = managedPermissionTitle(entry.id)
    val description = managedPermissionDesc(entry.id)

    Surface(
        shape = RoundedCornerShape(16.dp),
        color = LanStashTheme.palette.content,
        modifier = Modifier.fillMaxWidth(),
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(14.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                Surface(
                    shape = RoundedCornerShape(10.dp),
                    color = iconTint.copy(alpha = 0.14f),
                    modifier = Modifier.size(36.dp),
                ) {
                    Box(contentAlignment = Alignment.Center) {
                        Icon(
                            imageVector = icon,
                            contentDescription = null,
                            tint = iconTint,
                            modifier = Modifier.size(20.dp),
                        )
                    }
                }
                Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                    Row(
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        Text(
                            text = title,
                            style = MaterialTheme.typography.titleSmall,
                        )
                        LanStashPillBadge(
                            label = stringResource(
                                if (entry.granted) R.string.permissions_status_granted else R.string.permissions_status_denied,
                            ),
                            color = if (entry.granted) {
                                Color(0xFF1E8E4E).copy(alpha = 0.14f)
                            } else {
                                Color(0xFFD9820B).copy(alpha = 0.14f)
                            },
                            textColor = if (entry.granted) Color(0xFF1F7A44) else Color(0xFFB36800),
                        )
                    }
                }
            }
            Text(
                text = description,
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.End,
            ) {
                if (entry.granted) {
                    OutlinedButton(
                        onClick = onRevoke,
                        shape = RoundedCornerShape(10.dp),
                        contentPadding = PaddingValues(horizontal = 14.dp, vertical = 6.dp),
                    ) {
                        Text(
                            text = stringResource(R.string.permissions_action_revoke),
                            style = MaterialTheme.typography.labelMedium,
                        )
                    }
                } else {
                    Button(
                        onClick = onRequest,
                        shape = RoundedCornerShape(10.dp),
                        contentPadding = PaddingValues(horizontal = 14.dp, vertical = 6.dp),
                        colors = ButtonDefaults.buttonColors(containerColor = LanStashTheme.palette.accent),
                    ) {
                        Text(
                            text = stringResource(R.string.permissions_action_request),
                            style = MaterialTheme.typography.labelMedium,
                        )
                    }
                }
            }
        }
    }
}

@Composable
private fun BasicPermissionRow(
    icon: ImageVector,
    iconTint: Color,
    title: String,
    description: String,
) {
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .padding(14.dp),
        verticalAlignment = Alignment.Top,
        horizontalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        Surface(
            shape = RoundedCornerShape(10.dp),
            color = iconTint.copy(alpha = 0.14f),
            modifier = Modifier.size(34.dp),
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
        Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                Text(text = title, style = MaterialTheme.typography.titleSmall)
                LanStashPillBadge(
                    label = stringResource(R.string.permissions_status_system_default),
                    color = LanStashTheme.palette.glassTint,
                    textColor = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
            Text(
                text = description,
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
    }
}

@Composable
private fun managedPermissionTitle(id: ManagedPermissionId): String = when (id) {
    ManagedPermissionId.NOTIFICATIONS -> stringResource(R.string.perm_notifications_title)
    ManagedPermissionId.MICROPHONE -> stringResource(R.string.perm_microphone_title)
    ManagedPermissionId.INSTALL_UPDATES -> stringResource(R.string.perm_install_updates_title)
    ManagedPermissionId.LOCAL_NETWORK -> stringResource(R.string.perm_local_network_title)
}

@Composable
private fun managedPermissionDesc(id: ManagedPermissionId): String = when (id) {
    ManagedPermissionId.NOTIFICATIONS -> stringResource(R.string.perm_notifications_desc)
    ManagedPermissionId.MICROPHONE -> stringResource(R.string.perm_microphone_desc)
    ManagedPermissionId.INSTALL_UPDATES -> stringResource(R.string.perm_install_updates_desc)
    ManagedPermissionId.LOCAL_NETWORK -> stringResource(R.string.perm_local_network_desc)
}
