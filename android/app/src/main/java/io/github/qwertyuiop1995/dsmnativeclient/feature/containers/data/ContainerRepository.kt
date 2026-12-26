package io.github.qwertyuiop1995.dsmnativeclient.feature.containers.data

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
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonPrimitive

data class DockerContainerItem(
    val id: String,
    val name: String,
    val image: String,
    val state: String,
    val status: String,
) {
    val isRunning: Boolean get() = state.equals("running", ignoreCase = true)
}

data class DockerImageItem(
    val id: String,
    val repository: String,
    val tags: List<String>,
    val size: Long,
    val upgradable: Boolean,
)

data class DockerNetworkItem(
    val id: String,
    val name: String,
    val driver: String,
    val subnet: String,
    val gateway: String,
)

data class DockerProjectItem(
    val id: String,
    val name: String,
    val status: String,
)

data class DockerRegistryResult(
    val name: String,
    val description: String,
    val starCount: Int,
    val isOfficial: Boolean,
)

/**
 * Container Manager 仓储，严格遵循 docs/api/reference/containers.md。
 */
class ContainerRepository(
    private val workspace: ConnectedWorkspace,
) {
    private fun requireCap(name: String): ApiCapability =
        workspace.capability(name)
            ?: throw DsmFailure(102, "Container Manager is unavailable", "Install or enable Container Manager.", kind = DsmErrorKind.FEATURE_UNSUPPORTED)

    suspend fun listContainers(): List<DockerContainerItem> {
        val cap = requireCap("SYNO.Docker.Container")
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 1,
            parameters = mapOf("offset" to "0", "limit" to "-1", "type" to cap.encodeParameter("all")),
        )
        return data.arrayValue("containers").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            val stateObj = obj.objectValue("State") ?: obj.objectValue("state")
            val resolvedState = obj.string("State")
                ?: obj.string("state")
                ?: stateObj?.string("Status")
                ?: stateObj?.string("status")
                ?: when (stateObj?.bool("Running") ?: obj.bool("running")) {
                    true -> "running"
                    false -> "stopped"
                    null -> obj.string("status").orEmpty()
                }
            val resolvedStatus = obj.string("up_status")?.takeIf(String::isNotBlank)
                ?: obj.string("Status")
                ?: obj.string("status")
                ?: resolvedState
            DockerContainerItem(
                id = obj.string("id") ?: obj.string("Id") ?: obj.string("name") ?: return@mapNotNull null,
                name = (obj.string("name") ?: obj.string("Name").orEmpty()).trimStart('/'),
                image = obj.string("image") ?: obj.string("Image").orEmpty(),
                state = resolvedState,
                status = resolvedStatus,
            )
        }
    }

    suspend fun controlContainer(name: String, action: String): MutationResult<Unit> {
        require(action in setOf("start", "stop", "restart"))
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Docker.Container")
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, action, preferredVersion = 1, oneShot = true,
                parameters = mapOf("name" to cap.encodeParameter(name)),
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun deleteContainer(name: String): MutationResult<Unit> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Docker.Container")
            submitted = true
            workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "delete", preferredVersion = 1, oneShot = true,
                parameters = mapOf(
                    "name" to cap.encodeParameter(name),
                    "force" to "false",
                    "preserve_profile" to "false",
                ),
            )
            MutationResult.ConfirmedSuccess(Unit)
        } catch (error: DsmFailure) {
            error.toMutationResult(submitted)
        }
    }

    suspend fun listImages(): List<DockerImageItem> {
        val cap = requireCap("SYNO.Docker.Image")
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 1,
            parameters = mapOf("offset" to "0", "limit" to "-1", "show_dsm" to "false"),
        )
        return data.arrayValue("images").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            DockerImageItem(
                id = obj.string("id") ?: return@mapNotNull null,
                repository = obj.string("repository").orEmpty(),
                tags = obj.arrayValue("tags").mapNotNull { (it as? JsonPrimitive)?.contentOrNull },
                size = obj.long("size") ?: obj.long("virtual_size") ?: 0L,
                upgradable = obj["upgradable"]?.jsonPrimitive?.booleanOrNull == true,
            )
        }
    }

    /** Registry 必须固定 v1（v2 实测返回 103）。 */
    suspend fun searchRegistry(query: String): List<DockerRegistryResult> {
        val cap = requireCap("SYNO.Docker.Registry")
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "search", preferredVersion = 1,
            parameters = mapOf(
                "q" to cap.encodeParameter(query.trim()),
                "offset" to "0",
                "limit" to "50",
                "page_size" to "50",
            ),
        )
        return data.arrayValue("data").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            DockerRegistryResult(
                name = obj.string("name") ?: return@mapNotNull null,
                description = obj.string("description").orEmpty(),
                starCount = obj.int("star_count") ?: 0,
                isOfficial = obj["is_official"]?.jsonPrimitive?.booleanOrNull == true,
            )
        }
    }

    /** Registry.tags 返回顶层 JSON 数组（解码为 _array）。 */
    suspend fun listRegistryTags(repository: String): List<String> {
        val cap = requireCap("SYNO.Docker.Registry")
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "tags", preferredVersion = 1,
            parameters = mapOf("repo" to cap.encodeParameter(repository)),
        )
        return data.arrayValue("_array").mapNotNull { (it as? JsonObject)?.string("tag") }
    }

    suspend fun pullImage(repository: String, tag: String): MutationResult<String> {
        var submitted = false
        return try {
            val cap = requireCap("SYNO.Docker.Image")
            submitted = true
            val data = workspace.api.call(
                workspace.resolvedProfile, workspace.session, cap, "pull_start", preferredVersion = 1, oneShot = true,
                parameters = mapOf(
                    "repository" to cap.encodeParameter(repository),
                    "tag" to cap.encodeParameter(tag),
                ),
            )
            val taskId = data.string("task_id") ?: data.int("task_id")?.toString()
                ?: return MutationResult.SubmittedButUnverified(
                    DsmFailure(null, "Image pull task id missing", "Refresh images.", kind = DsmErrorKind.CHANGE_NOT_CONFIRMED),
                )
            MutationResult.ConfirmedSuccess(taskId)
        } catch (error: DsmFailure) {
            if (error.code == 1202) MutationResult.ConfirmedFailure(error) else error.toMutationResult(submitted)
        }
    }

    /** Docker.Network.list 返回单数键 network。 */
    suspend fun listNetworks(): List<DockerNetworkItem> {
        val cap = requireCap("SYNO.Docker.Network")
        val data = workspace.api.call(workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 1)
        return data.arrayValue("network").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            DockerNetworkItem(
                id = obj.string("id") ?: return@mapNotNull null,
                name = obj.string("name").orEmpty(),
                driver = obj.string("driver").orEmpty(),
                subnet = obj.string("subnet").orEmpty(),
                gateway = obj.string("gateway").orEmpty(),
            )
        }
    }

    /** Docker.Project.list 无项目时实测返回 data: null，须容错为空列表。 */
    suspend fun listProjects(): List<DockerProjectItem> {
        val cap = requireCap("SYNO.Docker.Project")
        val data = workspace.api.call(workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 1)
        val array = data.arrayValue("_array").ifEmpty { data.arrayValue("projects") }
        return array.mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            DockerProjectItem(
                id = obj.string("id") ?: obj.string("name") ?: return@mapNotNull null,
                name = obj.string("name").orEmpty(),
                status = obj.string("status").orEmpty(),
            )
        }
    }

    /** Docker.Log.list 必填全套 9 个参数，漏传返回 114/401。 */
    suspend fun listLogs(): List<String> {
        val cap = requireCap("SYNO.Docker.Log")
        val data = workspace.api.call(
            workspace.resolvedProfile, workspace.session, cap, "list", preferredVersion = 1,
            parameters = mapOf(
                "action" to cap.encodeParameter("load"),
                "offset" to "0",
                "limit" to "100",
                "sort_by" to cap.encodeParameter("time"),
                "sort_dir" to cap.encodeParameter("DESC"),
                "loglevel" to cap.encodeParameter(""),
                "filter_content" to cap.encodeParameter(""),
                "datefrom" to "0",
                "dateto" to "0",
            ),
        )
        return data.arrayValue("logs").mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            val level = obj.string("level").orEmpty()
            val event = obj.string("event") ?: return@mapNotNull null
            "[$level] $event"
        }
    }
}
