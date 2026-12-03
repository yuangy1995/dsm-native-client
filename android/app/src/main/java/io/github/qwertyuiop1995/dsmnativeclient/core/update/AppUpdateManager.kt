package io.github.qwertyuiop1995.dsmnativeclient.core.update

import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.provider.Settings
import androidx.core.content.FileProvider
import io.github.qwertyuiop1995.dsmnativeclient.BuildConfig
import java.io.File
import java.io.FileOutputStream
import java.security.MessageDigest
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.longOrNull
import okhttp3.OkHttpClient
import okhttp3.Request

data class AppReleaseInfo(
    val versionName: String,
    val tagName: String,
    val title: String,
    val releaseNotes: String,
    val publishedAt: String,
    val apkDownloadUrl: String,
    val apkFileName: String,
    val apkSizeBytes: Long,
    val sha256DownloadUrl: String? = null,
    val pageUrl: String = "",
)

enum class AppUpdateStatus {
    IDLE,
    CHECKING,
    UP_TO_DATE,
    AVAILABLE,
    DOWNLOADING,
    READY_TO_INSTALL,
    INSTALL_PERMISSION_REQUIRED,
    ERROR,
}

data class AppUpdateState(
    val status: AppUpdateStatus = AppUpdateStatus.IDLE,
    val currentVersion: String = normalizeVersionDisplay(BuildConfig.VERSION_NAME),
    val availableRelease: AppReleaseInfo? = null,
    val downloadedApkPath: String? = null,
    val downloadedBytes: Long = 0L,
    val totalBytes: Long = 0L,
    val errorKind: AppUpdateErrorKind? = null,
) {
    val downloadProgress: Float?
        get() = if (totalBytes > 0L) (downloadedBytes.toFloat() / totalBytes.toFloat()).coerceIn(0f, 1f) else null

    val hasAvailableUpdate: Boolean
        get() = availableRelease != null && status in setOf(
            AppUpdateStatus.AVAILABLE,
            AppUpdateStatus.DOWNLOADING,
            AppUpdateStatus.READY_TO_INSTALL,
            AppUpdateStatus.INSTALL_PERMISSION_REQUIRED,
        )
}

enum class AppUpdateErrorKind {
    NETWORK,
    DOWNLOAD_FAILED,
    CHECKSUM_MISMATCH,
    INSTALL_LAUNCH_FAILED,
}

/**
 * 应用内在线升级管理器（基于 GitHub Releases 正式版）：
 * - 启动静默检测或设置页手动检查最新 Android 正式版本；
 * - 应用内流式下载 APK 并自动做 SHA-256 校验（若发布页附带 .sha256）；
 * - 通过 FileProvider 一键调起系统安装器完成平滑覆盖升级。
 */
object AppUpdateManager {
    private const val RELEASES_API_URL =
        "https://api.github.com/repos/yuangy1995/dsm-native-client/releases?per_page=50"

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val json = Json { ignoreUnknownKeys = true }
    private val http: OkHttpClient by lazy {
        OkHttpClient.Builder()
            .connectTimeout(15, TimeUnit.SECONDS)
            .readTimeout(30, TimeUnit.SECONDS)
            .followRedirects(true)
            .followSslRedirects(true)
            .build()
    }

    private val _state = MutableStateFlow(AppUpdateState())
    val state: StateFlow<AppUpdateState> = _state.asStateFlow()

    @Volatile
    private var initialCheckTriggered = false

    fun triggerInitialSilentCheck() {
        if (initialCheckTriggered) return
        initialCheckTriggered = true
        checkForUpdates(silent = true)
    }

    fun checkForUpdates(silent: Boolean = false) {
        val currentStatus = _state.value.status
        if (currentStatus == AppUpdateStatus.CHECKING || currentStatus == AppUpdateStatus.DOWNLOADING) return
        if (!silent) {
            _state.update { it.copy(status = AppUpdateStatus.CHECKING, errorKind = null) }
        }
        scope.launch {
            val currentVer = normalizeVersionDisplay(BuildConfig.VERSION_NAME)
            try {
                val request = Request.Builder()
                    .url(RELEASES_API_URL)
                    .header("Accept", "application/vnd.github+json")
                    .header("User-Agent", "LanStash-Android/$currentVer")
                    .build()
                val bodyText = http.newCall(request).execute().use { resp ->
                    if (resp.code == 404) return@use "[]"
                    if (!resp.isSuccessful) error("HTTP ${resp.code}")
                    resp.body?.string().orEmpty()
                }
                val candidate = parseLatestEligibleRelease(
                    releasesJson = bodyText,
                    currentVersion = currentVer,
                )
                if (candidate != null) {
                    _state.update {
                        it.copy(
                            status = AppUpdateStatus.AVAILABLE,
                            currentVersion = currentVer,
                            availableRelease = candidate,
                            errorKind = null,
                        )
                    }
                } else {
                    _state.update {
                        it.copy(
                            status = if (silent) AppUpdateStatus.IDLE else AppUpdateStatus.UP_TO_DATE,
                            currentVersion = currentVer,
                            availableRelease = null,
                            errorKind = null,
                        )
                    }
                }
            } catch (_: Throwable) {
                if (!silent) {
                    _state.update {
                        it.copy(
                            status = AppUpdateStatus.ERROR,
                            errorKind = AppUpdateErrorKind.NETWORK,
                        )
                    }
                }
            }
        }
    }

    fun downloadAndInstall(context: Context) {
        val release = _state.value.availableRelease ?: return
        if (_state.value.status == AppUpdateStatus.DOWNLOADING) return
        val appContext = context.applicationContext

        // 若此前已完整下载同一安装包，直接唤起安装。
        val existingPath = _state.value.downloadedApkPath
        if (!existingPath.isNullOrBlank()) {
            val existingFile = File(existingPath)
            if (existingFile.exists() && existingFile.length() > 0L && existingFile.name == sanitizeApkFilename(release.apkFileName)) {
                launchInstaller(appContext, existingFile)
                return
            }
        }

        _state.update {
            it.copy(
                status = AppUpdateStatus.DOWNLOADING,
                downloadedBytes = 0L,
                totalBytes = release.apkSizeBytes.coerceAtLeast(0L),
                errorKind = null,
            )
        }
        scope.launch {
            if (!release.apkDownloadUrl.startsWith("https://", ignoreCase = true)) {
                _state.update { it.copy(status = AppUpdateStatus.ERROR, errorKind = AppUpdateErrorKind.DOWNLOAD_FAILED) }
                return@launch
            }
            val updatesDir = File(appContext.cacheDir, "updates").apply { mkdirs() }
            updatesDir.listFiles()?.forEach { runCatching { it.delete() } }
            val safeName = sanitizeApkFilename(release.apkFileName)
            val partFile = File(updatesDir, "$safeName.part")
            val finalFile = File(updatesDir, safeName)

            try {
                val request = Request.Builder()
                    .url(release.apkDownloadUrl)
                    .header("User-Agent", "LanStash-Android/${_state.value.currentVersion}")
                    .build()
                http.newCall(request).execute().use { resp ->
                    if (!resp.isSuccessful) error("Download failed: ${resp.code}")
                    val body = resp.body ?: error("Empty download body")
                    val total = body.contentLength().takeIf { it > 0L } ?: release.apkSizeBytes
                    _state.update { it.copy(totalBytes = total.coerceAtLeast(0L)) }
                    body.byteStream().use { input ->
                        FileOutputStream(partFile).use { output ->
                            val buffer = ByteArray(64 * 1024)
                            var downloaded = 0L
                            var lastEmit = 0L
                            while (true) {
                                val read = input.read(buffer)
                                if (read < 0) break
                                output.write(buffer, 0, read)
                                downloaded += read
                                val now = System.currentTimeMillis()
                                if (now - lastEmit >= 120L) {
                                    lastEmit = now
                                    _state.update { it.copy(downloadedBytes = downloaded) }
                                }
                            }
                            output.flush()
                            _state.update { it.copy(downloadedBytes = downloaded) }
                        }
                    }
                }

                // 若该版本附带 .sha256 校验文件，强制核验摘要后再允许安装。
                val shaUrl = release.sha256DownloadUrl?.takeIf { it.startsWith("https://", ignoreCase = true) }
                if (shaUrl != null) {
                    val expectedHex = fetchExpectedSha256(shaUrl)
                    if (expectedHex != null) {
                        val actualHex = sha256Hex(partFile)
                        if (!actualHex.equals(expectedHex, ignoreCase = true)) {
                            runCatching { partFile.delete() }
                            _state.update {
                                it.copy(status = AppUpdateStatus.ERROR, errorKind = AppUpdateErrorKind.CHECKSUM_MISMATCH)
                            }
                            return@launch
                        }
                    }
                }

                if (finalFile.exists()) finalFile.delete()
                if (!partFile.renameTo(finalFile)) {
                    partFile.copyTo(finalFile, overwrite = true)
                    partFile.delete()
                }
                _state.update {
                    it.copy(
                        status = AppUpdateStatus.READY_TO_INSTALL,
                        downloadedApkPath = finalFile.absolutePath,
                    )
                }
                withContext(Dispatchers.Main) {
                    launchInstaller(appContext, finalFile)
                }
            } catch (_: Throwable) {
                runCatching { partFile.delete() }
                _state.update {
                    it.copy(status = AppUpdateStatus.ERROR, errorKind = AppUpdateErrorKind.DOWNLOAD_FAILED)
                }
            }
        }
    }

    fun launchPendingInstall(context: Context) {
        val path = _state.value.downloadedApkPath ?: return
        val file = File(path)
        if (!file.exists()) {
            _state.update { it.copy(status = AppUpdateStatus.AVAILABLE, downloadedApkPath = null) }
            return
        }
        launchInstaller(context.applicationContext, file)
    }

    private fun launchInstaller(appContext: Context, apkFile: File) {
        try {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O && !appContext.packageManager.canRequestPackageInstalls()) {
                _state.update { it.copy(status = AppUpdateStatus.INSTALL_PERMISSION_REQUIRED) }
                val permIntent = Intent(
                    Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES,
                    Uri.parse("package:${appContext.packageName}"),
                ).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
                appContext.startActivity(permIntent)
                return
            }
            val apkUri = FileProvider.getUriForFile(
                appContext,
                "${appContext.packageName}.update.fileprovider",
                apkFile,
            )
            val installIntent = Intent(Intent.ACTION_VIEW).apply {
                setDataAndType(apkUri, "application/vnd.android.package-archive")
                addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
                addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            }
            appContext.startActivity(installIntent)
            _state.update { it.copy(status = AppUpdateStatus.READY_TO_INSTALL) }
        } catch (_: Throwable) {
            _state.update {
                it.copy(status = AppUpdateStatus.ERROR, errorKind = AppUpdateErrorKind.INSTALL_LAUNCH_FAILED)
            }
        }
    }

    private fun fetchExpectedSha256(url: String): String? = runCatching {
        val req = Request.Builder()
            .url(url)
            .header("User-Agent", "LanStash-Android/${_state.value.currentVersion}")
            .build()
        http.newCall(req).execute().use { resp ->
            if (!resp.isSuccessful) return@use null
            val text = resp.body?.string().orEmpty()
            Regex("\\b[0-9a-fA-F]{64}\\b").find(text)?.value
        }
    }.getOrNull()

    private fun sha256Hex(file: File): String {
        val digest = MessageDigest.getInstance("SHA-256")
        file.inputStream().use { input ->
            val buf = ByteArray(64 * 1024)
            while (true) {
                val n = input.read(buf)
                if (n < 0) break
                digest.update(buf, 0, n)
            }
        }
        return digest.digest().joinToString("") { "%02x".format(it) }
    }

    private fun sanitizeApkFilename(raw: String): String {
        val cleaned = raw.replace(Regex("[^A-Za-z0-9._-]"), "_")
        return if (cleaned.endsWith(".apk", ignoreCase = true)) cleaned else "$cleaned.apk"
    }

    internal fun parseLatestEligibleRelease(
        releasesJson: String,
        currentVersion: String,
    ): AppReleaseInfo? {
        val array = runCatching { json.parseToJsonElement(releasesJson) as? JsonArray }.getOrNull() ?: return null
        var best: AppReleaseInfo? = null
        for (element in array) {
            val obj = element as? JsonObject ?: continue
            if ((obj["draft"] as? JsonPrimitive)?.booleanOrNull == true) continue
            // 仅检测正式发行版，忽略预发布与带预发布后缀的版本。
            if ((obj["prerelease"] as? JsonPrimitive)?.booleanOrNull == true) continue

            val tagName = (obj["tag_name"] as? JsonPrimitive)?.contentOrNull?.trim().orEmpty()
            val lowerTag = tagName.lowercase()
            if (lowerTag.startsWith("macos/") || lowerTag.startsWith("ios/") || lowerTag.startsWith("windows/")) continue
            val versionName = extractSemanticVersion(tagName) ?: continue
            if (versionName.contains('-')) continue
            if (compareSemanticVersions(versionName, currentVersion) <= 0) continue

            val assets = (obj["assets"] as? JsonArray).orEmpty().mapNotNull { it as? JsonObject }
            val apkAsset = selectBestAndroidApkAsset(assets) ?: continue
            val apkName = (apkAsset["name"] as? JsonPrimitive)?.contentOrNull.orEmpty()
            val apkUrl = (apkAsset["browser_download_url"] as? JsonPrimitive)?.contentOrNull
                ?.takeIf { it.startsWith("https://", ignoreCase = true) }
                ?: continue
            val apkSize = (apkAsset["size"] as? JsonPrimitive)?.longOrNull ?: 0L
            val shaAsset = assets.firstOrNull { asset ->
                val name = (asset["name"] as? JsonPrimitive)?.contentOrNull.orEmpty()
                name.equals("$apkName.sha256", ignoreCase = true) ||
                    (name.contains("android", ignoreCase = true) && name.endsWith(".sha256", ignoreCase = true))
            }
            val shaUrl = (shaAsset?.get("browser_download_url") as? JsonPrimitive)?.contentOrNull
                ?.takeIf { it.startsWith("https://", ignoreCase = true) }

            val candidate = AppReleaseInfo(
                versionName = versionName,
                tagName = tagName,
                title = (obj["name"] as? JsonPrimitive)?.contentOrNull?.takeIf(String::isNotBlank) ?: tagName,
                releaseNotes = (obj["body"] as? JsonPrimitive)?.contentOrNull?.trim().orEmpty(),
                publishedAt = (obj["published_at"] as? JsonPrimitive)?.contentOrNull.orEmpty(),
                apkDownloadUrl = apkUrl,
                apkFileName = apkName,
                apkSizeBytes = apkSize,
                sha256DownloadUrl = shaUrl,
                pageUrl = (obj["html_url"] as? JsonPrimitive)?.contentOrNull.orEmpty(),
            )
            if (best == null || compareSemanticVersions(candidate.versionName, best.versionName) > 0) {
                best = candidate
            }
        }
        return best
    }

    private fun selectBestAndroidApkAsset(assets: List<JsonObject>): JsonObject? {
        val apks = assets.filter { asset ->
            val name = (asset["name"] as? JsonPrimitive)?.contentOrNull.orEmpty().lowercase()
            name.endsWith(".apk") && !name.contains("androidtest")
        }
        if (apks.isEmpty()) return null
        return apks.firstOrNull { asset ->
            val name = (asset["name"] as? JsonPrimitive)?.contentOrNull.orEmpty().lowercase()
            !name.contains("debug")
        } ?: apks.first()
    }
}

internal fun normalizeVersionDisplay(raw: String): String =
    extractSemanticVersion(raw) ?: raw.removeSuffix("-debug").trimStart('v', 'V')

internal fun extractSemanticVersion(raw: String): String? {
    val cleaned = raw.trim().removeSuffix("-debug")
    val match = Regex("(\\d+\\.\\d+(?:\\.\\d+)?(?:-[0-9A-Za-z.]+)?)").find(cleaned)
    return match?.groupValues?.get(1)
}

/**
 * 比较语义化版本（支持 0.1.0、0.2.0-beta.1、1.0.0-rc.2 等测试预发布版本）。
 * 正式版高于同主版本号的预发布版（如 0.2.0 > 0.2.0-beta.1 > 0.1.0）。
 */
internal fun compareSemanticVersions(a: String, b: String): Int {
    val parsedA = parseSemVer(a)
    val parsedB = parseSemVer(b)
    val maxCore = maxOf(parsedA.core.size, parsedB.core.size)
    for (i in 0 until maxCore) {
        val va = parsedA.core.getOrElse(i) { 0 }
        val vb = parsedB.core.getOrElse(i) { 0 }
        if (va != vb) return va.compareTo(vb)
    }
    return when {
        parsedA.pre == null && parsedB.pre == null -> 0
        parsedA.pre == null -> 1
        parsedB.pre == null -> -1
        else -> comparePrerelease(parsedA.pre, parsedB.pre)
    }
}

private data class ParsedSemVer(val core: List<Int>, val pre: List<String>?)

private fun parseSemVer(raw: String): ParsedSemVer {
    val norm = extractSemanticVersion(raw) ?: raw.trim()
    val dashIdx = norm.indexOf('-')
    val coreStr = if (dashIdx >= 0) norm.substring(0, dashIdx) else norm
    val preStr = if (dashIdx >= 0) norm.substring(dashIdx + 1) else null
    val core = coreStr.split('.').map { it.toIntOrNull() ?: 0 }
    val pre = preStr?.takeIf { it.isNotBlank() }?.split('.')
    return ParsedSemVer(core, pre)
}

private fun comparePrerelease(a: List<String>, b: List<String>): Int {
    val max = maxOf(a.size, b.size)
    for (i in 0 until max) {
        if (i >= a.size) return -1
        if (i >= b.size) return 1
        val pa = a[i]
        val pb = b[i]
        val na = pa.toIntOrNull()
        val nb = pb.toIntOrNull()
        val cmp = when {
            na != null && nb != null -> na.compareTo(nb)
            na != null -> -1
            nb != null -> 1
            else -> pa.compareTo(pb, ignoreCase = true)
        }
        if (cmp != 0) return cmp
    }
    return 0
}
