package io.github.qwertyuiop1995.dsmnativeclient.core.tasks

import android.content.ContentValues
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.provider.MediaStore
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.model.ConnectionRoute
import io.github.qwertyuiop1995.dsmnativeclient.core.model.MutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.network.NetworkTransferGuard
import io.github.qwertyuiop1995.dsmnativeclient.core.network.NetworkTransportState
import io.github.qwertyuiop1995.dsmnativeclient.core.notifications.AppNotificationCenter
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.core.ui.resolveDisplayFilename
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmErrorKind
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.data.FileStationRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.model.FileItem
import io.github.qwertyuiop1995.dsmnativeclient.localization.localize
import java.io.File
import java.io.FileOutputStream
import java.util.UUID
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.atomic.AtomicBoolean
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import kotlinx.coroutines.withContext

/**
 * 统一后台传输协调器：
 * - 上传前先在应用私有目录暂存文件并获取精确字节数，彻底解决部分文档提供器返回未知长度导致上传失败的问题；
 * - 下载通过 .part 临时文件 + HTTP Range 实现真正断点续传，暂停或进程被杀后重连自动从断点恢复；
 * - 有活跃传输时自动启停前台保活服务，同时限制并发数为 2 避免拖慢文件浏览。
 */
class TransferCoordinator(
    private val context: Context,
    private val taskCenter: WorkspaceTaskCenter,
) : TaskActionDelegate {
    private val appContext = context.applicationContext
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val concurrencyGate = Semaphore(MAX_CONCURRENT_TRANSFERS)
    private val workspaces = ConcurrentHashMap<String, ConnectedWorkspace>()
    private val runningJobs = ConcurrentHashMap<String, Job>()
    private val pauseFlags = ConcurrentHashMap<String, AtomicBoolean>()
    private val refreshListeners = ConcurrentHashMap<String, () -> Unit>()
    private val autoPausedForCellular = ConcurrentHashMap.newKeySet<String>()

    /** 跨 NAS 任务恢复时若目标设备尚未连接，由会话管理器静默按需重连。 */
    @Volatile
    var ensureProfileConnected: (suspend (String) -> ConnectedWorkspace?)? = null

    /** 是否启用移动网络/计费热点流量提醒与切换保护。 */
    @Volatile
    var isCellularWarningEnabled: () -> Boolean = { true }

    private val stagingDir: File
        get() = File(appContext.filesDir, "lanstash_transfers").apply { mkdirs() }

    init {
        taskCenter.attachDelegate(this)
        WorkspaceTransferService.onServiceTimeoutCallback = {
            workspaces.keys.forEach { profileId -> taskCenter.pauseAll(profileId) }
        }
    }

    fun registerFolderRefreshListener(profileId: String, listener: () -> Unit) {
        refreshListeners[profileId] = listener
    }

    fun onWorkspaceConnected(workspace: ConnectedWorkspace) {
        workspaces[workspace.profile.id] = workspace
        // 进程强杀/断网重连后，自动恢复该 NAS 下所有未完成且未手动暂停的任务（含跨 NAS 复制）。
        val pending = taskCenter.tasks.value
            .filter {
                it.status == WorkspaceTaskStatus.QUEUED &&
                    it.isManagedTransfer &&
                    (it.profileId == workspace.profile.id ||
                        (it.kind == WorkspaceTaskKind.CROSS_NAS && it.targetProfileId == workspace.profile.id && workspaces.containsKey(it.profileId)))
            }
            .reversed()
        if (pending.isEmpty()) return

        val networkState = NetworkTransferGuard.currentTransportState(appContext)
        val shouldGuardCellular = isCellularWarningEnabled() &&
            (networkState == NetworkTransportState.CELLULAR || networkState == NetworkTransportState.WIFI_METERED)
        if (shouldGuardCellular) {
            val reason = appContext.getString(R.string.tasks_paused_cellular_switch)
            pending.forEach { task ->
                autoPausedForCellular.add(task.id)
                taskCenter.markPaused(
                    taskId = task.id,
                    completedBytes = computePausedBytes(task),
                    pauseReason = reason,
                )
            }
            return
        }
        pending.forEach { task -> dispatchTask(task.id) }
    }

    /**
     * 网络类型变化时的传输保护：
     * - 切换至移动数据/计费热点且已开启流量提醒时，立刻暂停正在进行的受管传输并展示清晰提示，避免后台偷跑流量；
     * - 切回免费 Wi-Fi / 有线网络且网络稳定后（allowAutoResume = true），自动恢复此前因流量保护暂停的任务。
     */
    fun onNetworkTransportChanged(
        newState: NetworkTransportState,
        allowAutoResume: Boolean,
    ) {
        val metered = newState == NetworkTransportState.CELLULAR || newState == NetworkTransportState.WIFI_METERED
        if (metered && isCellularWarningEnabled()) {
            val reason = appContext.getString(R.string.tasks_paused_cellular_switch)
            val activeManaged = taskCenter.tasks.value.filter { it.isActive && it.isManagedTransfer }
            activeManaged.forEach { task ->
                autoPausedForCellular.add(task.id)
                pauseFlags.getOrPut(task.id) { AtomicBoolean(false) }.set(true)
                runningJobs.remove(task.id)?.cancel()
                taskCenter.markPaused(
                    taskId = task.id,
                    completedBytes = computePausedBytes(task),
                    pauseReason = reason,
                )
            }
            return
        }

        if (allowAutoResume && (newState == NetworkTransportState.WIFI_UNMETERED || newState == NetworkTransportState.ETHERNET)) {
            val toResume = autoPausedForCellular.toList()
            toResume.forEach { taskId ->
                autoPausedForCellular.remove(taskId)
                val task = taskCenter.taskById(taskId)
                if (task != null && task.status == WorkspaceTaskStatus.PAUSED && task.isManagedTransfer) {
                    pauseFlags[taskId]?.set(false)
                    taskCenter.markQueued(taskId, clearError = true)
                    if (workspaces.containsKey(task.profileId)) {
                        dispatchTask(taskId)
                    }
                }
            }
        }
    }

    /**
     * 当已连接工作区的底层路由发生热切换（例如远程中转升级为局域网直连，或局域网失效回落为远程通道）时，
     * 将受影响且支持断点续传的活跃任务从断点重新接入新路由，避免旧连接卡死或继续走慢速中转。
     */
    fun onWorkspaceRouteUpdated(
        workspace: ConnectedWorkspace,
        previousRoute: ConnectionRoute,
        newRoute: ConnectionRoute,
    ) {
        workspaces[workspace.profile.id] = workspace
        val upgradedToLan = previousRoute != ConnectionRoute.QUICK_CONNECT_LAN &&
            newRoute == ConnectionRoute.QUICK_CONNECT_LAN
        val leftLan = previousRoute == ConnectionRoute.QUICK_CONNECT_LAN &&
            newRoute != ConnectionRoute.QUICK_CONNECT_LAN
        if (!upgradedToLan && !leftLan) return

        val affected = taskCenter.tasks.value.filter { task ->
            task.status == WorkspaceTaskStatus.RUNNING &&
                task.isManagedTransfer &&
                (task.profileId == workspace.profile.id || task.targetProfileId == workspace.profile.id) &&
                (task.kind == WorkspaceTaskKind.DOWNLOAD ||
                    task.kind == WorkspaceTaskKind.CROSS_NAS ||
                    (task.kind == WorkspaceTaskKind.UPLOAD && leftLan))
        }
        affected.forEach { task ->
            // 中断旧路由的挂起流并立刻重新入队，从本地 .part 断点无缝切到新路由继续传输。
            pauseFlags.getOrPut(task.id) { AtomicBoolean(false) }.set(true)
            runningJobs.remove(task.id)?.cancel()
            pauseFlags[task.id]?.set(false)
            taskCenter.markQueued(task.id, clearError = true)
            dispatchTask(task.id)
        }
    }

    fun onWorkspaceDisconnected(profileId: String) {
        workspaces.remove(profileId)
    }

    fun enqueueUploads(
        workspace: ConnectedWorkspace,
        uris: List<Uri>,
        destinationFolder: String,
    ) {
        workspaces[workspace.profile.id] = workspace
        val resolver = appContext.contentResolver
        uris.forEach { uri ->
            scope.launch {
                val taskId = UUID.randomUUID().toString()
                val name = resolveDisplayFilename(appContext, uri, fallback = "upload.bin")
                val mimeType = runCatching { resolver.getType(uri) }.getOrNull()
                val stagedFile = File(stagingDir, "upload_$taskId.bin")

                // 先在后台把选中文件复制到私有暂存区，拿到 100% 精确大小并保证强杀重启后仍可自动续传。
                val copiedLength = runCatching {
                    resolver.openInputStream(uri)?.use { input ->
                        FileOutputStream(stagedFile).use { output ->
                            val buffer = ByteArray(COPY_BUFFER_BYTES)
                            var total = 0L
                            while (true) {
                                val read = input.read(buffer)
                                if (read < 0) break
                                output.write(buffer, 0, read)
                                total += read
                            }
                            output.flush()
                            total
                        }
                    } ?: error("Cannot open selected file")
                }.getOrElse {
                    runCatching { stagedFile.delete() }
                    taskCenter.register(
                        WorkspaceTask(
                            id = taskId,
                            profileId = workspace.profile.id,
                            profileName = workspace.profile.name,
                            kind = WorkspaceTaskKind.UPLOAD,
                            title = name,
                            detail = destinationFolder,
                            status = WorkspaceTaskStatus.FAILED,
                            errorMessage = appContext.getString(R.string.tasks_error_read_local_file),
                        ),
                    )
                    return@launch
                }

                val task = WorkspaceTask(
                    id = taskId,
                    profileId = workspace.profile.id,
                    profileName = workspace.profile.name,
                    kind = WorkspaceTaskKind.UPLOAD,
                    title = name,
                    detail = destinationFolder,
                    completedBytes = 0L,
                    totalBytes = copiedLength,
                    status = WorkspaceTaskStatus.QUEUED,
                    destinationFolder = destinationFolder,
                    localStagingPath = stagedFile.absolutePath,
                    contentType = mimeType,
                    overwrite = false,
                )
                taskCenter.register(task)
                dispatchTask(taskId)
            }
        }
    }

    fun enqueueDownload(
        workspace: ConnectedWorkspace,
        items: List<FileItem>,
        destinationUri: Uri,
    ) {
        if (items.isEmpty()) return
        workspaces[workspace.profile.id] = workspace
        runCatching {
            appContext.contentResolver.takePersistableUriPermission(
                destinationUri,
                Intent.FLAG_GRANT_WRITE_URI_PERMISSION or Intent.FLAG_GRANT_READ_URI_PERMISSION,
            )
        }
        val taskId = UUID.randomUUID().toString()
        val label = if (items.size == 1) items.first().name else "${items.first().name}.zip"
        val expectedBytes = items.singleOrNull()?.takeIf { !it.isDir && it.size > 0L }?.size
        val partFile = File(stagingDir, "download_$taskId.part")
        val detailPath = items.singleOrNull()?.path ?: items.first().path
        val task = WorkspaceTask(
            id = taskId,
            profileId = workspace.profile.id,
            profileName = workspace.profile.name,
            kind = WorkspaceTaskKind.DOWNLOAD,
            title = label,
            detail = detailPath,
            completedBytes = 0L,
            totalBytes = expectedBytes,
            status = WorkspaceTaskStatus.QUEUED,
            remotePaths = items.map { it.path },
            localStagingPath = partFile.absolutePath,
            destinationUriString = destinationUri.toString(),
        )
        taskCenter.register(task)
        dispatchTask(taskId)
    }

    /**
     * 跨 NAS 批量后台复制：持久化至任务中心并采用私有暂存区双阶段断点续传（阶段 A 支持 HTTP Range 续下，
     * 阶段 B 自动按需重连目标 NAS 并去重上传 + 回读校验），划掉应用重启后可自动无缝接续。
     */
    fun enqueueCrossNasCopies(
        sourceWorkspace: ConnectedWorkspace,
        targetWorkspace: ConnectedWorkspace,
        sourceItems: List<FileItem>,
        targetFolderPath: String,
    ) {
        workspaces[sourceWorkspace.profile.id] = sourceWorkspace
        workspaces[targetWorkspace.profile.id] = targetWorkspace
        val files = sourceItems.filter { !it.isDir }
        files.forEach { item ->
            val taskId = UUID.randomUUID().toString()
            val partFile = File(stagingDir, "xnas_$taskId.part")
            val task = WorkspaceTask(
                id = taskId,
                profileId = sourceWorkspace.profile.id,
                profileName = sourceWorkspace.profile.name,
                kind = WorkspaceTaskKind.CROSS_NAS,
                title = item.name,
                detail = "${sourceWorkspace.profile.name} → ${targetWorkspace.profile.name}",
                completedBytes = 0L,
                totalBytes = item.size.takeIf { it > 0L },
                status = WorkspaceTaskStatus.QUEUED,
                remotePaths = listOf(item.path),
                destinationFolder = targetFolderPath,
                localStagingPath = partFile.absolutePath,
                overwrite = false,
                targetProfileId = targetWorkspace.profile.id,
                targetProfileName = targetWorkspace.profile.name,
            )
            taskCenter.register(task)
            dispatchTask(taskId)
        }
    }

    private fun computePausedBytes(task: WorkspaceTask?): Long {
        if (task == null) return 0L
        val stagingFile = task.localStagingPath?.takeIf { it.isNotBlank() }?.let(::File)?.takeIf { it.exists() }
        return when (task.kind) {
            WorkspaceTaskKind.DOWNLOAD -> stagingFile?.length() ?: task.completedBytes
            WorkspaceTaskKind.CROSS_NAS -> {
                val halfStaged = (stagingFile?.length() ?: 0L) / 2L
                val halfTotal = task.totalBytes?.takeIf { it > 0L }?.let { it / 2L }
                val stageProgress = if (halfTotal != null) minOf(halfStaged, halfTotal) else halfStaged
                maxOf(stageProgress, 0L)
            }
            else -> task.completedBytes
        }
    }

    override fun onPauseTask(taskId: String) {
        autoPausedForCellular.remove(taskId)
        pauseFlags.getOrPut(taskId) { AtomicBoolean(false) }.set(true)
        runningJobs.remove(taskId)?.cancel()
        val task = taskCenter.taskById(taskId)
        taskCenter.markPaused(taskId, completedBytes = computePausedBytes(task))
    }

    override fun onResumeTask(taskId: String) {
        autoPausedForCellular.remove(taskId)
        val task = taskCenter.taskById(taskId) ?: return
        pauseFlags[taskId]?.set(false)
        taskCenter.markQueued(taskId, clearError = true)
        if (workspaces.containsKey(task.profileId)) {
            dispatchTask(taskId)
        }
    }

    override fun onRetryTask(taskId: String) {
        autoPausedForCellular.remove(taskId)
        val task = taskCenter.taskById(taskId) ?: return
        pauseFlags[taskId]?.set(false)
        taskCenter.markQueued(taskId, clearError = true)
        if (workspaces.containsKey(task.profileId)) {
            dispatchTask(taskId)
        }
    }

    override fun onDeleteTask(taskId: String) {
        autoPausedForCellular.remove(taskId)
        pauseFlags.getOrPut(taskId) { AtomicBoolean(false) }.set(true)
        runningJobs.remove(taskId)?.cancel()
        pauseFlags.remove(taskId)
    }

    override fun onActiveTasksChanged(activeTasks: List<WorkspaceTask>) {
        WorkspaceTransferService.sync(appContext, activeTasks)
    }

    private fun dispatchTask(taskId: String) {
        if (runningJobs[taskId]?.isActive == true) return
        val pauseFlag = pauseFlags.getOrPut(taskId) { AtomicBoolean(false) }
        pauseFlag.set(false)

        val job = scope.launch {
            try {
                concurrencyGate.withPermit {
                    val task = taskCenter.taskById(taskId) ?: return@withPermit
                    if (pauseFlag.get() || task.status == WorkspaceTaskStatus.PAUSED || task.status == WorkspaceTaskStatus.COMPLETED) {
                        return@withPermit
                    }
                    val workspace = workspaces[task.profileId] ?: return@withPermit
                    taskCenter.markRunning(taskId)
                    when (task.kind) {
                        WorkspaceTaskKind.UPLOAD -> runUpload(workspace, task, pauseFlag)
                        WorkspaceTaskKind.DOWNLOAD -> runDownload(workspace, task, pauseFlag)
                        WorkspaceTaskKind.CROSS_NAS -> runCrossNasCopy(workspace, task, pauseFlag)
                        else -> Unit
                    }
                    taskCenter.taskById(taskId)?.let { finishedTask ->
                        if (finishedTask.status == WorkspaceTaskStatus.COMPLETED ||
                            finishedTask.status == WorkspaceTaskStatus.FAILED ||
                            finishedTask.status == WorkspaceTaskStatus.UNVERIFIED
                        ) {
                            AppNotificationCenter.notifyTransferFinished(appContext, finishedTask)
                        }
                    }
                }
            } finally {
                runningJobs.remove(taskId)
            }
        }
        runningJobs[taskId] = job
    }

    private suspend fun runUpload(
        workspace: ConnectedWorkspace,
        task: WorkspaceTask,
        pauseFlag: AtomicBoolean,
    ) {
        val destinationFolder = task.destinationFolder
        val stagingPath = task.localStagingPath
        val stagedFile = stagingPath?.let(::File)
        if (destinationFolder.isNullOrBlank() || stagedFile == null || !stagedFile.exists()) {
            taskCenter.finish(
                taskId = task.id,
                status = WorkspaceTaskStatus.FAILED,
                errorMessage = appContext.getString(R.string.tasks_error_source_missing),
            )
            return
        }
        val fileLength = stagedFile.length()
        val repository = FileStationRepository(workspace)
        val remoteTargetPath = "${destinationFolder.trimEnd('/')}/${task.title}"

        // 重试或强杀重启恢复时，先核对 NAS 目标是否已完整存在，避免重复上传。
        val existing = runCatching { repository.getInfo(listOf(remoteTargetPath)).firstOrNull() }.getOrNull()
        if (existing != null && !existing.isDir && existing.size == fileLength && task.updatedAtMillis > task.createdAtMillis) {
            runCatching { stagedFile.delete() }
            taskCenter.finish(
                taskId = task.id,
                status = WorkspaceTaskStatus.COMPLETED,
                completedBytes = fileLength,
                clearStagingPath = true,
            )
            refreshListeners[workspace.profile.id]?.invoke()
            return
        }

        val shouldOverwrite = task.overwrite || (existing != null && !existing.isDir && existing.size != fileLength)
        try {
            val result = repository.uploadFile(
                destinationFolder = destinationFolder,
                filename = task.title,
                contentType = task.contentType,
                contentLength = fileLength,
                overwrite = shouldOverwrite,
                openInputStream = { stagedFile.inputStream().buffered() },
                onProgress = { done, total ->
                    if (!pauseFlag.get()) {
                        taskCenter.updateProgress(task.id, done, total)
                    }
                },
                isCancelled = { pauseFlag.get() },
            )
            if (pauseFlag.get()) {
                taskCenter.markPaused(task.id, completedBytes = 0L)
                return
            }
            when (result) {
                is MutationResult.ConfirmedSuccess -> {
                    runCatching { stagedFile.delete() }
                    taskCenter.finish(
                        taskId = task.id,
                        status = WorkspaceTaskStatus.COMPLETED,
                        completedBytes = fileLength,
                        clearStagingPath = true,
                    )
                    refreshListeners[workspace.profile.id]?.invoke()
                }
                is MutationResult.SubmittedButUnverified -> {
                    // 回读确认文件是否已上传成功
                    val confirmed = runCatching { repository.getInfo(listOf(remoteTargetPath)).firstOrNull() }.getOrNull()
                    if (confirmed != null && !confirmed.isDir && confirmed.size == fileLength) {
                        runCatching { stagedFile.delete() }
                        taskCenter.finish(
                            taskId = task.id,
                            status = WorkspaceTaskStatus.COMPLETED,
                            completedBytes = fileLength,
                            clearStagingPath = true,
                        )
                        refreshListeners[workspace.profile.id]?.invoke()
                    } else {
                        val localized = result.failure.localize(appContext)
                        taskCenter.finish(
                            taskId = task.id,
                            status = WorkspaceTaskStatus.FAILED,
                            errorMessage = localized.message,
                        )
                    }
                }
                is MutationResult.ConfirmedFailure -> {
                    val localized = result.failure.localize(appContext)
                    taskCenter.finish(
                        taskId = task.id,
                        status = WorkspaceTaskStatus.FAILED,
                        errorMessage = localized.message,
                    )
                }
                is MutationResult.PermissionDenied -> {
                    val localized = result.failure.localize(appContext)
                    taskCenter.finish(
                        taskId = task.id,
                        status = WorkspaceTaskStatus.FAILED,
                        errorMessage = localized.message,
                    )
                }
                is MutationResult.Unsupported -> {
                    val localized = result.failure.localize(appContext)
                    taskCenter.finish(
                        taskId = task.id,
                        status = WorkspaceTaskStatus.FAILED,
                        errorMessage = localized.message,
                    )
                }
                else -> {
                    taskCenter.finish(
                        taskId = task.id,
                        status = WorkspaceTaskStatus.FAILED,
                        errorMessage = appContext.getString(R.string.tasks_error_transfer_interrupted),
                    )
                }
            }
        } catch (cancelled: CancellationException) {
            if (pauseFlag.get()) {
                taskCenter.markPaused(task.id, completedBytes = 0L)
            } else {
                throw cancelled
            }
        } catch (error: Throwable) {
            if (pauseFlag.get()) {
                taskCenter.markPaused(task.id, completedBytes = 0L)
            } else {
                val msg = if (error is DsmFailure) {
                    error.localize(appContext).message
                } else {
                    appContext.getString(R.string.tasks_error_transfer_interrupted)
                }
                taskCenter.finish(taskId = task.id, status = WorkspaceTaskStatus.FAILED, errorMessage = msg)
            }
        }
    }

    private suspend fun runDownload(
        workspace: ConnectedWorkspace,
        task: WorkspaceTask,
        pauseFlag: AtomicBoolean,
    ) {
        val stagingPath = task.localStagingPath
        val partFile = stagingPath?.let(::File)
        if (task.remotePaths.isEmpty() || partFile == null) {
            taskCenter.finish(
                taskId = task.id,
                status = WorkspaceTaskStatus.FAILED,
                errorMessage = appContext.getString(R.string.tasks_error_source_missing),
            )
            return
        }
        partFile.parentFile?.mkdirs()
        val repository = FileStationRepository(workspace)
        val isSingleFile = task.remotePaths.size == 1
        var expectedBytes = task.totalBytes?.takeIf { it > 0L }
        if (isSingleFile && expectedBytes == null) {
            expectedBytes = runCatching {
                repository.getInfo(task.remotePaths).firstOrNull()?.takeIf { !it.isDir && it.size > 0L }?.size
            }.getOrNull()
        }

        val existingOffset = if (partFile.exists()) partFile.length() else 0L
        val canResumeRange = isSingleFile && expectedBytes != null && existingOffset in 1L until expectedBytes

        try {
            if (expectedBytes != null && existingOffset == expectedBytes) {
                // 临时分片文件已经完整，直接落盘到目标位置。
                taskCenter.updateProgress(task.id, expectedBytes, expectedBytes)
            } else if (canResumeRange) {
                try {
                    FileOutputStream(partFile, /* append = */ true).buffered().use { out ->
                        repository.downloadToOutput(
                            paths = task.remotePaths,
                            output = out,
                            expectedBytes = expectedBytes,
                            range = existingOffset until expectedBytes!!,
                            initialBytes = existingOffset,
                            onProgress = { done, total ->
                                if (!pauseFlag.get()) taskCenter.updateProgress(task.id, done, total)
                            },
                        )
                    }
                } catch (rangeError: DsmFailure) {
                    if (pauseFlag.get()) {
                        taskCenter.markPaused(task.id, completedBytes = partFile.length())
                        return
                    }
                    // 若服务端不支持 206 Range，回退为从头下载，保障成功率。
                    if (rangeError.kind == DsmErrorKind.INVALID_RESPONSE || rangeError.kind == DsmErrorKind.DOWNLOAD_LENGTH_MISMATCH) {
                        FileOutputStream(partFile, /* append = */ false).buffered().use { out ->
                            repository.downloadToOutput(
                                paths = task.remotePaths,
                                output = out,
                                expectedBytes = expectedBytes,
                                onProgress = { done, total ->
                                    if (!pauseFlag.get()) taskCenter.updateProgress(task.id, done, total)
                                },
                            )
                        }
                    } else {
                        throw rangeError
                    }
                }
            } else {
                FileOutputStream(partFile, /* append = */ false).buffered().use { out ->
                    repository.downloadToOutput(
                        paths = task.remotePaths,
                        output = out,
                        expectedBytes = expectedBytes,
                        onProgress = { done, total ->
                            if (!pauseFlag.get()) taskCenter.updateProgress(task.id, done, total)
                        },
                    )
                }
            }

            if (pauseFlag.get()) {
                taskCenter.markPaused(task.id, completedBytes = partFile.length())
                return
            }

            val savedLocation = flushDownloadedFile(partFile, task.title, task.destinationUriString)
            val finalSize = partFile.length()
            runCatching { partFile.delete() }
            taskCenter.finish(
                taskId = task.id,
                status = WorkspaceTaskStatus.COMPLETED,
                detail = savedLocation ?: task.detail,
                completedBytes = finalSize,
                clearStagingPath = true,
            )
        } catch (cancelled: CancellationException) {
            if (pauseFlag.get()) {
                taskCenter.markPaused(task.id, completedBytes = partFile.takeIf { it.exists() }?.length() ?: 0L)
            } else {
                throw cancelled
            }
        } catch (error: Throwable) {
            if (pauseFlag.get()) {
                taskCenter.markPaused(task.id, completedBytes = partFile.takeIf { it.exists() }?.length() ?: 0L)
            } else {
                val msg = if (error is DsmFailure) {
                    error.localize(appContext).message
                } else {
                    appContext.getString(R.string.tasks_error_transfer_interrupted)
                }
                taskCenter.finish(
                    taskId = task.id,
                    status = WorkspaceTaskStatus.FAILED,
                    completedBytes = partFile.takeIf { it.exists() }?.length() ?: task.completedBytes,
                    errorMessage = msg,
                )
            }
        }
    }

    /**
     * 跨 NAS 可恢复双阶段传输：
     * - 阶段 A（0%..50%）：从源 NAS 使用 HTTP Range 断点续传至私有暂存文件；
     * - 阶段 B（50%..100%）：若目标 NAS 尚未在线则自动后台重连，先核对目标是否已完整存在再上传并回读校验；
     * 任一阶段暂停、断网或划掉重启均保留已下载分片，不会从头重复消耗流量。
     */
    private suspend fun runCrossNasCopy(
        sourceWorkspace: ConnectedWorkspace,
        task: WorkspaceTask,
        pauseFlag: AtomicBoolean,
    ) {
        val sourcePath = task.remotePaths.firstOrNull()
        val targetProfileId = task.targetProfileId
        val targetFolderPath = task.destinationFolder
        val partFile = task.localStagingPath?.let(::File)
        if (sourcePath.isNullOrBlank() || targetProfileId.isNullOrBlank() || targetFolderPath.isNullOrBlank() || partFile == null) {
            taskCenter.finish(
                taskId = task.id,
                status = WorkspaceTaskStatus.FAILED,
                errorMessage = appContext.getString(R.string.tasks_error_source_missing),
            )
            return
        }
        partFile.parentFile?.mkdirs()

        val sourceRepo = FileStationRepository(sourceWorkspace)
        val targetDisplayName = task.targetProfileName ?: targetProfileId
        val downloadingDetail = appContext.getString(
            R.string.tasks_cross_nas_downloading,
            sourceWorkspace.profile.name,
            targetDisplayName,
        )
        val uploadingDetail = appContext.getString(
            R.string.tasks_cross_nas_uploading,
            sourceWorkspace.profile.name,
            targetDisplayName,
        )
        val routeSummary = "${sourceWorkspace.profile.name} → $targetDisplayName"

        try {
            var expectedBytes = task.totalBytes?.takeIf { it > 0L }
            if (expectedBytes == null) {
                expectedBytes = runCatching {
                    sourceRepo.getInfo(listOf(sourcePath)).firstOrNull()?.takeIf { !it.isDir && it.size > 0L }?.size
                }.getOrNull()
            }

            var existingOffset = if (partFile.exists()) partFile.length() else 0L
            if (expectedBytes != null && existingOffset > expectedBytes) {
                runCatching { partFile.delete() }
                existingOffset = 0L
            }

            // 阶段 A：源 NAS -> 本地持久化暂存文件（支持 HTTP Range 断点续传）
            taskCenter.markRunning(task.id, detail = downloadingDetail)
            if (expectedBytes != null && existingOffset == expectedBytes) {
                taskCenter.updateProgress(task.id, expectedBytes / 2L, expectedBytes, detail = downloadingDetail)
            } else if (expectedBytes != null && existingOffset in 1L until expectedBytes) {
                try {
                    FileOutputStream(partFile, /* append = */ true).buffered().use { out ->
                        sourceRepo.downloadToOutput(
                            paths = listOf(sourcePath),
                            output = out,
                            expectedBytes = expectedBytes,
                            range = existingOffset until expectedBytes!!,
                            initialBytes = existingOffset,
                            onProgress = { done, total ->
                                if (!pauseFlag.get()) {
                                    taskCenter.updateProgress(task.id, done / 2L, total ?: expectedBytes, detail = downloadingDetail)
                                }
                            },
                        )
                    }
                } catch (rangeError: DsmFailure) {
                    if (pauseFlag.get()) {
                        taskCenter.markPaused(task.id, completedBytes = computePausedBytes(task))
                        return
                    }
                    if (rangeError.kind == DsmErrorKind.INVALID_RESPONSE || rangeError.kind == DsmErrorKind.DOWNLOAD_LENGTH_MISMATCH) {
                        FileOutputStream(partFile, /* append = */ false).buffered().use { out ->
                            sourceRepo.downloadToOutput(
                                paths = listOf(sourcePath),
                                output = out,
                                expectedBytes = expectedBytes,
                                onProgress = { done, total ->
                                    if (!pauseFlag.get()) {
                                        taskCenter.updateProgress(task.id, done / 2L, total ?: expectedBytes, detail = downloadingDetail)
                                    }
                                },
                            )
                        }
                    } else {
                        throw rangeError
                    }
                }
            } else {
                FileOutputStream(partFile, /* append = */ false).buffered().use { out ->
                    sourceRepo.downloadToOutput(
                        paths = listOf(sourcePath),
                        output = out,
                        expectedBytes = expectedBytes,
                        onProgress = { done, total ->
                            if (!pauseFlag.get()) {
                                taskCenter.updateProgress(task.id, done / 2L, total ?: expectedBytes, detail = downloadingDetail)
                            }
                        },
                    )
                }
            }

            if (pauseFlag.get()) {
                taskCenter.markPaused(task.id, completedBytes = computePausedBytes(task))
                return
            }

            // 阶段 B：按需静默重连目标 NAS -> 上传暂存文件并回读校验
            val stagedLength = partFile.length()
            taskCenter.updateProgress(task.id, stagedLength / 2L, stagedLength.takeIf { it > 0L } ?: expectedBytes, detail = uploadingDetail)

            val targetWorkspace = workspaces[targetProfileId]
                ?: ensureProfileConnected?.invoke(targetProfileId)?.also { workspaces[it.profile.id] = it }
            if (targetWorkspace == null) {
                taskCenter.finish(
                    taskId = task.id,
                    status = WorkspaceTaskStatus.FAILED,
                    detail = routeSummary,
                    completedBytes = stagedLength / 2L,
                    errorMessage = appContext.getString(R.string.tasks_error_target_nas_offline),
                )
                return
            }

            val targetRepo = FileStationRepository(targetWorkspace)
            val remoteTargetPath = "${targetFolderPath.trimEnd('/')}/${task.title}"

            // 重试或强杀恢复时先核对目标 NAS 是否已完整写入，避免重复上传。
            val existing = runCatching { targetRepo.getInfo(listOf(remoteTargetPath)).firstOrNull() }.getOrNull()
            if (existing != null && !existing.isDir && existing.size == stagedLength && task.updatedAtMillis > task.createdAtMillis) {
                runCatching { partFile.delete() }
                taskCenter.finish(
                    taskId = task.id,
                    status = WorkspaceTaskStatus.COMPLETED,
                    detail = routeSummary,
                    completedBytes = stagedLength,
                    clearStagingPath = true,
                )
                refreshListeners[targetWorkspace.profile.id]?.invoke()
                return
            }

            val shouldOverwrite = task.overwrite || (existing != null && !existing.isDir && existing.size != stagedLength)
            val uploadResult = targetRepo.uploadFile(
                destinationFolder = targetFolderPath,
                filename = task.title,
                contentType = "application/octet-stream",
                contentLength = stagedLength,
                overwrite = shouldOverwrite,
                openInputStream = { partFile.inputStream().buffered() },
                onProgress = { done, total ->
                    if (!pauseFlag.get()) {
                        taskCenter.updateProgress(
                            taskId = task.id,
                            completedBytes = total / 2L + done / 2L,
                            totalBytes = total,
                            detail = uploadingDetail,
                        )
                    }
                },
                isCancelled = { pauseFlag.get() },
            )

            if (pauseFlag.get()) {
                taskCenter.markPaused(task.id, completedBytes = stagedLength / 2L)
                return
            }

            when (uploadResult) {
                is MutationResult.ConfirmedSuccess -> {
                    val verified = runCatching { targetRepo.getInfo(listOf(remoteTargetPath)).firstOrNull() }.getOrNull()
                    if (verified != null) {
                        runCatching { partFile.delete() }
                        taskCenter.finish(
                            taskId = task.id,
                            status = WorkspaceTaskStatus.COMPLETED,
                            detail = routeSummary,
                            completedBytes = stagedLength,
                            clearStagingPath = true,
                        )
                        refreshListeners[targetWorkspace.profile.id]?.invoke()
                    } else {
                        taskCenter.finish(
                            taskId = task.id,
                            status = WorkspaceTaskStatus.UNVERIFIED,
                            detail = routeSummary,
                            completedBytes = stagedLength / 2L,
                            errorMessage = appContext.getString(R.string.tasks_error_transfer_interrupted),
                        )
                    }
                }
                is MutationResult.SubmittedButUnverified -> {
                    val confirmed = runCatching { targetRepo.getInfo(listOf(remoteTargetPath)).firstOrNull() }.getOrNull()
                    if (confirmed != null && !confirmed.isDir && confirmed.size == stagedLength) {
                        runCatching { partFile.delete() }
                        taskCenter.finish(
                            taskId = task.id,
                            status = WorkspaceTaskStatus.COMPLETED,
                            detail = routeSummary,
                            completedBytes = stagedLength,
                            clearStagingPath = true,
                        )
                        refreshListeners[targetWorkspace.profile.id]?.invoke()
                    } else {
                        taskCenter.finish(
                            taskId = task.id,
                            status = WorkspaceTaskStatus.FAILED,
                            detail = routeSummary,
                            completedBytes = stagedLength / 2L,
                            errorMessage = uploadResult.failure.localize(appContext).message,
                        )
                    }
                }
                is MutationResult.ConfirmedFailure -> {
                    taskCenter.finish(
                        taskId = task.id,
                        status = WorkspaceTaskStatus.FAILED,
                        detail = routeSummary,
                        completedBytes = stagedLength / 2L,
                        errorMessage = uploadResult.failure.localize(appContext).message,
                    )
                }
                is MutationResult.PermissionDenied -> {
                    taskCenter.finish(
                        taskId = task.id,
                        status = WorkspaceTaskStatus.FAILED,
                        detail = routeSummary,
                        completedBytes = stagedLength / 2L,
                        errorMessage = uploadResult.failure.localize(appContext).message,
                    )
                }
                is MutationResult.Unsupported -> {
                    taskCenter.finish(
                        taskId = task.id,
                        status = WorkspaceTaskStatus.FAILED,
                        detail = routeSummary,
                        completedBytes = stagedLength / 2L,
                        errorMessage = uploadResult.failure.localize(appContext).message,
                    )
                }
                else -> {
                    taskCenter.finish(
                        taskId = task.id,
                        status = WorkspaceTaskStatus.FAILED,
                        detail = routeSummary,
                        completedBytes = stagedLength / 2L,
                        errorMessage = appContext.getString(R.string.tasks_error_transfer_interrupted),
                    )
                }
            }
        } catch (cancelled: CancellationException) {
            if (pauseFlag.get()) {
                taskCenter.markPaused(task.id, completedBytes = computePausedBytes(task))
            } else {
                throw cancelled
            }
        } catch (error: Throwable) {
            if (pauseFlag.get()) {
                taskCenter.markPaused(task.id, completedBytes = computePausedBytes(task))
            } else {
                val msg = if (error is DsmFailure) {
                    error.localize(appContext).message
                } else {
                    appContext.getString(R.string.tasks_error_transfer_interrupted)
                }
                taskCenter.finish(
                    taskId = task.id,
                    status = WorkspaceTaskStatus.FAILED,
                    detail = routeSummary,
                    completedBytes = computePausedBytes(task),
                    errorMessage = msg,
                )
            }
        }
    }

    private suspend fun flushDownloadedFile(
        partFile: File,
        filename: String,
        destinationUriString: String?,
    ): String? = withContext(Dispatchers.IO) {
        val resolver = appContext.contentResolver
        if (!destinationUriString.isNullOrBlank()) {
            val wroteToSaf = runCatching {
                val uri = Uri.parse(destinationUriString)
                resolver.openOutputStream(uri, "wt")?.use { out ->
                    partFile.inputStream().buffered().use { input ->
                        input.copyTo(out, COPY_BUFFER_BYTES)
                    }
                    out.flush()
                } ?: error("SAF output unavailable")
            }.isSuccess
            if (wroteToSaf) return@withContext null
        }
        // 进程重启后若原 SAF 授权过期，自动落盘到系统公共下载目录 Downloads/LanStash，确保用户不会丢文件。
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            val values = ContentValues().apply {
                put(MediaStore.Downloads.DISPLAY_NAME, filename)
                put(MediaStore.Downloads.RELATIVE_PATH, "${Environment.DIRECTORY_DOWNLOADS}/LanStash")
                put(MediaStore.Downloads.IS_PENDING, 1)
            }
            val uri = resolver.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, values)
                ?: error("Cannot create Downloads entry")
            try {
                resolver.openOutputStream(uri)?.use { out ->
                    partFile.inputStream().buffered().use { input ->
                        input.copyTo(out, COPY_BUFFER_BYTES)
                    }
                    out.flush()
                } ?: error("Cannot open Downloads output stream")
                values.clear()
                values.put(MediaStore.Downloads.IS_PENDING, 0)
                resolver.update(uri, values, null, null)
                return@withContext "${Environment.DIRECTORY_DOWNLOADS}/LanStash/$filename"
            } catch (e: Throwable) {
                runCatching { resolver.delete(uri, null, null) }
                throw e
            }
        }
        error("Destination file is no longer accessible")
    }

    private companion object {
        const val MAX_CONCURRENT_TRANSFERS = 2
        const val COPY_BUFFER_BYTES = 64 * 1024
    }
}
