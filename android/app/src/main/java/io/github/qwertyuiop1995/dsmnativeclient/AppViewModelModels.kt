package io.github.qwertyuiop1995.dsmnativeclient

import android.net.Uri
import io.github.qwertyuiop1995.dsmnativeclient.data.DsmRepository
import io.github.qwertyuiop1995.dsmnativeclient.data.PersistedVirtualMachineImageImportStage
import io.github.qwertyuiop1995.dsmnativeclient.domain.DownloadSettings
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmErrorKind
import io.github.qwertyuiop1995.dsmnativeclient.domain.FilePage
import io.github.qwertyuiop1995.dsmnativeclient.domain.FileServerMutationExpectedOutput
import io.github.qwertyuiop1995.dsmnativeclient.domain.FileServerMutationTarget
import io.github.qwertyuiop1995.dsmnativeclient.domain.Module
import io.github.qwertyuiop1995.dsmnativeclient.domain.MutationResult
import io.github.qwertyuiop1995.dsmnativeclient.domain.NasProfile
import io.github.qwertyuiop1995.dsmnativeclient.domain.OpaqueWorkspaceTarget
import io.github.qwertyuiop1995.dsmnativeclient.network.ConnectionStatus
import kotlinx.coroutines.flow.map

data class LoginState(
    val profiles: List<NasProfile> = emptyList(),
    val selectedProfileId: String? = null,
    val savedPassword: String = "",
    val rememberPassword: Boolean = false,
    val autoLoginEnabled: Boolean = false,
    val isConnecting: Boolean = false,
    val connectionStatus: ConnectionStatus? = null,
    val error: DsmFailure? = null,
    val needsOtp: Boolean = false,
    val pendingCertificateReview: io.github.qwertyuiop1995.dsmnativeclient.domain.DsmCertificateReview? = null,
)

data class VirtualMachineLocalImageImportUiState(
    val id: String,
    val imageName: String,
    val stage: PersistedVirtualMachineImageImportStage,
    val canRetry: Boolean,
    val needsReview: Boolean,
    val canRemove: Boolean,
)

sealed interface Loadable<out T> {
    data object Idle : Loadable<Nothing>
    data object Loading : Loadable<Nothing>
    data class Ready<T>(val value: T) : Loadable<T>
    data class Failed(val error: DsmFailure) : Loadable<Nothing>
}

internal enum class WorkspaceNavigationResult {
    APPLIED,
    ALREADY_SELECTED,
    REJECTED,
    DEFERRED,
}

internal fun shouldStopVirtualMachineTaskPollingAfterNavigation(
    previousModule: Module,
    nextModule: Module,
    result: WorkspaceNavigationResult,
): Boolean = previousModule == Module.VIRTUAL_MACHINES &&
    nextModule != Module.VIRTUAL_MACHINES && result == WorkspaceNavigationResult.APPLIED

internal fun Loadable<FilePage>.withFavoritePaths(paths: Set<String>): Loadable<FilePage> =
    (this as? Loadable.Ready)?.let { ready ->
        Loadable.Ready(
            ready.value.copy(
                items = ready.value.items.map { item ->
                    item.copy(isFavorite = item.path in paths)
                },
            ),
        )
    } ?: this


internal data class FileStationMutationClaim(
    val repository: DsmRepository,
    val profileId: String,
    val target: FileStationMutationTarget,
    val generation: Long,
    val verifyOnRefresh: Boolean = true,
)

internal enum class FileStationMutationRefresh {
    FILE_BROWSER,
    PHOTOS,
    FAVORITES,
    SHARE_LINKS,
    TEXT_PREVIEW,
}


internal data class FileUploadPreflightClaim(
    val repository: DsmRepository,
    val token: FileUploadPreflightToken,
)

internal data class FileServerTransferClaim(
    val repository: DsmRepository,
    val profileId: String,
    val sourceModule: Module,
    val taskId: String,
    val target: FileServerMutationTarget,
    val generation: Long,
)

internal data class FileServerMutationExecution(
    val result: MutationResult,
    val expectedOutputs: List<FileServerMutationExpectedOutput>,
)


enum class PreviewOwner { FILES, PHOTOS }


internal data class DownloadRssRefreshClaim(
    val repository: DsmRepository,
    val profileId: String,
    val target: DownloadRssRefreshTarget,
    val generation: Long,
)

internal data class DownloadSettingsMutationClaim(
    val repository: DsmRepository,
    val profileId: String,
    val generation: Long,
    val baseline: DownloadSettings,
    val desired: DownloadSettings,
)



internal data class VirtualMachineLocalImagePreparation(
    val profileId: String,
    val uri: Uri,
    val contentType: String?,
    val displayName: String,
)

/**
 * 对象外链在 ViewModel 内短暂保留的解析上下文。
 *
 * URI 只携带令牌；这里的目标来自加密资料存储，绝不进入 Activity Bundle 或持久 UI 状态。
 */
internal data class OpaqueExternalNavigationRequest(
    val token: String,
    val profileId: String,
    val target: OpaqueWorkspaceTarget,
    val repository: DsmRepository,
    val generation: Long,
    var phase: OpaqueExternalNavigationPhase,
)

internal enum class OpaqueExternalNavigationPhase {
    RESOLVING,
    RETRYABLE,
    WAITING_FOR_PREVIEW_DISCARD,
    APPLIED,
    REJECTED,
}

internal enum class OpaqueExternalNavigationResolution {
    APPLIED,
    DEFERRED,
    REJECTED,
    STALE,
}

internal sealed interface WorkspacePageLinkDestination {
    data class Fixed(val uri: String) : WorkspacePageLinkDestination
    data class Opaque(val target: OpaqueWorkspaceTarget) : WorkspacePageLinkDestination
    data object Unavailable : WorkspacePageLinkDestination
}

internal fun downloadControlTargetChangedFailure(): DsmFailure = DsmFailure(
    code = null,
    message = "The download task changed before confirmation",
    recovery = "Review the current task state before confirming the action again.",
    kind = DsmErrorKind.CHANGE_NOT_CONFIRMED,
)
