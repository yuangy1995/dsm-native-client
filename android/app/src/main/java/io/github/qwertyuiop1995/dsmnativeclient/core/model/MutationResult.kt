package io.github.qwertyuiop1995.dsmnativeclient.core.model

import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmErrorKind
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure

/**
 * 跨端统一写操作结果规范（对应 docs/api/reference/common.md）。
 * 所有写操作保留显式状态，网络中断或超时进入 SubmittedButUnverified，禁止盲目重放。
 */
sealed interface MutationResult<out T> {
    data class ConfirmedSuccess<T>(val value: T) : MutationResult<T>
    data class ConfirmedFailure(val failure: DsmFailure) : MutationResult<Nothing>
    data class PermissionDenied(val failure: DsmFailure) : MutationResult<Nothing>
    data class Unsupported(val failure: DsmFailure) : MutationResult<Nothing>
    data class SubmittedButUnverified(val failure: DsmFailure) : MutationResult<Nothing>
    data class PartialSuccess<T>(val succeeded: List<T>, val failed: List<Pair<String, DsmFailure>>) : MutationResult<T>
    data object CancelledBeforeSubmission : MutationResult<Nothing>
    data object CancellationRequestedAfterSubmission : MutationResult<Nothing>
}

fun DsmFailure.toMutationResult(submitted: Boolean): MutationResult<Nothing> = when {
    kind == DsmErrorKind.PERMISSION_DENIED -> MutationResult.PermissionDenied(this)
    kind == DsmErrorKind.FEATURE_UNSUPPORTED || kind == DsmErrorKind.PACKAGE_VERSION_UNSUPPORTED ->
        MutationResult.Unsupported(this)
    submitted && (kind == DsmErrorKind.CONNECTION_FAILED || kind == DsmErrorKind.RATE_LIMITED ||
        kind == DsmErrorKind.INVALID_RESPONSE || kind == DsmErrorKind.CHANGE_NOT_CONFIRMED) ->
        MutationResult.SubmittedButUnverified(this)
    else -> MutationResult.ConfirmedFailure(this)
}

enum class ConnectionRoute {
    LOCAL_DIRECT,
    EXTERNAL_DIRECT,
    QUICK_CONNECT_LAN,
    QUICK_CONNECT_WAN,
    QUICK_CONNECT_RELAY,
}

enum class WorkspaceSection {
    FILES,
    PHOTOS,
    CHAT,
    DOWNLOADS,
    CONTAINERS,
    VMS,
    NAS_ADMIN,
    SETTINGS,
}

/** 仅登记客户端已有内置模块授权键，避免保留无关会话隐私字段。 */
enum class DsmDesktopApplication(val apiKey: String) {
    FILES("SYNO.SDS.App.FileStation3.Instance"),
    CHAT("SYNO.SDS.Chat.Application"),
    DOWNLOADS("SYNO.SDS.DownloadStation.Application"),
    CONTAINERS("SYNO.SDS.ContainerManager.Application"),
    VIRTUAL_MACHINES("SYNO.SDS.Virtualization.Application"),
    NAS_ADMIN("SYNO.SDS.AdminCenter.Application"),
}

data class DsmDesktopAppPrivileges(
    val applications: Map<DsmDesktopApplication, Boolean>,
    val isAdministrator: Boolean,
) {
    fun isAllowed(application: DsmDesktopApplication): Boolean = applications[application] == true
}
