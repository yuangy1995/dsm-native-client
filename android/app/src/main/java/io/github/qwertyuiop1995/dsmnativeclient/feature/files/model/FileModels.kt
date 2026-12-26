package io.github.qwertyuiop1995.dsmnativeclient.feature.files.model

data class FileItem(
    val name: String,
    val path: String,
    val isDir: Boolean,
    val realPath: String? = null,
    val size: Long = 0L,
    val extension: String = "",
    val mountPointType: String? = null,
    val ownerUser: String? = null,
    val ownerGroup: String? = null,
    val createdEpochSeconds: Long? = null,
    val modifiedEpochSeconds: Long? = null,
    val accessedEpochSeconds: Long? = null,
    val posixMode: Int? = null,
    val isAclMode: Boolean = false,
    val canRead: Boolean? = null,
    val canWrite: Boolean? = null,
    val canDelete: Boolean? = null,
) {
    val isRecycleEntry: Boolean
        get() = path.split('/').contains("#recycle")

    val isImage: Boolean
        get() = extension.lowercase() in IMAGE_EXTENSIONS

    val isVideo: Boolean
        get() = extension.lowercase() in VIDEO_EXTENSIONS

    val isPdf: Boolean
        get() = extension.equals("pdf", ignoreCase = true)

    val isText: Boolean
        get() = extension.lowercase() in TEXT_EXTENSIONS

    val isArchive: Boolean
        get() = extension.lowercase() in ARCHIVE_EXTENSIONS

    companion object {
        val IMAGE_EXTENSIONS = setOf("jpg", "jpeg", "jfif", "png", "gif", "heic", "heif", "hif", "webp", "bmp", "tif", "tiff")
        val VIDEO_EXTENSIONS = setOf("mp4", "m4v", "mov", "avi", "mkv", "webm", "mpeg", "mpg")
        val TEXT_EXTENSIONS = setOf("txt", "md", "json", "xml", "yml", "yaml", "ini", "conf", "log", "csv", "sh", "kt", "swift", "py", "js", "ts", "html", "css")
        val ARCHIVE_EXTENSIONS = setOf("zip", "7z", "tar", "gz", "tgz", "rar", "bz2", "xz")
    }
}

data class FilePage(
    val items: List<FileItem>,
    val offset: Int,
    val total: Int,
) {
    val hasMore: Boolean get() = offset + items.size < total
}

data class FileSearchResult(
    val items: List<FileItem>,
    val total: Int,
    val finished: Boolean,
    val hasNotIndexShare: Boolean = false,
)

data class FileFavorite(
    val path: String,
    val name: String,
    val status: String,
)

data class FileShareLink(
    val id: String,
    val name: String,
    val path: String,
    val url: String,
    val isFolder: Boolean,
    val hasPassword: Boolean,
    val dateExpired: String?,
    val dateAvailable: String?,
    val expireTimes: Int,
    val enableUpload: Boolean,
    val linkOwner: String?,
)

data class ArchiveEntry(
    val itemId: Int,
    val name: String,
    val path: String,
    val isDir: Boolean,
    val size: Long,
)

data class FileBackgroundTask(
    val taskId: String,
    val api: String,
    val method: String,
    val finished: Boolean,
    val progress: Float,
)

data class FileAclRule(
    val ownerName: String,
    val ownerType: String,
    val permissionType: String,
    val canRead: Boolean,
    val canWrite: Boolean,
    val canDelete: Boolean,
    val canExecute: Boolean,
)

data class FilePermissionSummary(
    val realPath: String,
    val ownerName: String,
    val ownerType: String,
    val isAcl: Boolean,
    val isInherited: Boolean,
    val aclEditable: Boolean,
    val canChangePermission: Boolean,
    val rules: List<FileAclRule>,
)

data class FileMountEntry(
    val mountPoint: String,
    val remotePath: String,
    val protocol: String,
    val isIso: Boolean,
)

data class FileVfsProfile(
    val id: String,
    val protocol: String,
    val protocolName: String,
    val hostname: String,
    val port: Int?,
    val alias: String,
    val account: String,
    val uri: String?,
    val isConnected: Boolean,
)

data class FileVfsProtocol(
    val protocol: String,
    val name: String,
    val defaultPort: Int,
)

data class FileStationSettings(
    val bandwidthEnable: Boolean,
    val sharingAllow: Boolean,
    val fileRequestAllow: Boolean,
    val transferLogEnable: Boolean,
    val useUnixDefaultPerm: Boolean,
    val bandwidthMode: String = if (bandwidthEnable) "bandwidth_enable" else "bandwidth_disable",
    val sharingAllowMode: String = if (sharingAllow) "everyone" else "admin",
    val fileRequestAllowMode: String = if (fileRequestAllow) "everyone" else "admin",
)

data class FileBandwidthRule(
    val name: String,
    val ownerType: String,
    val policy: String,
    val uploadLimit1: Long,
    val downloadLimit1: Long,
    val schedulePlan: String,
)

data class FileShareTheme(
    val enableLogoCustomize: Boolean,
    val enableBackgroundCustomize: Boolean,
    val backgroundColor: String,
    val footerMessage: String,
)

enum class FileSortField(val apiValue: String) {
    NAME("name"),
    SIZE("size"),
    MODIFIED("mtime"),
    TYPE("type"),
}

enum class FileViewMode { LIST, GRID }

enum class FileBrowserTab {
    BROWSE,
    FAVORITES,
    SHARES,
    REMOTE,
    SETTINGS,
}

/** 防止归档条目路径逃逸（`..` 或绝对路径越界）。 */
fun isSafeArchiveEntryPath(path: String): Boolean {
    val normalized = path.replace('\\', '/')
    if (normalized.startsWith('/')) return false
    return normalized.split('/').none { it == ".." }
}
