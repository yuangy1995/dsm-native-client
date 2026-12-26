package io.github.qwertyuiop1995.dsmnativeclient.feature.files.data

import io.github.qwertyuiop1995.dsmnativeclient.core.model.MutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.model.toMutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.domain.ApiCapability
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmErrorKind
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.model.*
import io.github.qwertyuiop1995.dsmnativeclient.network.arrayValue
import io.github.qwertyuiop1995.dsmnativeclient.network.encodeParameter
import io.github.qwertyuiop1995.dsmnativeclient.network.int
import io.github.qwertyuiop1995.dsmnativeclient.network.long
import io.github.qwertyuiop1995.dsmnativeclient.network.objectValue
import io.github.qwertyuiop1995.dsmnativeclient.network.string
import java.io.File
import java.io.InputStream
import java.io.OutputStream
import kotlinx.coroutines.delay
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.doubleOrNull
import kotlinx.serialization.json.jsonPrimitive

/**
 * File Station 全量读写与跨 NAS 编排仓储，严格遵循 docs/api/reference/files.md。
 */
class FileStationRepository(
    private val workspace: ConnectedWorkspace,
) {
    private val json = Json { ignoreUnknownKeys = true }

    private fun requireCap(name: String, requiredVersion: Int? = null): ApiCapability {
        val cap = workspace.capability(name)
            ?: throw DsmFailure(102, "Feature unsupported", "Update DSM or File Station.", kind = DsmErrorKind.FEATURE_UNSUPPORTED)
        if (requiredVersion != null && requiredVersion !in cap.minVersion..cap.maxVersion) {
            throw DsmFailure(104, "Version unsupported", "Update DSM or File Station.", kind = DsmErrorKind.PACKAGE_VERSION_UNSUPPORTED)
        }
        return cap
    }

    suspend fun listShares(offset: Int = 0, limit: Int = 200, ascending: Boolean = true): FilePage {
        val cap = requireCap("SYNO.FileStation.List")
        val data = workspace.api.call(
            profile = workspace.resolvedProfile,
            session = workspace.session,
            capability = cap,
            method = "list_share",
            preferredVersion = 2,
            parameters = mapOf(
                "offset" to offset.toString(),
                "limit" to limit.toString(),
                "sort_by" to cap.encodeParameter("name"),
                "sort_direction" to cap.encodeParameter(if (ascending) "asc" else "desc"),
                "additional" to """["real_path","size","owner","time","volume_status"]""",
            ),
        )
        val items = data.arrayValue("shares").mapNotNull { (it as? JsonObject)?.toFileItem(defaultDir = true) }
        return FilePage(items = items, offset = data.int("offset") ?: offset, total = data.int("total") ?: items.size)
    }

    suspend fun listFolder(
        folderPath: String,
        offset: Int = 0,
        limit: Int = 200,
        sortBy: FileSortField = FileSortField.NAME,
        ascending: Boolean = true,
        fileType: String = "all",
    ): FilePage {
        val cap = requireCap("SYNO.FileStation.List")
        val isVfs = folderPath.contains("://")
        suspend fun fetch(targetPath: String, minimalAdditional: Boolean): JsonObject {
            val params = buildMap {
                put("folder_path", cap.encodeParameter(targetPath))
                put("offset", offset.toString())
                put("limit", limit.toString())
                put("sort_by", cap.encodeParameter(sortBy.apiValue))
                put("sort_direction", cap.encodeParameter(if (ascending) "asc" else "desc"))
                if (fileType != "all") {
                    put("filetype", cap.encodeParameter(fileType))
                }
                put(
                    "additional",
                    if (minimalAdditional) {
                        """["size","time","type"]"""
                    } else {
                        """["real_path","size","owner","time","type"]"""
                    },
                )
            }
            return workspace.api.call(
                profile = workspace.resolvedProfile,
                session = workspace.session,
                capability = cap,
                method = "list",
                preferredVersion = 2,
                parameters = params,
            )
        }
        val data = try {
            fetch(folderPath, minimalAdditional = isVfs)
        } catch (error: DsmFailure) {
            if (isVfs && !folderPath.endsWith("/") && (error.code == 401 || error.code == 408)) {
                fetch("$folderPath/", minimalAdditional = true)
            } else {
                throw error
            }
        }
        val items = data.arrayValue("files").mapNotNull { (it as? JsonObject)?.toFileItem() }
        return FilePage(items = items, offset = data.int("offset") ?: offset, total = data.int("total") ?: items.size)
    }

    suspend fun getInfo(paths: List<String>): List<FileItem> {
        val cap = requireCap("SYNO.FileStation.List", requiredVersion = 2)
        val data = workspace.api.call(
            profile = workspace.resolvedProfile,
            session = workspace.session,
            capability = cap,
            method = "getinfo",
            preferredVersion = 2,
            parameters = mapOf(
                "path" to json.encodeToString(paths),
                "additional" to """["real_path","size","owner","time","perm","type","mount_point_type"]""",
            ),
        )
        return data.arrayValue("files").mapNotNull { (it as? JsonObject)?.toFileItem() }
    }

    suspend fun getThumbnail(path: String, size: String = "medium"): ByteArray {
        val cap = requireCap("SYNO.FileStation.Thumb")
        return workspace.api.readBinary(
            profile = workspace.resolvedProfile,
            session = workspace.session,
            capability = cap,
            preferredVersion = 2,
            method = "get",
            parameters = mapOf(
                "path" to cap.encodeParameter(path),
                "size" to cap.encodeParameter(size),
                "rotate" to "0",
            ),
            maximumBytes = 8L * 1024L * 1024L,
        )
    }

    suspend fun readPreviewBytes(path: String, maxBytes: Long = 16L * 1024L * 1024L): ByteArray {
        val cap = requireCap("SYNO.FileStation.Download")
        return workspace.api.readBinary(
            profile = workspace.resolvedProfile,
            session = workspace.session,
            capability = cap,
            preferredVersion = 2,
            method = "download",
            parameters = mapOf(
                "path" to json.encodeToString(listOf(path)),
                "mode" to cap.encodeParameter("open"),
            ),
            maximumBytes = maxBytes,
        )
    }

    suspend fun downloadToOutput(
        paths: List<String>,
        output: OutputStream,
        expectedBytes: Long?,
        range: LongRange? = null,
        initialBytes: Long = 0L,
        onProgress: (Long, Long?) -> Unit = { _, _ -> },
    ): Long {
        val cap = requireCap("SYNO.FileStation.Download")
        return workspace.api.downloadBinaryToOutput(
            profile = workspace.resolvedProfile,
            session = workspace.session,
            capability = cap,
            preferredVersion = 2,
            method = "download",
            parameters = mapOf(
                "path" to json.encodeToString(paths),
                "mode" to cap.encodeParameter("download"),
            ),
            output = output,
            expectedBytes = if (paths.size == 1) expectedBytes else null,
            range = range,
            initialBytes = initialBytes,
            onProgress = onProgress,
        )
    }

    suspend fun uploadFile(
        destinationFolder: String,
        filename: String,
        contentType: String?,
        contentLength: Long,
        overwrite: Boolean,
        openInputStream: () -> InputStream,
        onProgress: (Long, Long) -> Unit = { _, _ -> },
        isCancelled: () -> Boolean = { false },
    ): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.FileStation.Upload")
            submitted = true
            workspace.api.upload(
                profile = workspace.resolvedProfile,
                session = workspace.session,
                capability = cap,
                destinationPath = destinationFolder,
                filename = filename,
                contentType = contentType,
                contentLength = contentLength,
                overwrite = overwrite,
                openInputStream = openInputStream,
                onProgress = onProgress,
                isCancelled = isCancelled,
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    /** 文本编辑保存：先核对原件未发生外部修改，再上传并回读验证大小。 */
    suspend fun saveTextFile(
        item: FileItem,
        newContent: String,
    ): MutationResult<FileItem> {
        val parentPath = item.path.substringBeforeLast('/').ifEmpty { "/" }
        val bytes = newContent.toByteArray(Charsets.UTF_8)
        var submitted = false
        return try {
            val before = getInfo(listOf(item.path)).firstOrNull()
            if (before != null && item.modifiedEpochSeconds != null && before.modifiedEpochSeconds != item.modifiedEpochSeconds) {
                return MutationResult.ConfirmedFailure(
                    DsmFailure(null, "File changed on NAS", "Reload the file before saving.", kind = DsmErrorKind.CHANGE_NOT_CONFIRMED),
                )
            }
            val cap = requireCap("SYNO.FileStation.Upload")
            submitted = true
            workspace.api.upload(
                profile = workspace.resolvedProfile,
                session = workspace.session,
                capability = cap,
                destinationPath = parentPath,
                filename = item.name,
                contentType = "text/plain; charset=utf-8",
                contentLength = bytes.size.toLong(),
                overwrite = true,
                openInputStream = { bytes.inputStream() },
                onProgress = { _, _ -> },
            )
            val after = getInfo(listOf(item.path)).firstOrNull()
                ?: return MutationResult.SubmittedButUnverified(
                    DsmFailure(null, "Save could not be confirmed", "Refresh the folder.", kind = DsmErrorKind.CHANGE_NOT_CONFIRMED),
                )
            MutationResult.ConfirmedSuccess(after)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun createFolder(parentPath: String, name: String): MutationResult<FileItem> {
        if (name.isBlank() || '/' in name || name == "." || name == "..") {
            return MutationResult.ConfirmedFailure(
                DsmFailure(null, "Invalid folder name", "Use a valid folder name.", kind = DsmErrorKind.INVALID_RESPONSE),
            )
        }
        var submitted = false
        return try {
            val cap = requireCap("SYNO.FileStation.CreateFolder", requiredVersion = 2)
            submitted = true
            val data = workspace.api.call(
                profile = workspace.resolvedProfile,
                session = workspace.session,
                capability = cap,
                method = "create",
                preferredVersion = 2,
                oneShot = true,
                parameters = mapOf(
                    "folder_path" to json.encodeToString(listOf(parentPath)),
                    "name" to json.encodeToString(listOf(name)),
                    "force_parent" to "false",
                ),
            )
            val created = data.arrayValue("folders").firstOrNull()?.let { (it as? JsonObject)?.toFileItem(defaultDir = true) }
                ?: getInfo(listOf("${parentPath.trimEnd('/')}/$name")).firstOrNull()
                ?: return MutationResult.SubmittedButUnverified(
                    DsmFailure(null, "Folder creation unverified", "Refresh the folder.", kind = DsmErrorKind.CHANGE_NOT_CONFIRMED),
                )
            MutationResult.ConfirmedSuccess(created)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun rename(path: String, newName: String): MutationResult<FileItem> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.FileStation.Rename", requiredVersion = 2)
            submitted = true
            val data = workspace.api.call(
                profile = workspace.resolvedProfile,
                session = workspace.session,
                capability = cap,
                method = "rename",
                preferredVersion = 2,
                oneShot = true,
                parameters = mapOf(
                    "path" to json.encodeToString(listOf(path)),
                    "name" to json.encodeToString(listOf(newName)),
                ),
            )
            val renamed = data.arrayValue("files").firstOrNull()?.let { (it as? JsonObject)?.toFileItem() }
                ?: return MutationResult.SubmittedButUnverified(
                    DsmFailure(null, "Rename unverified", "Refresh the folder.", kind = DsmErrorKind.CHANGE_NOT_CONFIRMED),
                )
            MutationResult.ConfirmedSuccess(renamed)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    /** 严禁裁剪路径首尾空格；完成后回读确认原路径消失。 */
    suspend fun delete(paths: List<String>): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.FileStation.Delete", requiredVersion = 2)
            submitted = true
            val start = workspace.api.call(
                profile = workspace.resolvedProfile,
                session = workspace.session,
                capability = cap,
                method = "start",
                preferredVersion = 2,
                oneShot = true,
                parameters = mapOf(
                    "path" to json.encodeToString(paths),
                    "recursive" to "true",
                    "accurate_progress" to "true",
                ),
            )
            val taskId = start.string("taskid")
                ?: return MutationResult.SubmittedButUnverified(
                    DsmFailure(null, "Delete task id missing", "Refresh the folder.", kind = DsmErrorKind.CHANGE_NOT_CONFIRMED),
                )
            pollTaskUntilFinished(cap, 2, taskId)
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun copyMove(
        paths: List<String>,
        destinationFolder: String,
        removeSource: Boolean,
        overwrite: Boolean,
        isRecycleRestore: Boolean = false,
    ): MutationResult<Unit> {
        var submitted = false
        return try {
            val requiredVersion = if (isRecycleRestore) 3 else null
            val cap = requireCap("SYNO.FileStation.CopyMove", requiredVersion = requiredVersion)
            val version = if (isRecycleRestore) 3 else cap.version(3)
            submitted = true
            val start = workspace.api.call(
                profile = workspace.resolvedProfile,
                session = workspace.session,
                capability = cap,
                method = "start",
                preferredVersion = version,
                oneShot = true,
                parameters = mapOf(
                    "path" to json.encodeToString(paths),
                    "dest_folder_path" to cap.encodeParameter(destinationFolder),
                    "overwrite" to (if (isRecycleRestore) false else overwrite).toString(),
                    "remove_src" to (if (isRecycleRestore) true else removeSource).toString(),
                    "accurate_progress" to "true",
                ),
            )
            val taskId = start.string("taskid")
                ?: return MutationResult.SubmittedButUnverified(
                    DsmFailure(null, "Copy/move task id missing", "Refresh the folder.", kind = DsmErrorKind.CHANGE_NOT_CONFIRMED),
                )
            pollTaskUntilFinished(cap, version, taskId)
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun search(
        folderPaths: List<String>,
        pattern: String,
        recursive: Boolean = true,
        searchContent: Boolean = false,
        extension: String? = null,
        limit: Int = 200,
    ): FileSearchResult {
        val cap = requireCap("SYNO.FileStation.Search", requiredVersion = 2)
        val params = buildMap {
            put("folder_path", json.encodeToString(folderPaths))
            put("pattern", cap.encodeParameter(pattern))
            put("recursive", recursive.toString())
            if (searchContent) {
                put("search_content", "true")
                put("search_type", cap.encodeParameter("advance"))
            }
            extension?.takeIf { it.isNotBlank() }?.let { put("extension", cap.encodeParameter(it)) }
        }
        val start = workspace.api.call(
            profile = workspace.resolvedProfile,
            session = workspace.session,
            capability = cap,
            method = "start",
            preferredVersion = 2,
            parameters = params,
        )
        val taskId = start.string("taskid")
            ?: throw DsmFailure(null, "Search did not start", "Try again later.", kind = DsmErrorKind.INVALID_RESPONSE)
        try {
            var lastResult = FileSearchResult(emptyList(), 0, finished = false)
            repeat(30) {
                val reply = workspace.api.call(
                    profile = workspace.resolvedProfile,
                    session = workspace.session,
                    capability = cap,
                    method = "list",
                    preferredVersion = 2,
                    parameters = mapOf(
                        "taskid" to cap.encodeParameter(taskId),
                        "offset" to "0",
                        "limit" to limit.toString(),
                        "additional" to """["real_path","size","owner","time","perm","type","mount_point_type"]""",
                    ),
                )
                val items = reply.arrayValue("files").mapNotNull { (it as? JsonObject)?.toFileItem() }
                val finished = reply["finished"]?.jsonPrimitive?.booleanOrNull == true
                val hasNotIndex = reply["has_not_index_share"]?.jsonPrimitive?.booleanOrNull == true
                lastResult = FileSearchResult(items, reply.int("total") ?: items.size, finished, hasNotIndex)
                if (finished) return lastResult
                delay(350)
            }
            return lastResult
        } finally {
            runCatching {
                workspace.api.call(
                    profile = workspace.resolvedProfile,
                    session = workspace.session,
                    capability = cap,
                    method = "clean",
                    preferredVersion = 2,
                    parameters = mapOf("taskid" to cap.encodeParameter(taskId)),
                )
            }
        }
    }

    suspend fun calculateDirSize(paths: List<String>): Triple<Int, Int, Long> {
        val cap = requireCap("SYNO.FileStation.DirSize", requiredVersion = 2)
        val taskId = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "start",
            preferredVersion = 2, parameters = mapOf("path" to json.encodeToString(paths)),
        ).string("taskid") ?: throw DsmFailure(null, "DirSize failed", "Try again.", kind = DsmErrorKind.INVALID_RESPONSE)
        repeat(40) {
            val status = workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "status",
                preferredVersion = 2, parameters = mapOf("taskid" to cap.encodeParameter(taskId)),
            )
            if (status["finished"]?.jsonPrimitive?.booleanOrNull == true) {
                return Triple(status.int("num_dir") ?: 0, status.int("num_file") ?: 0, status.long("total_size") ?: 0L)
            }
            delay(300)
        }
        throw DsmFailure(null, "DirSize timed out", "Try again.", kind = DsmErrorKind.REQUEST_FAILED)
    }

    suspend fun calculateMd5(path: String): String {
        val cap = requireCap("SYNO.FileStation.MD5")
        val version = cap.version(2)
        val taskId = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "start",
            preferredVersion = version, parameters = mapOf("file_path" to cap.encodeParameter(path)),
        ).string("taskid") ?: throw DsmFailure(null, "MD5 failed", "Try again.", kind = DsmErrorKind.INVALID_RESPONSE)
        repeat(40) {
            val status = workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "status",
                preferredVersion = version, parameters = mapOf("taskid" to cap.encodeParameter(taskId)),
            )
            if (status["finished"]?.jsonPrimitive?.booleanOrNull == true) {
                return status.string("md5").orEmpty()
            }
            delay(300)
        }
        throw DsmFailure(null, "MD5 timed out", "Try again.", kind = DsmErrorKind.REQUEST_FAILED)
    }

    suspend fun listFavorites(): List<FileFavorite> {
        val cap = requireCap("SYNO.FileStation.Favorite", requiredVersion = 2)
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 2,
            parameters = mapOf("offset" to "0", "limit" to "5000"),
        )
        return data.arrayValue("favorites").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            val path = obj.string("path") ?: return@mapNotNull null
            FileFavorite(path, obj.string("name") ?: path.substringAfterLast('/'), obj.string("status").orEmpty())
        }
    }

    suspend fun setFavorite(path: String, name: String, add: Boolean): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.FileStation.Favorite", requiredVersion = 2)
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap,
                method = if (add) "add" else "delete",
                preferredVersion = 2,
                oneShot = true,
                parameters = buildMap {
                    put("path", cap.encodeParameter(path))
                    if (add) put("name", cap.encodeParameter(name))
                },
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun listShareLinks(): List<FileShareLink> {
        val cap = requireCap("SYNO.FileStation.Sharing", requiredVersion = 3)
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 3,
            parameters = mapOf("offset" to "0", "limit" to "500"),
        )
        return data.arrayValue("links").mapNotNull { (it as? JsonObject)?.toShareLink() }
    }

    suspend fun createShareLink(
        path: String,
        password: String? = null,
        dateExpired: String? = null,
        expireTimes: Int = 0,
        enableUpload: Boolean = false,
    ): MutationResult<FileShareLink> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.FileStation.Sharing", requiredVersion = 3)
            submitted = true
            val data = workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "create", preferredVersion = 3, oneShot = true,
                parameters = buildMap {
                    put("path", json.encodeToString(listOf(path)))
                    password?.takeIf(String::isNotBlank)?.let { put("password", cap.encodeParameter(it)) }
                    dateExpired?.takeIf(String::isNotBlank)?.let { put("date_expired", cap.encodeParameter(it)) }
                    if (expireTimes > 0) put("expire_times", expireTimes.toString())
                    if (enableUpload) put("file_request", "true")
                },
            )
            val created = data.arrayValue("links").firstOrNull()?.let { (it as? JsonObject)?.toShareLink() }
                ?: return MutationResult.SubmittedButUnverified(
                    DsmFailure(null, "Share link creation unverified", "Refresh shares.", kind = DsmErrorKind.CHANGE_NOT_CONFIRMED),
                )
            MutationResult.ConfirmedSuccess(created)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun deleteShareLink(id: String): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.FileStation.Sharing", requiredVersion = 3)
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "delete", preferredVersion = 3, oneShot = true,
                parameters = mapOf("id" to json.encodeToString(listOf(id))),
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun listArchive(filePath: String, password: String? = null): List<ArchiveEntry> {
        val cap = requireCap("SYNO.FileStation.Extract", requiredVersion = 2)
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 2,
            parameters = buildMap {
                put("file_path", cap.encodeParameter(filePath))
                password?.takeIf(String::isNotBlank)?.let { put("password", cap.encodeParameter(it)) }
            },
        )
        return data.arrayValue("items").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            val entryPath = obj.string("path") ?: obj.string("name") ?: return@mapNotNull null
            if (!isSafeArchiveEntryPath(entryPath)) return@mapNotNull null
            ArchiveEntry(
                itemId = obj.int("itemid") ?: obj.int("item_id") ?: return@mapNotNull null,
                name = obj.string("name") ?: entryPath.substringAfterLast('/'),
                path = entryPath,
                isDir = obj["is_dir"]?.jsonPrimitive?.booleanOrNull == true,
                size = obj.long("size") ?: 0L,
            )
        }
    }

    suspend fun compress(paths: List<String>, destFilePath: String, format: String = "zip", password: String? = null): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.FileStation.Compress", requiredVersion = 3)
            submitted = true
            val taskId = workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "start", preferredVersion = 3, oneShot = true,
                parameters = buildMap {
                    put("path", json.encodeToString(paths))
                    put("dest_file_path", cap.encodeParameter(destFilePath))
                    put("level", cap.encodeParameter("moderate"))
                    put("mode", cap.encodeParameter("add"))
                    put("format", cap.encodeParameter(format))
                    password?.takeIf(String::isNotBlank)?.let { put("password", cap.encodeParameter(it)) }
                },
            ).string("taskid") ?: return MutationResult.SubmittedButUnverified(
                DsmFailure(null, "Compress task id missing", "Refresh folder.", kind = DsmErrorKind.CHANGE_NOT_CONFIRMED),
            )
            pollTaskUntilFinished(cap, 3, taskId)
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun extract(
        filePath: String,
        destFolderPath: String,
        overwrite: Boolean,
        itemIds: List<Int>? = null,
        password: String? = null,
    ): MutationResult<Unit> {
        if (itemIds != null && itemIds.isEmpty()) {
            return MutationResult.ConfirmedFailure(
                DsmFailure(null, "Select at least one archive entry", "Choose entries to extract.", kind = DsmErrorKind.INVALID_RESPONSE),
            )
        }
        var submitted = false
        return try {
            val cap = requireCap("SYNO.FileStation.Extract", requiredVersion = 2)
            submitted = true
            val taskId = workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "start", preferredVersion = 2, oneShot = true,
                parameters = buildMap {
                    put("file_path", cap.encodeParameter(filePath))
                    put("dest_folder_path", cap.encodeParameter(destFolderPath))
                    put("overwrite", overwrite.toString())
                    put("keep_dir", "true")
                    put("create_subfolder", "false")
                    itemIds?.let { put("item_id", cap.encodeParameter(it.distinct().sorted().joinToString(","))) }
                    password?.takeIf(String::isNotBlank)?.let { put("password", cap.encodeParameter(it)) }
                },
            ).string("taskid") ?: return MutationResult.SubmittedButUnverified(
                DsmFailure(null, "Extract task id missing", "Refresh folder.", kind = DsmErrorKind.CHANGE_NOT_CONFIRMED),
            )
            pollTaskUntilFinished(cap, 2, taskId)
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    /** 权限读取严格使用物理路径 real_path（docs/api/reference/files.md 4.1）。 */
    suspend fun getPermissions(realPath: String): FilePermissionSummary {
        val ownerCap = requireCap("SYNO.FileStation.Property.ACLOwner", requiredVersion = 1)
        val aclCap = requireCap("SYNO.Core.ACL", requiredVersion = 1)
        val ownerData = workspace.api.call(
            workspace.resolvedProfile, workspace.session, ownerCap, "get", preferredVersion = 1,
            parameters = mapOf("file" to ownerCap.encodeParameter(realPath)),
        )
        val aclData = workspace.api.call(
            workspace.resolvedProfile, workspace.session, aclCap, "get", preferredVersion = 1,
            parameters = mapOf(
                "file_path" to aclCap.encodeParameter(realPath),
                "type" to aclCap.encodeParameter("all"),
                "include_noname_rules" to "true",
            ),
        )
        val rules = aclData.arrayValue("acl").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            val perm = obj.objectValue("permission")
            FileAclRule(
                ownerName = obj.string("owner_name").orEmpty(),
                ownerType = obj.string("owner_type").orEmpty(),
                permissionType = obj.string("permission_type").orEmpty(),
                canRead = perm?.get("read_data")?.jsonPrimitive?.booleanOrNull == true,
                canWrite = perm?.get("write_data")?.jsonPrimitive?.booleanOrNull == true,
                canDelete = perm?.get("delete")?.jsonPrimitive?.booleanOrNull == true,
                canExecute = perm?.get("exe_file")?.jsonPrimitive?.booleanOrNull == true,
            )
        }
        return FilePermissionSummary(
            realPath = realPath,
            ownerName = ownerData.string("name").orEmpty(),
            ownerType = ownerData.string("type").orEmpty(),
            isAcl = aclData["is_acl"]?.jsonPrimitive?.booleanOrNull == true,
            isInherited = aclData["is_inherited"]?.jsonPrimitive?.booleanOrNull == true,
            aclEditable = aclData["acl_editable"]?.jsonPrimitive?.booleanOrNull == true,
            canChangePermission = aclData["change_permission"]?.jsonPrimitive?.booleanOrNull == true,
            rules = rules,
        )
    }

    suspend fun listMounts(): List<FileMountEntry> {
        val cap = requireCap("SYNO.FileStation.Mount.List", requiredVersion = 1)
        val data = workspace.api.call(workspace.resolvedProfile, workspace.session, cap, "get", preferredVersion = 1)
        val remotes = data.arrayValue("remoteList").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            FileMountEntry(
                mountPoint = obj.string("mount_point") ?: obj.string("mountPoint") ?: return@mapNotNull null,
                remotePath = obj.string("source") ?: obj.string("remotePath") ?: obj.string("remote_path").orEmpty(),
                protocol = obj.string("type") ?: obj.string("protocol") ?: "cifs",
                isIso = false,
            )
        }
        val isos = data.arrayValue("isoList").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            FileMountEntry(
                mountPoint = obj.string("mount_point") ?: obj.string("mountPoint") ?: return@mapNotNull null,
                remotePath = obj.string("source") ?: obj.string("isoPath") ?: obj.string("iso_path").orEmpty(),
                protocol = obj.string("type") ?: "iso",
                isIso = true,
            )
        }
        return remotes + isos
    }

    suspend fun unmount(mountPoint: String): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.FileStation.Mount.List", requiredVersion = 1)
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "unmount", preferredVersion = 1, oneShot = true,
                parameters = mapOf("mount_point" to json.encodeToString(listOf(mountPoint))),
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun listVfsProfiles(): List<FileVfsProfile> {
        val cap = requireCap("SYNO.FileStation.VFS.Profile", requiredVersion = 1)
        // DSM 7.2.1 未传 protocol 时会挂起超时，显式传 protocol="all" 获取全部连接配置。
        val data = workspace.api.call(
            workspace.resolvedProfile,
            workspace.session,
            cap,
            "list",
            preferredVersion = 1,
            parameters = mapOf("protocol" to cap.encodeParameter("all")),
        )
        return data.arrayValue("profiles").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            FileVfsProfile(
                id = obj.string("id") ?: return@mapNotNull null,
                protocol = obj.string("protocol").orEmpty(),
                protocolName = obj.string("protocol_name") ?: obj.string("protocol").orEmpty(),
                hostname = obj.string("hostname").orEmpty(),
                port = obj.int("port"),
                alias = obj.string("alias") ?: obj.string("hostname").orEmpty(),
                account = obj.string("account").orEmpty(),
                uri = obj.string("uri"),
                isConnected = (obj.int("connect_status") ?: 0) != 0,
            )
        }
    }

    suspend fun listVfsProtocols(): List<FileVfsProtocol> {
        val cap = requireCap("SYNO.FileStation.VFS.Protocol", requiredVersion = 1)
        val data = workspace.api.call(workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 1)
        return data.arrayValue("protocols").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            FileVfsProtocol(
                protocol = obj.string("protocol") ?: return@mapNotNull null,
                name = obj.string("name") ?: obj.string("protocol").orEmpty(),
                defaultPort = obj.int("default_port") ?: 0,
            )
        }
    }

    suspend fun setVfsConnection(profileId: String, connect: Boolean): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.FileStation.VFS.Connection", requiredVersion = 1)
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap,
                method = if (connect) "create" else "delete",
                preferredVersion = 1,
                oneShot = true,
                parameters = if (connect) {
                    mapOf("profile_id" to cap.encodeParameter(profileId), "force" to "false")
                } else {
                    mapOf("id" to cap.encodeParameter(profileId))
                },
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun listBackgroundTasks(): List<FileBackgroundTask> {
        val cap = requireCap("SYNO.FileStation.BackgroundTask", requiredVersion = 3)
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 3,
            parameters = mapOf("offset" to "0", "limit" to "100"),
        )
        return data.arrayValue("tasks").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            FileBackgroundTask(
                taskId = obj.string("taskid") ?: return@mapNotNull null,
                api = obj.string("api").orEmpty(),
                method = obj.string("method").orEmpty(),
                finished = obj["finished"]?.jsonPrimitive?.booleanOrNull == true,
                progress = obj["progress"]?.jsonPrimitive?.doubleOrNull?.toFloat() ?: 0f,
            )
        }
    }

    /**
     * 后台任务控制严格对齐 docs/api/reference/files.md：
     * - 清理已完成任务调用 SYNO.FileStation.BackgroundTask v3 clear_finished（taskid 为字符串数组）；
     * - 停止运行中任务必须调用该任务所属原始 API（CopyMove/Delete/Compress/Extract）的 stop 方法。
     */
    suspend fun stopOrCleanBackgroundTask(
        taskId: String,
        clean: Boolean,
        taskApi: String? = null,
    ): MutationResult<Unit> {
        var submitted = false
        return try {
            if (clean) {
                val cap = requireCap("SYNO.FileStation.BackgroundTask", requiredVersion = 3)
                submitted = true
                workspace.api.call(
                    workspace.resolvedProfile, workspace.session, cap,
                    method = "clear_finished",
                    preferredVersion = 3,
                    oneShot = true,
                    parameters = mapOf("taskid" to json.encodeToString(listOf(taskId))),
                )
            } else {
                val (targetApi, targetVersion) = when (taskApi) {
                    "SYNO.FileStation.CopyMove" -> "SYNO.FileStation.CopyMove" to 3
                    "SYNO.FileStation.Delete" -> "SYNO.FileStation.Delete" to 2
                    "SYNO.FileStation.Compress" -> "SYNO.FileStation.Compress" to 3
                    "SYNO.FileStation.Extract" -> "SYNO.FileStation.Extract" to 2
                    else -> return MutationResult.Unsupported(
                        DsmFailure(103, "Background task cannot be stopped", "Refresh tasks and try again.", kind = DsmErrorKind.FEATURE_UNSUPPORTED),
                    )
                }
                val cap = requireCap(targetApi, requiredVersion = targetVersion)
                submitted = true
                workspace.api.call(
                    workspace.resolvedProfile, workspace.session, cap,
                    method = "stop",
                    preferredVersion = targetVersion,
                    oneShot = true,
                    parameters = mapOf("taskid" to cap.encodeParameter(taskId)),
                )
            }
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun getSettings(): FileStationSettings {
        val cap = requireCap("SYNO.FileStation.Settings", requiredVersion = 1)
        val data = workspace.api.call(workspace.resolvedProfile, workspace.session, cap, "get", preferredVersion = 1)
        val bandwidthRaw = data.string("bandwidth_enable")?.trim().orEmpty()
        val bandwidthMode = when {
            bandwidthRaw in setOf("bandwidth_disable", "bandwidth_enable", "bandwidth_schedule") -> bandwidthRaw
            bandwidthRaw.equals("true", ignoreCase = true) || data["bandwidth_enable"]?.jsonPrimitive?.booleanOrNull == true -> "bandwidth_enable"
            else -> "bandwidth_disable"
        }
        val sharingMode = normalizeSettingsAccessScope(
            data.string("sharing_allow"),
            data["sharing_allow"]?.jsonPrimitive?.booleanOrNull,
        )
        val requestMode = normalizeSettingsAccessScope(
            data.string("file_request_allow"),
            data["file_request_allow"]?.jsonPrimitive?.booleanOrNull,
        )
        return FileStationSettings(
            bandwidthEnable = bandwidthMode != "bandwidth_disable",
            sharingAllow = sharingMode != "admin",
            fileRequestAllow = requestMode != "admin",
            transferLogEnable = data["transfer_log_enable"]?.jsonPrimitive?.booleanOrNull == true,
            useUnixDefaultPerm = data["use_unix_default_perm"]?.jsonPrimitive?.booleanOrNull == true,
            bandwidthMode = bandwidthMode,
            sharingAllowMode = sharingMode,
            fileRequestAllowMode = requestMode,
        )
    }

    /**
     * 按 SYNO.FileStation.Settings v1 契约差量提交合法枚举值：
     * - sharing_allow / file_request_allow 仅允许 "admin" | "everyone" | "per_user"；
     * - bandwidth_enable 仅允许 "bandwidth_disable" | "bandwidth_enable" | "bandwidth_schedule"。
     */
    suspend fun updateSettings(
        settings: FileStationSettings,
        baseline: FileStationSettings? = null,
    ): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.FileStation.Settings", requiredVersion = 1)
            val resolvedBandwidth = when {
                settings.bandwidthMode in VALID_BANDWIDTH_MODES &&
                    (settings.bandwidthMode != "bandwidth_disable") == settings.bandwidthEnable -> settings.bandwidthMode
                settings.bandwidthEnable -> "bandwidth_enable"
                else -> "bandwidth_disable"
            }
            val resolvedSharing = when {
                settings.sharingAllowMode in VALID_ACCESS_SCOPES &&
                    (settings.sharingAllowMode != "admin") == settings.sharingAllow -> settings.sharingAllowMode
                settings.sharingAllow -> "everyone"
                else -> "admin"
            }
            val resolvedRequest = when {
                settings.fileRequestAllowMode in VALID_ACCESS_SCOPES &&
                    (settings.fileRequestAllowMode != "admin") == settings.fileRequestAllow -> settings.fileRequestAllowMode
                settings.fileRequestAllow -> "everyone"
                else -> "admin"
            }
            val parameters = buildMap {
                if (baseline == null || baseline.bandwidthEnable != settings.bandwidthEnable || baseline.bandwidthMode != resolvedBandwidth) {
                    put("bandwidth_enable", cap.encodeParameter(resolvedBandwidth))
                }
                if (baseline == null || baseline.sharingAllow != settings.sharingAllow || baseline.sharingAllowMode != resolvedSharing) {
                    put("sharing_allow", cap.encodeParameter(resolvedSharing))
                }
                if (baseline == null || baseline.fileRequestAllow != settings.fileRequestAllow || baseline.fileRequestAllowMode != resolvedRequest) {
                    put("file_request_allow", cap.encodeParameter(resolvedRequest))
                }
                if (baseline == null || baseline.transferLogEnable != settings.transferLogEnable) {
                    put("transfer_log_enable", settings.transferLogEnable.toString())
                }
                if (baseline == null || baseline.useUnixDefaultPerm != settings.useUnixDefaultPerm) {
                    put("use_unix_default_perm", settings.useUnixDefaultPerm.toString())
                }
            }
            if (parameters.isEmpty()) return MutationResult.ConfirmedSuccess(Unit)
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "set", preferredVersion = 1, oneShot = true,
                parameters = parameters,
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    /** 严格遵守实测规则：读方法为 list，且 protocol 首字母大写传 "FileStation"。 */
    suspend fun listBandwidthRules(ownerType: String = "local_user"): List<FileBandwidthRule> {
        val cap = requireCap("SYNO.Core.BandwidthControl", requiredVersion = 1)
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 1,
            parameters = mapOf(
                "protocol" to cap.encodeParameter("FileStation"),
                "owner_type" to cap.encodeParameter(ownerType),
                "offset" to "0",
                "limit" to "200",
            ),
        )
        return data.arrayValue("bandwidths").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            FileBandwidthRule(
                name = obj.string("name") ?: return@mapNotNull null,
                ownerType = obj.string("owner_type") ?: ownerType,
                policy = obj.string("policy").orEmpty(),
                uploadLimit1 = obj.long("upload_limit_1") ?: 0L,
                downloadLimit1 = obj.long("download_limit_1") ?: 0L,
                schedulePlan = obj.string("schedule_plan").orEmpty(),
            )
        }
    }

    suspend fun getShareTheme(): FileShareTheme {
        val cap = requireCap("SYNO.Core.Theme.FileSharingLogin", requiredVersion = 1)
        val data = workspace.api.call(workspace.resolvedProfile, workspace.session, cap, "get", preferredVersion = 1)
        return FileShareTheme(
            enableLogoCustomize = data["enable_logo_customize"]?.jsonPrimitive?.booleanOrNull == true,
            enableBackgroundCustomize = data["enable_background_customize"]?.jsonPrimitive?.booleanOrNull == true,
            backgroundColor = data.string("background_color").orEmpty(),
            footerMessage = data.string("footer_msg").orEmpty(),
        )
    }

    /**
     * 跨 NAS 复制：由源端流式下载至受保护缓存，再上传至独立目标 NAS 并回读确认。
     * 跨 NAS 移动的删源必须由 UI 二次确认后显式调用 delete()，本方法绝不自动删源。
     */
    suspend fun crossNasCopyFile(
        sourceItem: FileItem,
        targetWorkspace: ConnectedWorkspace,
        targetFolderPath: String,
        overwrite: Boolean,
        onProgress: (Long, Long?) -> Unit = { _, _ -> },
    ): MutationResult<FileItem> {
        val tempFile = File(workspace.cacheDirectories.previews.apply { mkdirs() }, "xnas_${System.nanoTime()}_${sourceItem.name}")
        return try {
            tempFile.outputStream().buffered().use { out ->
                downloadToOutput(listOf(sourceItem.path), out, sourceItem.size) { done, total ->
                    onProgress(done / 2, total)
                }
            }
            val targetRepo = FileStationRepository(targetWorkspace)
            val uploadResult = targetRepo.uploadFile(
                destinationFolder = targetFolderPath,
                filename = sourceItem.name,
                contentType = "application/octet-stream",
                contentLength = tempFile.length(),
                overwrite = overwrite,
                openInputStream = { tempFile.inputStream() },
                onProgress = { done, total -> onProgress(total / 2 + done / 2, total) },
            )
            if (uploadResult !is MutationResult.ConfirmedSuccess) {
                @Suppress("UNCHECKED_CAST")
                return uploadResult as MutationResult<FileItem>
            }
            val targetPath = "${targetFolderPath.trimEnd('/')}/${sourceItem.name}"
            val verified = targetRepo.getInfo(listOf(targetPath)).firstOrNull()
                ?: return MutationResult.SubmittedButUnverified(
                    DsmFailure(null, "Target file verification failed", "Refresh the destination folder.", kind = DsmErrorKind.CHANGE_NOT_CONFIRMED),
                )
            MutationResult.ConfirmedSuccess(verified)
        } finally {
            tempFile.delete()
        }
    }

    private suspend fun pollTaskUntilFinished(cap: ApiCapability, version: Int, taskId: String) {
        repeat(120) {
            val status = workspace.api.call(
                profile = workspace.resolvedProfile,
                session = workspace.session,
                capability = cap,
                method = "status",
                preferredVersion = version,
                parameters = mapOf("taskid" to cap.encodeParameter(taskId)),
            )
            if (status["finished"]?.jsonPrimitive?.booleanOrNull == true) return
            delay(350)
        }
        throw DsmFailure(null, "Task status timed out", "Refresh to check the result.", kind = DsmErrorKind.CHANGE_NOT_CONFIRMED)
    }

    internal companion object {
        private val VALID_ACCESS_SCOPES = setOf("admin", "everyone", "per_user")
        private val VALID_BANDWIDTH_MODES = setOf("bandwidth_disable", "bandwidth_enable", "bandwidth_schedule")

        private fun normalizeSettingsAccessScope(raw: String?, boolFallback: Boolean?): String =
            when (raw?.trim()?.lowercase()) {
                "admin", "none", "false" -> "admin"
                "per_user" -> "per_user"
                "everyone", "all", "true" -> "everyone"
                null, "" -> if (boolFallback == true) "everyone" else "admin"
                else -> "admin"
            }

        fun JsonObject.toFileItem(defaultDir: Boolean = false): FileItem? {
            val name = string("name") ?: return null
            val path = string("path") ?: return null
            val isDir = this["isdir"]?.jsonPrimitive?.booleanOrNull ?: defaultDir
            val add = objectValue("additional")
            val owner = add?.objectValue("owner")
            val time = add?.objectValue("time")
            val perm = add?.objectValue("perm")
            val acl = perm?.objectValue("acl")
            val rawMount = add?.string("mount_point_type")?.takeIf { it.isNotEmpty() }
            val ext = add?.string("type")?.takeIf { it.isNotBlank() }
                ?: if (!isDir && '.' in name) name.substringAfterLast('.') else ""
            return FileItem(
                name = name,
                path = path,
                isDir = isDir,
                realPath = add?.string("real_path"),
                size = add?.long("size") ?: 0L,
                extension = ext,
                mountPointType = rawMount,
                ownerUser = owner?.string("user"),
                ownerGroup = owner?.string("group"),
                createdEpochSeconds = time?.long("crtime"),
                modifiedEpochSeconds = time?.long("mtime"),
                accessedEpochSeconds = time?.long("atime"),
                posixMode = perm?.int("posix"),
                isAclMode = perm?.get("is_acl_mode")?.jsonPrimitive?.booleanOrNull == true,
                canRead = acl?.get("read")?.jsonPrimitive?.booleanOrNull,
                canWrite = acl?.get("write")?.jsonPrimitive?.booleanOrNull,
                canDelete = acl?.get("del")?.jsonPrimitive?.booleanOrNull,
            )
        }

        fun JsonObject.toShareLink(): FileShareLink? {
            val id = string("id") ?: return null
            return FileShareLink(
                id = id,
                name = string("name").orEmpty(),
                path = string("path").orEmpty(),
                url = string("url").orEmpty(),
                isFolder = this["isFolder"]?.jsonPrimitive?.booleanOrNull == true,
                hasPassword = this["has_password"]?.jsonPrimitive?.booleanOrNull == true,
                dateExpired = string("date_expired")?.takeIf { it.isNotBlank() },
                dateAvailable = string("date_available")?.takeIf { it.isNotBlank() },
                expireTimes = int("expire_times") ?: 0,
                enableUpload = this["enable_upload"]?.jsonPrimitive?.booleanOrNull == true,
                linkOwner = string("link_owner"),
            )
        }
    }
}
