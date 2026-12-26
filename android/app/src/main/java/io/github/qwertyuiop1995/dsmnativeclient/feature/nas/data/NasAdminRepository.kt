package io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data

import io.github.qwertyuiop1995.dsmnativeclient.core.model.MutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.model.toMutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.domain.ApiCapability
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmErrorKind
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.network.arrayValue
import io.github.qwertyuiop1995.dsmnativeclient.network.bool
import io.github.qwertyuiop1995.dsmnativeclient.network.encodeParameter
import io.github.qwertyuiop1995.dsmnativeclient.network.int
import io.github.qwertyuiop1995.dsmnativeclient.network.long
import io.github.qwertyuiop1995.dsmnativeclient.network.objectValue
import io.github.qwertyuiop1995.dsmnativeclient.network.string
import java.io.InputStream
import java.net.URLDecoder
import java.text.SimpleDateFormat
import java.util.Calendar
import java.util.Locale
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonNull
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.doubleOrNull
import kotlinx.serialization.json.put

data class NasSystemOverview(
    val model: String,
    val firmwareVersion: String,
    val ramSizeMb: Int,
    val cpuCores: Int,
    val cpuFamily: String = "",
    val cpuSeries: String = "",
    val cpuClockSpeedMhz: Int = 0,
    val temperatureCelsius: Int?,
    val uptimeText: String,
    val cpuUsagePercent: Int?,
    val memoryUsagePercent: Int?,
    val swapUsagePercent: Int? = null,
    val networkRxBytesPerSec: Long = 0L,
    val networkTxBytesPerSec: Long = 0L,
    val diskReadBytesPerSec: Long = 0L,
    val diskWriteBytesPerSec: Long = 0L,
    val diskUtilizationPercent: Int? = null,
    val totalStorageBytes: Long = 0L,
    val usedStorageBytes: Long = 0L,
) {
    val cpuDisplayName: String
        get() = listOf(cpuFamily, cpuSeries)
            .map(String::trim)
            .filter(String::isNotBlank)
            .distinct()
            .joinToString(" ")
}

data class NasStoragePoolItem(
    val id: String,
    val name: String,
    val raidType: String = "",
    val status: String = "",
    val totalBytes: Long = 0L,
    val usedBytes: Long = 0L,
    val isWritable: Boolean = true,
    val isScrubbing: Boolean = false,
    val diskIds: List<String> = emptyList(),
    val spareDiskIds: List<String> = emptyList(),
) {
    val usageFraction: Float
        get() = if (totalBytes > 0L) (usedBytes.toFloat() / totalBytes.toFloat()).coerceIn(0f, 1f) else 0f
}

data class NasVolumeItem(
    val id: String,
    val status: String,
    val totalBytes: Long,
    val usedBytes: Long,
    val fileSystem: String = "",
    val isEncrypted: Boolean = false,
    val isWritable: Boolean = true,
    val poolId: String = "",
    val volumePath: String = "",
) {
    val freeBytes: Long get() = (totalBytes - usedBytes).coerceAtLeast(0L)
    val usageFraction: Float
        get() = if (totalBytes > 0) (usedBytes.toFloat() / totalBytes.toFloat()).coerceIn(0f, 1f) else 0f
}

data class NasDiskItem(
    val id: String,
    val device: String,
    val name: String,
    val model: String,
    val sizeBytes: Long,
    val temperatureCelsius: Int?,
    val status: String,
    val smartStatus: String,
    val vendor: String = "",
    val diskType: String = "",
    val isSsd: Boolean = false,
    val usedBy: String = "",
    val serialNumber: String = "",
    val firmwareVersion: String = "",
    val location: String = "",
    val estimatedLifePercent: Int? = null,
    val badSectorCount: Int? = null,
    val supportsSmartTest: Boolean = true,
)

data class NasExternalDevice(
    val id: String,
    val name: String,
    val busType: String,
    val status: String,
)

data class NasPackageItem(
    val id: String,
    val name: String,
    val version: String,
    val description: String,
    val status: String,
    val startable: Boolean,
    val installType: String = "",
    val dsmApps: List<String> = emptyList(),
    val canUninstall: Boolean = false,
    val isUpgradeAvailable: Boolean = false,
    val upgradeVersion: String? = null,
    val upgradeLink: String? = null,
    val upgradeMd5: String? = null,
    val upgradeSizeBytes: Long? = null,
    val upgradeTypeInt: Int = 0,
    val upgradeIsOfficial: Boolean = true,
    val upgradeIsQuick: Boolean = false,
    val upgradeIsBeta: Boolean = false,
    val url: String? = null,
) {
    val isRunning: Boolean get() = status.equals("running", ignoreCase = true) || status.equals("active", ignoreCase = true)
}

data class NasPackageCatalogItem(
    val id: String,
    val name: String,
    val version: String,
    val description: String,
    val changelog: String = "",
    val publisher: String = "",
    val isOfficial: Boolean = true,
    val isBeta: Boolean = false,
    val sizeBytes: Long? = null,
    val installedVersion: String? = null,
    val isUpdateAvailable: Boolean = false,
    val isQuickInstall: Boolean = false,
    val link: String? = null,
    val md5: String? = null,
    val installTypeInt: Int = 0,
    val thumbnailUrl: String? = null,
    val isPaid: Boolean = false,
) {
    val isInstalled: Boolean get() = !installedVersion.isNullOrBlank()
}

data class NasPackageFeed(
    val name: String,
    val url: String,
)

data class NasPackageCatalogSnapshot(
    val items: List<NasPackageCatalogItem>,
    val feeds: List<NasPackageFeed>,
    val communityAvailable: Boolean,
)

data class NasScheduledTask(
    val id: Int,
    val name: String,
    val owner: String,
    val realOwner: String,
    val enabled: Boolean,
    val canRun: Boolean,
    val type: String = "",
)

data class NasUserItem(
    val name: String,
    val description: String,
    val email: String,
    val expired: String,
    val isDisabled: Boolean = false,
)

data class NasConnectionItem(
    val who: String,
    val from: String,
    val type: String,
    val descr: String,
    val pid: String? = null,
    val did: String? = null,
    val time: String = "",
    val isCurrentConnection: Boolean = false,
    val canKick: Boolean = false,
) {
    val stableKey: String get() = "$type|$who|$from|${did ?: pid ?: descr}|$time"
}

enum class NasLogSeverity {
    INFO,
    WARNING,
    ERROR,
}

enum class NasLogTimeRange {
    ALL,
    TODAY,
    LAST_7_DAYS,
    LAST_30_DAYS,
}

fun filterNasLogs(
    logs: List<NasLogItem>,
    timeRange: NasLogTimeRange,
    severity: NasLogSeverity?,
    query: String,
    nowMillis: Long = System.currentTimeMillis(),
): List<NasLogItem> {
    val timeFiltered = filterNasLogsByTime(logs, timeRange, nowMillis)
    val severityFiltered = if (severity == null) {
        timeFiltered
    } else {
        timeFiltered.filter { it.severity == severity }
    }
    val trimmed = query.trim()
    if (trimmed.isEmpty()) return severityFiltered
    return severityFiltered.filter { item ->
        item.description.contains(trimmed, ignoreCase = true) ||
            item.who.contains(trimmed, ignoreCase = true) ||
            item.source.contains(trimmed, ignoreCase = true) ||
            item.time.contains(trimmed, ignoreCase = true)
    }
}

fun filterNasLogsByTime(
    logs: List<NasLogItem>,
    timeRange: NasLogTimeRange,
    nowMillis: Long = System.currentTimeMillis(),
): List<NasLogItem> {
    if (timeRange == NasLogTimeRange.ALL) return logs
    val cutoffMillis = when (timeRange) {
        NasLogTimeRange.ALL -> Long.MIN_VALUE
        NasLogTimeRange.TODAY -> Calendar.getInstance().apply {
            timeInMillis = nowMillis
            set(Calendar.HOUR_OF_DAY, 0)
            set(Calendar.MINUTE, 0)
            set(Calendar.SECOND, 0)
            set(Calendar.MILLISECOND, 0)
        }.timeInMillis
        NasLogTimeRange.LAST_7_DAYS -> nowMillis - 7L * 86_400_000L
        NasLogTimeRange.LAST_30_DAYS -> nowMillis - 30L * 86_400_000L
    }
    return logs.filter { item ->
        val ts = item.epochMillis ?: return@filter false
        ts >= cutoffMillis
    }
}

enum class PackageInstallPhase {
    CHECKING,
    DOWNLOADING,
    INSTALLING,
    VERIFYING,
    COMPLETED,
    FAILED,
}

data class NasLogItem(
    val time: String,
    val level: String,
    val who: String,
    val description: String,
    val source: String = "",
    val epochMillis: Long? = null,
    val severity: NasLogSeverity = classifyLogSeverity(level),
)

data class NasStorageSnapshot(
    val volumes: List<NasVolumeItem>,
    val disks: List<NasDiskItem>,
    val externalDevices: List<NasExternalDevice>,
    val overallStatus: String = "",
    val pools: List<NasStoragePoolItem> = emptyList(),
)

internal fun classifyLogSeverity(rawLevel: String): NasLogSeverity {
    val normalized = rawLevel.trim().lowercase()
    return when {
        normalized.contains("err") || normalized.contains("crit") || normalized.contains("alert") ||
            normalized.contains("emerg") || normalized.contains("fail") -> NasLogSeverity.ERROR
        normalized.contains("warn") -> NasLogSeverity.WARNING
        else -> NasLogSeverity.INFO
    }
}

internal fun parseNasLogEpochMillis(rawTime: String): Long? {
    val trimmed = rawTime.trim()
    if (trimmed.isEmpty()) return null
    val patterns = listOf(
        "yyyy/MM/dd HH:mm:ss",
        "yyyy-MM-dd HH:mm:ss",
        "yyyy/MM/dd HH:mm",
        "yyyy-MM-dd HH:mm",
        "yyyy-MM-dd'T'HH:mm:ss",
    )
    for (pattern in patterns) {
        val parsed = runCatching {
            SimpleDateFormat(pattern, Locale.US).apply { isLenient = false }.parse(trimmed)?.time
        }.getOrNull()
        if (parsed != null) return parsed
    }
    return null
}

/**
 * NAS 系统管理、存储与套件中心仓储，严格遵循 system-management.md 与 storage.md。
 * 注：DSM 在线补丁/跨版本更新按功能基准在 Android 端明确舍弃，不接入升级写接口。
 */
class NasAdminRepository(
    private val workspace: ConnectedWorkspace,
) {
    private val json = Json { ignoreUnknownKeys = true }

    private fun requireCap(name: String, requiredVersion: Int? = null): ApiCapability {
        val cap = workspace.capability(name)
            ?: throw DsmFailure(102, "Feature unsupported", "Check administrator permission or DSM version.", kind = DsmErrorKind.FEATURE_UNSUPPORTED)
        if (requiredVersion != null && requiredVersion !in cap.minVersion..cap.maxVersion) {
            throw DsmFailure(104, "Version unsupported", "Update DSM.", kind = DsmErrorKind.PACKAGE_VERSION_UNSUPPORTED)
        }
        return cap
    }

    suspend fun getOverview(): NasSystemOverview {
        val sysCap = requireCap("SYNO.Core.System")
        val info = workspace.api.call(workspace.resolvedProfile, workspace.session, sysCap, "info", preferredVersion = 3)
        val util = runCatching {
            val utilCap = requireCap("SYNO.Core.System.Utilization", 1)
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, utilCap, "get", preferredVersion = 1,
                parameters = mapOf(
                    "type" to utilCap.encodeParameter("current"),
                    "resource" to utilCap.encodeParameter("all"),
                ),
            )
        }.getOrNull()

        val cpuObj = util?.objectValue("cpu")
        val cpuUsage = cpuObj?.let {
            val user = it.int("user_load") ?: 0
            val sys = it.int("system_load") ?: 0
            val other = it.int("other_load") ?: 0
            (user + sys + other).coerceIn(0, 100)
        }
        val memObj = util?.objectValue("memory")
        val memUsage = memObj?.int("real_usage")
        val swapUsage = memObj?.int("swap_usage")

        val networkRows = util?.arrayValue("network").orEmpty().mapNotNull { it as? JsonObject }
        val totalNet = networkRows.firstOrNull { it.string("device").equals("total", ignoreCase = true) }
            ?: networkRows.firstOrNull()
        val netRx = totalNet?.long("rx") ?: 0L
        val netTx = totalNet?.long("tx") ?: 0L

        val diskTotal = util?.objectValue("disk")?.objectValue("total")
        val diskRead = diskTotal?.long("read_byte") ?: 0L
        val diskWrite = diskTotal?.long("write_byte") ?: 0L
        val diskUtil = diskTotal?.int("utilization")

        val storageSummary = runCatching { getStorageSnapshot().volumes }.getOrDefault(emptyList())
        val totalStorage = storageSummary.sumOf { it.totalBytes }
        val usedStorage = storageSummary.sumOf { it.usedBytes }

        return NasSystemOverview(
            model = info.string("model").orEmpty(),
            firmwareVersion = info.string("firmware_ver").orEmpty(),
            ramSizeMb = info.int("ram_size") ?: 0,
            cpuCores = info.int("cpu_cores") ?: 0,
            cpuFamily = info.string("cpu_family").orEmpty(),
            cpuSeries = info.string("cpu_series").orEmpty(),
            cpuClockSpeedMhz = info.int("cpu_clock_speed") ?: 0,
            temperatureCelsius = info.int("sys_temp"),
            uptimeText = info.string("up_time") ?: info.long("up_time")?.toString().orEmpty(),
            cpuUsagePercent = cpuUsage,
            memoryUsagePercent = memUsage,
            swapUsagePercent = swapUsage,
            networkRxBytesPerSec = netRx,
            networkTxBytesPerSec = netTx,
            diskReadBytesPerSec = diskRead,
            diskWriteBytesPerSec = diskWrite,
            diskUtilizationPercent = diskUtil,
            totalStorageBytes = totalStorage,
            usedStorageBytes = usedStorage,
        )
    }

    suspend fun getStorageSnapshot(): NasStorageSnapshot {
        val cap = requireCap("SYNO.Storage.CGI.Storage", 1)
        val data = workspace.api.call(workspace.resolvedProfile, workspace.session, cap, "load_info", preferredVersion = 1)
        val overallStatus = data.objectValue("overview_data")?.string("status_level")
            ?: data.objectValue("env")?.string("status")
            ?: ""
        val pools = data.arrayValue("storagePools").mapIndexedNotNull { index, entry ->
            val obj = entry as? JsonObject ?: return@mapIndexedNotNull null
            val id = obj.string("id") ?: obj.string("uuid") ?: "pool_${index + 1}"
            val size = obj.objectValue("size")
            val diskIds = obj.arrayValue("disks").mapNotNull { (it as? JsonPrimitive)?.content }
            val spareIds = obj.arrayValue("spares").mapNotNull { (it as? JsonPrimitive)?.content }
            NasStoragePoolItem(
                id = id,
                name = obj.string("desc")?.takeIf(String::isNotBlank)
                    ?: obj.string("vol_desc")?.takeIf(String::isNotBlank)
                    ?: id,
                raidType = obj.string("raidType") ?: obj.string("device_type").orEmpty(),
                status = obj.string("summary_status") ?: obj.string("status") ?: obj.string("space_status").orEmpty(),
                totalBytes = size?.long("total") ?: obj.long("size_total") ?: 0L,
                usedBytes = size?.long("used") ?: obj.long("size_used") ?: 0L,
                isWritable = obj.bool("is_writable") != false,
                isScrubbing = obj.bool("data_scrubbing") == true ||
                    obj.objectValue("data_scrubbing")?.string("status")?.let {
                        it.equals("running", ignoreCase = true) || it.equals("scrubbing", ignoreCase = true)
                    } == true ||
                    obj.bool("is_actioning") == true,
                diskIds = diskIds,
                spareDiskIds = spareIds,
            )
        }
        val volumes = data.arrayValue("volumes").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            val size = obj.objectValue("size")
            NasVolumeItem(
                id = obj.string("id") ?: return@mapNotNull null,
                status = obj.string("summary_status") ?: obj.string("status") ?: obj.string("space_status").orEmpty(),
                totalBytes = size?.long("total") ?: obj.long("size_total") ?: 0L,
                usedBytes = size?.long("used") ?: obj.long("size_used") ?: 0L,
                fileSystem = obj.string("fs_type").orEmpty(),
                isEncrypted = obj.bool("is_encrypted") == true,
                isWritable = obj.bool("is_writable") != false,
                poolId = obj.string("pool_path").orEmpty(),
                volumePath = obj.string("vol_path").orEmpty(),
            )
        }
        val disks = data.arrayValue("disks").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            val id = obj.string("id")?.takeIf(String::isNotBlank) ?: return@mapNotNull null
            val device = obj.string("device")?.takeIf(String::isNotBlank) ?: return@mapNotNull null
            val remainLife = obj.int("remain_life")?.takeIf { it >= 0 }
            val badSectors = obj.int("unc")?.takeIf { it >= 0 }
            NasDiskItem(
                id = id,
                device = device,
                name = obj.string("longName")?.takeIf(String::isNotBlank) ?: obj.string("name") ?: id,
                model = obj.string("model").orEmpty(),
                sizeBytes = obj.long("size_total") ?: 0L,
                temperatureCelsius = obj.int("temp"),
                status = obj.string("summary_status_key")
                    ?: obj.string("drive_status_key")
                    ?: obj.string("overview_status")
                    ?: obj.string("status").orEmpty(),
                smartStatus = obj.string("smart_status").orEmpty(),
                vendor = obj.string("vendor").orEmpty(),
                diskType = obj.string("diskType") ?: obj.string("portType").orEmpty(),
                isSsd = obj.bool("isSsd") == true,
                usedBy = obj.string("used_by") ?: obj.string("allocation_role").orEmpty(),
                serialNumber = obj.string("serial").orEmpty(),
                firmwareVersion = obj.string("firm").orEmpty(),
                location = obj.objectValue("container")?.string("str").orEmpty(),
                estimatedLifePercent = remainLife,
                badSectorCount = badSectors,
                supportsSmartTest = obj.bool("smart_test_support") != false,
            )
        }
        val externals = buildList {
            workspace.capability("SYNO.Core.ExternalDevice.Storage.USB")?.let { usbCap ->
                runCatching {
                    val res = workspace.api.call(workspace.resolvedProfile, workspace.session, usbCap, "list", preferredVersion = 1)
                    res.arrayValue("devices").mapNotNull { it as? JsonObject }.forEach { dev ->
                        add(
                            NasExternalDevice(
                                id = dev.string("dev_id") ?: dev.string("id").orEmpty(),
                                name = dev.string("dev_title") ?: dev.string("name") ?: "USB",
                                busType = "USB",
                                status = dev.string("status").orEmpty(),
                            ),
                        )
                    }
                }
            }
            workspace.capability("SYNO.Core.ExternalDevice.Storage.eSATA")?.let { sataCap ->
                runCatching {
                    val res = workspace.api.call(workspace.resolvedProfile, workspace.session, sataCap, "list", preferredVersion = 1)
                    res.arrayValue("devices").mapNotNull { it as? JsonObject }.forEach { dev ->
                        add(
                            NasExternalDevice(
                                id = dev.string("dev_id") ?: dev.string("id").orEmpty(),
                                name = dev.string("dev_title") ?: dev.string("name") ?: "eSATA",
                                busType = "eSATA",
                                status = dev.string("status").orEmpty(),
                            ),
                        )
                    }
                }
            }
        }
        return NasStorageSnapshot(
            volumes = volumes,
            disks = disks,
            externalDevices = externals,
            overallStatus = overallStatus,
            pools = pools,
        )
    }

    /** SMART 检测必须传原始 device 字段（不可用 UI 磁盘 id 替代）。 */
    suspend fun runSmartTest(device: String, type: String): MutationResult<Unit> {
        require(type in setOf("quick", "extend", "stop"))
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Core.Storage.Disk", 1)
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "do_smart_test", preferredVersion = 1, oneShot = true,
                parameters = mapOf(
                    "device" to cap.encodeParameter(device),
                    "type" to cap.encodeParameter(type),
                ),
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun listPackages(): List<NasPackageItem> {
        val cap = requireCap("SYNO.Core.Package")
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 2,
            parameters = mapOf(
                "offset" to "0",
                "limit" to "1000",
                "additional" to """["status","description","install_type","startable","dsm_apps","available_operation","ctl_uninstall","url"]""",
            ),
        )
        return data.arrayValue("packages").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            val add = obj.objectValue("additional")
            val installType = add?.string("install_type").orEmpty()
            val opObj = add?.objectValue("available_operation")
            val opList = add?.arrayValue("available_operation").orEmpty()
                .mapNotNull { (it as? JsonPrimitive)?.content?.lowercase() }
                .toSet()
            val ctlUninstall = add?.bool("ctl_uninstall")
            val canUninstall = installType.isNotBlank() &&
                !installType.equals("system", ignoreCase = true) &&
                !installType.equals("system_hidden", ignoreCase = true) &&
                ctlUninstall != false &&
                (ctlUninstall == true || "uninstall" in opList)
            val upgradeObj = opObj?.objectValue("upgrade")
            val isUpgradeAvailable = upgradeObj != null || "upgrade" in opList
            val dsmApps = when (val rawApps = add?.get("dsm_apps")) {
                is JsonPrimitive -> rawApps.content.split(Regex("\\s+")).filter(String::isNotBlank)
                is JsonArray -> rawApps.mapNotNull { (it as? JsonPrimitive)?.content?.takeIf(String::isNotBlank) }
                else -> emptyList()
            }
            val urlList = add?.arrayValue("url").orEmpty().mapNotNull { (it as? JsonPrimitive)?.content }
            val upgradeOfficial = upgradeObj?.string("source")?.equals("syno", ignoreCase = true) ?: true
            val upgradeQuick = upgradeOfficial &&
                (upgradeObj?.bool("qupgrade") != false) &&
                (upgradeObj?.objectValue("info")?.bool("blqinst") != false)

            NasPackageItem(
                id = obj.string("id") ?: return@mapNotNull null,
                name = obj.string("name") ?: obj.string("id").orEmpty(),
                version = obj.string("version").orEmpty(),
                description = add?.string("description").orEmpty(),
                status = add?.string("status") ?: add?.string("status_code").orEmpty(),
                startable = add?.bool("startable") == true,
                installType = installType,
                dsmApps = dsmApps,
                canUninstall = canUninstall,
                isUpgradeAvailable = isUpgradeAvailable,
                upgradeVersion = upgradeObj?.string("version"),
                upgradeLink = upgradeObj?.string("link"),
                upgradeMd5 = upgradeObj?.string("md5"),
                upgradeSizeBytes = upgradeObj?.long("size"),
                upgradeTypeInt = upgradeObj?.int("type") ?: 0,
                upgradeIsOfficial = upgradeOfficial,
                upgradeIsQuick = upgradeQuick,
                upgradeIsBeta = upgradeObj?.bool("beta") == true,
                url = urlList.firstOrNull(),
            )
        }.sortedBy { it.name.lowercase() }
    }

    suspend fun getPackageIcon(packageId: String, version: String): ByteArray? {
        val cap = workspace.capability("SYNO.Core.Package.Thumb") ?: return null
        return runCatching {
            workspace.api.readBinary(
                profile = workspace.resolvedProfile,
                session = workspace.session,
                capability = cap,
                preferredVersion = 1,
                method = "get",
                parameters = mapOf(
                    "name" to cap.encodeParameter(packageId),
                    "ver" to cap.encodeParameter(version),
                    "size" to "128",
                ),
                maximumBytes = 2L * 1024L * 1024L,
            )
        }.getOrNull()
    }

    suspend fun listPackageFeeds(): List<NasPackageFeed> {
        val cap = workspace.capability("SYNO.Core.Package.Feed") ?: return emptyList()
        val data = workspace.api.call(workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 1)
        return data.arrayValue("items").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            val url = obj.string("feed")?.takeIf(String::isNotBlank) ?: return@mapNotNull null
            val name = obj.string("name")?.takeIf(String::isNotBlank) ?: url
            NasPackageFeed(name = name, url = url)
        }
    }

    /** 加载官方与已配置第三方套件源（应用商店）目录；第三方源失败不阻断官方目录。 */
    suspend fun loadPackageCatalog(installedPackages: List<NasPackageItem>? = null): NasPackageCatalogSnapshot {
        val installed = installedPackages ?: listPackages()
        val installedById = installed.associateBy { it.id }
        val feeds = runCatching { listPackageFeeds() }.getOrDefault(emptyList())
        val serverCap = requireCap("SYNO.Core.Package.Server", 2)

        val officialData = workspace.api.call(
            workspace.resolvedProfile, workspace.session, serverCap, "list", preferredVersion = 2,
            parameters = mapOf("blforcereload" to "false", "blloadothers" to "false"),
        )
        val rows = mutableListOf<JsonObject>()
        officialData.arrayValue("packages").mapNotNullTo(rows) { it as? JsonObject }
        officialData.arrayValue("beta_packages").mapNotNullTo(rows) { it as? JsonObject }

        var communityAvailable = true
        try {
            val othersData = workspace.api.call(
                workspace.resolvedProfile, workspace.session, serverCap, "list", preferredVersion = 2,
                parameters = mapOf("blforcereload" to "false", "blloadothers" to "true"),
            )
            othersData.arrayValue("packages").mapNotNullTo(rows) { it as? JsonObject }
        } catch (_: Throwable) {
            communityAvailable = false
        }

        val dedup = linkedMapOf<String, NasPackageCatalogItem>()
        for (obj in rows) {
            val id = obj.string("id")?.takeIf(String::isNotBlank) ?: continue
            val name = obj.string("dname") ?: obj.string("name") ?: id
            val version = obj.string("version").orEmpty()
            val source = obj.string("source").orEmpty()
            val isOfficial = source.equals("syno", ignoreCase = true)
            val isBeta = obj.bool("beta") == true
            val current = installedById[id]
            val isUpdate = current != null &&
                version.isNotBlank() &&
                current.version.isNotBlank() &&
                current.version != version &&
                (current.isUpgradeAvailable || !isBeta)
            val quickFlag = if (current == null) obj.bool("qinst") else obj.bool("qupgrade")
            val isQuick = isOfficial && quickFlag != false && (obj.objectValue("info")?.bool("blqinst") != false)
            val thumbs = obj.arrayValue("thumbnail").mapNotNull { (it as? JsonPrimitive)?.content }
            val pricePresent = obj["price"] != null && obj["price"] != kotlinx.serialization.json.JsonNull
            val typeInt = obj.int("type") ?: current?.upgradeTypeInt ?: 0
            val matchedUpgrade = current?.takeIf { it.isUpgradeAvailable && it.upgradeVersion == version }

            val item = NasPackageCatalogItem(
                id = id,
                name = name,
                version = version,
                description = obj.string("desc") ?: obj.string("description").orEmpty(),
                changelog = obj.string("changelog").orEmpty(),
                publisher = obj.string("distributor") ?: obj.string("maintainer") ?: source,
                isOfficial = isOfficial,
                isBeta = isBeta,
                sizeBytes = obj.long("size") ?: matchedUpgrade?.upgradeSizeBytes,
                installedVersion = current?.version,
                isUpdateAvailable = isUpdate,
                isQuickInstall = isQuick,
                link = obj.string("link")?.takeIf(String::isNotBlank) ?: matchedUpgrade?.upgradeLink,
                md5 = obj.string("md5")?.takeIf(String::isNotBlank) ?: matchedUpgrade?.upgradeMd5,
                installTypeInt = typeInt,
                thumbnailUrl = thumbs.lastOrNull(),
                isPaid = pricePresent && typeInt != 0,
            )
            val prev = dedup[id]
            if (prev == null || (!prev.isOfficial && item.isOfficial)) {
                dedup[id] = item
            }
        }
        return NasPackageCatalogSnapshot(
            items = dedup.values.sortedBy { it.name.lowercase() },
            feeds = feeds,
            communityAvailable = communityAvailable,
        )
    }

    suspend fun controlPackage(
        packageId: String,
        start: Boolean,
        dsmApps: List<String> = emptyList(),
    ): MutationResult<Unit> {
        var submitted = false
        return try {
            val pkgCap = requireCap("SYNO.Core.Package", 1)
            val cap = requireCap("SYNO.Core.Package.Control", 1)
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, pkgCap, "feasibility_check", preferredVersion = 1,
                parameters = mapOf(
                    "type" to pkgCap.encodeParameter(if (start) "start_check" else "stop_check"),
                    "packages" to json.encodeToString(listOf(packageId)),
                ),
            )
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap,
                method = if (start) "start" else "stop",
                preferredVersion = 1,
                oneShot = true,
                parameters = buildMap {
                    put("id", cap.encodeParameter(packageId))
                    if (start) put("dsm_apps", json.encodeToString(dsmApps))
                },
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    /** 卸载套件：先做 feasibility_check，再单次提交卸载，最后回读确认已移除。 */
    suspend fun uninstallPackage(pkg: NasPackageItem): MutationResult<Unit> {
        if (!pkg.canUninstall) {
            return MutationResult.PermissionDenied(
                DsmFailure(null, "System package cannot be uninstalled", "This package is managed by DSM.", kind = DsmErrorKind.PERMISSION_DENIED),
            )
        }
        var submitted = false
        return try {
            val pkgCap = requireCap("SYNO.Core.Package", 1)
            val uninstallCap = requireCap("SYNO.Core.Package.Uninstallation", 1)
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, pkgCap, "feasibility_check", preferredVersion = 1,
                parameters = mapOf(
                    "type" to pkgCap.encodeParameter("uninstall_check"),
                    "packages" to json.encodeToString(listOf(pkg.id)),
                ),
            )
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, uninstallCap, "uninstall", preferredVersion = 1, oneShot = true,
                parameters = mapOf(
                    "id" to uninstallCap.encodeParameter(pkg.id),
                    "dsm_apps" to json.encodeToString(pkg.dsmApps),
                ),
            )
            val remaining = runCatching { listPackages() }.getOrNull()
            if (remaining != null && remaining.none { it.id == pkg.id }) {
                MutationResult.ConfirmedSuccess(Unit)
            } else {
                MutationResult.SubmittedButUnverified(
                    DsmFailure(null, "Uninstall submitted", "Refresh packages shortly.", kind = DsmErrorKind.CHANGE_NOT_CONFIRMED),
                )
            }
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    /**
     * 安装或升级套件（完整对齐 DSM 两阶段协议与 macOS 基线）：
     * - 快速安装/升级（blqinst=true）：提交单步任务 → 轮询 status → 回读 listPackages 核对版本号。
     * - 非快速/第三方套件（blqinst=false）：阶段 1 下载安装包并轮询 status → 阶段 2 调用
     *   SYNO.Core.Package.Installation.Download/check 校验下载包并提取安装参数 → 阶段 3 提交同步
     *   install/upgrade 真正安装 → 阶段 4 回读 listPackages 确认目标版本号已生效。
     */
    suspend fun installOrUpgradePackage(
        entry: NasPackageCatalogItem,
        onProgress: (PackageInstallPhase, Float?) -> Unit = { _, _ -> },
    ): MutationResult<Unit> {
        if (entry.isPaid) {
            return MutationResult.Unsupported(
                DsmFailure(null, "Paid package requires DSM Package Center", "Complete purchase in DSM Package Center.", kind = DsmErrorKind.FEATURE_UNSUPPORTED),
            )
        }
        var submitted = false
        var checkedDownloadForCleanup: JsonObject? = null
        val installCap = runCatching { requireCap("SYNO.Core.Package.Installation", 1) }.getOrNull()
        return try {
            onProgress(PackageInstallPhase.CHECKING, 0.05f)
            val pkgCap = requireCap("SYNO.Core.Package", 1)
            val cap = installCap ?: requireCap("SYNO.Core.Package.Installation", 1)
            val isUpgrade = entry.isInstalled
            val apiMethod = if (isUpgrade) "upgrade" else "install"

            workspace.api.call(
                workspace.resolvedProfile, workspace.session, pkgCap, "feasibility_check", preferredVersion = 1,
                parameters = mapOf(
                    "type" to pkgCap.encodeParameter("install_check"),
                    "packages" to json.encodeToString(listOf(entry.id)),
                ),
            )

            val checkData = if (2 in cap.minVersion..cap.maxVersion) {
                workspace.api.call(
                    workspace.resolvedProfile, workspace.session, cap, "check", preferredVersion = 2,
                    parameters = buildMap {
                        put("id", cap.encodeParameter(entry.id))
                        put("ver", cap.encodeParameter(entry.version))
                        put("blupgrade", isUpgrade.toString())
                        put("blCheckDep", "false")
                        entry.sizeBytes?.let { put("size", it.toString()) }
                    },
                )
            } else {
                null
            }
            if (checkData?.bool("is_occupied") == true) {
                onProgress(PackageInstallPhase.FAILED, null)
                return MutationResult.ConfirmedFailure(
                    DsmFailure(null, "Package Center is busy", "Wait for current package task to finish.", kind = DsmErrorKind.WORKSPACE_BUSY),
                )
            }
            val initialVolumes = checkData?.arrayValue("volume_list").orEmpty().mapNotNull { it as? JsonObject }
            val initialVolumePath = checkData?.string("volume_path")?.takeIf(String::isNotBlank)
                ?: initialVolumes.firstOrNull()?.string("mount_point")
                ?: "/volume1"

            if (entry.isQuickInstall) {
                // 路径 A：官方快速安装/升级（一步完成下载与安装）
                onProgress(PackageInstallPhase.INSTALLING, 0.12f)
                submitted = true
                val res = workspace.api.call(
                    workspace.resolvedProfile, workspace.session, cap,
                    method = apiMethod,
                    preferredVersion = 1,
                    oneShot = true,
                    parameters = mapOf(
                        "name" to cap.encodeParameter(entry.id),
                        "blqinst" to "true",
                        "volume_path" to cap.encodeParameter(initialVolumePath),
                        "is_syno" to entry.isOfficial.toString(),
                        "beta" to entry.isBeta.toString(),
                        "installrunpackage" to "true",
                    ),
                )
                val initialProgress = extractDouble(res, "progress")
                if (initialProgress != null && initialProgress < 0.0) {
                    onProgress(PackageInstallPhase.FAILED, null)
                    return MutationResult.ConfirmedFailure(
                        DsmFailure(null, "Package installation rejected", "Check Package Center.", kind = DsmErrorKind.REQUEST_FAILED),
                    )
                }
                val taskId = extractTaskId(res)
                if (!taskId.isNullOrBlank()) {
                    val pollOutcome = pollPackageTaskUntilFinished(
                        installCap = cap,
                        taskId = taskId,
                        maxAttempts = 300,
                        onTick = { rawProgress, attempt ->
                            val frac = rawProgress?.let { (0.12f + it * 0.78f).coerceIn(0.12f, 0.92f) }
                                ?: (0.15f + (attempt.coerceAtMost(75) * 0.01f)).coerceAtMost(0.90f)
                            onProgress(PackageInstallPhase.INSTALLING, frac)
                        },
                    )
                    if (pollOutcome == PackagePollOutcome.FAILED) {
                        onProgress(PackageInstallPhase.FAILED, null)
                        return MutationResult.ConfirmedFailure(
                            DsmFailure(null, "Package installation failed", "Check Package Center logs.", kind = DsmErrorKind.REQUEST_FAILED),
                        )
                    }
                }
            } else {
                // 路径 B：非快速/第三方套件两阶段流程（下载 → 校验 → 同步安装）
                val link = entry.link?.takeIf(String::isNotBlank)
                    ?: run {
                        onProgress(PackageInstallPhase.FAILED, null)
                        return MutationResult.ConfirmedFailure(
                            DsmFailure(null, "Package download link unavailable", "Install from DSM Package Center.", kind = DsmErrorKind.INVALID_RESPONSE),
                        )
                    }
                val downloadCap = requireCap("SYNO.Core.Package.Installation.Download", 1)

                // 阶段 1：下载 .spk 安装包到 NAS 暂存目录（不传 volume_path / installrunpackage）
                onProgress(PackageInstallPhase.DOWNLOADING, 0.10f)
                submitted = true
                val dlParams = buildMap {
                    put("name", cap.encodeParameter(entry.id))
                    put("blqinst", "false")
                    put("url", cap.encodeParameter(link))
                    entry.md5?.takeIf(String::isNotBlank)?.let { put("checksum", cap.encodeParameter(it)) }
                    entry.sizeBytes?.takeIf { it > 0 }?.let { put("filesize", it.toString()) }
                    put("type", entry.installTypeInt.toString())
                    put("operation", cap.encodeParameter(if (isUpgrade) "upgrade" else "install"))
                }
                val dlRes = workspace.api.call(
                    workspace.resolvedProfile, workspace.session, cap,
                    method = apiMethod,
                    preferredVersion = 1,
                    oneShot = true,
                    parameters = dlParams,
                )
                val dlInitialProgress = extractDouble(dlRes, "progress")
                if (dlInitialProgress != null && dlInitialProgress < 0.0) {
                    onProgress(PackageInstallPhase.FAILED, null)
                    return MutationResult.ConfirmedFailure(
                        DsmFailure(null, "Package download rejected", "Check network and Package Center.", kind = DsmErrorKind.DOWNLOAD_FAILED),
                    )
                }
                val dlTaskId = extractTaskId(dlRes)
                if (dlTaskId.isNullOrBlank()) {
                    onProgress(PackageInstallPhase.FAILED, null)
                    return MutationResult.ConfirmedFailure(
                        DsmFailure(null, "Missing package download task ID", "Try again later.", kind = DsmErrorKind.INVALID_RESPONSE),
                    )
                }
                val dlOutcome = pollPackageTaskUntilFinished(
                    installCap = cap,
                    taskId = dlTaskId,
                    maxAttempts = 300,
                    onTick = { rawProgress, attempt ->
                        val frac = rawProgress?.let { (0.10f + it * 0.45f).coerceIn(0.10f, 0.55f) }
                            ?: (0.12f + (attempt.coerceAtMost(40) * 0.01f)).coerceAtMost(0.52f)
                        onProgress(PackageInstallPhase.DOWNLOADING, frac)
                    },
                )
                if (dlOutcome != PackagePollOutcome.SUCCEEDED) {
                    onProgress(PackageInstallPhase.FAILED, null)
                    return MutationResult.ConfirmedFailure(
                        DsmFailure(null, "Package download failed", "Check NAS network and try again.", kind = DsmErrorKind.DOWNLOAD_FAILED),
                    )
                }

                // 阶段 2：校验已下载安装包并提取第二阶段安装元数据
                onProgress(PackageInstallPhase.INSTALLING, 0.58f)
                val checked = workspace.api.call(
                    workspace.resolvedProfile, workspace.session, downloadCap,
                    method = "check",
                    preferredVersion = 1,
                    parameters = mapOf("taskid" to downloadCap.encodeParameter("@SYNOPKG_DOWNLOAD_${entry.id}")),
                )
                checkedDownloadForCleanup = checked

                val errMsg = checked.string("errmsg")?.trim().orEmpty()
                if (errMsg.isNotEmpty()) {
                    cleanDownloadedPackage(cap, checked)
                    checkedDownloadForCleanup = null
                    onProgress(PackageInstallPhase.FAILED, null)
                    return MutationResult.ConfirmedFailure(
                        DsmFailure(null, errMsg, "Check Package Center.", kind = DsmErrorKind.REQUEST_FAILED),
                    )
                }
                val codesignErr = checked["codesign_error"]
                if (codesignErr != null && codesignErr !is JsonNull && codesignErr.toString().trim('"', ' ').isNotEmpty()) {
                    cleanDownloadedPackage(cap, checked)
                    checkedDownloadForCleanup = null
                    onProgress(PackageInstallPhase.FAILED, null)
                    return MutationResult.ConfirmedFailure(
                        DsmFailure(null, "Package signature not trusted", "Check trust level in DSM Package Center.", kind = DsmErrorKind.PERMISSION_DENIED),
                    )
                }

                val extraValuesJson = buildDefaultExtraValuesJson(checked, isUpgrade = isUpgrade)
                if (extraValuesJson == null) {
                    cleanDownloadedPackage(cap, checked)
                    checkedDownloadForCleanup = null
                    onProgress(PackageInstallPhase.FAILED, null)
                    return MutationResult.Unsupported(
                        DsmFailure(null, "Package requires interactive setup", "Complete installation in DSM Package Center.", kind = DsmErrorKind.FEATURE_UNSUPPORTED),
                    )
                }

                val preparedTaskId = packageCheckedMetadata(checked, "task_id")?.let { (it as? JsonPrimitive)?.contentOrNull }
                    ?.takeIf(String::isNotBlank)
                val preparedFilename = checked.string("filename")?.takeIf(String::isNotBlank)
                if (preparedTaskId == null && preparedFilename == null) {
                    cleanDownloadedPackage(cap, checked)
                    checkedDownloadForCleanup = null
                    onProgress(PackageInstallPhase.FAILED, null)
                    return MutationResult.ConfirmedFailure(
                        DsmFailure(null, "Incomplete package metadata", "Try again in DSM Package Center.", kind = DsmErrorKind.INVALID_RESPONSE),
                    )
                }

                // 阶段 2.5：结合下载包元数据重新检查目标存储空间
                val installTypeStr = packageCheckedMetadata(checked, "install_type")
                    ?.let { (it as? JsonPrimitive)?.contentOrNull }
                    .orEmpty()
                val isSystemPkg = installTypeStr.equals("system", ignoreCase = true) ||
                    installTypeStr.equals("system_hidden", ignoreCase = true)
                val envCheckParams = buildMap {
                    put("id", cap.encodeParameter(entry.id))
                    put("blCheckDep", "false")
                    listOf(
                        "install_type" to "install_type",
                        "install_on_cold_storage" to "install_on_cold_storage",
                        "breakpkgs" to "break_pkgs",
                        "replacepkgs" to "replace_pkgs",
                    ).forEach { (paramKey, sourceKey) ->
                        val metaVal = packageCheckedMetadata(checked, sourceKey)
                        if (metaVal != null && metaVal !is JsonNull) {
                            put(paramKey, cap.encodeParameter(metaVal))
                        }
                    }
                }
                val envData = if (2 in cap.minVersion..cap.maxVersion) {
                    runCatching {
                        workspace.api.call(
                            workspace.resolvedProfile, workspace.session, cap,
                            method = "check",
                            preferredVersion = 2,
                            parameters = envCheckParams,
                        )
                    }.getOrNull()
                } else {
                    null
                }
                val envVolumes = envData?.arrayValue("volume_list").orEmpty().mapNotNull { it as? JsonObject }
                val finalVolumePath = when {
                    isSystemPkg && envVolumes.isEmpty() -> ""
                    else -> envData?.string("volume_path")?.takeIf(String::isNotBlank)
                        ?: envVolumes.firstOrNull()?.string("mount_point")
                        ?: initialVolumePath
                }

                val canStart = (packageCheckedMetadata(checked, "startable")?.let { (it as? JsonPrimitive)?.booleanOrNull } != false) &&
                    (packageCheckedMetadata(checked, "install_reboot")?.let { (it as? JsonPrimitive)?.booleanOrNull } != true)
                val preparedTypeInt = checked.int("type") ?: entry.installTypeInt

                // 阶段 3：提交同步安装/升级请求（此时 NAS 真正停服、解包、替换并重启套件）
                onProgress(PackageInstallPhase.INSTALLING, 0.65f)
                val finalParams = buildMap {
                    put("volume_path", cap.encodeParameter(finalVolumePath))
                    put("extra_values", cap.encodeParameter(extraValuesJson))
                    put("type", preparedTypeInt.toString())
                    put("check_codesign", "true")
                    put("force", "true")
                    put("installrunpackage", canStart.toString())
                    if (preparedTaskId != null) {
                        put("task_id", cap.encodeParameter(preparedTaskId))
                    } else if (preparedFilename != null) {
                        put("path", cap.encodeParameter(preparedFilename))
                    }
                }
                checkedDownloadForCleanup = null
                var syncTimedOut = false
                try {
                    coroutineScope {
                        val ticker = launch {
                            var p = 0.66f
                            while (p < 0.90f) {
                                delay(2_000)
                                p = (p + 0.03f).coerceAtMost(0.90f)
                                onProgress(PackageInstallPhase.INSTALLING, p)
                            }
                        }
                        try {
                            workspace.api.call(
                                workspace.resolvedProfile, workspace.session, cap,
                                method = apiMethod,
                                preferredVersion = 1,
                                oneShot = true,
                                parameters = finalParams,
                            )
                        } finally {
                            ticker.cancel()
                        }
                    }
                } catch (error: DsmFailure) {
                    if (error.kind == DsmErrorKind.CONNECTION_FAILED && error.code == null) {
                        // 大套件同步安装超过 HTTP 读超时时，不误判失败，转入阶段 4 持续回读核对版本号。
                        syncTimedOut = true
                    } else {
                        throw error
                    }
                }

                // 阶段 4：强制回读已安装列表核对实际版本号
                onProgress(PackageInstallPhase.VERIFYING, 0.94f)
                val verified = verifyInstalledPackageVersion(
                    packageId = entry.id,
                    expectedVersion = entry.version,
                    maxAttempts = if (syncTimedOut) 30 else 15,
                )
                return if (verified) {
                    MutationResult.ConfirmedSuccess(Unit)
                } else {
                    onProgress(PackageInstallPhase.FAILED, null)
                    MutationResult.SubmittedButUnverified(
                        DsmFailure(null, "Package version not updated yet", "Refresh packages shortly or check DSM Package Center.", kind = DsmErrorKind.CHANGE_NOT_CONFIRMED),
                    )
                }
            }

            // 快速安装路径同样必须强制回读核对版本号，绝不误报“秒完成”
            onProgress(PackageInstallPhase.VERIFYING, 0.94f)
            val verified = verifyInstalledPackageVersion(
                packageId = entry.id,
                expectedVersion = entry.version,
                maxAttempts = 15,
            )
            if (verified) {
                MutationResult.ConfirmedSuccess(Unit)
            } else {
                onProgress(PackageInstallPhase.FAILED, null)
                MutationResult.SubmittedButUnverified(
                    DsmFailure(null, "Package version not updated yet", "Refresh packages shortly or check DSM Package Center.", kind = DsmErrorKind.CHANGE_NOT_CONFIRMED),
                )
            }
        } catch (error: DsmFailure) {
            if (checkedDownloadForCleanup != null && installCap != null) {
                runCatching { cleanDownloadedPackage(installCap, checkedDownloadForCleanup) }
            }
            onProgress(PackageInstallPhase.FAILED, null)
            error.toMutationResult(submitted)
        }
    }

    private enum class PackagePollOutcome { SUCCEEDED, FAILED, TIMEOUT }

    private suspend fun pollPackageTaskUntilFinished(
        installCap: ApiCapability,
        taskId: String,
        maxAttempts: Int,
        onTick: (Float?, Int) -> Unit,
    ): PackagePollOutcome {
        repeat(maxAttempts) { attempt ->
            delay(1_000)
            val envelope = runCatching {
                workspace.api.callEnvelope(
                    workspace.resolvedProfile, workspace.session, installCap, "status", preferredVersion = 1,
                    parameters = mapOf("task_id" to installCap.encodeParameter(taskId)),
                )
            }.getOrElse { err ->
                if (err is DsmFailure && err.kind in setOf(DsmErrorKind.PERMISSION_DENIED, DsmErrorKind.SESSION_EXPIRED)) {
                    throw err
                }
                runCatching {
                    workspace.api.callEnvelope(
                        workspace.resolvedProfile, workspace.session, installCap, "status", preferredVersion = 1,
                        parameters = mapOf("taskid" to installCap.encodeParameter(taskId)),
                    )
                }.getOrNull()
            } ?: return@repeat

            val payload = envelope.objectValue("data") ?: envelope
            val rawProgress = extractDouble(payload, "progress")
                ?.takeIf { it.isFinite() && it in 0.0..1.0 }
                ?.toFloat()
            onTick(rawProgress, attempt)

            val finished = payload.bool("finished") ?: envelope.bool("finished")
            if (finished == true) {
                val succeeded = payload.bool("success") ?: envelope.bool("success")
                return if (succeeded == true) PackagePollOutcome.SUCCEEDED else PackagePollOutcome.FAILED
            }
        }
        return PackagePollOutcome.TIMEOUT
    }

    private suspend fun verifyInstalledPackageVersion(
        packageId: String,
        expectedVersion: String,
        maxAttempts: Int,
    ): Boolean {
        repeat(maxAttempts) { attempt ->
            val current = runCatching { listPackages() }.getOrNull()?.firstOrNull { it.id == packageId }
            if (current != null && (expectedVersion.isBlank() || current.version == expectedVersion)) {
                val status = current.status.lowercase()
                val settling = status.contains("install") || status.contains("upgrad") || status == "starting"
                if (!settling || attempt >= maxAttempts - 1) {
                    return true
                }
            }
            if (attempt < maxAttempts - 1) {
                delay(2_000)
            }
        }
        return false
    }

    private suspend fun cleanDownloadedPackage(installCap: ApiCapability, checked: JsonObject) {
        val filename = checked.string("filename")?.takeIf(String::isNotBlank)
        val taskId = packageCheckedMetadata(checked, "task_id")
            ?.let { (it as? JsonPrimitive)?.contentOrNull }
            ?.takeIf(String::isNotBlank)
        when {
            filename != null -> runCatching {
                workspace.api.call(
                    workspace.resolvedProfile, workspace.session, installCap, "delete", preferredVersion = 1,
                    parameters = mapOf("path" to installCap.encodeParameter(filename)),
                )
            }
            taskId != null -> runCatching {
                workspace.api.call(
                    workspace.resolvedProfile, workspace.session, installCap, "clean", preferredVersion = 1,
                    parameters = mapOf("task_id" to installCap.encodeParameter(taskId)),
                )
            }
        }
    }

    private fun extractTaskId(obj: JsonObject): String? =
        obj.string("taskid")?.takeIf(String::isNotBlank)
            ?: obj.string("task_id")?.takeIf(String::isNotBlank)
            ?: obj.objectValue("data")?.string("taskid")?.takeIf(String::isNotBlank)
            ?: obj.objectValue("data")?.string("task_id")?.takeIf(String::isNotBlank)

    private fun extractDouble(obj: JsonObject, key: String): Double? =
        (obj[key] as? JsonPrimitive)?.doubleOrNull
            ?: (obj.objectValue("data")?.get(key) as? JsonPrimitive)?.doubleOrNull

    private fun packageCheckedMetadata(checked: JsonObject, key: String): JsonElement? =
        checked.objectValue("additional")?.get(key) ?: checked[key]

    /**
     * 解析下载包中的 install_pages 向导字段默认值。
     * 若新安装包含必填且无默认值的交互项，返回 null 提示用户前往套件中心完成配置。
     */
    internal fun buildDefaultExtraValuesJson(checked: JsonObject, isUpgrade: Boolean): String? {
        val rawPages = packageCheckedMetadata(checked, "install_pages") ?: return "{}"
        if (rawPages is JsonNull) return "{}"
        val parsedArray: JsonArray = when (rawPages) {
            is JsonArray -> rawPages
            is JsonPrimitive -> {
                val text = rawPages.contentOrNull?.trim().orEmpty()
                if (text.isEmpty()) return "{}"
                val decoded = runCatching { URLDecoder.decode(text, "UTF-8") }.getOrDefault(text)
                runCatching { json.parseToJsonElement(decoded) as? JsonArray }.getOrNull()
                    ?: return if (isUpgrade) "{}" else null
            }
            else -> return if (isUpgrade) "{}" else null
        }
        val defaults = linkedMapOf<String, JsonElement>()
        for (pageEl in parsedArray) {
            val items = (pageEl as? JsonObject)?.arrayValue("items").orEmpty()
            for (itemEl in items) {
                val itemObj = itemEl as? JsonObject ?: continue
                val type = itemObj.string("type") ?: continue
                val subitems = itemObj.arrayValue("subitems")
                for (subEl in subitems) {
                    val sub = subEl as? JsonObject ?: continue
                    val key = sub.string("key")?.takeIf(String::isNotBlank) ?: continue
                    val isBoolType = type == "multiselect" || type == "singleselect"
                    if (isBoolType) {
                        val flag = (sub["defaultValue"] as? JsonPrimitive)?.booleanOrNull == true
                        defaults[key] = JsonPrimitive(flag)
                    } else {
                        val defaultStr = sub.string("defaultValue") ?: sub.string("value").orEmpty()
                        val allowBlank = sub.objectValue("validator")?.bool("allowBlank")
                        if (!isUpgrade && allowBlank == false && defaultStr.isBlank()) {
                            return null
                        }
                        defaults[key] = JsonPrimitive(defaultStr)
                    }
                }
            }
        }
        return JsonObject(defaults).toString()
    }

    suspend fun uploadSpkPackage(contentLength: Long, openInputStream: () -> InputStream): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Core.Package.Installation", 1)
            submitted = true
            workspace.api.uploadMultipart(
                profile = workspace.resolvedProfile,
                session = workspace.session,
                capability = cap,
                version = 1,
                method = "upload",
                formFields = mapOf(
                    "additional" to """["description","maintainer","distributor","startable","dsm_apps","status","install_reboot"]""",
                ),
                filePartName = "file",
                filename = "package.spk",
                contentType = "application/octet-stream",
                contentLength = contentLength,
                openInputStream = openInputStream,
                includeSidInForm = false,
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    /** TaskScheduler.list 固定使用 v3（v4 实测返回 103）。 */
    suspend fun listScheduledTasks(): List<NasScheduledTask> {
        val cap = requireCap("SYNO.Core.TaskScheduler", 3)
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 3,
            parameters = mapOf("start" to "0", "limit" to "200"),
        )
        return data.arrayValue("tasks").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            NasScheduledTask(
                id = obj.int("id") ?: return@mapNotNull null,
                name = obj.string("name").orEmpty(),
                owner = obj.string("owner").orEmpty(),
                realOwner = obj.string("real_owner") ?: obj.string("owner").orEmpty(),
                enabled = obj.bool("enable") == true,
                canRun = obj.bool("can_run") != false,
                type = obj.string("type").orEmpty(),
            )
        }
    }

    /** 对齐官方 admin_center.js：set_enable 使用 v2 及 status 对象数组。 */
    suspend fun setScheduledTaskEnabled(task: NasScheduledTask, enabled: Boolean): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Core.TaskScheduler", 2)
            val statusArray = buildJsonArray {
                add(
                    buildJsonObject {
                        put("id", task.id)
                        if (task.realOwner.isNotBlank()) {
                            put("real_owner", task.realOwner)
                        }
                        put("enable", enabled)
                    },
                )
            }
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "set_enable", preferredVersion = 2, oneShot = true,
                parameters = mapOf("status" to statusArray.toString()),
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    /** 对齐官方 admin_center.js：run 使用 v2 及 tasks 对象数组 [{id, real_owner}]。 */
    suspend fun runScheduledTask(taskId: Int, realOwner: String = ""): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Core.TaskScheduler", 2)
            val tasksArray = buildJsonArray {
                add(
                    buildJsonObject {
                        put("id", taskId)
                        if (realOwner.isNotBlank()) {
                            put("real_owner", realOwner)
                        }
                    },
                )
            }
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "run", preferredVersion = 2, oneShot = true,
                parameters = mapOf("tasks" to tasksArray.toString()),
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun listUsers(): List<NasUserItem> {
        val cap = requireCap("SYNO.Core.User", 1)
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 1,
            parameters = mapOf("offset" to "0", "limit" to "200", "additional" to """["email","description","expired"]"""),
        )
        return data.arrayValue("users").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            val expiredRaw = obj.string("expired").orEmpty()
            val disabled = expiredRaw.equals("now", ignoreCase = true) || obj.bool("expired") == true
            NasUserItem(
                name = obj.string("name") ?: return@mapNotNull null,
                description = obj.string("description").orEmpty(),
                email = obj.string("email").orEmpty(),
                expired = expiredRaw,
                isDisabled = disabled,
            )
        }.sortedBy { it.name.lowercase() }
    }

    suspend fun createUser(
        name: String,
        description: String,
        email: String,
        password: String,
        disabled: Boolean = false,
    ): MutationResult<Unit> {
        val trimmed = name.trim()
        if (trimmed.isEmpty() || password.isEmpty()) {
            return MutationResult.ConfirmedFailure(
                DsmFailure(null, "Username and password required", "Enter username and password.", kind = DsmErrorKind.INVALID_RESPONSE),
            )
        }
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Core.User", 1)
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "create", preferredVersion = 1, oneShot = true,
                parameters = mapOf(
                    "name" to cap.encodeParameter(trimmed),
                    "description" to cap.encodeParameter(description.trim()),
                    "email" to cap.encodeParameter(email.trim()),
                    "expired" to disabled.toString(),
                    "password" to cap.encodeParameter(password),
                    "password_confirm" to cap.encodeParameter(password),
                ),
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun updateUser(
        name: String,
        description: String,
        email: String,
        disabled: Boolean,
        newPassword: String? = null,
    ): MutationResult<Unit> {
        if (workspace.profile.username.equals(name, ignoreCase = true) && disabled) {
            return MutationResult.PermissionDenied(
                DsmFailure(null, "Cannot disable current account", "Switch to another administrator account first.", kind = DsmErrorKind.PERMISSION_DENIED),
            )
        }
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Core.User", 1)
            submitted = true
            val params = buildMap {
                put("name", cap.encodeParameter(name))
                put("description", cap.encodeParameter(description.trim()))
                put("email", cap.encodeParameter(email.trim()))
                put("expired", disabled.toString())
                if (!newPassword.isNullOrEmpty()) {
                    put("password", cap.encodeParameter(newPassword))
                    put("password_confirm", cap.encodeParameter(newPassword))
                }
            }
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "set", preferredVersion = 1, oneShot = true,
                parameters = params,
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun deleteUser(name: String): MutationResult<Unit> {
        val trimmed = name.trim()
        if (trimmed.isEmpty() ||
            trimmed.equals("admin", ignoreCase = true) ||
            trimmed.equals("guest", ignoreCase = true) ||
            workspace.profile.username.equals(trimmed, ignoreCase = true)
        ) {
            return MutationResult.PermissionDenied(
                DsmFailure(null, "Protected account cannot be deleted", "System and current accounts are protected.", kind = DsmErrorKind.PERMISSION_DENIED),
            )
        }
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Core.User", 1)
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "delete", preferredVersion = 1, oneShot = true,
                parameters = mapOf("name" to json.encodeToString(listOf(trimmed))),
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun listConnections(): List<NasConnectionItem> {
        val cap = requireCap("SYNO.Core.CurrentConnection", 1)
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 1,
            parameters = mapOf(
                "start" to "0",
                "limit" to "100",
                "sort_by" to cap.encodeParameter("time"),
                "sort_direction" to cap.encodeParameter("DESC"),
            ),
        )
        return data.arrayValue("items").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            val who = obj.string("who") ?: return@mapNotNull null
            val from = obj.string("from").orEmpty()
            val type = obj.string("type").orEmpty()
            val descr = obj.string("descr").orEmpty()
            val pid = obj.string("pid") ?: obj.long("pid")?.toString()
            val did = obj.string("did")
            val isCurrent = obj.bool("is_current_connected") == true
            val isHttp = type.equals("HTTP/HTTPS", ignoreCase = true)
            val identityKnown = if (isHttp) !did.isNullOrBlank() && descr.isNotBlank() else !pid.isNullOrBlank() && type.isNotBlank()
            val canKick = (obj.bool("can_be_kicked") == true) && !isCurrent && identityKnown && from.isNotBlank()
            NasConnectionItem(
                who = who,
                from = from,
                type = type,
                descr = descr,
                pid = pid,
                did = did,
                time = obj.string("time").orEmpty(),
                isCurrentConnection = isCurrent,
                canKick = canKick,
            )
        }
    }

    suspend fun kickConnection(connection: NasConnectionItem): MutationResult<Unit> {
        if (!connection.canKick || connection.isCurrentConnection) {
            return MutationResult.PermissionDenied(
                DsmFailure(null, "Connection cannot be disconnected", "Current or protected connections cannot be kicked.", kind = DsmErrorKind.PERMISSION_DENIED),
            )
        }
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Core.CurrentConnection", 1)
            val isHttp = connection.type.equals("HTTP/HTTPS", ignoreCase = true)
            val serviceArr = if (!isHttp) {
                buildJsonArray {
                    add(
                        buildJsonObject {
                            put("who", connection.who)
                            put("from", connection.from)
                            put("pid", connection.pid.orEmpty())
                            put("type", connection.type)
                        },
                    )
                }
            } else {
                buildJsonArray {}
            }
            val httpArr = if (isHttp) {
                buildJsonArray {
                    add(
                        buildJsonObject {
                            put("who", connection.who)
                            put("from", connection.from)
                            put("did", connection.did.orEmpty())
                            put("descr", connection.descr)
                        },
                    )
                }
            } else {
                buildJsonArray {}
            }
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "kick_connection", preferredVersion = 1, oneShot = true,
                parameters = mapOf(
                    "service_conn" to serviceArr.toString(),
                    "http_conn" to httpArr.toString(),
                ),
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun listSystemLogs(limit: Int = 500): List<NasLogItem> {
        val cap = requireCap("SYNO.Core.SyslogClient.Log", 1)
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 1,
            parameters = mapOf("offset" to "0", "limit" to limit.coerceIn(1, 500).toString()),
        )
        return data.arrayValue("items").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            val rawTime = obj.string("time").orEmpty()
            val rawLevel = obj.string("level").orEmpty()
            NasLogItem(
                time = rawTime,
                level = rawLevel,
                who = obj.string("who").orEmpty(),
                description = obj.string("descr") ?: obj.string("message") ?: obj.string("msg").orEmpty(),
                source = obj.string("logtype") ?: obj.string("orginalLogType").orEmpty(),
                epochMillis = parseNasLogEpochMillis(rawTime),
                severity = classifyLogSeverity(rawLevel),
            )
        }
    }

    /** 关机或重启前先执行 Core.System.info 预检；单次提交，绝不自动重放。 */
    suspend fun executePowerAction(reboot: Boolean): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Core.System")
            workspace.api.call(workspace.resolvedProfile, workspace.session, cap, "info", preferredVersion = 3)
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap,
                method = if (reboot) "reboot" else "shutdown",
                preferredVersion = 3,
                oneShot = true,
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }
}
