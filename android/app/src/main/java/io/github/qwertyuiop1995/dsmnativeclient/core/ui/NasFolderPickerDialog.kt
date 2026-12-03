package io.github.qwertyuiop1995.dsmnativeclient.core.ui

import android.content.Context
import android.net.Uri
import android.provider.OpenableColumns
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.ArrowUpward
import androidx.compose.material.icons.outlined.CreateNewFolder
import androidx.compose.material.icons.outlined.Dns
import androidx.compose.material.icons.outlined.Folder
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.Dialog
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashCard
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDialogTextField
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashModalDialog
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashStatusBanner
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.domain.NasProfile
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.data.FileStationRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.model.FileItem
import io.github.qwertyuiop1995.dsmnativeclient.localization.localize
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme
import kotlinx.coroutines.launch

/**
 * 通用 NAS 可视化目录选择器：
 * 直接浏览共享文件夹与子目录，支持面包屑返回与弹窗内新建文件夹；
 * 传入多台 NAS 配置时支持原地切换目标设备（含未登录设备按需登录并拉取目录，失败友好提示）。
 */
@Composable
fun NasFolderPickerDialog(
    workspace: ConnectedWorkspace,
    title: String,
    initialPath: String = "",
    stripLeadingSlash: Boolean = false,
    availableProfiles: List<NasProfile> = emptyList(),
    connectedWorkspaces: Map<String, ConnectedWorkspace> = mapOf(workspace.profile.id to workspace),
    onConnectProfile: (suspend (NasProfile) -> ConnectedWorkspace?)? = null,
    crossNasBlockedMessage: String? = null,
    confirmLabel: String? = null,
    onSelectWithWorkspace: ((ConnectedWorkspace, String) -> Unit)? = null,
    onSelect: (String) -> Unit = {},
    onDismiss: () -> Unit,
) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()

    val showDeviceSwitcher = availableProfiles.size > 1
    var selectedProfileId by remember(workspace.profile.id) { mutableStateOf(workspace.profile.id) }
    var localConnected by remember { mutableStateOf<Map<String, ConnectedWorkspace>>(emptyMap()) }
    var connectingProfileId by remember { mutableStateOf<String?>(null) }
    var unavailableProfileId by remember { mutableStateOf<String?>(null) }

    val mergedWorkspaces = remember(connectedWorkspaces, localConnected, workspace) {
        buildMap {
            put(workspace.profile.id, workspace)
            putAll(connectedWorkspaces)
            putAll(localConnected)
        }
    }
    val selectedProfile = remember(availableProfiles, selectedProfileId, workspace.profile) {
        availableProfiles.firstOrNull { it.id == selectedProfileId } ?: workspace.profile
    }
    val activeWorkspace = mergedWorkspaces[selectedProfileId]
    val isCrossNasSelected = selectedProfileId != workspace.profile.id
    val isBlockedForCrossNas = isCrossNasSelected && !crossNasBlockedMessage.isNullOrBlank()
    val repository = remember(activeWorkspace?.owner) { activeWorkspace?.let(::FileStationRepository) }

    var currentPath by remember(workspace.profile.id, initialPath) {
        mutableStateOf(normalizeNasFolderPath(initialPath, stripLeadingSlash = false))
    }
    var folders by remember { mutableStateOf<List<FileItem>>(emptyList()) }
    var loading by remember { mutableStateOf(true) }
    var errorFailure by remember { mutableStateOf<DsmFailure?>(null) }
    var showCreateFolder by remember { mutableStateOf(false) }

    fun loadFoldersFor(repo: FileStationRepository, path: String) {
        scope.launch {
            loading = true
            errorFailure = null
            try {
                folders = if (path.isEmpty()) {
                    repo.listShares().items
                } else {
                    repo.listFolder(path, fileType = "dir").items.filter { it.isDir }
                }
            } catch (error: DsmFailure) {
                errorFailure = error
            } finally {
                loading = false
            }
        }
    }

    fun tryConnectSelected(profile: NasProfile) {
        val connector = onConnectProfile
        if (connector == null) {
            unavailableProfileId = profile.id
            loading = false
            return
        }
        scope.launch {
            connectingProfileId = profile.id
            unavailableProfileId = null
            errorFailure = null
            folders = emptyList()
            val connected = connector(profile)
            if (selectedProfileId != profile.id) {
                if (connectingProfileId == profile.id) connectingProfileId = null
                return@launch
            }
            connectingProfileId = null
            if (connected != null) {
                localConnected = localConnected + (profile.id to connected)
            } else {
                unavailableProfileId = profile.id
                loading = false
            }
        }
    }

    LaunchedEffect(selectedProfileId, activeWorkspace?.owner, currentPath) {
        if (isBlockedForCrossNas) {
            loading = false
            return@LaunchedEffect
        }
        val repo = repository
        if (repo != null) {
            unavailableProfileId = null
            loadFoldersFor(repo, currentPath)
        } else if (connectingProfileId != selectedProfileId && unavailableProfileId != selectedProfileId) {
            tryConnectSelected(selectedProfile)
        }
    }

    Dialog(onDismissRequest = onDismiss) {
        Surface(
            modifier = Modifier.fillMaxWidth(),
            shape = RoundedCornerShape(20.dp),
            color = LanStashTheme.palette.surface,
            border = BorderStroke(1.dp, LanStashTheme.palette.separator),
        ) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(18.dp),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(
                        text = title,
                        style = MaterialTheme.typography.titleMedium,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                        modifier = Modifier.weight(1f),
                    )
                    if (currentPath.isNotEmpty() && repository != null && !isBlockedForCrossNas) {
                        IconButton(onClick = { showCreateFolder = true }) {
                            Icon(Icons.Outlined.CreateNewFolder, contentDescription = stringResource(R.string.files_new_folder))
                        }
                    }
                }

                // 多 NAS 目标设备切换条（已登录与未登录设备均直接可见并支持按需连接）
                if (showDeviceSwitcher) {
                    Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                        Text(
                            text = stringResource(R.string.folder_picker_target_nas),
                            style = MaterialTheme.typography.labelMedium,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                        LazyRow(
                            horizontalArrangement = Arrangement.spacedBy(8.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            items(availableProfiles, key = { it.id }) { profile ->
                                val isSelected = profile.id == selectedProfileId
                                val isOnline = mergedWorkspaces.containsKey(profile.id)
                                val isThisConnecting = connectingProfileId == profile.id
                                val isCurrentSource = profile.id == workspace.profile.id
                                Surface(
                                    shape = RoundedCornerShape(12.dp),
                                    color = if (isSelected) {
                                        LanStashTheme.palette.accent.copy(alpha = 0.14f)
                                    } else {
                                        LanStashTheme.palette.glassTint
                                    },
                                    border = BorderStroke(
                                        width = if (isSelected) 1.5.dp else 1.dp,
                                        color = if (isSelected) LanStashTheme.palette.accent else LanStashTheme.palette.edge,
                                    ),
                                    modifier = Modifier
                                        .clip(RoundedCornerShape(12.dp))
                                        .clickable {
                                            if (selectedProfileId != profile.id) {
                                                selectedProfileId = profile.id
                                                unavailableProfileId = null
                                                errorFailure = null
                                                currentPath = if (profile.id == workspace.profile.id) {
                                                    normalizeNasFolderPath(initialPath, stripLeadingSlash = false)
                                                } else {
                                                    ""
                                                }
                                            } else if (!isOnline && connectingProfileId == null) {
                                                tryConnectSelected(profile)
                                            }
                                        },
                                ) {
                                    Row(
                                        modifier = Modifier.padding(horizontal = 10.dp, vertical = 7.dp),
                                        verticalAlignment = Alignment.CenterVertically,
                                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                                    ) {
                                        if (isThisConnecting) {
                                            CircularProgressIndicator(
                                                modifier = Modifier.size(14.dp),
                                                strokeWidth = 2.dp,
                                                color = LanStashTheme.palette.accent,
                                            )
                                        } else {
                                            Icon(
                                                imageVector = Icons.Outlined.Dns,
                                                contentDescription = null,
                                                tint = if (isSelected) LanStashTheme.palette.accent else MaterialTheme.colorScheme.onSurfaceVariant,
                                                modifier = Modifier.size(15.dp),
                                            )
                                        }
                                        Text(
                                            text = profile.name,
                                            style = MaterialTheme.typography.labelLarge.copy(
                                                fontWeight = if (isSelected) FontWeight.SemiBold else FontWeight.Normal,
                                            ),
                                            color = if (isSelected) LanStashTheme.palette.accent else MaterialTheme.colorScheme.onSurface,
                                            maxLines = 1,
                                            overflow = TextOverflow.Ellipsis,
                                        )
                                        Box(
                                            modifier = Modifier
                                                .size(6.dp)
                                                .clip(CircleShape)
                                                .background(
                                                    when {
                                                        isOnline -> Color(0xFF2E9E5B)
                                                        else -> MaterialTheme.colorScheme.onSurfaceVariant.copy(alpha = 0.45f)
                                                    },
                                                ),
                                        )
                                        if (isCurrentSource) {
                                            Text(
                                                text = stringResource(R.string.folder_picker_nas_current),
                                                style = MaterialTheme.typography.labelSmall,
                                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                            )
                                        } else if (!isOnline && !isThisConnecting) {
                                            Text(
                                                text = stringResource(R.string.folder_picker_nas_offline),
                                                style = MaterialTheme.typography.labelSmall,
                                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                            )
                                        }
                                    }
                                }
                            }
                        }
                        HorizontalDivider(color = LanStashTheme.palette.separator.copy(alpha = 0.55f))
                    }
                }

                if (repository != null && !isBlockedForCrossNas) {
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .horizontalScroll(rememberScrollState()),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(4.dp),
                    ) {
                        if (currentPath.isNotEmpty()) {
                            OutlinedButton(
                                onClick = {
                                    val parent = currentPath.substringBeforeLast('/')
                                    currentPath = if (parent == currentPath) "" else parent
                                },
                                shape = RoundedCornerShape(10.dp),
                                contentPadding = PaddingValues(horizontal = 10.dp, vertical = 6.dp),
                            ) {
                                Icon(Icons.Outlined.ArrowUpward, contentDescription = null, modifier = Modifier.size(16.dp))
                                Spacer(modifier = Modifier.size(4.dp))
                                Text(stringResource(R.string.files_up))
                            }
                        }
                        val segments = currentPath.split('/').filter { it.isNotBlank() }
                        TextButton(
                            onClick = { currentPath = "" },
                            contentPadding = PaddingValues(horizontal = 8.dp, vertical = 4.dp),
                        ) {
                            Text(
                                text = stringResource(R.string.files_root),
                                color = if (segments.isEmpty()) MaterialTheme.colorScheme.onSurface else LanStashTheme.palette.accent,
                                style = if (segments.isEmpty()) MaterialTheme.typography.titleSmall else MaterialTheme.typography.labelLarge,
                            )
                        }
                        segments.forEachIndexed { idx, seg ->
                            val isCurrent = idx == segments.lastIndex
                            val target = "/" + segments.take(idx + 1).joinToString("/")
                            Text(
                                text = "›",
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                style = MaterialTheme.typography.labelLarge,
                            )
                            TextButton(
                                onClick = { currentPath = target },
                                contentPadding = PaddingValues(horizontal = 6.dp, vertical = 4.dp),
                            ) {
                                Text(
                                    text = seg,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis,
                                    color = if (isCurrent) MaterialTheme.colorScheme.onSurface else LanStashTheme.palette.accent,
                                    style = if (isCurrent) MaterialTheme.typography.titleSmall else MaterialTheme.typography.labelLarge,
                                )
                            }
                        }
                    }
                }

                when {
                    isBlockedForCrossNas -> Column(
                        modifier = Modifier
                            .fillMaxWidth()
                            .heightIn(min = 120.dp),
                        verticalArrangement = Arrangement.Center,
                    ) {
                        LanStashStatusBanner(
                            message = crossNasBlockedMessage!!,
                            isError = false,
                        )
                    }
                    connectingProfileId == selectedProfileId -> Column(
                        modifier = Modifier
                            .fillMaxWidth()
                            .heightIn(min = 132.dp),
                        verticalArrangement = Arrangement.Center,
                        horizontalAlignment = Alignment.CenterHorizontally,
                    ) {
                        CircularProgressIndicator(color = LanStashTheme.palette.accent)
                        Spacer(modifier = Modifier.height(10.dp))
                        Text(
                            text = stringResource(R.string.folder_picker_connecting_nas, selectedProfile.name),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                    unavailableProfileId == selectedProfileId -> Column(
                        modifier = Modifier
                            .fillMaxWidth()
                            .heightIn(min = 132.dp),
                        verticalArrangement = Arrangement.Center,
                    ) {
                        LanStashStatusBanner(
                            message = stringResource(R.string.folder_picker_nas_unavailable),
                            isError = true,
                            actionLabel = stringResource(R.string.action_retry),
                            onAction = { tryConnectSelected(selectedProfile) },
                        )
                    }
                    loading -> Column(
                        modifier = Modifier
                            .fillMaxWidth()
                            .heightIn(min = 120.dp),
                        verticalArrangement = Arrangement.Center,
                        horizontalAlignment = Alignment.CenterHorizontally,
                    ) {
                        CircularProgressIndicator(color = LanStashTheme.palette.accent)
                    }
                    errorFailure != null -> Column(
                        modifier = Modifier
                            .fillMaxWidth()
                            .heightIn(min = 120.dp),
                        verticalArrangement = Arrangement.Center,
                    ) {
                        val localized = errorFailure!!.localize(context)
                        LanStashStatusBanner(
                            message = if (isCrossNasSelected) {
                                stringResource(R.string.folder_picker_nas_unavailable)
                            } else {
                                localized.message
                            },
                            recovery = if (isCrossNasSelected) null else localized.recovery,
                            isError = true,
                            actionLabel = stringResource(R.string.action_retry),
                            onAction = { repository?.let { loadFoldersFor(it, currentPath) } },
                        )
                    }
                    folders.isEmpty() -> Column(
                        modifier = Modifier
                            .fillMaxWidth()
                            .heightIn(min = 96.dp),
                        verticalArrangement = Arrangement.Center,
                        horizontalAlignment = Alignment.CenterHorizontally,
                    ) {
                        Text(
                            text = stringResource(R.string.folder_picker_no_subfolders),
                            style = MaterialTheme.typography.bodyMedium,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                    else -> LazyColumn(
                        modifier = Modifier
                            .fillMaxWidth()
                            .heightIn(max = 320.dp),
                        contentPadding = PaddingValues(vertical = 4.dp),
                        verticalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        items(folders, key = { it.path }) { folder ->
                            LanStashCard(
                                modifier = Modifier.fillMaxWidth(),
                                onClick = { currentPath = folder.path },
                            ) {
                                Row(
                                    verticalAlignment = Alignment.CenterVertically,
                                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                                ) {
                                    Icon(
                                        imageVector = Icons.Outlined.Folder,
                                        contentDescription = null,
                                        tint = LanStashTheme.palette.folderIcon,
                                    )
                                    Text(
                                        text = folder.name,
                                        style = MaterialTheme.typography.titleSmall,
                                        maxLines = 1,
                                        overflow = TextOverflow.Ellipsis,
                                    )
                                }
                            }
                        }
                    }
                }

                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.End,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    TextButton(onClick = onDismiss) {
                        Text(stringResource(R.string.action_cancel))
                    }
                    Spacer(modifier = Modifier.size(8.dp))
                    Button(
                        enabled = currentPath.isNotEmpty() &&
                            activeWorkspace != null &&
                            connectingProfileId == null &&
                            unavailableProfileId != selectedProfileId &&
                            !isBlockedForCrossNas,
                        onClick = {
                            val chosenWorkspace = activeWorkspace ?: return@Button
                            val normalized = normalizeNasFolderPath(currentPath, stripLeadingSlash = stripLeadingSlash)
                            if (onSelectWithWorkspace != null) {
                                onSelectWithWorkspace(chosenWorkspace, normalized)
                            } else {
                                onSelect(normalized)
                            }
                        },
                        shape = RoundedCornerShape(10.dp),
                    ) {
                        Text(confirmLabel ?: stringResource(R.string.folder_picker_choose_here))
                    }
                }
            }
        }
    }

    if (showCreateFolder && currentPath.isNotEmpty() && repository != null) {
        var newName by remember { mutableStateOf("") }
        LanStashModalDialog(
            onDismiss = { showCreateFolder = false },
            title = stringResource(R.string.files_new_folder),
        ) {
            LanStashDialogTextField(
                value = newName,
                onValueChange = { newName = it },
                placeholder = stringResource(R.string.files_folder_name),
                leadingIcon = Icons.Outlined.CreateNewFolder,
            )
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                OutlinedButton(
                    onClick = { showCreateFolder = false },
                    shape = RoundedCornerShape(12.dp),
                    modifier = Modifier.weight(1f).height(44.dp),
                ) { Text(stringResource(R.string.action_cancel)) }
                Button(
                    enabled = newName.isNotBlank(),
                    onClick = {
                        val trimmed = newName.trim()
                        showCreateFolder = false
                        if (trimmed.isNotEmpty()) {
                            scope.launch {
                                repository.createFolder(currentPath, trimmed)
                                loadFoldersFor(repository, currentPath)
                            }
                        }
                    },
                    shape = RoundedCornerShape(12.dp),
                    modifier = Modifier.weight(1.4f).height(44.dp),
                ) { Text(stringResource(R.string.action_confirm)) }
            }
        }
    }
}

/** 规范化 NAS 目录路径：File Station 需要前导斜杠，Download Station 去掉前导斜杠。 */
internal fun normalizeNasFolderPath(rawPath: String, stripLeadingSlash: Boolean): String {
    val cleaned = rawPath.trim().replace(Regex("/{2,}"), "/").trimEnd('/')
    if (cleaned.isEmpty() || cleaned == "/") return ""
    val withLeading = if (cleaned.startsWith('/')) cleaned else "/$cleaned"
    return if (stripLeadingSlash) withLeading.trimStart('/') else withLeading
}

/** 从 SAF Uri 读取真实显示文件名，避免上传时产生 document:123 等系统内部 ID。 */
fun resolveDisplayFilename(context: Context, uri: Uri, fallback: String): String {
    val queried = runCatching {
        context.contentResolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)?.use { cursor ->
            if (cursor.moveToFirst()) cursor.getString(0) else null
        }
    }.getOrNull()
    return queried?.takeIf { it.isNotBlank() }
        ?: uri.lastPathSegment?.substringAfterLast('/')?.takeIf { it.isNotBlank() }
        ?: fallback
}
