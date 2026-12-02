package io.github.qwertyuiop1995.dsmnativeclient.core.tasks

import java.util.UUID
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update

enum class WorkspaceTaskKind {
    UPLOAD,
    DOWNLOAD,
    CROSS_NAS,
    ARCHIVE,
    PHOTO_EXPORT,
    PACKAGE_UPLOAD,
}

enum class WorkspaceTaskStatus {
    RUNNING,
    COMPLETED,
    FAILED,
    CANCELLED,
    UNVERIFIED,
}

data class WorkspaceTask(
    val id: String = UUID.randomUUID().toString(),
    val profileId: String,
    val profileName: String,
    val kind: WorkspaceTaskKind,
    val title: String,
    val detail: String,
    val completedBytes: Long = 0L,
    val totalBytes: Long? = null,
    val status: WorkspaceTaskStatus = WorkspaceTaskStatus.RUNNING,
    val createdAtMillis: Long = System.currentTimeMillis(),
) {
    val progress: Float?
        get() = totalBytes?.takeIf { it > 0 }?.let { (completedBytes.toFloat() / it.toFloat()).coerceIn(0f, 1f) }

    val isActive: Boolean
        get() = status == WorkspaceTaskStatus.RUNNING
}

/**
 * 统一任务中心状态容器：所有任务按 profileId 隔离归属，禁止跨账号混显或接管。
 */
class WorkspaceTaskCenter {
    private val _tasks = MutableStateFlow<List<WorkspaceTask>>(emptyList())
    val tasks: StateFlow<List<WorkspaceTask>> = _tasks.asStateFlow()

    private val cancelHandlers = mutableMapOf<String, () -> Unit>()

    fun register(task: WorkspaceTask, onCancel: (() -> Unit)? = null): String {
        if (onCancel != null) {
            synchronized(cancelHandlers) { cancelHandlers[task.id] = onCancel }
        }
        _tasks.update { current -> listOf(task) + current }
        return task.id
    }

    fun updateProgress(taskId: String, completedBytes: Long, totalBytes: Long?, detail: String? = null) {
        _tasks.update { list ->
            list.map { item ->
                if (item.id == taskId && item.status == WorkspaceTaskStatus.RUNNING) {
                    item.copy(
                        completedBytes = completedBytes,
                        totalBytes = totalBytes ?: item.totalBytes,
                        detail = detail ?: item.detail,
                    )
                } else {
                    item
                }
            }
        }
    }

    fun finish(taskId: String, status: WorkspaceTaskStatus, detail: String? = null) {
        synchronized(cancelHandlers) { cancelHandlers.remove(taskId) }
        _tasks.update { list ->
            list.map { item ->
                if (item.id == taskId) {
                    item.copy(
                        status = status,
                        completedBytes = if (status == WorkspaceTaskStatus.COMPLETED && item.totalBytes != null) {
                            item.totalBytes
                        } else {
                            item.completedBytes
                        },
                        detail = detail ?: item.detail,
                    )
                } else {
                    item
                }
            }
        }
    }

    fun cancel(taskId: String) {
        val handler = synchronized(cancelHandlers) { cancelHandlers.remove(taskId) }
        handler?.invoke()
        finish(taskId, WorkspaceTaskStatus.CANCELLED)
    }

    fun cancelAllForProfile(profileId: String) {
        val activeIds = _tasks.value.filter { it.profileId == profileId && it.isActive }.map { it.id }
        activeIds.forEach(::cancel)
    }

    fun clearFinished(profileId: String? = null) {
        _tasks.update { list ->
            list.filter { item ->
                item.isActive || (profileId != null && item.profileId != profileId)
            }
        }
    }
}
