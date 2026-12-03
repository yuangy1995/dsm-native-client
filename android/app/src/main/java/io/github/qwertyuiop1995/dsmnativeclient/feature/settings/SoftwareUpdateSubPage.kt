package io.github.qwertyuiop1995.dsmnativeclient.feature.settings

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Image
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
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.CheckCircle
import androidx.compose.material.icons.outlined.CloudDownload
import androidx.compose.material.icons.outlined.ErrorOutline
import androidx.compose.material.icons.outlined.Refresh
import androidx.compose.material.icons.outlined.SystemUpdate
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashPillBadge
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashStatusBanner
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashSubPage
import io.github.qwertyuiop1995.dsmnativeclient.core.network.NetworkTransferGuard
import io.github.qwertyuiop1995.dsmnativeclient.core.network.NetworkTransportState
import io.github.qwertyuiop1995.dsmnativeclient.core.update.AppUpdateErrorKind
import io.github.qwertyuiop1995.dsmnativeclient.core.update.AppUpdateManager
import io.github.qwertyuiop1995.dsmnativeclient.core.update.AppUpdateStatus
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.ui.formatByteSize
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme

/**
 * 原生全屏“应用更新”子页面：
 * - 居中品牌标识与当前正式版本徽章；
 * - 清晰区分检查中、已是最新、发现新版本（含更新日志与流式下载进度）以及失败重试状态。
 */
@Composable
fun SoftwareUpdateSubPage(
    cellularWarningEnabled: Boolean,
    onBack: () -> Unit,
) {
    val context = LocalContext.current
    val updateState by AppUpdateManager.state.collectAsState()
    var confirmCellularDownload by remember { mutableStateOf(false) }

    LanStashSubPage(
        title = stringResource(R.string.update_sheet_title),
        onBack = onBack,
        trailingAction = if (updateState.status != AppUpdateStatus.CHECKING && updateState.status != AppUpdateStatus.DOWNLOADING) {
            {
                TextButton(onClick = { AppUpdateManager.checkForUpdates(silent = false) }) {
                    Text(stringResource(R.string.update_recheck))
                }
            }
        } else {
            null
        },
    ) {
        Column(
            modifier = Modifier
                .fillMaxSize()
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 20.dp, vertical = 24.dp),
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.spacedBy(20.dp),
        ) {
            // 顶部品牌视觉区
            Column(
                horizontalAlignment = Alignment.CenterHorizontally,
                verticalArrangement = Arrangement.spacedBy(10.dp),
                modifier = Modifier.padding(top = 8.dp),
            ) {
                Surface(
                    shape = RoundedCornerShape(20.dp),
                    color = LanStashTheme.palette.surface,
                    shadowElevation = 6.dp,
                    border = BorderStroke(1.dp, LanStashTheme.palette.edge.copy(alpha = 0.7f)),
                    modifier = Modifier.size(76.dp),
                ) {
                    Image(
                        painter = painterResource(R.drawable.brand_logo),
                        contentDescription = stringResource(R.string.app_name),
                        modifier = Modifier
                            .fillMaxSize()
                            .clip(RoundedCornerShape(20.dp)),
                    )
                }
                Text(
                    text = stringResource(R.string.app_name),
                    style = MaterialTheme.typography.titleLarge.copy(fontWeight = FontWeight.SemiBold),
                )
                LanStashPillBadge(
                    label = stringResource(R.string.update_current_version_pill, updateState.currentVersion),
                    color = LanStashTheme.palette.surface,
                    textColor = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }

            // 状态主体卡片
            when (updateState.status) {
                AppUpdateStatus.IDLE,
                AppUpdateStatus.CHECKING -> {
                    Surface(
                        shape = RoundedCornerShape(20.dp),
                        color = LanStashTheme.palette.surface,
                        border = BorderStroke(1.dp, LanStashTheme.palette.edge.copy(alpha = 0.7f)),
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Column(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(horizontal = 24.dp, vertical = 32.dp),
                            horizontalAlignment = Alignment.CenterHorizontally,
                            verticalArrangement = Arrangement.spacedBy(14.dp),
                        ) {
                            CircularProgressIndicator(
                                modifier = Modifier.size(28.dp),
                                strokeWidth = 2.6.dp,
                                color = LanStashTheme.palette.accent,
                            )
                            Text(
                                text = stringResource(R.string.update_checking),
                                style = MaterialTheme.typography.titleSmall,
                            )
                            Text(
                                text = stringResource(R.string.update_checking_subtitle),
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                textAlign = TextAlign.Center,
                            )
                        }
                    }
                }

                AppUpdateStatus.UP_TO_DATE -> {
                    Surface(
                        shape = RoundedCornerShape(20.dp),
                        color = LanStashTheme.palette.surface,
                        border = BorderStroke(1.dp, LanStashTheme.palette.edge.copy(alpha = 0.7f)),
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Column(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(horizontal = 24.dp, vertical = 28.dp),
                            horizontalAlignment = Alignment.CenterHorizontally,
                            verticalArrangement = Arrangement.spacedBy(10.dp),
                        ) {
                            Surface(
                                shape = CircleShape,
                                color = Color(0xFF1E8E4E).copy(alpha = 0.12f),
                                modifier = Modifier.size(48.dp),
                            ) {
                                Box(contentAlignment = Alignment.Center) {
                                    Icon(
                                        imageVector = Icons.Outlined.CheckCircle,
                                        contentDescription = null,
                                        tint = Color(0xFF1F7A44),
                                        modifier = Modifier.size(26.dp),
                                    )
                                }
                            }
                            Text(
                                text = stringResource(R.string.update_up_to_date_title),
                                style = MaterialTheme.typography.titleMedium,
                            )
                            Text(
                                text = stringResource(R.string.update_up_to_date_desc, updateState.currentVersion),
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                textAlign = TextAlign.Center,
                            )
                            Spacer(modifier = Modifier.height(6.dp))
                            OutlinedButton(
                                onClick = { AppUpdateManager.checkForUpdates(silent = false) },
                                shape = RoundedCornerShape(12.dp),
                                contentPadding = PaddingValues(horizontal = 20.dp, vertical = 10.dp),
                            ) {
                                Icon(Icons.Outlined.Refresh, contentDescription = null, modifier = Modifier.size(16.dp))
                                Spacer(modifier = Modifier.width(6.dp))
                                Text(stringResource(R.string.update_recheck))
                            }
                        }
                    }
                }

                AppUpdateStatus.ERROR -> {
                    val errText = when (updateState.errorKind) {
                        AppUpdateErrorKind.CHECKSUM_MISMATCH -> stringResource(R.string.update_error_checksum)
                        AppUpdateErrorKind.DOWNLOAD_FAILED -> stringResource(R.string.update_error_download)
                        AppUpdateErrorKind.INSTALL_LAUNCH_FAILED -> stringResource(R.string.update_error_install)
                        else -> stringResource(R.string.update_error_network)
                    }
                    Surface(
                        shape = RoundedCornerShape(20.dp),
                        color = LanStashTheme.palette.surface,
                        border = BorderStroke(1.dp, MaterialTheme.colorScheme.error.copy(alpha = 0.28f)),
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Column(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(horizontal = 24.dp, vertical = 28.dp),
                            horizontalAlignment = Alignment.CenterHorizontally,
                            verticalArrangement = Arrangement.spacedBy(12.dp),
                        ) {
                            Surface(
                                shape = CircleShape,
                                color = MaterialTheme.colorScheme.error.copy(alpha = 0.10f),
                                modifier = Modifier.size(48.dp),
                            ) {
                                Box(contentAlignment = Alignment.Center) {
                                    Icon(
                                        imageVector = Icons.Outlined.ErrorOutline,
                                        contentDescription = null,
                                        tint = MaterialTheme.colorScheme.error,
                                        modifier = Modifier.size(26.dp),
                                    )
                                }
                            }
                            Text(
                                text = errText,
                                style = MaterialTheme.typography.bodyMedium,
                                color = MaterialTheme.colorScheme.onSurface,
                                textAlign = TextAlign.Center,
                            )
                            Button(
                                onClick = {
                                    if (updateState.availableRelease != null && updateState.errorKind != AppUpdateErrorKind.NETWORK) {
                                        AppUpdateManager.downloadAndInstall(context)
                                    } else {
                                        AppUpdateManager.checkForUpdates(silent = false)
                                    }
                                },
                                shape = RoundedCornerShape(12.dp),
                                colors = ButtonDefaults.buttonColors(containerColor = LanStashTheme.palette.accent),
                                contentPadding = PaddingValues(horizontal = 24.dp, vertical = 10.dp),
                            ) {
                                Text(stringResource(R.string.action_retry))
                            }
                        }
                    }
                }

                AppUpdateStatus.AVAILABLE,
                AppUpdateStatus.DOWNLOADING,
                AppUpdateStatus.READY_TO_INSTALL,
                AppUpdateStatus.INSTALL_PERMISSION_REQUIRED -> {
                    val release = updateState.availableRelease
                    if (release != null) {
                        Surface(
                            shape = RoundedCornerShape(20.dp),
                            color = LanStashTheme.palette.surface,
                            border = BorderStroke(1.dp, LanStashTheme.palette.edge.copy(alpha = 0.7f)),
                            modifier = Modifier.fillMaxWidth(),
                        ) {
                            Column(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .padding(18.dp),
                                verticalArrangement = Arrangement.spacedBy(12.dp),
                            ) {
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    verticalAlignment = Alignment.CenterVertically,
                                    horizontalArrangement = Arrangement.spacedBy(12.dp),
                                ) {
                                    Surface(
                                        shape = RoundedCornerShape(12.dp),
                                        color = LanStashTheme.palette.accent.copy(alpha = 0.12f),
                                        modifier = Modifier.size(42.dp),
                                    ) {
                                        Box(contentAlignment = Alignment.Center) {
                                            Icon(
                                                imageVector = Icons.Outlined.SystemUpdate,
                                                contentDescription = null,
                                                tint = LanStashTheme.palette.accent,
                                                modifier = Modifier.size(22.dp),
                                            )
                                        }
                                    }
                                    Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                                        Text(
                                            text = stringResource(R.string.update_new_badge, release.versionName),
                                            style = MaterialTheme.typography.titleMedium,
                                        )
                                        if (release.apkSizeBytes > 0L) {
                                            Text(
                                                text = formatByteSize(release.apkSizeBytes),
                                                style = MaterialTheme.typography.bodySmall,
                                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                            )
                                        }
                                    }
                                }

                                if (release.releaseNotes.isNotBlank()) {
                                    HorizontalDivider(color = LanStashTheme.palette.separator)
                                    Text(
                                        text = stringResource(R.string.update_release_notes_title),
                                        style = MaterialTheme.typography.labelLarge,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    )
                                    Text(
                                        text = release.releaseNotes,
                                        style = MaterialTheme.typography.bodyMedium,
                                        color = MaterialTheme.colorScheme.onSurface,
                                    )
                                }

                                HorizontalDivider(color = LanStashTheme.palette.separator)

                                when (updateState.status) {
                                    AppUpdateStatus.DOWNLOADING -> {
                                        Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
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
                                    }

                                    AppUpdateStatus.INSTALL_PERMISSION_REQUIRED -> {
                                        LanStashStatusBanner(message = stringResource(R.string.update_install_permission_hint))
                                        Button(
                                            onClick = { AppUpdateManager.launchPendingInstall(context) },
                                            shape = RoundedCornerShape(14.dp),
                                            modifier = Modifier
                                                .fillMaxWidth()
                                                .height(48.dp),
                                        ) {
                                            Text(stringResource(R.string.update_install_now))
                                        }
                                    }

                                    AppUpdateStatus.READY_TO_INSTALL -> {
                                        Button(
                                            onClick = { AppUpdateManager.launchPendingInstall(context) },
                                            shape = RoundedCornerShape(14.dp),
                                            modifier = Modifier
                                                .fillMaxWidth()
                                                .height(48.dp),
                                        ) {
                                            Text(stringResource(R.string.update_install_now))
                                        }
                                    }

                                    else -> {
                                        Button(
                                            onClick = {
                                                val net = NetworkTransferGuard.currentTransportState(context)
                                                if (cellularWarningEnabled &&
                                                    (net == NetworkTransportState.CELLULAR || net == NetworkTransportState.WIFI_METERED)
                                                ) {
                                                    confirmCellularDownload = true
                                                } else {
                                                    AppUpdateManager.downloadAndInstall(context)
                                                }
                                            },
                                            shape = RoundedCornerShape(14.dp),
                                            modifier = Modifier
                                                .fillMaxWidth()
                                                .height(48.dp),
                                        ) {
                                            Icon(Icons.Outlined.CloudDownload, contentDescription = null, modifier = Modifier.size(18.dp))
                                            Spacer(modifier = Modifier.width(8.dp))
                                            Text(stringResource(R.string.update_download_install))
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

    if (confirmCellularDownload) {
        val apkSize = updateState.availableRelease?.apkSizeBytes ?: 0L
        AlertDialog(
            onDismissRequest = { confirmCellularDownload = false },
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
                    confirmCellularDownload = false
                    AppUpdateManager.downloadAndInstall(context)
                }) { Text(stringResource(R.string.transfer_warn_continue)) }
            },
            dismissButton = {
                TextButton(onClick = { confirmCellularDownload = false }) {
                    Text(stringResource(R.string.action_cancel))
                }
            },
        )
    }
}
