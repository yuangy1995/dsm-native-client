package io.github.qwertyuiop1995.dsmnativeclient.feature.photos.data

import io.github.qwertyuiop1995.dsmnativeclient.core.media.DsmVideoQualityOption
import io.github.qwertyuiop1995.dsmnativeclient.core.media.DsmVideoStreamSpec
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
import kotlinx.coroutines.delay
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
    private val deletionPollIntervalMs: Long = 250L,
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
        personId: Int? = null,
        conceptId: Int? = null,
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
        // 相册查询为统一入口，固定走 SYNO.Foto.Browse.Item，具体空间归属由每项的 owner_user_id 决定。
        val browseApiName = if (albumId != null) {
            "SYNO.Foto.Browse.Item"
        } else {
            "${space.apiPrefix}.Browse.Item"
        }
        val cap = requireCap(browseApiName)
        val params = buildMap {
            put("offset", offset.toString())
            put("limit", limit.toString())
            put("additional", ITEM_ADDITIONAL)
            folderId?.let { put("folder_id", it.toString()) }
            albumId?.let { put("album_id", it.toString()) }
            personId?.let { put("person_id", it.toString()) }
            conceptId?.let { put("concept_id", it.toString()) }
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
            val rawName = obj.string("name").orEmpty()
            val displayName = rawName.trim('/').substringAfterLast('/').ifBlank { rawName.trimStart('/') }
            PhotoFolder(
                id = obj.int("id") ?: return@mapNotNull null,
                name = displayName,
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
            val thumb = obj.objectValue("additional")?.objectValue("thumbnail")
            PhotoAlbum(
                id = obj.int("id") ?: return@mapNotNull null,
                name = obj.string("name").orEmpty(),
                itemCount = obj.int("item_count") ?: 0,
                type = obj.string("type") ?: "normal",
                shared = obj["shared"]?.jsonPrimitive?.booleanOrNull == true,
                passphrase = obj.string("passphrase")?.takeIf(String::isNotBlank),
                isFrozen = obj["freeze_album"]?.jsonPrimitive?.booleanOrNull == true,
                isTemporaryShared = obj["temporary_shared"]?.jsonPrimitive?.booleanOrNull == true,
                coverUnitId = thumb?.int("unit_id"),
                coverCacheKey = thumb?.string("cache_key"),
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
            parameters = mapOf(
                "offset" to "0",
                "limit" to "200",
                "show_more" to "true",
                "additional" to """["thumbnail"]""",
            ),
        )
        return data.arrayValue("list").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            val id = obj.int("id") ?: return@mapNotNull null
            val thumb = obj.objectValue("additional")?.objectValue("thumbnail")
            val unitId = thumb?.int("unit_id")?.takeIf { it > 0 }
            PhotoPerson(
                id = id,
                name = obj.string("name").orEmpty(),
                itemCount = obj.int("item_count") ?: 0,
                visible = obj["show"]?.jsonPrimitive?.booleanOrNull != false,
                space = space,
                coverUnitId = unitId ?: id,
                coverCacheKey = thumb?.string("cache_key"),
                coverType = if (unitId == null) "person" else "unit",
            )
        }
    }

    suspend fun listConcepts(space: PhotoSpace): List<PhotoConcept> {
        val cap = requireCap("${space.apiPrefix}.Browse.Concept")
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 2,
            parameters = mapOf(
                "offset" to "0",
                "limit" to "200",
                "additional" to """["thumbnail"]""",
            ),
        )
        return data.arrayValue("list").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            val thumb = obj.objectValue("additional")?.objectValue("thumbnail")
            PhotoConcept(
                id = obj.int("id") ?: return@mapNotNull null,
                name = obj.string("name").orEmpty(),
                itemCount = obj.int("item_count") ?: 0,
                space = space,
                coverUnitId = thumb?.int("unit_id")?.takeIf { it > 0 },
                coverCacheKey = thumb?.string("cache_key")?.takeIf(String::isNotBlank),
            )
        }
    }

    suspend fun loadConceptCover(concept: PhotoConcept): ByteArray? {
        val unitId = concept.coverUnitId?.takeIf { it > 0 } ?: return null
        val cacheKey = concept.coverCacheKey?.takeIf(String::isNotBlank) ?: return null
        val cap = ApiCapability(
            name = "${concept.space.apiPrefix}.Thumbnail",
            path = "/synofoto/api/v2/${concept.space.thumbnailSegment}/Thumbnail/get",
            minVersion = 2,
            maxVersion = 2,
            requestFormat = "JSON",
        )
        return runCatching {
            workspace.api.readBinary(
                profile = workspace.resolvedProfile,
                session = workspace.session,
                capability = cap,
                preferredVersion = 2,
                method = "get",
                parameters = mapOf(
                    "id" to unitId.toString(),
                    "cache_key" to cap.encodeParameter(cacheKey),
                    "type" to cap.encodeParameter("unit"),
                    "size" to cap.encodeParameter("m"),
                ),
                maximumBytes = 4L * 1024L * 1024L,
            )
        }.getOrNull()
    }

    suspend fun listPhotoRequests(): List<PhotoRequestItem> {
        val cap = requireCap("SYNO.Foto.PhotoRequest", 1)
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 1,
            parameters = mapOf("offset" to "0", "limit" to "100"),
        )
        return data.arrayValue("list").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            val passphrase = obj.string("passphrase")?.takeIf(String::isNotBlank)
            val id = obj.int("id") ?: passphrase?.hashCode() ?: return@mapNotNull null
            val name = obj.string("subject")?.takeIf(String::isNotBlank) ?: obj.string("name").orEmpty()
            val enabled = obj["is_folder_valid"]?.jsonPrimitive?.booleanOrNull
                ?: (obj["enabled"]?.jsonPrimitive?.booleanOrNull != false)
            PhotoRequestItem(
                id = id,
                name = name,
                passphrase = passphrase,
                enabled = enabled,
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
                "cache_key" to cap.encodeParameter(cacheKey),
                "type" to cap.encodeParameter("unit"),
                "size" to cap.encodeParameter(size),
            ),
            maximumBytes = 8L * 1024L * 1024L,
        )
    }

    suspend fun loadAlbumCover(album: PhotoAlbum): ByteArray? {
        val unitId = album.coverUnitId?.takeIf { it > 0 } ?: return null
        val cacheKey = album.coverCacheKey?.takeIf(String::isNotBlank) ?: return null
        val cap = ApiCapability(
            name = "SYNO.Foto.Thumbnail",
            path = "/synofoto/api/v2/p/Thumbnail/get",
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
                "id" to unitId.toString(),
                "cache_key" to cap.encodeParameter(cacheKey),
                "type" to cap.encodeParameter("unit"),
                "album_id" to album.id.toString(),
                "size" to cap.encodeParameter("m"),
            ),
            maximumBytes = 4L * 1024L * 1024L,
        )
    }

    suspend fun loadPersonAvatar(person: PhotoPerson): ByteArray? {
        val unitId = person.coverUnitId?.takeIf { it > 0 } ?: person.id.takeIf { it > 0 } ?: return null
        val cacheKey = person.coverCacheKey?.takeIf(String::isNotBlank) ?: "${unitId}_0"
        val cap = ApiCapability(
            name = "${person.space.apiPrefix}.Thumbnail",
            path = "/synofoto/api/v2/${person.space.thumbnailSegment}/Thumbnail/get",
            minVersion = 2,
            maxVersion = 2,
            requestFormat = "JSON",
        )
        val baseParams = mapOf(
            "id" to unitId.toString(),
            "cache_key" to cap.encodeParameter(cacheKey),
            "type" to cap.encodeParameter(person.coverType),
        )
        return runCatching {
            workspace.api.readBinary(
                profile = workspace.resolvedProfile,
                session = workspace.session,
                capability = cap,
                preferredVersion = 2,
                method = "get",
                parameters = if (person.coverType == "person") baseParams else baseParams + ("size" to cap.encodeParameter("m")),
                maximumBytes = 4L * 1024L * 1024L,
            )
        }.getOrElse {
            runCatching {
                workspace.api.readBinary(
                    profile = workspace.resolvedProfile,
                    session = workspace.session,
                    capability = cap,
                    preferredVersion = 2,
                    method = "get",
                    parameters = baseParams + ("size" to cap.encodeParameter("sm")),
                    maximumBytes = 4L * 1024L * 1024L,
                )
            }.getOrNull()
        }
    }

    private data class ResolvedVideoSourceInfo(
        val videoId: Int,
        val sourceType: String,
        val conversions: List<String>,
    )

    private suspend fun fetchVideoSourceInfo(item: PhotoItem): ResolvedVideoSourceInfo {
        if (!item.isVideo && !item.isLivePhoto) {
            throw DsmFailure(null, "Not a playable media item", "Select a video or Live Photo.", kind = DsmErrorKind.INVALID_RESPONSE)
        }
        if (item.isLivePhoto) {
            val unitCap = requireCap("${item.space.apiPrefix}.Browse.Unit", 1)
            val data = workspace.api.call(
                profile = workspace.resolvedProfile,
                session = workspace.session,
                capability = unitCap,
                method = "get",
                preferredVersion = 1,
                parameters = mapOf(
                    "id_item" to json.encodeToString(listOf(item.id)),
                    "additional" to """["orientation","resolution","thumbnail","video_meta","video_convert"]""",
                ),
            )
            val entries = data.arrayValue("list").mapNotNull { it as? JsonObject }
            val entry = entries.singleOrNull()?.takeIf { it.int("id_item") == item.id }
                ?: throw DsmFailure(null, "Live Photo unit not found", "Refresh the photo library and retry.", kind = DsmErrorKind.INVALID_RESPONSE)
            val videoUnits = entry.arrayValue("unit")
                .mapNotNull { it as? JsonObject }
                .filter { it.string("live_type") == "video" }
            val videoUnit = videoUnits.singleOrNull()
            val resolvedUnitId = videoUnit?.int("id")?.takeIf { it > 0 }
                ?: throw DsmFailure(null, "Live Photo video unit unavailable", "Try downloading the original file instead.", kind = DsmErrorKind.INVALID_RESPONSE)
            val conversions = videoUnit.objectValue("additional")
                ?.arrayValue("video_convert")
                ?.mapNotNull { (it as? JsonObject)?.string("quality") }
                .orEmpty()
            return ResolvedVideoSourceInfo(resolvedUnitId, "unit", conversions)
        }

        val itemCap = requireCap("${item.space.apiPrefix}.Browse.Item")
        val data = workspace.api.call(
            profile = workspace.resolvedProfile,
            session = workspace.session,
            capability = itemCap,
            method = "get",
            preferredVersion = 5,
            parameters = mapOf(
                "id" to json.encodeToString(listOf(item.id)),
                "additional" to """["video_convert"]""",
            ),
        )
        val entries = data.arrayValue("list").mapNotNull { it as? JsonObject }
        val entry = entries.singleOrNull()?.takeIf {
            it.int("id") == item.id && it.string("type").equals("video", ignoreCase = true)
        } ?: throw DsmFailure(null, "Video metadata not found", "Refresh the photo library and retry.", kind = DsmErrorKind.INVALID_RESPONSE)
        val conversions = entry.objectValue("additional")
            ?.arrayValue("video_convert")
            ?.mapNotNull { (it as? JsonObject)?.string("quality") }
            .orEmpty()
        return ResolvedVideoSourceInfo(item.id, "item", conversions)
    }

    /**
     * 解析视频或实况照片的安全流媒体源（严格对齐 macOS 与 docs/api/discovery/endpoints/photos-library.md）：
     * - 实况照片：调用 <NS>.Browse.Unit v1，定位 live_type == "video" 的唯一视频单元（绝不回退主照片 ID）。
     * - 普通视频：调用 <NS>.Browse.Item v5 读取 video_convert 列表。
     * - 画质顺序：raw > orig_h264 > high > medium > low > mobile；命中 raw 或无转码版时走无 force_download 的 Download v2，否则走 Streaming v2。
     */
    suspend fun resolveVideoStream(item: PhotoItem): DsmVideoStreamSpec {
        val info = fetchVideoSourceInfo(item)
        val selectedQuality = VIDEO_QUALITY_PRIORITY.firstOrNull { candidate -> candidate in info.conversions }
        val streamingCap = workspace.capability("${item.space.apiPrefix}.Streaming")
        if (selectedQuality == null || selectedQuality == "raw" || streamingCap == null) {
            val downloadCap = requireCap("${item.space.apiPrefix}.Download", 2)
            val idParamKey = if (info.sourceType == "unit") "unit_id" else "item_id"
            return DsmVideoStreamSpec(
                capability = downloadCap,
                preferredVersion = 2,
                method = "download",
                parameters = mapOf(idParamKey to json.encodeToString(listOf(info.videoId))),
                expectedTotalBytes = if (info.sourceType == "item") item.filesize.takeIf { it > 0 } else null,
                preferLocalTempFile = item.isLivePhoto,
            )
        }
        return DsmVideoStreamSpec(
            capability = streamingCap,
            preferredVersion = 2,
            method = "streaming",
            parameters = mapOf(
                "id" to info.videoId.toString(),
                "type" to streamingCap.encodeParameter(info.sourceType),
                "quality" to streamingCap.encodeParameter(selectedQuality),
                "use_mov" to "true",
            ),
            expectedTotalBytes = null,
            preferLocalTempFile = item.isLivePhoto,
        )
    }

    /**
     * 解析视频可供用户切换的全部画质列表（原画 + 服务端实际生成的转码规格）：
     * - 始终包含 `"original"`（无 force_download 的 Download v2）。
     * - 按 `orig_h264` > `high` > `medium` > `low` > `mobile` 顺序追加 DSM `video_convert` 中实际返回的档位，跳过 `"raw"`。
     */
    suspend fun resolveVideoQualities(item: PhotoItem): List<DsmVideoQualityOption> {
        val info = fetchVideoSourceInfo(item)
        val downloadCap = requireCap("${item.space.apiPrefix}.Download", 2)
        val streamingCap = workspace.capability("${item.space.apiPrefix}.Streaming")
        return buildVideoQualityOptions(
            videoId = info.videoId,
            sourceType = info.sourceType,
            conversions = info.conversions,
            filesize = item.filesize,
            preferLocalTempFile = item.isLivePhoto,
            downloadCap = downloadCap,
            streamingCap = streamingCap,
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
        mtimeEpochSeconds: Long = System.currentTimeMillis() / 1000L,
    ): MutationResult<Int> {
        var submitted = false
        return try {
            val cap = requireCap("${space.apiPrefix}.Upload.Item", 1)
            submitted = true
            val fields = buildMap {
                put("name", cap.encodeParameter(filename))
                put("duplicate", cap.encodeParameter("rename"))
                put("mtime", mtimeEpochSeconds.toString())
                if (targetFolderId != null) {
                    put("target_folder_id", targetFolderId.toString())
                } else {
                    put("folder", """["PhotoLibrary"]""")
                    put("uploadDestination", cap.encodeParameter("timeline"))
                }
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

    /**
     * 删除主流程必须走 <NS>.BackgroundTask.File.delete v1（同时携带 item_id 与 folder_id 数组），
     * 提交后只读确认统一后台任务状态及同空间 Browse.Item.get v5 空回读，不自动重放删除请求。
     */
    suspend fun deleteItems(space: PhotoSpace, itemIds: List<Int>): MutationResult<Unit> {
        val targetIds = itemIds.distinct()
        if (targetIds.isEmpty()) return MutationResult.ConfirmedSuccess(Unit)
        var submitted = false
        val receipt = try {
            val cap = requireCap("${space.apiPrefix}.BackgroundTask.File", 1)
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "delete", preferredVersion = 1, oneShot = true,
                parameters = mapOf(
                    "item_id" to json.encodeToString(targetIds),
                    "folder_id" to "[]",
                ),
            )
        } catch (error: DsmFailure) {
            return error.toMutationResult(submitted)
        }
        val taskId = receipt.objectValue("task_info")?.int("id")?.takeIf { it > 0 }
        return verifyDeletedItems(space, targetIds, taskId)
    }

    private suspend fun verifyDeletedItems(
        space: PhotoSpace,
        targetIds: List<Int>,
        taskId: Int?,
    ): MutationResult<Unit> {
        var taskDoneCleanly = false
        val infoCap = workspace.capability("SYNO.Foto.BackgroundTask.Info")
            ?.takeIf { 1 in it.minVersion..it.maxVersion }
        if (taskId != null && infoCap != null) {
            for (attempt in 0 until DELETE_STATUS_MAX_POLLS) {
                val statusData = try {
                    workspace.api.call(
                        workspace.resolvedProfile, workspace.session, infoCap, "get_status", preferredVersion = 1,
                        parameters = mapOf("id" to "[$taskId]"),
                    )
                } catch (error: DsmFailure) {
                    if (error.kind == DsmErrorKind.PERMISSION_DENIED || error.kind == DsmErrorKind.SESSION_EXPIRED) {
                        return error.toMutationResult(submitted = true)
                    }
                    break
                }
                val entry = statusData.arrayValue("list")
                    .mapNotNull { it as? JsonObject }
                    .firstOrNull { it.int("id") == taskId }
                    ?: break
                when (entry.string("status")) {
                    "done" -> {
                        val errors = entry.int("error") ?: 0
                        val skips = entry.int("skip") ?: 0
                        if (errors > 0 || skips > 0) {
                            return MutationResult.ConfirmedFailure(
                                DsmFailure(
                                    null,
                                    "Some items could not be deleted",
                                    "Refresh and check permissions.",
                                    kind = DsmErrorKind.REQUEST_FAILED,
                                ),
                            )
                        }
                        taskDoneCleanly = true
                        break
                    }
                    "error", "failed", "aborted" -> {
                        return MutationResult.ConfirmedFailure(
                            DsmFailure(
                                null,
                                "Deletion task did not complete",
                                "Refresh and try again.",
                                kind = DsmErrorKind.REQUEST_FAILED,
                            ),
                        )
                    }
                    else -> {
                        if (attempt + 1 < DELETE_STATUS_MAX_POLLS && deletionPollIntervalMs > 0L) {
                            delay(deletionPollIntervalMs)
                        }
                    }
                }
            }
        }

        val itemCap = workspace.capability("${space.apiPrefix}.Browse.Item")
            ?.takeIf { 5 in it.minVersion..it.maxVersion }
        if (itemCap == null) {
            return if (taskDoneCleanly) {
                MutationResult.ConfirmedSuccess(Unit)
            } else {
                MutationResult.SubmittedButUnverified(
                    DsmFailure(
                        null,
                        "Deletion could not be confirmed",
                        "Refresh the list to check the result.",
                        kind = DsmErrorKind.CHANGE_NOT_CONFIRMED,
                    ),
                )
            }
        }

        val targetIdSet = targetIds.toSet()
        for (attempt in 0 until DELETE_VERIFY_MAX_ATTEMPTS) {
            var anyStillPresent = false
            for (chunk in targetIds.chunked(100)) {
                val data = try {
                    workspace.api.call(
                        workspace.resolvedProfile, workspace.session, itemCap, "get", preferredVersion = 5,
                        parameters = mapOf("id" to json.encodeToString(chunk)),
                    )
                } catch (error: DsmFailure) {
                    return if (error.kind == DsmErrorKind.PERMISSION_DENIED || error.kind == DsmErrorKind.SESSION_EXPIRED) {
                        error.toMutationResult(submitted = true)
                    } else {
                        MutationResult.SubmittedButUnverified(error)
                    }
                }
                val stillPresent = data.arrayValue("list")
                    .mapNotNull { (it as? JsonObject)?.int("id") }
                    .any { it in targetIdSet }
                if (stillPresent) {
                    anyStillPresent = true
                    break
                }
            }
            if (!anyStillPresent) {
                return MutationResult.ConfirmedSuccess(Unit)
            }
            if (attempt + 1 < DELETE_VERIFY_MAX_ATTEMPTS && deletionPollIntervalMs > 0L) {
                delay(deletionPollIntervalMs)
            }
        }
        return MutationResult.SubmittedButUnverified(
            DsmFailure(
                null,
                "Deletion is still being processed",
                "Refresh the list to check the result.",
                kind = DsmErrorKind.CHANGE_NOT_CONFIRMED,
            ),
        )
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
        private const val DELETE_STATUS_MAX_POLLS = 16
        private const val DELETE_VERIFY_MAX_ATTEMPTS = 3
        private val VIDEO_QUALITY_PRIORITY = listOf("raw", "orig_h264", "high", "medium", "low", "mobile")
        internal val TRANSCODED_QUALITY_ORDER = listOf("orig_h264", "high", "medium", "low", "mobile")
        private const val ITEM_ADDITIONAL =
            """["thumbnail","resolution","orientation","video_meta","video_convert","exif","tag","description","rating"]"""

        internal fun buildVideoQualityOptions(
            videoId: Int,
            sourceType: String,
            conversions: List<String>,
            filesize: Long,
            preferLocalTempFile: Boolean,
            downloadCap: ApiCapability,
            streamingCap: ApiCapability?,
        ): List<DsmVideoQualityOption> {
            val idParamKey = if (sourceType == "unit") "unit_id" else "item_id"
            val options = mutableListOf(
                DsmVideoQualityOption(
                    key = "original",
                    spec = DsmVideoStreamSpec(
                        capability = downloadCap,
                        preferredVersion = 2,
                        method = "download",
                        parameters = mapOf(idParamKey to "[${videoId}]"),
                        expectedTotalBytes = if (sourceType == "item") filesize.takeIf { it > 0 } else null,
                        preferLocalTempFile = preferLocalTempFile,
                    ),
                ),
            )
            if (streamingCap != null) {
                val available = conversions.toSet()
                TRANSCODED_QUALITY_ORDER
                    .filter { candidate -> candidate in available }
                    .forEach { quality ->
                        options += DsmVideoQualityOption(
                            key = quality,
                            spec = DsmVideoStreamSpec(
                                capability = streamingCap,
                                preferredVersion = 2,
                                method = "streaming",
                                parameters = mapOf(
                                    "id" to videoId.toString(),
                                    "type" to streamingCap.encodeParameter(sourceType),
                                    "quality" to streamingCap.encodeParameter(quality),
                                    "use_mov" to "true",
                                ),
                                expectedTotalBytes = null,
                                preferLocalTempFile = preferLocalTempFile,
                            ),
                        )
                    }
            }
            return options
        }

        fun JsonObject.toPhotoItem(defaultSpace: PhotoSpace): PhotoItem? {
            val id = int("id") ?: return null
            val rawOwnerUserId = int("owner_user_id")
            val resolvedSpace = when {
                rawOwnerUserId == null -> defaultSpace
                rawOwnerUserId == 0 -> PhotoSpace.SHARED
                else -> PhotoSpace.PERSONAL
            }
            val add = objectValue("additional")
            val thumb = add?.objectValue("thumbnail")
            val res = add?.objectValue("resolution")
            val video = add?.objectValue("video_meta")
            val exif = add?.objectValue("exif")
            val tags = add?.arrayValue("tag")?.mapNotNull { (it as? JsonObject)?.string("name") }.orEmpty()
            return PhotoItem(
                id = id,
                unitId = thumb?.int("unit_id") ?: id,
                space = resolvedSpace,
                filename = string("filename") ?: "item_$id",
                filesize = long("filesize") ?: 0L,
                takenEpochSeconds = long("time") ?: 0L,
                indexedEpochMillis = long("indexed_time") ?: 0L,
                ownerUserId = rawOwnerUserId ?: 0,
                folderId = int("folder_id") ?: 0,
                mediaType = string("type") ?: "photo",
                cacheKey = thumb?.string("cache_key"),
                width = res?.int("width") ?: 0,
                height = res?.int("height") ?: 0,
                orientation = add?.int("orientation") ?: 1,
                durationMillis = video?.long("duration") ?: video?.get("duration")?.jsonPrimitive?.doubleOrNull?.toLong(),
                description = add?.string("description").orEmpty(),
                rating = add?.int("rating") ?: 0,
                camera = exif?.string("camera"),
                lens = exif?.string("lens"),
                tags = tags,
            )
        }
    }
}
