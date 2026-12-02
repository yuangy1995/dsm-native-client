package io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data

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
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.doubleOrNull
import kotlinx.serialization.json.jsonPrimitive

data class NasSystemOverview(
    val model: String,
    val firmwareVersion: String,
    val ramSizeMb: Int,
    val cpuCores: Int,
    val temperatureCelsius: Int?,
    val uptimeText: String,
    val cpuUsagePercent: Int?,
    val memoryUsagePercent: Int?,
)

data class NasVolumeItem(
    val id: String,
    val status: String,
    val totalBytes: Long,
    val usedBytes: Long,
) {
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
) {
    val isRunning: Boolean get() = status.equals("running", ignoreCase = true)
}

data class NasScheduledTask(
    val id: Int,
    val name: String,
    val owner: String,
    val realOwner: String,
    val enabled: Boolean,
    val canRun: Boolean,
)

data class NasUserItem(
    val name: String,
    val description: String,
    val email: String,
    val expired: String,
)

data class NasConnectionItem(
    val who: String,
    val from: String,
    val type: String,
    val descr: String,
)

data class NasLogItem(
    val time: String,
    val level: String,
    val who: String,
    val description: String,
)

data class NasStorageSnapshot(
    val volumes: List<NasVolumeItem>,
    val disks: List<NasDiskItem>,
    val externalDevices: List<NasExternalDevice>,
)

/**
 * NAS 系统管理、存储与套件中心仓储，严格遵循 system-management.md 与 storage.md。
 * 注：DSM 在线补丁/跨版本更新按功能基准在 Android 端明确舍弃，不接入升级写接口。
 */
class NasAdminRepository(
    private val workspace: ConnectedWorkspace,
) {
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
                    "resource" to """["cpu","memory","network","disk","space"]""",
                ),
            )
        }.getOrNull()
        val cpuObj = util?.objectValue("cpu")
        val cpuUsage = cpuObj?.let {
            val user = it.int("user_load") ?: 0
            val sys = it.int("system_load") ?: 0
            (user + sys).coerceIn(0, 100)
        }
        val memUsage = util?.objectValue("memory")?.int("real_usage")
        return NasSystemOverview(
            model = info.string("model").orEmpty(),
            firmwareVersion = info.string("firmware_ver").orEmpty(),
            ramSizeMb = info.int("ram_size") ?: 0,
            cpuCores = info.int("cpu_cores") ?: 0,
            temperatureCelsius = info.int("sys_temp"),
            uptimeText = info.string("up_time") ?: info.long("up_time")?.toString().orEmpty(),
            cpuUsagePercent = cpuUsage,
            memoryUsagePercent = memUsage,
        )
    }

    suspend fun getStorageSnapshot(): NasStorageSnapshot {
        val cap = requireCap("SYNO.Storage.CGI.Storage", 1)
        val data = workspace.api.call(workspace.resolvedProfile, workspace.session, cap, "load_info", preferredVersion = 1)
        val volumes = data.arrayValue("volumes").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            val size = obj.objectValue("size")
            NasVolumeItem(
                id = obj.string("id") ?: return@mapNotNull null,
                status = obj.string("status").orEmpty(),
                totalBytes = size?.long("total") ?: obj.long("size_total") ?: 0L,
                usedBytes = size?.long("used") ?: obj.long("size_used") ?: 0L,
            )
        }
        val disks = data.arrayValue("disks").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            val id = obj.string("id")?.takeIf(String::isNotBlank) ?: return@mapNotNull null
            val device = obj.string("device")?.takeIf(String::isNotBlank) ?: return@mapNotNull null
            NasDiskItem(
                id = id,
                device = device,
                name = obj.string("name") ?: id,
                model = obj.string("model").orEmpty(),
                sizeBytes = obj.long("size_total") ?: 0L,
                temperatureCelsius = obj.int("temp"),
                status = obj.string("status").orEmpty(),
                smartStatus = obj.string("smart_status").orEmpty(),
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
        return NasStorageSnapshot(volumes, disks, externals)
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
            parameters = mapOf("additional" to """["description","dsm_apps","status","url","startable"]"""),
        )
        return data.arrayValue("packages").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            val add = obj.objectValue("additional")
            NasPackageItem(
                id = obj.string("id") ?: return@mapNotNull null,
                name = obj.string("name") ?: obj.string("id").orEmpty(),
                version = obj.string("version").orEmpty(),
                description = add?.string("description").orEmpty(),
                status = add?.string("status").orEmpty(),
                startable = add?.get("startable")?.jsonPrimitive?.booleanOrNull == true,
            )
        }
    }

    suspend fun controlPackage(packageId: String, start: Boolean): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Core.Package.Control", 1)
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap,
                method = if (start) "start" else "stop",
                preferredVersion = 1,
                oneShot = true,
                parameters = mapOf("id" to cap.encodeParameter(packageId)),
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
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
                enabled = obj["enable"]?.jsonPrimitive?.booleanOrNull == true,
                canRun = obj["can_run"]?.jsonPrimitive?.booleanOrNull != false,
            )
        }
    }

    suspend fun runScheduledTask(taskId: Int): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Core.TaskScheduler", 3)
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "run", preferredVersion = 3, oneShot = true,
                parameters = mapOf("tasks" to "[$taskId]"),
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
            NasUserItem(
                name = obj.string("name") ?: return@mapNotNull null,
                description = obj.string("description").orEmpty(),
                email = obj.string("email").orEmpty(),
                expired = obj.string("expired").orEmpty(),
            )
        }
    }

    suspend fun listConnections(): List<NasConnectionItem> {
        val cap = requireCap("SYNO.Core.CurrentConnection", 1)
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 1,
            parameters = mapOf("start" to "0", "limit" to "100"),
        )
        return data.arrayValue("items").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            NasConnectionItem(
                who = obj.string("who") ?: return@mapNotNull null,
                from = obj.string("from").orEmpty(),
                type = obj.string("type").orEmpty(),
                descr = obj.string("descr").orEmpty(),
            )
        }
    }

    suspend fun listSystemLogs(): List<NasLogItem> {
        val cap = requireCap("SYNO.Core.SyslogClient.Log", 1)
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 1,
            parameters = mapOf("offset" to "0", "limit" to "100"),
        )
        return data.arrayValue("items").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            NasLogItem(
                time = obj.string("time").orEmpty(),
                level = obj.string("level").orEmpty(),
                who = obj.string("who").orEmpty(),
                description = obj.string("descr").orEmpty(),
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
