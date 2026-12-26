package io.github.qwertyuiop1995.dsmnativeclient.feature.photos.model

enum class PhotoSpace(val apiPrefix: String, val thumbnailSegment: String) {
    PERSONAL("SYNO.Foto", "p"),
    SHARED("SYNO.FotoTeam", "t"),
}

data class PhotoIdentity(
    val profileId: String,
    val space: PhotoSpace,
    val unitId: Int,
)

data class PhotoItem(
    val id: Int,
    val unitId: Int,
    val space: PhotoSpace,
    val filename: String,
    val filesize: Long,
    val takenEpochSeconds: Long,
    val indexedEpochMillis: Long,
    val ownerUserId: Int,
    val folderId: Int,
    val mediaType: String,
    val cacheKey: String?,
    val width: Int = 0,
    val height: Int = 0,
    val orientation: Int = 1,
    val durationMillis: Long? = null,
    val description: String = "",
    val rating: Int = 0,
    val camera: String? = null,
    val lens: String? = null,
    val tags: List<String> = emptyList(),
) {
    val isVideo: Boolean get() = mediaType.equals("video", ignoreCase = true)
    val isLivePhoto: Boolean get() = mediaType.equals("live", ignoreCase = true)
    fun identity(profileId: String) = PhotoIdentity(profileId, space, unitId)
}

data class PhotoFolder(
    val id: Int,
    val name: String,
    val parentId: Int,
    val space: PhotoSpace,
    val shared: Boolean,
)

data class PhotoAlbum(
    val id: Int,
    val name: String,
    val itemCount: Int,
    val type: String,
    val shared: Boolean,
    val passphrase: String?,
    val isFrozen: Boolean,
    val isTemporaryShared: Boolean,
    val coverUnitId: Int? = null,
    val coverCacheKey: String? = null,
)

data class PhotoPerson(
    val id: Int,
    val name: String,
    val itemCount: Int,
    val visible: Boolean,
    val space: PhotoSpace,
    val coverUnitId: Int? = null,
    val coverCacheKey: String? = null,
    val coverType: String = "person",
)

data class PhotoConcept(
    val id: Int,
    val name: String,
    val itemCount: Int,
    val space: PhotoSpace,
    val coverUnitId: Int? = null,
    val coverCacheKey: String? = null,
)

data class PhotoRequestItem(
    val id: Int,
    val name: String,
    val passphrase: String?,
    val enabled: Boolean,
)

data class PhotosCapabilitySummary(
    val personalAvailable: Boolean,
    val sharedAvailable: Boolean,
    val sharedDisabledByServer: Boolean,
    val userDisplayName: String?,
)

enum class PhotosTab {
    TIMELINE,
    FOLDERS,
    ALBUMS,
    PEOPLE,
    CONCEPTS,
    SHARING,
}
