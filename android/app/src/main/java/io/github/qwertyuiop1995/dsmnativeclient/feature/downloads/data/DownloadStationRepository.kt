package io.github.qwertyuiop1995.dsmnativeclient.feature.downloads.data

import io.github.qwertyuiop1995.dsmnativeclient.core.model.MutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.model.toMutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.domain.ApiCapability
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmErrorKind
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.network.arrayValue
import io.github.qwertyuiop1995.dsmnativeclient.network.encodeParameter
import io.github.qwertyuiop1995.dsmnativeclient.network.int
import io.github.qwertyuiop1995.dsmnativeclient.network.long
import io.github.qwertyuiop1995.dsmnativeclient.network.objectValue
import io.github.qwertyuiop1995.dsmnativeclient.network.string
import java.io.InputStream
import kotlinx.coroutines.delay
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.booleanOrNull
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
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap,
                method = if (pause) "pause" else "resume",
                preferredVersion = 1,
                oneShot = true,
                parameters = mapOf("id" to taskIds.joinToString(",")),
            )
            MutationResult.ConfirmedSuccess(Unit)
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
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "edit", preferredVersion = 2, oneShot = true,
                parameters = mapOf(
                    "id" to taskId,
                    "destination" to destination.trim().trimStart('/'),
                ),
            )
            MutationResult.ConfirmedSuccess(Unit)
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
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "delete", preferredVersion = 1, oneShot = true,
                parameters = mapOf(
                    "id" to taskIds.joinToString(","),
                    "force_complete" to moveIncompleteFiles.toString(),
                ),
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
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

        private fun mapNumericTaskStatus(code: Int): String = when (code) {
            1 -> "waiting"
            2 -> "downloading"
            3 -> "paused"
            4 -> "finishing"
            5 -> "finished"
            8 -> "seeding"
            101 -> "error"
            else -> "status_$code"
        }
    }
}
