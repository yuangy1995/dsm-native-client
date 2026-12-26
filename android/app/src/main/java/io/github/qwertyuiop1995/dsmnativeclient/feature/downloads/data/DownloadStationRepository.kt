package io.github.qwertyuiop1995.dsmnativeclient.feature.downloads.data

import io.github.qwertyuiop1995.dsmnativeclient.core.model.MutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.model.toMutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.domain.ApiCapability
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmErrorKind
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.network.arrayValue
import io.github.qwertyuiop1995.dsmnativeclient.network.dsmApiFailure
import io.github.qwertyuiop1995.dsmnativeclient.network.encodeParameter
import io.github.qwertyuiop1995.dsmnativeclient.network.int
import io.github.qwertyuiop1995.dsmnativeclient.network.long
import io.github.qwertyuiop1995.dsmnativeclient.network.objectValue
import io.github.qwertyuiop1995.dsmnativeclient.network.string
import io.github.qwertyuiop1995.dsmnativeclient.network.supportsJsonVersion
import io.github.qwertyuiop1995.dsmnativeclient.network.usesJsonRequestFormat
import java.io.InputStream
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.delay
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.intOrNull
import kotlinx.serialization.json.jsonPrimitive

data class DownloadTaskItem(
    val id: String,
    val title: String,
    val size: Long,
    val status: String,
    val type: String,
    val username: String,
    val destination: String,
    val downloadedBytes: Long,
    val uploadedBytes: Long,
    val speedDownload: Long,
    val speedUpload: Long,
) {
    val progress: Float
        get() = if (size > 0) (downloadedBytes.toFloat() / size.toFloat()).coerceIn(0f, 1f) else 0f
}

data class DownloadStats(
    val downloadSpeed: Long,
    val uploadSpeed: Long,
)

data class DownloadSettings(
    val defaultDestination: String,
    val btMaxDownload: Int,
    val btMaxUpload: Int,
    val httpMaxDownload: Int,
    val unzipEnabled: Boolean,
    val scheduleEnabled: Boolean,
)

data class RssSite(
    val id: Int,
    val title: String,
    val isUpdating: Boolean,
)

data class RssFeedItem(
    val title: String,
    val downloadUri: String,
    val size: String,
)

data class BtSearchResult(
    val title: String,
    val downloadUri: String,
    val size: Long,
    val seeds: Int,
    val leechs: Int,
)

/**
 * Download Station 仓储：优先使用官方公开 SYNO.DownloadStation.*，不可用时回退 SYNO.DownloadStation2.*。
 */
class DownloadStationRepository(
    private val workspace: ConnectedWorkspace,
    private val completePollIntervalMs: Long = 1_500L,
    private val completePollMaxAttempts: Int = 40,
) {
    private fun requireCap(name: String, requiredVersion: Int? = null): ApiCapability {
        val cap = workspace.capability(name)
            ?: throw DsmFailure(102, "Download Station is unavailable", "Install or enable Download Station.", kind = DsmErrorKind.FEATURE_UNSUPPORTED)
        if (requiredVersion != null && requiredVersion !in cap.minVersion..cap.maxVersion) {
            throw DsmFailure(104, "Version unsupported", "Update Download Station.", kind = DsmErrorKind.PACKAGE_VERSION_UNSUPPORTED)
        }
        return cap
    }

    suspend fun getStats(): DownloadStats {
        val publicCap = workspace.capability("SYNO.DownloadStation.Statistic")
        if (publicCap != null) {
            val data = workspace.api.call(workspace.resolvedProfile, workspace.session, publicCap, "getinfo", preferredVersion = 1)
            return DownloadStats(
                downloadSpeed = data.long("speed_download") ?: 0L,
                uploadSpeed = data.long("speed_upload") ?: 0L,
            )
        }
        val fallbackCap = requireCap("SYNO.DownloadStation2.Task.Statistic", 1)
        val data = workspace.api.call(workspace.resolvedProfile, workspace.session, fallbackCap, "get", preferredVersion = 1)
        return DownloadStats(
            downloadSpeed = data.long("download_rate") ?: 0L,
            uploadSpeed = data.long("upload_rate") ?: 0L,
        )
    }

    suspend fun listTasks(offset: Int = 0, limit: Int = 500): List<DownloadTaskItem> {
        val publicCap = workspace.capability("SYNO.DownloadStation.Task")
        if (publicCap != null) {
            val data = workspace.api.call(
                workspace.resolvedProfile, workspace.session, publicCap, "list", preferredVersion = 1,
                parameters = mapOf(
                    "offset" to offset.toString(),
                    "limit" to limit.toString(),
                    "additional" to "detail,transfer",
                ),
            )
            return data.arrayValue("tasks").mapNotNull { (it as? JsonObject)?.toTaskItem() }
        }
        val fallbackCap = requireCap("SYNO.DownloadStation2.Task")
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, fallbackCap, "list", preferredVersion = 2,
            parameters = mapOf(
                "offset" to offset.toString(),
                "limit" to limit.toString(),
                "type" to "[]",
                "type_inverse" to "true",
                "additional" to """["detail","transfer"]""",
            ),
        )
        return data.arrayValue("task").mapNotNull { (it as? JsonObject)?.toTaskItem() }
    }

    /** 链接创建固定使用 v3，避免降级静默丢失 destination。 */
    suspend fun createFromUri(uri: String, destination: String? = null): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.DownloadStation.Task", requiredVersion = 3)
            submitted = true
            val normalizedDest = destination?.trim()?.trimStart('/')?.takeIf { it.isNotEmpty() }
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "create", preferredVersion = 3, oneShot = true,
                parameters = buildMap {
                    put("uri", uri.trim())
                    normalizedDest?.let { put("destination", it) }
                },
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun createFromFile(
        filename: String,
        contentType: String?,
        contentLength: Long,
        destination: String?,
        openInputStream: () -> InputStream,
    ): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.DownloadStation.Task")
            val normalizedDest = destination?.trim()?.trimStart('/')?.takeIf { it.isNotEmpty() }
            val version = if (normalizedDest == null) 1 else 2
            if (version !in cap.minVersion..cap.maxVersion) {
                throw DsmFailure(104, "Version unsupported", "Update Download Station.", kind = DsmErrorKind.PACKAGE_VERSION_UNSUPPORTED)
            }
            submitted = true
            workspace.api.uploadMultipart(
                profile = workspace.resolvedProfile,
                session = workspace.session,
                capability = cap,
                version = version,
                method = "create",
                formFields = buildMap {
                    normalizedDest?.let { put("destination", it) }
                },
                filePartName = "file",
                filename = filename,
                contentType = contentType,
                contentLength = contentLength,
                openInputStream = openInputStream,
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun pauseOrResume(taskIds: List<String>, pause: Boolean): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.DownloadStation.Task", 1)
            submitted = true
            val data = workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap,
                method = if (pause) "pause" else "resume",
                preferredVersion = 1,
                oneShot = true,
                parameters = mapOf("id" to taskIds.joinToString(",")),
            )
            verifyPerItemTaskMutation(data, taskIds)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    /** 编辑保存位置固定使用 Task v2。 */
    suspend fun editDestination(taskId: String, destination: String): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.DownloadStation.Task", 2)
            submitted = true
            val data = workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "edit", preferredVersion = 2, oneShot = true,
                parameters = mapOf(
                    "id" to taskId,
                    "destination" to destination.trim().trimStart('/'),
                ),
            )
            verifyPerItemTaskMutation(data, listOf(taskId))
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    /** force_complete=false 移除任务；force_complete=true 请求将未完成文件移入目标目录。 */
    suspend fun deleteTasks(taskIds: List<String>, moveIncompleteFiles: Boolean): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.DownloadStation.Task", 1)
            submitted = true
            val data = workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "delete", preferredVersion = 1, oneShot = true,
                parameters = mapOf(
                    "id" to taskIds.joinToString(","),
                    "force_complete" to moveIncompleteFiles.toString(),
                ),
            )
            verifyPerItemTaskMutation(data, taskIds)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    /** 仅当能力发现确认 SYNO.DownloadStation2.Task.Complete v1 且为 JSON 格式可用时开放结束做种入口。 */
    fun supportsFinishSeeding(): Boolean =
        workspace.capability("SYNO.DownloadStation2.Task.Complete")?.supportsJsonVersion(1) == true

    /**
     * 结束做种（SYNO.DownloadStation2.Task.Complete v1 异步三步：start -> status -> stop）。
     * 提交前核实目标均为 seeding 且已下载字节大于 0，结束后回读任务列表确认已变为 finished。
     */
    suspend fun finishSeeding(taskIds: List<String>): MutationResult<Unit> {
        val targets = taskIds.map { it.trim() }.filter { it.isNotEmpty() }.distinct()
        if (targets.isEmpty()) {
            return MutationResult.ConfirmedFailure(
                DsmFailure(null, "No download task selected", "Select a seeding task and try again.", kind = DsmErrorKind.REQUEST_FAILED),
            )
        }
        var submitted = false
        return try {
            val cap = requireCap("SYNO.DownloadStation2.Task.Complete", requiredVersion = 1)
            if (!cap.usesJsonRequestFormat()) {
                throw DsmFailure(102, "Download Station is unavailable", "Install or enable Download Station.", kind = DsmErrorKind.FEATURE_UNSUPPORTED)
            }
            val currentById = listTasks().associateBy { it.id }
            val invalidTarget = targets.any { id ->
                val item = currentById[id]
                item == null || !item.status.equals("seeding", ignoreCase = true) || item.downloadedBytes <= 0L
            }
            if (invalidTarget) {
                return MutationResult.ConfirmedFailure(
                    DsmFailure(null, "Task cannot finish seeding", "Refresh tasks and check the task status.", kind = DsmErrorKind.CHANGE_NOT_CONFIRMED),
                )
            }
            submitted = true
            val startData = workspace.api.call(
                workspace.resolvedProfile,
                workspace.session,
                cap,
                method = "start",
                preferredVersion = 1,
                oneShot = true,
                parameters = mapOf("id" to JsonArray(targets.map(::JsonPrimitive)).toString()),
            )
            val asyncTaskId = startData.string("task_id")?.takeIf { it.isNotBlank() }
                ?: throw DsmFailure(null, "The NAS returned an invalid response", "Refresh tasks and check the result.", kind = DsmErrorKind.INVALID_RESPONSE)
            var pollFailure: Throwable? = null
            var stopFailure: DsmFailure? = null
            try {
                var finished = false
                for (attempt in 0 until completePollMaxAttempts) {
                    if (attempt > 0 && completePollIntervalMs > 0L) {
                        delay(completePollIntervalMs)
                    }
                    val statusData = workspace.api.call(
                        workspace.resolvedProfile,
                        workspace.session,
                        cap,
                        method = "status",
                        preferredVersion = 1,
                        parameters = mapOf("task_id" to cap.encodeParameter(asyncTaskId)),
                    )
                    if (statusData["finish"]?.jsonPrimitive?.booleanOrNull == true) {
                        val objErrCode = statusData.objectValue("error")?.int("code")
                        val scalarErrCode = (statusData["error"] as? JsonPrimitive)?.intOrNull
                        val errCode = (objErrCode ?: scalarErrCode)?.takeIf { it != 0 }
                        if (errCode != null) {
                            throw dsmApiFailure(errCode)
                        }
                        if (statusData["success"]?.jsonPrimitive?.booleanOrNull == false) {
                            throw dsmApiFailure(null)
                        }
                        finished = true
                        break
                    }
                }
                if (!finished) {
                    throw DsmFailure(null, "Task mutation unverified", "Refresh tasks to check the result.", kind = DsmErrorKind.CHANGE_NOT_CONFIRMED)
                }
            } catch (error: Throwable) {
                pollFailure = error
                throw error
            } finally {
                val stopResult = withContext(NonCancellable) {
                    runCatching {
                        workspace.api.call(
                            workspace.resolvedProfile,
                            workspace.session,
                            cap,
                            method = "stop",
                            preferredVersion = 1,
                            parameters = mapOf("task_id" to cap.encodeParameter(asyncTaskId)),
                        )
                    }
                }
                if (pollFailure == null) {
                    stopResult.exceptionOrNull()?.let { err ->
                        when (err) {
                            is CancellationException -> throw err
                            is DsmFailure -> {
                                if (err.kind == DsmErrorKind.SESSION_EXPIRED || err.kind == DsmErrorKind.PERMISSION_DENIED) {
                                    throw err
                                }
                                stopFailure = err
                            }
                            else -> throw err
                        }
                    }
                }
            }
            val refreshedById = try {
                listTasks().associateBy { it.id }
            } catch (readbackError: DsmFailure) {
                if (readbackError.kind == DsmErrorKind.SESSION_EXPIRED || readbackError.kind == DsmErrorKind.PERMISSION_DENIED) {
                    return readbackError.toMutationResult(submitted = true)
                }
                return MutationResult.SubmittedButUnverified(stopFailure ?: readbackError)
            }
            val verifiedFinished = targets.all { id ->
                refreshedById[id]?.status?.equals("finished", ignoreCase = true) == true
            }
            if (!verifiedFinished) {
                MutationResult.SubmittedButUnverified(
                    stopFailure ?: DsmFailure(null, "Task mutation unverified", "Refresh tasks to check the result.", kind = DsmErrorKind.CHANGE_NOT_CONFIRMED),
                )
            } else {
                MutationResult.ConfirmedSuccess(Unit)
            }
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    /** 校验 SYNO.DownloadStation.Task 写接口逐项回执 [{id, error}]，防止单项 error != 0 被误报成功。 */
    private fun verifyPerItemTaskMutation(data: JsonObject, expectedIds: List<String>): MutationResult<Unit> {
        val rows = data.arrayValue("_array").mapNotNull { it as? JsonObject }
        if (rows.isEmpty()) return MutationResult.ConfirmedSuccess(Unit)
        val firstError = rows.firstNotNullOfOrNull { row -> row.int("error")?.takeIf { it != 0 } }
        if (firstError != null) {
            return dsmApiFailure(firstError).toMutationResult(submitted = true)
        }
        val returnedIds = rows.mapNotNull { it.string("id") }.toSet()
        if (expectedIds.isNotEmpty() && returnedIds.isNotEmpty() && expectedIds.any { it !in returnedIds }) {
            return MutationResult.SubmittedButUnverified(
                DsmFailure(null, "Task mutation unverified", "Refresh tasks to check the result.", kind = DsmErrorKind.CHANGE_NOT_CONFIRMED),
            )
        }
        return MutationResult.ConfirmedSuccess(Unit)
    }

    suspend fun listRssSites(): List<RssSite> {
        val cap = requireCap("SYNO.DownloadStation.RSS.Site", 1)
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 1,
            parameters = mapOf("offset" to "0", "limit" to "200"),
        )
        val list = data.arrayValue("sites").ifEmpty { data.arrayValue("site") }
        return list.mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            RssSite(
                id = obj.int("id") ?: return@mapNotNull null,
                title = obj.string("title").orEmpty(),
                isUpdating = obj["is_updating"]?.jsonPrimitive?.booleanOrNull == true,
            )
        }
    }

    suspend fun refreshRssSite(siteId: Int): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.DownloadStation.RSS.Site", 1)
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "refresh", preferredVersion = 1,
                parameters = mapOf("id" to siteId.toString()),
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun listRssFeeds(siteId: Int): List<RssFeedItem> {
        val cap = requireCap("SYNO.DownloadStation.RSS.Feed", 1)
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 1,
            parameters = mapOf("id" to siteId.toString(), "offset" to "0", "limit" to "100"),
        )
        return data.arrayValue("feeds").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            RssFeedItem(
                title = obj.string("title") ?: return@mapNotNull null,
                downloadUri = obj.string("download_uri") ?: return@mapNotNull null,
                size = obj.string("size").orEmpty(),
            )
        }
    }

    suspend fun btSearch(keyword: String): List<BtSearchResult> {
        val cap = requireCap("SYNO.DownloadStation.BTSearch", 1)
        val taskId = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "start", preferredVersion = 1,
            parameters = mapOf("keyword" to keyword.trim(), "module" to "enabled"),
        ).string("taskid") ?: return emptyList()
        try {
            var results = emptyList<BtSearchResult>()
            repeat(15) {
                val data = workspace.api.call(
                    workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 1,
                    parameters = mapOf("taskid" to taskId, "offset" to "0", "limit" to "50"),
                )
                results = data.arrayValue("items").mapNotNull { entry ->
                    val obj = entry as? JsonObject ?: return@mapNotNull null
                    BtSearchResult(
                        title = obj.string("title") ?: return@mapNotNull null,
                        downloadUri = obj.string("download_uri") ?: return@mapNotNull null,
                        size = obj.long("size") ?: 0L,
                        seeds = obj.int("seeds") ?: 0,
                        leechs = obj.int("leechs") ?: 0,
                    )
                }
                if (data["finished"]?.jsonPrimitive?.booleanOrNull == true) return results
                delay(400)
            }
            return results
        } finally {
            runCatching {
                workspace.api.call(
                    workspace.resolvedProfile, workspace.session, cap, "clean", preferredVersion = 1,
                    parameters = mapOf("taskid" to taskId),
                )
            }
        }
    }

    suspend fun getSettings(): DownloadSettings {
        val infoCap = requireCap("SYNO.DownloadStation.Info")
        val cfg = workspace.api.call(workspace.resolvedProfile, workspace.session, infoCap, "getconfig", preferredVersion = 2)
        val sched = runCatching {
            val sCap = requireCap("SYNO.DownloadStation.Schedule", 1)
            workspace.api.call(workspace.resolvedProfile, workspace.session, sCap, "getconfig", preferredVersion = 1)
        }.getOrNull()
        return DownloadSettings(
            defaultDestination = cfg.string("default_destination").orEmpty(),
            btMaxDownload = cfg.int("bt_max_download") ?: 0,
            btMaxUpload = cfg.int("bt_max_upload") ?: 0,
            httpMaxDownload = cfg.int("http_max_download") ?: 0,
            unzipEnabled = cfg["unzip_service_enabled"]?.jsonPrimitive?.booleanOrNull == true,
            scheduleEnabled = sched?.get("enabled")?.jsonPrimitive?.booleanOrNull == true,
        )
    }

    internal companion object {
        fun JsonObject.toTaskItem(): DownloadTaskItem? {
            val id = string("id") ?: return null
            val add = objectValue("additional")
            val detail = add?.objectValue("detail")
            val transfer = add?.objectValue("transfer")
            val rawStatus = int("status")?.let(::mapNumericTaskStatus) ?: string("status") ?: "unknown"
            return DownloadTaskItem(
                id = id,
                title = string("title") ?: id,
                size = long("size") ?: 0L,
                status = rawStatus,
                type = string("type").orEmpty(),
                username = string("username").orEmpty(),
                destination = detail?.string("destination").orEmpty(),
                downloadedBytes = transfer?.long("size_downloaded") ?: 0L,
                uploadedBytes = transfer?.long("size_uploaded") ?: 0L,
                speedDownload = transfer?.long("speed_download") ?: 0L,
                speedUpload = transfer?.long("speed_upload") ?: 0L,
            )
        }

        /** 完整对齐官方 download.js TASK_STATUS_INT 枚举映射（1..15 及 >=101 错误码）。 */
        private fun mapNumericTaskStatus(code: Int): String = when (code) {
            1 -> "waiting"
            2 -> "downloading"
            3 -> "paused"
            4 -> "finishing"
            5 -> "finished"
            6 -> "hash_checking"
            7 -> "pre_seeding"
            8 -> "seeding"
            9 -> "filehosting_waiting"
            10 -> "extracting"
            11 -> "preprocessing"
            12 -> "preprocesspass"
            13 -> "downloaded"
            14 -> "postprocessing"
            15 -> "captcha_needed"
            101 -> "error"
            102 -> "broken_link"
            103 -> "dest_not_exist"
            else -> if (code >= 101) "error" else "status_$code"
        }
    }
}
