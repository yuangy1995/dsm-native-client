package io.github.qwertyuiop1995.dsmnativeclient.feature.photos.data

import io.github.qwertyuiop1995.dsmnativeclient.core.model.MutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.model.toMutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.domain.ApiCapability
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmErrorKind
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.feature.photos.model.*
import io.github.qwertyuiop1995.dsmnativeclient.network.arrayValue
import io.github.qwertyuiop1995.dsmnativeclient.network.encodeParameter
import io.github.qwertyuiop1995.dsmnativeclient.network.int
import io.github.qwertyuiop1995.dsmnativeclient.network.long
import io.github.qwertyuiop1995.dsmnativeclient.network.objectValue
import io.github.qwertyuiop1995.dsmnativeclient.network.string
import java.io.InputStream
import java.io.OutputStream
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.doubleOrNull
import kotlinx.serialization.json.jsonPrimitive

/**
 * Synology Photos 全量双空间仓储，严格遵循 docs/api/reference/photos.md。
 */
class SynologyPhotosRepository(
    private val workspace: ConnectedWorkspace,
) {
    private val json = Json { ignoreUnknownKeys = true }

    private fun requireCap(name: String, requiredVersion: Int? = null): ApiCapability {
        val cap = workspace.capability(name)
            ?: throw DsmFailure(102, "Synology Photos is unavailable", "Install or enable Synology Photos.", kind = DsmErrorKind.FEATURE_UNSUPPORTED)
        if (requiredVersion != null && requiredVersion !in cap.minVersion..cap.maxVersion) {
            throw DsmFailure(104, "Version unsupported", "Update Synology Photos.", kind = DsmErrorKind.PACKAGE_VERSION_UNSUPPORTED)
        }
        return cap
    }

    suspend fun probeAvailability(): PhotosCapabilitySummary {
        val userInfo = runCatching {
            val cap = requireCap("SYNO.Foto.UserInfo", 1)
            workspace.api.call(workspace.resolvedProfile, workspace.session, cap, "me", preferredVersion = 1)
        }.getOrNull()
        val personalOk = userInfo?.get("enabled")?.jsonPrimitive?.booleanOrNull == true ||
            workspace.capability("SYNO.Foto.Browse.Item") != null
        var sharedOk = false
        var sharedDisabled = false
        if (workspace.capability("SYNO.FotoTeam.Browse.Item") != null) {
            try {
                val cap = requireCap("SYNO.Foto.Setting.TeamSpace", 1)
                val ts = workspace.api.call(workspace.resolvedProfile, workspace.session, cap, "get", preferredVersion = 1)
                sharedOk = ts["enabled"]?.jsonPrimitive?.booleanOrNull == true
                sharedDisabled = !sharedOk
            } catch (error: DsmFailure) {
                // DSM 801 表示 NAS 未开启共享空间，区别于空库。
                if (error.code == 801) sharedDisabled = true
            }
        }
        return PhotosCapabilitySummary(
            personalAvailable = personalOk,
            sharedAvailable = sharedOk,
            sharedDisabledByServer = sharedDisabled,
            userDisplayName = userInfo?.string("name"),
        )
    }

    suspend fun listItems(
        space: PhotoSpace,
        offset: Int = 0,
        limit: Int = 100,
        folderId: Int? = null,
        albumId: Int? = null,
        keyword: String? = null,
    ): List<PhotoItem> {
        if (!keyword.isNullOrBlank()) {
            val searchCap = requireCap("${space.apiPrefix}.Search.Search", 1)
            val data = workspace.api.call(
                workspace.resolvedProfile, workspace.session, searchCap, "list_item", preferredVersion = 1,
                parameters = mapOf(
                    "keyword" to searchCap.encodeParameter(keyword.trim()),
                    "offset" to offset.toString(),
                    "limit" to limit.toString(),
                    "additional" to ITEM_ADDITIONAL,
                ),
            )
            return data.arrayValue("list").mapNotNull { (it as? JsonObject)?.toPhotoItem(space) }
        }
        val cap = requireCap("${space.apiPrefix}.Browse.Item")
        val params = buildMap {
            put("offset", offset.toString())
            put("limit", limit.toString())
            put("additional", ITEM_ADDITIONAL)
            folderId?.let { put("folder_id", it.toString()) }
            albumId?.let { put("album_id", it.toString()) }
        }
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 4, parameters = params,
        )
        return data.arrayValue("list").mapNotNull { (it as? JsonObject)?.toPhotoItem(space) }
    }

    suspend fun listFolders(space: PhotoSpace, parentId: Int = 0): List<PhotoFolder> {
        val cap = requireCap("${space.apiPrefix}.Browse.Folder", 2)
        val params = buildMap {
            if (parentId > 0) put("id", parentId.toString())
            put("offset", "0")
            put("limit", "200")
        }
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 2, parameters = params,
        )
        return data.arrayValue("list").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            PhotoFolder(
                id = obj.int("id") ?: return@mapNotNull null,
                name = obj.string("name").orEmpty(),
                parentId = obj.int("parent") ?: parentId,
                space = space,
                shared = obj["shared"]?.jsonPrimitive?.booleanOrNull == true,
            )
        }
    }

    suspend fun listAlbums(offset: Int = 0, limit: Int = 200): List<PhotoAlbum> {
        val cap = requireCap("SYNO.Foto.Browse.Album")
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 4,
            parameters = mapOf(
                "offset" to offset.toString(),
                "limit" to limit.toString(),
                "additional" to """["thumbnail","sharing_info"]""",
            ),
        )
        return data.arrayValue("list").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            PhotoAlbum(
                id = obj.int("id") ?: return@mapNotNull null,
                name = obj.string("name").orEmpty(),
                itemCount = obj.int("item_count") ?: 0,
                type = obj.string("type") ?: "normal",
                shared = obj["shared"]?.jsonPrimitive?.booleanOrNull == true,
                passphrase = obj.string("passphrase")?.takeIf(String::isNotBlank),
                isFrozen = obj["freeze_album"]?.jsonPrimitive?.booleanOrNull == true,
                isTemporaryShared = obj["temporary_shared"]?.jsonPrimitive?.booleanOrNull == true,
            )
        }
    }

    suspend fun createNormalAlbum(name: String, itemIds: List<Int> = emptyList()): MutationResult<Int> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Foto.Browse.NormalAlbum", 1)
            submitted = true
            val data = workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "create", preferredVersion = 1, oneShot = true,
                parameters = buildMap {
                    put("name", cap.encodeParameter(name))
                    if (itemIds.isNotEmpty()) put("item", json.encodeToString(itemIds))
                },
            )
            val id = data.objectValue("album")?.int("id") ?: data.int("id")
                ?: return MutationResult.SubmittedButUnverified(
                    DsmFailure(null, "Album creation unverified", "Refresh albums.", kind = DsmErrorKind.CHANGE_NOT_CONFIRMED),
                )
            MutationResult.ConfirmedSuccess(id)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun addItemsToAlbum(albumId: Int, itemIds: List<Int>): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Foto.Browse.NormalAlbum", 1)
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "add_item", preferredVersion = 1, oneShot = true,
                parameters = mapOf("id" to albumId.toString(), "item" to json.encodeToString(itemIds)),
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun deleteAlbum(albumId: Int): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Foto.Browse.Album", 1)
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "delete", preferredVersion = 1, oneShot = true,
                parameters = mapOf("id" to json.encodeToString(listOf(albumId))),
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun listPeople(space: PhotoSpace): List<PhotoPerson> {
        val cap = requireCap("${space.apiPrefix}.Browse.Person", 1)
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 1,
            parameters = mapOf("offset" to "0", "limit" to "200"),
        )
        return data.arrayValue("list").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            PhotoPerson(
                id = obj.int("id") ?: return@mapNotNull null,
                name = obj.string("name").orEmpty(),
                itemCount = obj.int("item_count") ?: 0,
                visible = obj["show"]?.jsonPrimitive?.booleanOrNull != false,
                space = space,
            )
        }
    }

    suspend fun listConcepts(space: PhotoSpace): List<PhotoConcept> {
        val cap = requireCap("${space.apiPrefix}.Browse.Concept")
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 2,
            parameters = mapOf("offset" to "0", "limit" to "200"),
        )
        return data.arrayValue("list").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            PhotoConcept(
                id = obj.int("id") ?: return@mapNotNull null,
                name = obj.string("name").orEmpty(),
                itemCount = obj.int("item_count") ?: 0,
                space = space,
            )
        }
    }

    suspend fun listPhotoRequests(): List<PhotoRequestItem> {
        val cap = requireCap("SYNO.Foto.PhotoRequest", 1)
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 1,
            parameters = mapOf("offset" to "0", "limit" to "100"),
        )
        return data.arrayValue("list").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            PhotoRequestItem(
                id = obj.int("id") ?: return@mapNotNull null,
                name = obj.string("name").orEmpty(),
                passphrase = obj.string("passphrase"),
                enabled = obj["enabled"]?.jsonPrimitive?.booleanOrNull != false,
            )
        }
    }

    /** 同源缩略图读取，会话仅放 Header。 */
    suspend fun loadThumbnail(item: PhotoItem, size: String = "m"): ByteArray {
        val cacheKey = item.cacheKey ?: "${item.unitId}_${item.takenEpochSeconds}"
        val cap = ApiCapability(
            name = "${item.space.apiPrefix}.Thumbnail",
            path = "/synofoto/api/v2/${item.space.thumbnailSegment}/Thumbnail/get",
            minVersion = 2,
            maxVersion = 2,
            requestFormat = "JSON",
        )
        return workspace.api.readBinary(
            profile = workspace.resolvedProfile,
            session = workspace.session,
            capability = cap,
            preferredVersion = 2,
            method = "get",
            parameters = mapOf(
                "id" to item.unitId.toString(),
                "cache_key" to "\"$cacheKey\"",
                "type" to "\"unit\"",
                "size" to "\"$size\"",
            ),
            maximumBytes = 8L * 1024L * 1024L,
        )
    }

    suspend fun downloadOriginal(item: PhotoItem, output: OutputStream, onProgress: (Long, Long?) -> Unit = { _, _ -> }): Long {
        val cap = requireCap("${item.space.apiPrefix}.Download", 2)
        return workspace.api.downloadBinaryToOutput(
            profile = workspace.resolvedProfile,
            session = workspace.session,
            capability = cap,
            preferredVersion = 2,
            method = "download",
            parameters = mapOf(
                "unit_id" to json.encodeToString(listOf(item.unitId)),
                "force_download" to "true",
            ),
            output = output,
            expectedBytes = item.filesize.takeIf { it > 0 },
            onProgress = onProgress,
        )
    }

    /** 原件上传与入册严格分步；入册失败不重传原件。 */
    suspend fun uploadItem(
        space: PhotoSpace,
        filename: String,
        contentType: String?,
        contentLength: Long,
        targetFolderId: Int? = null,
        openInputStream: () -> InputStream,
        onProgress: (Long, Long) -> Unit = { _, _ -> },
    ): MutationResult<Int> {
        var submitted = false
        return try {
            val cap = requireCap("${space.apiPrefix}.Upload.Item", 1)
            submitted = true
            val fields = buildMap {
                put("name", cap.encodeParameter(filename))
                put("duplicate", cap.encodeParameter("rename"))
                targetFolderId?.let { put("target_folder_id", it.toString()) }
            }
            val data = workspace.api.uploadMultipart(
                profile = workspace.resolvedProfile,
                session = workspace.session,
                capability = cap,
                version = 1,
                method = if (targetFolderId != null) "upload_to_folder" else "upload",
                formFields = fields,
                filePartName = "file",
                filename = "upload",
                contentType = contentType ?: "application/octet-stream",
                contentLength = contentLength,
                openInputStream = openInputStream,
                onProgress = onProgress,
                includeSidInForm = false,
            )
            val id = data.int("id") ?: data.int("unit_id") ?: 0
            MutationResult.ConfirmedSuccess(id)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    /** 更新描述/评分/旋转方向/绝对时间戳（严禁发送相对偏移）。 */
    suspend fun updateItemMetadata(
        item: PhotoItem,
        description: String? = null,
        rating: Int? = null,
        orientation: Int? = null,
        absoluteTimeEpochSeconds: Long? = null,
    ): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("${item.space.apiPrefix}.Browse.Item", 2)
            submitted = true
            val params = buildMap {
                put("id", json.encodeToString(listOf(item.id)))
                description?.let { put("description", cap.encodeParameter(it)) }
                rating?.let { put("rating", it.coerceIn(0, 5).toString()) }
                orientation?.let { put("orientation", it.coerceIn(1, 8).toString()) }
                absoluteTimeEpochSeconds?.let { put("time", it.toString()) }
            }
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "set", preferredVersion = 2, oneShot = true, parameters = params,
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    /** 删除主流程必须走 <NS>.BackgroundTask.File.delete v1。 */
    suspend fun deleteItems(space: PhotoSpace, itemIds: List<Int>): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("${space.apiPrefix}.BackgroundTask.File", 1)
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "delete", preferredVersion = 1, oneShot = true,
                parameters = mapOf("item_id" to json.encodeToString(itemIds)),
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun triggerReindex(): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Foto.Index", 1)
            submitted = true
            workspace.api.call(workspace.resolvedProfile, workspace.session, cap, "reindex", preferredVersion = 1, oneShot = true)
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    internal companion object {
        private const val ITEM_ADDITIONAL =
            """["thumbnail","resolution","orientation","video_meta","exif","tag","description"]"""

        fun JsonObject.toPhotoItem(defaultSpace: PhotoSpace): PhotoItem? {
            val id = int("id") ?: return null
            val ownerUserId = int("owner_user_id") ?: 0
            val add = objectValue("additional")
            val thumb = add?.objectValue("thumbnail")
            val res = add?.objectValue("resolution")
            val video = add?.objectValue("video_meta")
            val exif = add?.objectValue("exif")
            val tags = add?.arrayValue("tag")?.mapNotNull { (it as? JsonObject)?.string("name") }.orEmpty()
            return PhotoItem(
                id = id,
                unitId = thumb?.int("unit_id") ?: id,
                space = if (defaultSpace == PhotoSpace.SHARED || ownerUserId == 0) defaultSpace else PhotoSpace.PERSONAL,
                filename = string("filename") ?: "item_$id",
                filesize = long("filesize") ?: 0L,
                takenEpochSeconds = long("time") ?: 0L,
                indexedEpochMillis = long("indexed_time") ?: 0L,
                ownerUserId = ownerUserId,
                folderId = int("folder_id") ?: 0,
                mediaType = string("type") ?: "photo",
                cacheKey = thumb?.string("cache_key"),
                width = res?.int("width") ?: 0,
                height = res?.int("height") ?: 0,
                orientation = add?.int("orientation") ?: 1,
                durationSeconds = video?.get("duration")?.jsonPrimitive?.doubleOrNull,
                description = add?.string("description").orEmpty(),
                rating = add?.int("rating") ?: 0,
                camera = exif?.string("camera"),
                lens = exif?.string("lens"),
                tags = tags,
            )
        }
    }
}
