package io.github.qwertyuiop1995.dsmnativeclient.feature.vms.data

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

/**
 * Virtual Machine Manager 仓储，严格区分公开 API (SYNO.Virtualization.API.*) 与内部 API，
 * 遵循 docs/api/reference/virtual-machines.md。
 */
class VmmRepository(
    private val workspace: ConnectedWorkspace,
) {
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
}
