package io.github.qwertyuiop1995.dsmnativeclient.feature.tasks.ui

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.background
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.outlined.ArrowBack
import androidx.compose.material.icons.outlined.Archive
import androidx.compose.material.icons.outlined.CheckBox
import androidx.compose.material.icons.outlined.Checklist
import androidx.compose.material.icons.outlined.CloudDownload
import androidx.compose.material.icons.outlined.CloudUpload
import androidx.compose.material.icons.outlined.DeleteOutline
import androidx.compose.material.icons.outlined.DeleteSweep
import androidx.compose.material.icons.outlined.ErrorOutline
import androidx.compose.material.icons.outlined.Info
import androidx.compose.material.icons.outlined.Pause
import androidx.compose.material.icons.outlined.PhotoLibrary
import androidx.compose.material.icons.outlined.PlayArrow
import androidx.compose.material.icons.outlined.Refresh
import androidx.compose.material.icons.outlined.SwapVert
import androidx.compose.material.icons.outlined.SyncAlt
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Checkbox
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Scaffold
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
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashCard
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDestructiveConfirmDialog
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashPillBadge
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashStateContainer
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.PageLoadState
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTask
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTaskCenter
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTaskKind
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTaskStatus
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.ui.formatByteSize
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme

private enum class TaskFilterTab {
    ALL,
    ACTIVE,
    PAUSED,
    COMPLETED,
    FAILED,
}

@OptIn(ExperimentalFoundationApi::class)
@Composable
fun TaskCenterScreen(
    profileId: String,
    taskCenter: WorkspaceTaskCenter,
    onBack: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val allTasks by taskCenter.tasks.collectAsState()
    val workspaceTasks = remember(allTasks, profileId) {
        allTasks.filter { it.profileId == profileId }
    }
    var selectedTab by remember { mutableStateOf(TaskFilterTab.ALL) }
    var selectionMode by remember { mutableStateOf(false) }
    var selectedIds by remember { mutableStateOf<Set<String>>(emptySet()) }
    var confirmBatchDelete by remember { mutableStateOf(false) }

    BackHandler {
        if (selectionMode) {
            selectionMode = false
            selectedIds = emptySet()
        } else {
            onBack()
        }
    }

    val activeTasks = remember(workspaceTasks) { workspaceTasks.filter { it.isActive } }
    val pausedTasks = remember(workspaceTasks) { workspaceTasks.filter { it.isPaused } }
    val completedTasks = remember(workspaceTasks) { workspaceTasks.filter { it.isCompleted } }
    val failedTasks = remember(workspaceTasks) { workspaceTasks.filter { it.isFailedLike } }

    val visibleTasks = remember(workspaceTasks, selectedTab) {
        when (selectedTab) {
            TaskFilterTab.ALL -> workspaceTasks
            TaskFilterTab.ACTIVE -> activeTasks
            TaskFilterTab.PAUSED -> pausedTasks
            TaskFilterTab.COMPLETED -> completedTasks
            TaskFilterTab.FAILED -> failedTasks
        }
    }

    val totalUploadSpeed = remember(activeTasks) {
        activeTasks.filter { it.kind == WorkspaceTaskKind.UPLOAD || it.kind == WorkspaceTaskKind.PACKAGE_UPLOAD }
            .sumOf { it.speedBytesPerSec }
    }
    val totalDownloadSpeed = remember(activeTasks) {
        activeTasks.filter { it.kind == WorkspaceTaskKind.DOWNLOAD || it.kind == WorkspaceTaskKind.PHOTO_EXPORT }
            .sumOf { it.speedBytesPerSec }
    }
    val hasPausable = activeTasks.any { it.canPause }
    val hasResumable = pausedTasks.any { it.canResume }
    val hasFinished = workspaceTasks.any { !it.isActive && !it.isPaused }

    Scaffold(
        modifier = modifier.fillMaxSize(),
        containerColor = LanStashTheme.palette.content,
        topBar = {
            Surface(color = LanStashTheme.palette.surface) {
                Column(modifier = Modifier.statusBarsPadding()) {
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(horizontal = 8.dp, vertical = 8.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        IconButton(
                            onClick = {
                                if (selectionMode) {
                                    selectionMode = false
                                    selectedIds = emptySet()
                                } else {
                                    onBack()
                                }
                            },
                        ) {
                            Icon(
                                imageVector = Icons.AutoMirrored.Outlined.ArrowBack,
                                contentDescription = stringResource(R.string.action_back),
                            )
                        }
                        Text(
                            text = if (selectionMode) {
                                stringResource(R.string.tasks_selected_count, selectedIds.size)
                            } else {
                                stringResource(R.string.nav_tasks)
                            },
                            style = MaterialTheme.typography.titleMedium,
                            modifier = Modifier.weight(1f),
                        )
                        if (workspaceTasks.isNotEmpty()) {
                            if (selectionMode) {
                                val allVisibleSelected = visibleTasks.isNotEmpty() && visibleTasks.all { it.id in selectedIds }
                                TextButton(
                                    onClick = {
                                        selectedIds = if (allVisibleSelected) {
                                            emptySet()
                                        } else {
                                            visibleTasks.map { it.id }.toSet()
                                        }
                                    },
                                ) {
                                    Text(
                                        text = if (allVisibleSelected) {
                                            stringResource(R.string.action_deselect_all)
                                        } else {
                                            stringResource(R.string.action_select_all)
                                        },
                                    )
                                }
                            } else {
                                IconButton(
                                    onClick = {
                                        selectionMode = true
                                        selectedIds = emptySet()
                                    },
                                ) {
                                    Icon(
                                        imageVector = Icons.Outlined.Checklist,
                                        contentDescription = stringResource(R.string.tasks_batch_manage),
                                    )
                                }
                                if (hasFinished) {
                                    IconButton(onClick = { taskCenter.clearFinished(profileId) }) {
                                        Icon(
                                            imageVector = Icons.Outlined.DeleteSweep,
                                            contentDescription = stringResource(R.string.tasks_clear_finished),
                                        )
                                    }
                                }
                            }
                        }
                    }
                    HorizontalDivider(color = LanStashTheme.palette.separator)
                }
            }
        },
        bottomBar = {
            if (selectionMode) {
                Surface(
                    color = LanStashTheme.palette.surface,
                    tonalElevation = 3.dp,
                ) {
                    Column(modifier = Modifier.navigationBarsPadding()) {
                        HorizontalDivider(color = LanStashTheme.palette.separator)
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(horizontal = 16.dp, vertical = 10.dp),
                            horizontalArrangement = Arrangement.spacedBy(10.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            OutlinedButton(
                                onClick = {
                                    selectionMode = false
                                    selectedIds = emptySet()
                                },
                                modifier = Modifier.weight(1f),
                                shape = RoundedCornerShape(10.dp),
                            ) {
                                Text(stringResource(R.string.action_cancel))
                            }
                            Button(
                                enabled = selectedIds.isNotEmpty(),
                                onClick = { confirmBatchDelete = true },
                                colors = ButtonDefaults.buttonColors(
                                    containerColor = MaterialTheme.colorScheme.error,
                                    contentColor = MaterialTheme.colorScheme.onError,
                                ),
                                modifier = Modifier.weight(1f),
                                shape = RoundedCornerShape(10.dp),
                            ) {
                                Icon(Icons.Outlined.DeleteOutline, contentDescription = null, modifier = Modifier.size(18.dp))
                                Spacer(modifier = Modifier.size(6.dp))
                                Text(stringResource(R.string.tasks_batch_delete, selectedIds.size))
                            }
                        }
                    }
                }
            }
        },
    ) { innerPadding ->
        Column(
            modifier = Modifier
                .fillMaxSize()
                .padding(innerPadding),
        ) {
            if (activeTasks.isNotEmpty() || pausedTasks.isNotEmpty()) {
                // 汇总速度与全局控制栏
                LanStashCard(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 16.dp, vertical = 10.dp),
                    contentPadding = PaddingValues(horizontal = 14.dp, vertical = 12.dp),
                ) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.SpaceBetween,
                    ) {
                        Column(
                            modifier = Modifier.weight(1f),
                            verticalArrangement = Arrangement.spacedBy(3.dp),
                        ) {
                            Text(
                                text = stringResource(R.string.tasks_summary_active, activeTasks.size, pausedTasks.size),
                                style = MaterialTheme.typography.titleSmall,
                            )
                            val speedSummary = buildList {
                                if (totalUploadSpeed > 0L) add("↑ ${formatByteSize(totalUploadSpeed)}/s")
                                if (totalDownloadSpeed > 0L) add("↓ ${formatByteSize(totalDownloadSpeed)}/s")
                            }.joinToString(" · ")
                            Text(
                                text = speedSummary.ifBlank { stringResource(R.string.tasks_keep_alive_hint) },
                                style = MaterialTheme.typography.bodySmall,
                                color = if (speedSummary.isNotBlank()) {
                                    LanStashTheme.palette.accent
                                } else {
                                    MaterialTheme.colorScheme.onSurfaceVariant
                                },
                            )
                        }
                        Row(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                            if (hasPausable) {
                                OutlinedButton(
                                    onClick = { taskCenter.pauseAll(profileId) },
                                    contentPadding = PaddingValues(horizontal = 10.dp, vertical = 6.dp),
                                    shape = RoundedCornerShape(10.dp),
                                ) {
                                    Icon(Icons.Outlined.Pause, contentDescription = null, modifier = Modifier.size(16.dp))
                                    Spacer(modifier = Modifier.size(4.dp))
                                    Text(stringResource(R.string.tasks_pause_all), style = MaterialTheme.typography.labelMedium)
                                }
                            }
                            if (hasResumable) {
                                Button(
                                    onClick = { taskCenter.resumeAll(profileId) },
                                    contentPadding = PaddingValues(horizontal = 10.dp, vertical = 6.dp),
                                    shape = RoundedCornerShape(10.dp),
                                ) {
                                    Icon(Icons.Outlined.PlayArrow, contentDescription = null, modifier = Modifier.size(16.dp))
                                    Spacer(modifier = Modifier.size(4.dp))
                                    Text(stringResource(R.string.tasks_resume_all), style = MaterialTheme.typography.labelMedium)
                                }
                            }
                        }
                    }
                }
            }

            // 任务分类筛选标签（始终显示，方便直接切换查看各状态任务）
            LazyRow(
                modifier = Modifier.fillMaxWidth(),
                contentPadding = PaddingValues(horizontal = 16.dp, vertical = 8.dp),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                val tabs = listOf(
                    TaskFilterTab.ALL to workspaceTasks.size,
                    TaskFilterTab.ACTIVE to activeTasks.size,
                    TaskFilterTab.PAUSED to pausedTasks.size,
                    TaskFilterTab.COMPLETED to completedTasks.size,
                    TaskFilterTab.FAILED to failedTasks.size,
                )
                items(tabs, key = { it.first.name }) { (tab, count) ->
                    FilterChip(
                        selected = selectedTab == tab,
                        onClick = { selectedTab = tab },
                        label = {
                            Text(
                                text = if (count > 0) "${taskFilterLabel(tab)} ($count)" else taskFilterLabel(tab),
                            )
                        },
                    )
                }
            }

            LanStashStateContainer(
                state = if (visibleTasks.isEmpty()) PageLoadState.EMPTY else PageLoadState.CONTENT,
                modifier = Modifier.weight(1f),
                emptyIcon = Icons.Outlined.SwapVert,
                emptyTitle = if (workspaceTasks.isEmpty()) {
                    stringResource(R.string.tasks_empty)
                } else {
                    stringResource(R.string.tasks_filter_empty)
                },
                emptyDescription = if (workspaceTasks.isEmpty()) {
                    stringResource(R.string.tasks_empty_desc)
                } else {
                    ""
                },
            ) {
                LazyColumn(
                    contentPadding = PaddingValues(horizontal = 16.dp, vertical = 10.dp),
                    verticalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    items(visibleTasks, key = { it.id }) { task ->
                        val isSelected = task.id in selectedIds
                        TaskItemCard(
                            task = task,
                            selectionMode = selectionMode,
                            selected = isSelected,
                            onToggleSelect = {
                                selectedIds = if (isSelected) selectedIds - task.id else selectedIds + task.id
                            },
                            onEnterSelection = {
                                selectionMode = true
                                selectedIds = selectedIds + task.id
                            },
                            onPause = { taskCenter.pause(task.id) },
                            onResume = { taskCenter.resume(task.id) },
                            onRetry = { taskCenter.retry(task.id) },
                            onDelete = { taskCenter.delete(task.id) },
                        )
                    }
                }
            }
        }
    }

    if (confirmBatchDelete) {
        LanStashDestructiveConfirmDialog(
            title = stringResource(R.string.tasks_batch_delete_title),
            message = stringResource(R.string.tasks_batch_delete_confirm, selectedIds.size),
            confirmLabel = stringResource(R.string.action_delete),
            onConfirm = {
                taskCenter.deleteMany(selectedIds)
                selectedIds = emptySet()
                selectionMode = false
                confirmBatchDelete = false
            },
            onDismiss = { confirmBatchDelete = false },
        )
    }
}

@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun TaskItemCard(
    task: WorkspaceTask,
    selectionMode: Boolean,
    selected: Boolean,
    onToggleSelect: () -> Unit,
    onEnterSelection: () -> Unit,
    onPause: () -> Unit,
    onResume: () -> Unit,
    onRetry: () -> Unit,
    onDelete: () -> Unit,
) {
    val (statusColor, statusBg) = when (task.status) {
        WorkspaceTaskStatus.RUNNING -> LanStashTheme.palette.accent to LanStashTheme.palette.accent.copy(alpha = 0.14f)
        WorkspaceTaskStatus.QUEUED -> LanStashTheme.palette.accent to LanStashTheme.palette.glassTint
        WorkspaceTaskStatus.PAUSED -> Color(0xFFB4690E) to Color(0xFFB4690E).copy(alpha = 0.14f)
        WorkspaceTaskStatus.COMPLETED -> Color(0xFF1F8B4C) to Color(0xFF1F8B4C).copy(alpha = 0.14f)
        WorkspaceTaskStatus.FAILED,
        WorkspaceTaskStatus.UNVERIFIED,
        WorkspaceTaskStatus.CANCELLED -> MaterialTheme.colorScheme.error to MaterialTheme.colorScheme.error.copy(alpha = 0.12f)
    }

    LanStashCard(
        selected = selected,
        contentPadding = PaddingValues(14.dp),
        modifier = Modifier
            .fillMaxWidth()
            .combinedClickable(
                onClick = { if (selectionMode) onToggleSelect() },
                onLongClick = onEnterSelection,
            ),
    ) {
        Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                if (selectionMode) {
                    Checkbox(
                        checked = selected,
                        onCheckedChange = { onToggleSelect() },
                    )
                } else {
                    Box(
                        modifier = Modifier
                            .size(38.dp)
                            .clip(CircleShape)
                            .background(statusBg),
                        contentAlignment = Alignment.Center,
                    ) {
                        Icon(
                            imageVector = taskKindIcon(task.kind),
                            contentDescription = null,
                            tint = statusColor,
                            modifier = Modifier.size(20.dp),
                        )
                    }
                }
                Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(3.dp)) {
                    Row(
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        Text(
                            text = task.title,
                            style = MaterialTheme.typography.titleSmall,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                            modifier = Modifier.weight(1f, fill = false),
                        )
                        LanStashPillBadge(
                            label = taskStatusLabel(task.status),
                            color = statusBg,
                            textColor = statusColor,
                        )
                    }
                    Text(
                        text = "${taskKindLabel(task.kind)} · ${task.detail}",
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                }
                if (!selectionMode) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        if (task.canPause) {
                            IconButton(onClick = onPause) {
                                Icon(
                                    imageVector = Icons.Outlined.Pause,
                                    contentDescription = stringResource(R.string.action_pause),
                                    tint = LanStashTheme.palette.accent,
                                )
                            }
                        } else if (task.canResume) {
                            IconButton(onClick = onResume) {
                                Icon(
                                    imageVector = Icons.Outlined.PlayArrow,
                                    contentDescription = stringResource(R.string.action_resume),
                                    tint = LanStashTheme.palette.accent,
                                )
                            }
                        } else if (task.canRetry) {
                            IconButton(onClick = onRetry) {
                                Icon(
                                    imageVector = Icons.Outlined.Refresh,
                                    contentDescription = stringResource(R.string.action_retry),
                                    tint = LanStashTheme.palette.accent,
                                )
                            }
                        }
                        IconButton(onClick = onDelete) {
                            Icon(
                                imageVector = Icons.Outlined.DeleteOutline,
                                contentDescription = stringResource(R.string.action_delete),
                                tint = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                    }
                }
            }

            // 进度条与传输速度 / 大小统计
            val total = task.totalBytes?.takeIf { it > 0L }
            val pct = task.progress?.let { (it * 100f).toInt().coerceIn(0, 100) }
            if (task.isActive || task.isPaused || (task.isCompleted && total != null)) {
                val barProgress = when {
                    task.isCompleted -> 1f
                    task.progress != null -> task.progress!!
                    else -> null
                }
                if (barProgress != null) {
                    LinearProgressIndicator(
                        progress = { barProgress },
                        modifier = Modifier
                            .fillMaxWidth()
                            .height(5.dp)
                            .clip(RoundedCornerShape(4.dp)),
                        color = statusColor,
                    )
                } else if (task.isActive) {
                    LinearProgressIndicator(
                        modifier = Modifier
                            .fillMaxWidth()
                            .height(5.dp)
                            .clip(RoundedCornerShape(4.dp)),
                        color = statusColor,
                    )
                }
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    val sizeText = when {
                        total != null -> "${formatByteSize(task.completedBytes)} / ${formatByteSize(total)}"
                        task.completedBytes > 0L -> formatByteSize(task.completedBytes)
                        else -> ""
                    }
                    Text(
                        text = buildString {
                            append(sizeText)
                            if (pct != null && !task.isCompleted) {
                                if (isNotEmpty()) append(" · ")
                                append("$pct%")
                            }
                        },
                        style = MaterialTheme.typography.labelSmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                    if (task.isRunning && task.speedBytesPerSec > 0L) {
                        val etaText = if (total != null && total > task.completedBytes) {
                            val sec = ((total - task.completedBytes) / task.speedBytesPerSec).coerceAtLeast(1L)
                            " · ${formatRemainingSeconds(sec)}"
                        } else {
                            ""
                        }
                        Text(
                            text = "${formatByteSize(task.speedBytesPerSec)}/s$etaText",
                            style = MaterialTheme.typography.labelSmall,
                            color = LanStashTheme.palette.accent,
                        )
                    }
                }
            }

            val errText = task.errorMessage
            if (task.isPaused && !errText.isNullOrBlank()) {
                Surface(
                    shape = RoundedCornerShape(8.dp),
                    color = LanStashTheme.palette.accent.copy(alpha = 0.10f),
                ) {
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(horizontal = 10.dp, vertical = 6.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        Icon(
                            imageVector = Icons.Outlined.Info,
                            contentDescription = null,
                            tint = LanStashTheme.palette.accent,
                            modifier = Modifier.size(16.dp),
                        )
                        Text(
                            text = errText,
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                }
            } else if (task.isFailedLike && !errText.isNullOrBlank()) {
                Surface(
                    shape = RoundedCornerShape(8.dp),
                    color = MaterialTheme.colorScheme.error.copy(alpha = 0.08f),
                ) {
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(horizontal = 10.dp, vertical = 6.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        Icon(
                            imageVector = Icons.Outlined.ErrorOutline,
                            contentDescription = null,
                            tint = MaterialTheme.colorScheme.error,
                            modifier = Modifier.size(16.dp),
                        )
                        Text(
                            text = errText,
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.error,
                        )
                    }
                }
            }
        }
    }
}

@Composable
private fun formatRemainingSeconds(seconds: Long): String = when {
    seconds < 60L -> stringResource(R.string.tasks_eta_seconds, seconds.toInt())
    seconds < 3600L -> stringResource(R.string.tasks_eta_minutes, (seconds / 60L).toInt())
    else -> stringResource(R.string.tasks_eta_hours, (seconds / 3600L).toInt())
}

private fun taskKindIcon(kind: WorkspaceTaskKind): ImageVector = when (kind) {
    WorkspaceTaskKind.UPLOAD,
    WorkspaceTaskKind.PACKAGE_UPLOAD -> Icons.Outlined.CloudUpload
    WorkspaceTaskKind.DOWNLOAD -> Icons.Outlined.CloudDownload
    WorkspaceTaskKind.CROSS_NAS -> Icons.Outlined.SyncAlt
    WorkspaceTaskKind.ARCHIVE -> Icons.Outlined.Archive
    WorkspaceTaskKind.PHOTO_EXPORT -> Icons.Outlined.PhotoLibrary
}

@Composable
private fun taskKindLabel(kind: WorkspaceTaskKind): String = when (kind) {
    WorkspaceTaskKind.UPLOAD -> stringResource(R.string.task_kind_upload)
    WorkspaceTaskKind.DOWNLOAD -> stringResource(R.string.task_kind_download)
    WorkspaceTaskKind.CROSS_NAS -> stringResource(R.string.task_kind_cross_nas)
    WorkspaceTaskKind.ARCHIVE -> stringResource(R.string.task_kind_archive)
    WorkspaceTaskKind.PHOTO_EXPORT -> stringResource(R.string.task_kind_photo_export)
    WorkspaceTaskKind.PACKAGE_UPLOAD -> stringResource(R.string.task_kind_package_upload)
}

@Composable
private fun taskFilterLabel(tab: TaskFilterTab): String = when (tab) {
    TaskFilterTab.ALL -> stringResource(R.string.tasks_filter_all)
    TaskFilterTab.ACTIVE -> stringResource(R.string.tasks_filter_active)
    TaskFilterTab.PAUSED -> stringResource(R.string.tasks_filter_paused)
    TaskFilterTab.COMPLETED -> stringResource(R.string.tasks_filter_completed)
    TaskFilterTab.FAILED -> stringResource(R.string.tasks_filter_failed)
}

@Composable
private fun taskStatusLabel(status: WorkspaceTaskStatus): String = when (status) {
    WorkspaceTaskStatus.QUEUED -> stringResource(R.string.task_status_queued)
    WorkspaceTaskStatus.RUNNING -> stringResource(R.string.task_status_running)
    WorkspaceTaskStatus.PAUSED -> stringResource(R.string.task_status_paused)
    WorkspaceTaskStatus.COMPLETED -> stringResource(R.string.task_status_completed)
    WorkspaceTaskStatus.FAILED -> stringResource(R.string.task_status_failed)
    WorkspaceTaskStatus.CANCELLED -> stringResource(R.string.task_status_cancelled)
    WorkspaceTaskStatus.UNVERIFIED -> stringResource(R.string.task_status_unverified)
}
