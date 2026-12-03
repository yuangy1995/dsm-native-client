package io.github.qwertyuiop1995.dsmnativeclient.core.session

import io.github.qwertyuiop1995.dsmnativeclient.core.model.DsmDesktopAppPrivileges
import io.github.qwertyuiop1995.dsmnativeclient.core.model.DsmDesktopApplication
import io.github.qwertyuiop1995.dsmnativeclient.domain.ApiCapability
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmErrorKind
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmSession
import io.github.qwertyuiop1995.dsmnativeclient.domain.NasProfile
import io.github.qwertyuiop1995.dsmnativeclient.network.DsmApiClient
import io.github.qwertyuiop1995.dsmnativeclient.network.objectValue
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.jsonPrimitive

/**
 * 内部只读接口 SYNO.Core.Desktop.Initdata (v1, method=get_user_service, GET)。
 * 仅解码 6 个内置应用白名单与管理员标志；isLogined == false 一律视为未认证。
 */
internal object DsmDesktopAppPrivilegesService {
    private const val API_NAME = "SYNO.Core.Desktop.Initdata"

    suspend fun read(
        api: DsmApiClient,
        profile: NasProfile,
        session: DsmSession,
        capabilities: Map<String, ApiCapability>,
    ): DsmDesktopAppPrivileges {
        val capability = capabilities[API_NAME]
            ?.takeIf { 1 in it.minVersion..it.maxVersion }
            ?: throw DsmFailure(
                null,
                "Desktop privilege summary is unavailable",
                "Refresh or check account permissions in DSM.",
                kind = DsmErrorKind.FEATURE_UNSUPPORTED,
            )
        val data = api.get(
            profile = profile,
            session = session,
            capability = capability,
            method = "get_user_service",
            parameters = mapOf("launch_app" to "null"),
            preferredVersion = 1,
        )
        return decode(data)
    }

    internal fun decode(data: JsonObject): DsmDesktopAppPrivileges {
        val sessionObj = data.objectValue("Session")
        val isLogined = sessionObj?.get("isLogined")?.jsonPrimitive?.booleanOrNull
        if (isLogined == false) {
            throw DsmFailure(
                null,
                "The session is not authenticated",
                "Sign in again.",
                isAuthenticationFailure = true,
                kind = DsmErrorKind.SESSION_EXPIRED,
            )
        }
        val isAdmin = sessionObj?.get("is_admin")?.jsonPrimitive?.booleanOrNull == true
        val privilegeObj = data.objectValue("AppPrivilege")
        val apps = buildMap {
            DsmDesktopApplication.entries.forEach { app ->
                val allowed = privilegeObj?.get(app.apiKey)?.jsonPrimitive?.booleanOrNull
                    ?: if (app == DsmDesktopApplication.CONTAINERS) {
                        privilegeObj?.get("SYNO.SDS.Docker.Application")?.jsonPrimitive?.booleanOrNull
                    } else {
                        null
                    }
                if (allowed != null) put(app, allowed)
            }
        }
        return DsmDesktopAppPrivileges(applications = apps, isAdministrator = isAdmin)
    }
}
