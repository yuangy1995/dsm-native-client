package io.github.qwertyuiop1995.dsmnativeclient.feature.vms.data

import io.github.qwertyuiop1995.dsmnativeclient.core.model.MutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.model.toMutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.domain.ApiCapability
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmErrorKind
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.feature.vms.console.DsmVmmConsoleTransport
import io.github.qwertyuiop1995.dsmnativeclient.feature.vms.console.VmmConsoleException
import io.github.qwertyuiop1995.dsmnativeclient.feature.vms.console.VmmConsolePolicy
import io.github.qwertyuiop1995.dsmnativeclient.feature.vms.console.VmmConsoleTransport
import io.github.qwertyuiop1995.dsmnativeclient.network.arrayValue
import io.github.qwertyuiop1995.dsmnativeclient.network.bool
import io.github.qwertyuiop1995.dsmnativeclient.network.encodeParameter
import io.github.qwertyuiop1995.dsmnativeclient.network.int
import io.github.qwertyuiop1995.dsmnativeclient.network.long
import io.github.qwertyuiop1995.dsmnativeclient.network.string
import kotlinx.serialization.json.JsonObject

data class VmmGuestItem(
    val id: String,
    val name: String,
    val status: String,
    val vcpuCount: Int,
    val vramSizeMb: Long,
    val description: String,
) {
    val isRunning: Boolean get() = status.equals("running", ignoreCase = true)
}

data class VmmNetworkItem(
    val id: String,
    val name: String,
)

data class VmmImageItem(
    val id: String,
    val name: String,
    val type: String,
)

data class VmmProtectionSummary(
    val protectIds: List<String>,
)

data class VmmConsoleSession(
    val policy: VmmConsolePolicy,
    val transport: VmmConsoleTransport,
) {
    val id: String get() = policy.idString
}

/**
 * Virtual Machine Manager 仓储，严格区分公开 API (SYNO.Virtualization.API.*) 与内部 API，
 * 遵循 docs/api/reference/virtual-machines.md。
 */
class VmmRepository internal constructor(
    private val workspace: ConnectedWorkspace,
    private val consoleTransportFactory: (VmmConsolePolicy) -> VmmConsoleTransport,
) {
    constructor(workspace: ConnectedWorkspace) : this(
        workspace = workspace,
        consoleTransportFactory = { policy ->
            DsmVmmConsoleTransport(
                policy = policy,
                profile = workspace.resolvedProfile,
                session = workspace.session,
                api = workspace.api,
            )
        },
    )
    private fun requireCap(name: String): ApiCapability =
        workspace.capability(name)
            ?: throw DsmFailure(102, "Virtual Machine Manager is unavailable", "Install or enable Virtual Machine Manager.", kind = DsmErrorKind.FEATURE_UNSUPPORTED)

    suspend fun listGuests(): List<VmmGuestItem> {
        val publicCap = workspace.capability("SYNO.Virtualization.API.Guest")
        if (publicCap != null) {
            val data = workspace.api.call(
                workspace.resolvedProfile, workspace.session, publicCap, "list", preferredVersion = 1,
                parameters = mapOf("additional" to "true"),
            )
            return data.arrayValue("guests").mapNotNull { entry ->
                val obj = entry as? JsonObject ?: return@mapNotNull null
                VmmGuestItem(
                    id = obj.string("guest_id") ?: return@mapNotNull null,
                    name = obj.string("guest_name") ?: obj.string("name").orEmpty(),
                    status = obj.string("status").orEmpty(),
                    vcpuCount = obj.int("vcpu_num") ?: 0,
                    vramSizeMb = obj.long("vram_size") ?: 0L,
                    description = obj.string("description").orEmpty(),
                )
            }
        }
        // 内部接口内存返回单位为 KiB，此处明确转换为 MiB。
        val internalCap = requireCap("SYNO.Virtualization.Guest")
        val data = workspace.api.call(workspace.resolvedProfile, workspace.session, internalCap, "list", preferredVersion = 2)
        return data.arrayValue("guests").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            VmmGuestItem(
                id = obj.string("guest_id") ?: return@mapNotNull null,
                name = obj.string("name") ?: obj.string("guest_name").orEmpty(),
                status = obj.string("status").orEmpty(),
                vcpuCount = obj.int("vcpu_num") ?: 0,
                vramSizeMb = (obj.long("vram_size") ?: 0L) / 1024L,
                description = obj.string("desc").orEmpty(),
            )
        }
    }

    suspend fun powerAction(guestId: String, action: String): MutationResult<Unit> {
        require(action in setOf("poweron", "shutdown", "poweroff", "reboot"))
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Virtualization.API.Guest.Action")
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, action, preferredVersion = 1, oneShot = true,
                parameters = mapOf("guest_id" to cap.encodeParameter(guestId)),
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun deleteGuest(guestId: String): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Virtualization.Guest")
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "delete", preferredVersion = 1, oneShot = true,
                parameters = mapOf("guest_id" to cap.encodeParameter(guestId)),
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun listNetworks(): List<VmmNetworkItem> {
        val cap = workspace.capability("SYNO.Virtualization.API.Network") ?: requireCap("SYNO.Virtualization.Network")
        val version = if (cap.name.contains(".API.")) 1 else 2
        val data = workspace.api.call(workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = version)
        return data.arrayValue("networks").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            VmmNetworkItem(
                id = obj.string("network_id") ?: obj.string("id") ?: return@mapNotNull null,
                name = obj.string("network_name") ?: obj.string("name").orEmpty(),
            )
        }
    }

    suspend fun listImages(): List<VmmImageItem> {
        val cap = workspace.capability("SYNO.Virtualization.API.Guest.Image") ?: requireCap("SYNO.Virtualization.Guest.Image")
        val version = if (cap.name.contains(".API.")) 1 else 2
        val data = workspace.api.call(workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = version)
        return data.arrayValue("images").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            VmmImageItem(
                id = obj.string("image_id") ?: return@mapNotNull null,
                name = obj.string("image_name") ?: obj.string("name").orEmpty(),
                type = obj.string("type").orEmpty(),
            )
        }
    }

    /** 兼容 protect_ids: [] 空清单，非空编号保留供后续明细读取。 */
    suspend fun listProtectionPlans(): VmmProtectionSummary {
        val cap = requireCap("SYNO.Virtualization.GuestProtect.Plan")
        val data = workspace.api.call(workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 2)
        val ids = data.arrayValue("protect_ids").mapNotNull {
            runCatching { it.toString().trim('"') }.getOrNull()?.takeIf(String::isNotBlank)
        }
        return VmmProtectionSummary(protectIds = ids)
    }

    fun supportsConsole(): Boolean {
        val cap = workspace.capability("SYNO.Virtualization.Guest") ?: return false
        return 2 in cap.minVersion..cap.maxVersion
    }

    /**
     * 控制台连接前只读校验：核实虚拟机处于 running、在线且键盘布局非 Default，
     * 随后生成固定单窗口策略与隔离传输实例（绝不向网页暴露会话凭据）。
     */
    suspend fun openConsole(guest: VmmGuestItem): VmmConsoleSession {
        if (!VmmConsolePolicy.isSegment(guest.id) || !supportsConsole()) {
            throw DsmFailure(
                102,
                "Virtual Machine Manager console is unavailable",
                "Install or update Virtual Machine Manager.",
                kind = DsmErrorKind.FEATURE_UNSUPPORTED,
            )
        }
        val current = listGuests().firstOrNull { it.id == guest.id }
        if (current == null || !current.isRunning || current.name != guest.name) {
            throw DsmFailure(
                null,
                "The virtual machine is no longer available",
                "Refresh the virtual machine list and try again.",
                kind = DsmErrorKind.CHANGE_NOT_CONFIRMED,
            )
        }
        val guestCap = requireCap("SYNO.Virtualization.Guest")
        if (2 !in guestCap.minVersion..guestCap.maxVersion) {
            throw DsmFailure(
                104,
                "Version unsupported",
                "Update Virtual Machine Manager.",
                kind = DsmErrorKind.PACKAGE_VERSION_UNSUPPORTED,
            )
        }
        val detail = workspace.api.call(
            workspace.resolvedProfile,
            workspace.session,
            guestCap,
            method = "get",
            preferredVersion = 2,
            parameters = mapOf("guest_id" to guestCap.encodeParameter(guest.id)),
        )
        val actualId = detail.string("guest_id")
        val actualName = detail.string("name") ?: detail.string("guest_name")
        val isOnline = detail.bool("is_online") == true
        var keyboard = detail.string("kb_layout")?.takeIf { it.isNotBlank() }
        if (actualId != guest.id || actualName != current.name || !isOnline || keyboard == null) {
            throw DsmFailure(
                null,
                "The NAS returned an invalid virtual machine state",
                "Refresh the virtual machine list and try again.",
                kind = DsmErrorKind.INVALID_RESPONSE,
            )
        }
        if (keyboard == "Default") {
            val generalCap = workspace.capability("SYNO.Virtualization.Setting.General")
                ?: throw DsmFailure(
                    102,
                    "Virtual Machine Manager settings are unavailable",
                    "Install or enable Virtual Machine Manager.",
                    kind = DsmErrorKind.FEATURE_UNSUPPORTED,
                )
            if (1 !in generalCap.minVersion..generalCap.maxVersion) {
                throw DsmFailure(
                    104,
                    "Version unsupported",
                    "Update Virtual Machine Manager.",
                    kind = DsmErrorKind.PACKAGE_VERSION_UNSUPPORTED,
                )
            }
            val general = workspace.api.call(
                workspace.resolvedProfile,
                workspace.session,
                generalCap,
                method = "get",
                preferredVersion = 1,
            )
            keyboard = general.string("kb_layout")?.takeIf { it.isNotBlank() && it != "Default" }
                ?: throw DsmFailure(
                    null,
                    "The NAS returned an invalid keyboard layout",
                    "Check Virtual Machine Manager settings in DSM and try again.",
                    kind = DsmErrorKind.INVALID_RESPONSE,
                )
        }
        val policy = try {
            VmmConsolePolicy(
                baseUrl = workspace.api.endpoint(workspace.resolvedProfile),
                machineId = guest.id,
                name = current.name,
                keyboardLayout = keyboard,
            )
        } catch (_: VmmConsoleException) {
            throw DsmFailure(
                null,
                "The virtual machine console target is invalid",
                "Check the NAS address and virtual machine settings.",
                kind = DsmErrorKind.INVALID_RESPONSE,
            )
        }
        return VmmConsoleSession(policy = policy, transport = consoleTransportFactory(policy))
    }
}
