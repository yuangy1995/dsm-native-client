package io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data

import android.content.Context
import io.github.qwertyuiop1995.dsmnativeclient.core.model.MutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTask
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTaskCenter
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTaskKind
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTaskStatus
import io.github.qwertyuiop1995.dsmnativeclient.localization.localize
import java.util.concurrent.ConcurrentHashMap
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch

data class PackageOpProgress(
    val profileId: String,
    val packageId: String,
    val packageName: String,
    val isUpgrade: Boolean,
    val phase: PackageInstallPhase,
    val progress: Float? = null,
    val targetVersion: String = "",
    val errorMessage: String? = null,
    val updatedAtMillis: Long = System.currentTimeMillis(),
) {
    val isActive: Boolean
        get() = phase == PackageInstallPhase.CHECKING ||
            phase == PackageInstallPhase.DOWNLOADING ||
            phase == PackageInstallPhase.INSTALLING ||
            phase == PackageInstallPhase.VERIFYING
}

/**
 * 应用级后台套件升级/安装追踪器：
 * 独立于 Composable 生命周期运行，切换其他页面甚至离开设备页后再返回时，
 * 仍持续后台执行并准确展示当前步骤与进度条，彻底避免升级状态丢失或按钮误恢复。
 */
object PackageOperationManager {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val _operations = MutableStateFlow<Map<String, PackageOpProgress>>(emptyMap())
    val operations: StateFlow<Map<String, PackageOpProgress>> = _operations.asStateFlow()

    private val refreshCallbacks = ConcurrentHashMap<String, () -> Unit>()

    private fun opKey(profileId: String, packageId: String) = "$profileId:$packageId"

    fun registerRefreshCallback(profileId: String, callback: () -> Unit) {
        refreshCallbacks[profileId] = callback
    }

    fun startInstallOrUpgrade(
        context: Context,
        workspace: ConnectedWorkspace,
        entry: NasPackageCatalogItem,
        taskCenter: WorkspaceTaskCenter? = null,
    ) {
        val profileId = workspace.profile.id
        val key = opKey(profileId, entry.id)
        if (_operations.value[key]?.isActive == true) return

        val appContext = context.applicationContext
        val isUpgrade = entry.isInstalled
        val repository = NasAdminRepository(workspace)

        val taskId = taskCenter?.register(
            WorkspaceTask(
                profileId = profileId,
                profileName = workspace.profile.name,
                kind = WorkspaceTaskKind.PACKAGE_UPLOAD,
                title = entry.name,
                detail = entry.version,
                completedBytes = 0L,
                totalBytes = 100L,
                status = WorkspaceTaskStatus.RUNNING,
            ),
        )

        updateOp(
            key,
            PackageOpProgress(
                profileId = profileId,
                packageId = entry.id,
                packageName = entry.name,
                isUpgrade = isUpgrade,
                phase = PackageInstallPhase.CHECKING,
                progress = 0.05f,
                targetVersion = entry.version,
            ),
        )

        scope.launch {
            val result = repository.installOrUpgradePackage(entry) { phase, fraction ->
                updateOp(
                    key,
                    PackageOpProgress(
                        profileId = profileId,
                        packageId = entry.id,
                        packageName = entry.name,
                        isUpgrade = isUpgrade,
                        phase = phase,
                        progress = fraction,
                        targetVersion = entry.version,
                    ),
                )
                if (taskId != null && fraction != null) {
                    taskCenter.updateProgress(taskId, (fraction * 100f).toLong().coerceIn(0L, 100L), 100L)
                }
            }

            when (result) {
                is MutationResult.ConfirmedSuccess -> {
                    updateOp(
                        key,
                        PackageOpProgress(
                            profileId = profileId,
                            packageId = entry.id,
                            packageName = entry.name,
                            isUpgrade = isUpgrade,
                            phase = PackageInstallPhase.COMPLETED,
                            progress = 1f,
                            targetVersion = entry.version,
                        ),
                    )
                    taskId?.let { taskCenter.finish(it, WorkspaceTaskStatus.COMPLETED, completedBytes = 100L) }
                    refreshCallbacks[profileId]?.invoke()
                    delay(4_000)
                    clearIfTerminal(key)
                }
                is MutationResult.ConfirmedFailure -> {
                    val msg = result.failure.localize(appContext).message
                    updateOp(
                        key,
                        PackageOpProgress(
                            profileId = profileId,
                            packageId = entry.id,
                            packageName = entry.name,
                            isUpgrade = isUpgrade,
                            phase = PackageInstallPhase.FAILED,
                            targetVersion = entry.version,
                            errorMessage = msg,
                        ),
                    )
                    taskId?.let { taskCenter.finish(it, WorkspaceTaskStatus.FAILED, errorMessage = msg) }
                }
                is MutationResult.PermissionDenied -> {
                    val msg = result.failure.localize(appContext).message
                    updateOp(
                        key,
                        PackageOpProgress(
                            profileId = profileId,
                            packageId = entry.id,
                            packageName = entry.name,
                            isUpgrade = isUpgrade,
                            phase = PackageInstallPhase.FAILED,
                            targetVersion = entry.version,
                            errorMessage = msg,
                        ),
                    )
                    taskId?.let { taskCenter.finish(it, WorkspaceTaskStatus.FAILED, errorMessage = msg) }
                }
                is MutationResult.Unsupported -> {
                    val msg = result.failure.localize(appContext).message
                    updateOp(
                        key,
                        PackageOpProgress(
                            profileId = profileId,
                            packageId = entry.id,
                            packageName = entry.name,
                            isUpgrade = isUpgrade,
                            phase = PackageInstallPhase.FAILED,
                            targetVersion = entry.version,
                            errorMessage = msg,
                        ),
                    )
                    taskId?.let { taskCenter.finish(it, WorkspaceTaskStatus.FAILED, errorMessage = msg) }
                }
                is MutationResult.SubmittedButUnverified -> {
                    val msg = result.failure.localize(appContext).message
                    updateOp(
                        key,
                        PackageOpProgress(
                            profileId = profileId,
                            packageId = entry.id,
                            packageName = entry.name,
                            isUpgrade = isUpgrade,
                            phase = PackageInstallPhase.FAILED,
                            targetVersion = entry.version,
                            errorMessage = msg,
                        ),
                    )
                    taskId?.let { taskCenter.finish(it, WorkspaceTaskStatus.UNVERIFIED, errorMessage = msg) }
                    refreshCallbacks[profileId]?.invoke()
                }
                else -> {
                    updateOp(
                        key,
                        PackageOpProgress(
                            profileId = profileId,
                            packageId = entry.id,
                            packageName = entry.name,
                            isUpgrade = isUpgrade,
                            phase = PackageInstallPhase.FAILED,
                            targetVersion = entry.version,
                        ),
                    )
                    taskId?.let { taskCenter.finish(it, WorkspaceTaskStatus.UNVERIFIED) }
                }
            }
        }
    }

    fun dismissResult(profileId: String, packageId: String) {
        val key = opKey(profileId, packageId)
        _operations.update { current ->
            if (current[key]?.isActive == true) current else current - key
        }
    }

    private fun updateOp(key: String, state: PackageOpProgress) {
        _operations.update { it + (key to state) }
    }

    private fun clearIfTerminal(key: String) {
        _operations.update { current ->
            if (current[key]?.isActive == false) current - key else current
        }
    }
}
