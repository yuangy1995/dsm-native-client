package io.github.qwertyuiop1995.dsmnativeclient.core.tasks

import java.io.File
import java.util.UUID
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.serialization.Serializable
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

enum class WorkspaceTaskKind {
    UPLOAD,
    DOWNLOAD,
    CROSS_NAS,
    ARCHIVE,
    PHOTO_EXPORT,
    PACKAGE_UPLOAD,
}

enum class WorkspaceTaskStatus {
    QUEUED,
    RUNNING,
    PAUSED,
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
    val speedBytesPerSec: Long = 0L,
    val status: WorkspaceTaskStatus = WorkspaceTaskStatus.RUNNING,
    val errorMessage: String? = null,
    val createdAtMillis: Long = System.currentTimeMillis(),
    val updatedAtMillis: Long = createdAtMillis,
    val remotePaths: List<String> = emptyList(),
    val destinationFolder: String? = null,
    val localStagingPath: String? = null,
    val destinationUriString: String? = null,
    val contentType: String? = null,
    val overwrite: Boolean = false,
    val targetProfileId: String? = null,
    val targetProfileName: String? = null,
) {
    val progress: Float?
        get() = totalBytes?.takeIf { it > 0 }?.let { (completedBytes.toFloat() / it.toFloat()).coerceIn(0f, 1f) }

    val isActive: Boolean
        get() = status == WorkspaceTaskStatus.RUNNING || status == WorkspaceTaskStatus.QUEUED

    val isRunning: Boolean
        get() = status == WorkspaceTaskStatus.RUNNING

    val isPaused: Boolean
        get() = status == WorkspaceTaskStatus.PAUSED

    val isCompleted: Boolean
        get() = status == WorkspaceTaskStatus.COMPLETED

    val isFailedLike: Boolean
        get() = status == WorkspaceTaskStatus.FAILED ||
            status == WorkspaceTaskStatus.UNVERIFIED ||
            status == WorkspaceTaskStatus.CANCELLED

    val canPause: Boolean
        get() = isActive && isManagedTransfer

    val canResume: Boolean
        get() = status == WorkspaceTaskStatus.PAUSED && isManagedTransfer

    val canRetry: Boolean
        get() = isFailedLike && isManagedTransfer

    val isManagedTransfer: Boolean
        get() = when (kind) {
            WorkspaceTaskKind.UPLOAD -> !destinationFolder.isNullOrBlank() && !localStagingPath.isNullOrBlank()
            WorkspaceTaskKind.DOWNLOAD -> remotePaths.isNotEmpty() && !localStagingPath.isNullOrBlank()
            WorkspaceTaskKind.CROSS_NAS ->
                !targetProfileId.isNullOrBlank() &&
                    remotePaths.isNotEmpty() &&
                    !destinationFolder.isNullOrBlank() &&
                    !localStagingPath.isNullOrBlank()
            else -> false
        }
}

interface TaskActionDelegate {
    fun onPauseTask(taskId: String)
    fun onResumeTask(taskId: String)
    fun onRetryTask(taskId: String)
    fun onDeleteTask(taskId: String)
    fun onActiveTasksChanged(activeTasks: List<WorkspaceTask>)
}

@Serializable
private data class PersistedTransferTask(
    val id: String,
    val profileId: String,
    val profileName: String,
    val kind: String,
    val title: String,
    val detail: String,
    val completedBytes: Long = 0L,
    val totalBytes: Long? = null,
    val status: String,
    val errorMessage: String? = null,
    val createdAtMillis: Long = 0L,
    val updatedAtMillis: Long = 0L,
    val remotePaths: List<String> = emptyList(),
    val destinationFolder: String? = null,
    val localStagingPath: String? = null,
    val destinationUriString: String? = null,
    val contentType: String? = null,
    val overwrite: Boolean = false,
    val targetProfileId: String? = null,
    val targetProfileName: String? = null,
)

private data class SpeedSample(
    var lastBytes: Long,
    var lastTimeMillis: Long,
    var smoothedBytesPerSec: Long = 0L,
)

/**
 * 统一任务中心状态容器：所有任务按 profileId 隔离归属，禁止跨账号混显或接管。
 * 支持实时速度统计、暂停/继续/重试/批量删除，以及进程重启后的任务队列持久化。
 */
class WorkspaceTaskCenter(
    private val storageFile: File? = null,
) {
    private val json = Json { ignoreUnknownKeys = true }
    private val persistLock = Any()
    private val speedSamples = mutableMapOf<String, SpeedSample>()
    private val cancelHandlers = mutableMapOf<String, () -> Unit>()

    @Volatile
    private var delegate: TaskActionDelegate? = null

    private val _tasks = MutableStateFlow(loadPersistedTasks())
    val tasks: StateFlow<List<WorkspaceTask>> = _tasks.asStateFlow()

    fun attachDelegate(actionDelegate: TaskActionDelegate?) {
        delegate = actionDelegate
        notifyActiveChanged()
    }

    fun taskById(taskId: String): WorkspaceTask? = _tasks.value.firstOrNull { it.id == taskId }

    fun register(task: WorkspaceTask, onCancel: (() -> Unit)? = null): String {
        if (onCancel != null) {
            synchronized(cancelHandlers) { cancelHandlers[task.id] = onCancel }
        }
        synchronized(speedSamples) {
            speedSamples[task.id] = SpeedSample(task.completedBytes, System.currentTimeMillis(), 0L)
        }
        _tasks.update { current -> listOf(task) + current.filterNot { it.id == task.id } }
        persistNow()
        notifyActiveChanged()
        return task.id
    }

    fun markRunning(taskId: String, detail: String? = null) {
        val now = System.currentTimeMillis()
        val currentBytes = taskById(taskId)?.completedBytes ?: 0L
        synchronized(speedSamples) {
            speedSamples[taskId] = SpeedSample(currentBytes, now, 0L)
        }
        _tasks.update { list ->
            list.map { item ->
                if (item.id == taskId) {
                    item.copy(
                        status = WorkspaceTaskStatus.RUNNING,
                        speedBytesPerSec = 0L,
                        errorMessage = null,
                        detail = detail ?: item.detail,
                        updatedAtMillis = now,
                    )
                } else {
                    item
                }
            }
        }
        persistNow()
        notifyActiveChanged()
    }

    fun markQueued(taskId: String, clearError: Boolean = true) {
        val now = System.currentTimeMillis()
        synchronized(speedSamples) { speedSamples.remove(taskId) }
        _tasks.update { list ->
            list.map { item ->
                if (item.id == taskId) {
                    item.copy(
                        status = WorkspaceTaskStatus.QUEUED,
                        speedBytesPerSec = 0L,
                        errorMessage = if (clearError) null else item.errorMessage,
                        updatedAtMillis = now,
                    )
                } else {
                    item
                }
            }
        }
        persistNow()
        notifyActiveChanged()
    }

    fun markPaused(taskId: String, completedBytes: Long? = null, pauseReason: String? = null) {
        val now = System.currentTimeMillis()
        synchronized(speedSamples) { speedSamples.remove(taskId) }
        _tasks.update { list ->
            list.map { item ->
                if (item.id == taskId) {
                    item.copy(
                        status = WorkspaceTaskStatus.PAUSED,
                        completedBytes = completedBytes ?: item.completedBytes,
                        speedBytesPerSec = 0L,
                        errorMessage = pauseReason,
                        updatedAtMillis = now,
                    )
                } else {
                    item
                }
            }
        }
        persistNow()
        notifyActiveChanged()
    }

    fun updateProgress(taskId: String, completedBytes: Long, totalBytes: Long?, detail: String? = null) {
        val now = System.currentTimeMillis()
        val speed = synchronized(speedSamples) {
            val sample = speedSamples.getOrPut(taskId) { SpeedSample(completedBytes, now, 0L) }
            val dt = now - sample.lastTimeMillis
            val dBytes = (completedBytes - sample.lastBytes).coerceAtLeast(0L)
            if (dt >= 250L) {
                val instant = (dBytes * 1000L) / dt
                sample.smoothedBytesPerSec = if (sample.smoothedBytesPerSec == 0L) {
                    instant
                } else {
                    (sample.smoothedBytesPerSec * 6L + instant * 4L) / 10L
                }
                sample.lastBytes = completedBytes
                sample.lastTimeMillis = now
            }
            sample.smoothedBytesPerSec
        }
        var shouldPersist = false
        _tasks.update { list ->
            list.map { item ->
                if (item.id == taskId && item.status == WorkspaceTaskStatus.RUNNING) {
                    if (now - item.updatedAtMillis >= 1500L) shouldPersist = true
                    item.copy(
                        completedBytes = completedBytes,
                        totalBytes = totalBytes ?: item.totalBytes,
                        speedBytesPerSec = speed,
                        detail = detail ?: item.detail,
                        updatedAtMillis = if (shouldPersist) now else item.updatedAtMillis,
                    )
                } else {
                    item
                }
            }
        }
        if (shouldPersist) persistNow()
        notifyActiveChanged()
    }

    fun finish(
        taskId: String,
        status: WorkspaceTaskStatus,
        detail: String? = null,
        errorMessage: String? = null,
        completedBytes: Long? = null,
        clearStagingPath: Boolean = false,
    ) {
        synchronized(cancelHandlers) { cancelHandlers.remove(taskId) }
        synchronized(speedSamples) { speedSamples.remove(taskId) }
        val now = System.currentTimeMillis()
        _tasks.update { list ->
            list.map { item ->
                if (item.id == taskId) {
                    item.copy(
                        status = status,
                        completedBytes = when {
                            completedBytes != null -> completedBytes
                            status == WorkspaceTaskStatus.COMPLETED && item.totalBytes != null -> item.totalBytes
                            else -> item.completedBytes
                        },
                        speedBytesPerSec = 0L,
                        detail = detail ?: item.detail,
                        errorMessage = if (status == WorkspaceTaskStatus.COMPLETED) null else (errorMessage ?: item.errorMessage),
                        localStagingPath = if (clearStagingPath) null else item.localStagingPath,
                        updatedAtMillis = now,
                    )
                } else {
                    item
                }
            }
        }
        persistNow()
        notifyActiveChanged()
    }

    fun pause(taskId: String) {
        val task = taskById(taskId) ?: return
        if (!task.isActive) return
        val activeDelegate = delegate
        if (activeDelegate != null && task.isManagedTransfer) {
            activeDelegate.onPauseTask(taskId)
        } else {
            cancel(taskId)
        }
    }

    fun resume(taskId: String) {
        val task = taskById(taskId) ?: return
        if (!task.canResume) return
        delegate?.onResumeTask(taskId)
    }

    fun retry(taskId: String) {
        val task = taskById(taskId) ?: return
        if (!task.canRetry) return
        delegate?.onRetryTask(taskId)
    }

    fun pauseAll(profileId: String) {
        _tasks.value
            .filter { it.profileId == profileId && it.canPause }
            .forEach { pause(it.id) }
    }

    fun resumeAll(profileId: String) {
        _tasks.value
            .filter { it.profileId == profileId && it.canResume }
            .forEach { resume(it.id) }
    }

    fun cancel(taskId: String) {
        val handler = synchronized(cancelHandlers) { cancelHandlers.remove(taskId) }
        handler?.invoke()
        val task = taskById(taskId)
        if (task?.isManagedTransfer == true && delegate != null) {
            delegate?.onPauseTask(taskId)
            finish(taskId, WorkspaceTaskStatus.CANCELLED)
        } else {
            finish(taskId, WorkspaceTaskStatus.CANCELLED)
        }
    }

    fun delete(taskId: String) {
        deleteMany(setOf(taskId))
    }

    fun deleteMany(taskIds: Set<String>) {
        if (taskIds.isEmpty()) return
        val targets = _tasks.value.filter { it.id in taskIds }
        targets.forEach { task ->
            val handler = synchronized(cancelHandlers) { cancelHandlers.remove(task.id) }
            handler?.invoke()
            synchronized(speedSamples) { speedSamples.remove(task.id) }
            delegate?.onDeleteTask(task.id)
            task.localStagingPath?.let { path -> runCatching { File(path).delete() } }
        }
        _tasks.update { list -> list.filterNot { it.id in taskIds } }
        persistNow()
        notifyActiveChanged()
    }

    fun cancelAllForProfile(profileId: String) {
        val activeIds = _tasks.value.filter { it.profileId == profileId && it.isActive }.map { it.id }
        activeIds.forEach(::cancel)
    }

    fun clearFinished(profileId: String? = null) {
        val toRemove = _tasks.value
            .filter { item -> !item.isActive && !item.isPaused && (profileId == null || item.profileId == profileId) }
            .map { it.id }
            .toSet()
        deleteMany(toRemove)
    }

    private fun notifyActiveChanged() {
        val active = _tasks.value.filter { it.isActive }
        delegate?.onActiveTasksChanged(active)
    }

    private fun loadPersistedTasks(): List<WorkspaceTask> {
        val file = storageFile ?: return emptyList()
        if (!file.exists()) return emptyList()
        return runCatching {
            val raw = file.readText(Charsets.UTF_8)
            val saved = json.decodeFromString<List<PersistedTransferTask>>(raw)
            saved.mapNotNull { item ->
                val kind = runCatching { WorkspaceTaskKind.valueOf(item.kind) }.getOrNull() ?: return@mapNotNull null
                val rawStatus = runCatching { WorkspaceTaskStatus.valueOf(item.status) }.getOrNull() ?: return@mapNotNull null
                // 若进程被强杀前任务处于 RUNNING/QUEUED，启动后自动置为 QUEUED 等待连接后恢复断点续传。
                val stagingExists = item.localStagingPath?.let { File(it).exists() } == true
                val hasManagedCrossNasMeta = kind == WorkspaceTaskKind.CROSS_NAS &&
                    !item.targetProfileId.isNullOrBlank() &&
                    item.remotePaths.isNotEmpty() &&
                    !item.destinationFolder.isNullOrBlank() &&
                    !item.localStagingPath.isNullOrBlank()
                val restoredStatus = when {
                    rawStatus == WorkspaceTaskStatus.RUNNING || rawStatus == WorkspaceTaskStatus.QUEUED -> {
                        if (kind == WorkspaceTaskKind.UPLOAD && !stagingExists) {
                            WorkspaceTaskStatus.FAILED
                        } else if (kind == WorkspaceTaskKind.UPLOAD ||
                            kind == WorkspaceTaskKind.DOWNLOAD ||
                            hasManagedCrossNasMeta
                        ) {
                            WorkspaceTaskStatus.QUEUED
                        } else {
                            WorkspaceTaskStatus.FAILED
                        }
                    }
                    else -> rawStatus
                }
                val restoredCompleted = when {
                    kind == WorkspaceTaskKind.DOWNLOAD && stagingExists && restoredStatus != WorkspaceTaskStatus.COMPLETED ->
                        File(item.localStagingPath!!).length()
                    kind == WorkspaceTaskKind.CROSS_NAS && stagingExists && restoredStatus != WorkspaceTaskStatus.COMPLETED -> {
                        val halfStaged = File(item.localStagingPath!!).length() / 2L
                        val halfTotal = item.totalBytes?.takeIf { it > 0L }?.let { it / 2L }
                        if (halfTotal != null) minOf(halfStaged, halfTotal) else halfStaged
                    }
                    else -> item.completedBytes
                }
                WorkspaceTask(
                    id = item.id,
                    profileId = item.profileId,
                    profileName = item.profileName,
                    kind = kind,
                    title = item.title,
                    detail = item.detail,
                    completedBytes = restoredCompleted,
                    totalBytes = item.totalBytes,
                    speedBytesPerSec = 0L,
                    status = restoredStatus,
                    errorMessage = item.errorMessage,
                    createdAtMillis = item.createdAtMillis,
                    updatedAtMillis = item.updatedAtMillis,
                    remotePaths = item.remotePaths,
                    destinationFolder = item.destinationFolder,
                    localStagingPath = item.localStagingPath,
                    destinationUriString = item.destinationUriString,
                    contentType = item.contentType,
                    overwrite = item.overwrite,
                    targetProfileId = item.targetProfileId,
                    targetProfileName = item.targetProfileName,
                )
            }
        }.getOrDefault(emptyList())
    }

    private fun persistNow() {
        val file = storageFile ?: return
        val snapshot = _tasks.value.take(MAX_PERSISTED_TASKS).map { task ->
            PersistedTransferTask(
                id = task.id,
                profileId = task.profileId,
                profileName = task.profileName,
                kind = task.kind.name,
                title = task.title,
                detail = task.detail,
                completedBytes = task.completedBytes,
                totalBytes = task.totalBytes,
                status = task.status.name,
                errorMessage = task.errorMessage,
                createdAtMillis = task.createdAtMillis,
                updatedAtMillis = task.updatedAtMillis,
                remotePaths = task.remotePaths,
                destinationFolder = task.destinationFolder,
                localStagingPath = task.localStagingPath,
                destinationUriString = task.destinationUriString,
                contentType = task.contentType,
                overwrite = task.overwrite,
                targetProfileId = task.targetProfileId,
                targetProfileName = task.targetProfileName,
            )
        }
        synchronized(persistLock) {
            runCatching {
                file.parentFile?.mkdirs()
                val tmp = File(file.parentFile, "${file.name}.tmp")
                tmp.writeText(json.encodeToString(snapshot), Charsets.UTF_8)
                if (!tmp.renameTo(file)) {
                    file.writeText(tmp.readText(Charsets.UTF_8), Charsets.UTF_8)
                    tmp.delete()
                }
            }
        }
    }

    private companion object {
        const val MAX_PERSISTED_TASKS = 200
    }
}
