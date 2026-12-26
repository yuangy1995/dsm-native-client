package io.github.qwertyuiop1995.dsmnativeclient.core.session

import android.content.Context
import io.github.qwertyuiop1995.dsmnativeclient.core.model.ConnectionRoute
import io.github.qwertyuiop1995.dsmnativeclient.core.model.DsmDesktopAppPrivileges
import io.github.qwertyuiop1995.dsmnativeclient.core.model.DsmDesktopApplication
import io.github.qwertyuiop1995.dsmnativeclient.core.model.WorkspaceSection
import io.github.qwertyuiop1995.dsmnativeclient.core.network.NetworkTransportState
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.TransferCoordinator
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTaskCenter
import io.github.qwertyuiop1995.dsmnativeclient.domain.ApiCapability
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmCertificateReview
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmErrorKind
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmSession
import io.github.qwertyuiop1995.dsmnativeclient.domain.NasProfile
import io.github.qwertyuiop1995.dsmnativeclient.network.ConnectionStatus
import io.github.qwertyuiop1995.dsmnativeclient.network.DsmApiClient
import io.github.qwertyuiop1995.dsmnativeclient.network.DsmCertificateTrustStore
import io.github.qwertyuiop1995.dsmnativeclient.network.DsmConnectionResolver
import io.github.qwertyuiop1995.dsmnativeclient.network.LocalNetworkAccess
import io.github.qwertyuiop1995.dsmnativeclient.network.NasAddressKind
import io.github.qwertyuiop1995.dsmnativeclient.network.NasAddressParser
import io.github.qwertyuiop1995.dsmnativeclient.storage.SecureProfileStore
import io.github.qwertyuiop1995.dsmnativeclient.storage.WorkspaceCacheDirectories
import io.github.qwertyuiop1995.dsmnativeclient.storage.WorkspaceOwner
import io.github.qwertyuiop1995.dsmnativeclient.storage.WorkspaceOwnerLease
import java.io.File
import java.util.UUID
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withTimeoutOrNull
import okhttp3.Dispatcher
import okhttp3.OkHttpClient

/** 单个已登录 NAS 工作区的强隔离上下文。 */
class ConnectedWorkspace internal constructor(
    val profile: NasProfile,
    resolvedProfile: NasProfile,
    val session: DsmSession,
    internal val owner: WorkspaceOwner,
    internal val lease: WorkspaceOwnerLease,
    val capabilities: Map<String, ApiCapability>,
    val privileges: DsmDesktopAppPrivileges?,
    route: ConnectionRoute,
    val api: DsmApiClient,
    internal val cacheDirectories: WorkspaceCacheDirectories,
) {
    @Volatile
    var resolvedProfile: NasProfile = resolvedProfile
        internal set

    @Volatile
    var route: ConnectionRoute = route
        internal set

    internal fun updateRoute(newProfile: NasProfile, newRoute: ConnectionRoute) {
        resolvedProfile = newProfile
        route = newRoute
    }

    fun capability(name: String): ApiCapability? = capabilities[name]

    fun hasCapability(prefix: String): Boolean = capabilities.keys.any { it.startsWith(prefix) }

    fun isModuleAllowed(section: WorkspaceSection): Boolean = when (section) {
        WorkspaceSection.FILES ->
            hasCapability("SYNO.FileStation.") && (privileges == null || privileges.isAllowed(DsmDesktopApplication.FILES))
        WorkspaceSection.PHOTOS ->
            hasCapability("SYNO.Foto.") || hasCapability("SYNO.FotoTeam.")
        WorkspaceSection.CHAT ->
            hasCapability("SYNO.Chat.") && (privileges == null || privileges.isAllowed(DsmDesktopApplication.CHAT))
        WorkspaceSection.DOWNLOADS ->
            hasCapability("SYNO.DownloadStation") && (privileges == null || privileges.isAllowed(DsmDesktopApplication.DOWNLOADS))
        WorkspaceSection.CONTAINERS ->
            hasCapability("SYNO.Docker.") && (
                privileges == null ||
                    (privileges.applications[DsmDesktopApplication.CONTAINERS] != false &&
                        (privileges.isAdministrator || privileges.isAllowed(DsmDesktopApplication.CONTAINERS)))
                )
        WorkspaceSection.VMS ->
            hasCapability("SYNO.Virtualization.") && (privileges == null || privileges.isAllowed(DsmDesktopApplication.VIRTUAL_MACHINES))
        WorkspaceSection.NAS_ADMIN ->
            privileges == null ||
                (privileges.applications[DsmDesktopApplication.NAS_ADMIN] != false &&
                    (privileges.isAdministrator || privileges.isAllowed(DsmDesktopApplication.NAS_ADMIN)))
        WorkspaceSection.SETTINGS -> true
    }
}

data class CertificatePromptState(
    val review: DsmCertificateReview,
    val previousFingerprint: String?,
    val pendingAction: PendingAuthAction,
)

sealed interface PendingAuthAction {
    data class Connect(
        val profile: NasProfile,
        val password: String,
        val otp: String?,
        val rememberPassword: Boolean,
        val autoLogin: Boolean,
    ) : PendingAuthAction

    data class Restore(val profile: NasProfile) : PendingAuthAction
}

data class SessionUiState(
    val profiles: List<NasProfile> = emptyList(),
    val activeProfileId: String? = null,
    val workspaces: Map<String, ConnectedWorkspace> = emptyMap(),
    val isConnecting: Boolean = false,
    val connectingProfileId: String? = null,
    val connectingProfileName: String? = null,
    val connectionStatus: ConnectionStatus? = null,
    val failure: DsmFailure? = null,
    val otpRequiredForProfileId: String? = null,
    val certificatePrompt: CertificatePromptState? = null,
    val selectedSection: WorkspaceSection = WorkspaceSection.FILES,
    val showAddNasForm: Boolean = false,
    val routeRevision: Long = 0L,
) {
    val activeWorkspace: ConnectedWorkspace?
        get() = activeProfileId?.let(workspaces::get)
}

class SessionManager internal constructor(
    private val profileStore: SecureProfileStore,
    private val certificateStore: DsmCertificateTrustStore,
    private val baseApiClient: DsmApiClient,
    private val cacheRoot: File,
    val taskCenter: WorkspaceTaskCenter = WorkspaceTaskCenter(),
    val transferCoordinator: TransferCoordinator? = null,
) {
    constructor(context: Context) : this(
        context = context.applicationContext,
        taskCenter = WorkspaceTaskCenter(
            storageFile = File(context.applicationContext.filesDir, "lanstash_transfers/tasks.json"),
        ),
    )

    private constructor(context: Context, taskCenter: WorkspaceTaskCenter) : this(
        profileStore = SecureProfileStore(context),
        certificateStore = DsmCertificateTrustStore(context),
        baseApiClient = DsmApiClient(buildDefaultOkHttpClient(context)),
        cacheRoot = context.cacheDir,
        taskCenter = taskCenter,
        transferCoordinator = TransferCoordinator(context, taskCenter),
    )

    private val routeReevaluationMutex = Mutex()

    private val _state = MutableStateFlow(
        SessionUiState(
            profiles = profileStore.profiles(),
            activeProfileId = profileStore.lastProfileId(),
        ),
    )
    val state: StateFlow<SessionUiState> = _state.asStateFlow()

    init {
        transferCoordinator?.ensureProfileConnected = { profileId ->
            val targetProfile = profileStore.profiles().firstOrNull { it.id == profileId }
            if (targetProfile != null) {
                ensureProfileConnectedInBackground(targetProfile)
            } else {
                null
            }
        }
    }

    fun savedPassword(profileId: String): String? = profileStore.password(profileId)
    fun isAutoLoginEnabled(profileId: String): Boolean = profileStore.isAutoLoginEnabled(profileId)
    fun hasSavedSession(profileId: String): Boolean = profileStore.session(profileId) != null

    fun openAddNasForm() {
        _state.update { it.copy(showAddNasForm = true, failure = null, otpRequiredForProfileId = null) }
    }

    fun closeAddNasForm() {
        _state.update { it.copy(showAddNasForm = false, failure = null, otpRequiredForProfileId = null) }
    }

    fun clearFailure() {
        _state.update { it.copy(failure = null) }
    }

    fun selectSection(section: WorkspaceSection) {
        _state.update { it.copy(selectedSection = section) }
    }

    fun switchToConnectedProfile(profileId: String) {
        if (_state.value.workspaces.containsKey(profileId)) {
            profileStore.setLastProfileId(profileId)
            _state.update {
                it.copy(
                    activeProfileId = profileId,
                    showAddNasForm = false,
                    failure = null,
                )
            }
        }
    }

    suspend fun restoreInitialConnection() {
        val lastId = profileStore.lastProfileId() ?: return
        val profile = profileStore.profiles().firstOrNull { it.id == lastId } ?: return
        if (profileStore.session(lastId) != null ||
            (profileStore.isAutoLoginEnabled(lastId) && !profileStore.password(lastId).isNullOrEmpty())
        ) {
            restoreSavedConnection(profile, allowSavedPasswordFallback = false)
        }
    }

    /**
     * 恢复已保存设备的连接：
     * - 冷启动自动恢复（allowSavedPasswordFallback = false）：仅在有有效会话或开启“自动登录”时重连；
     * - 用户主动点击“连接”（allowSavedPasswordFallback = true）：退出登录后只要保留了已保存密码即可直接重新登录，
     *   不再因未开启“自动登录”而误报“没有可恢复的登录”。
     */
    suspend fun restoreSavedConnection(
        profile: NasProfile,
        allowSavedPasswordFallback: Boolean = false,
    ) {
        if (_state.value.workspaces.containsKey(profile.id)) {
            switchToConnectedProfile(profile.id)
            return
        }
        val savedSession = profileStore.session(profile.id)
        val savedPassword = profileStore.password(profile.id)
        val autoLogin = profileStore.isAutoLoginEnabled(profile.id)
        val canUseSavedPassword = !savedPassword.isNullOrEmpty() && (autoLogin || allowSavedPasswordFallback)
        if (savedSession == null) {
            if (canUseSavedPassword) {
                connect(profile, savedPassword!!, null, rememberPassword = true, autoLogin = autoLogin)
            } else {
                _state.update {
                    it.copy(
                        failure = DsmFailure(
                            null,
                            "No saved sign-in is available",
                            "Enter your password and connect again.",
                            isAuthenticationFailure = true,
                            kind = DsmErrorKind.NO_SAVED_SESSION,
                        ),
                    )
                }
            }
            return
        }

        val attempt = profileStore.connectionAttempt(profile.id)
        _state.update {
            it.copy(
                isConnecting = true,
                connectingProfileId = profile.id,
                connectingProfileName = profile.name,
                connectionStatus = ConnectionStatus.RESTORING_SESSION,
                failure = null,
                certificatePrompt = null,
            )
        }
        try {
            val resolver = DsmConnectionResolver(baseApiClient)
            val discovered = resolver.discover(profile) { status ->
                _state.update { it.copy(connectionStatus = status) }
            }
            val privileges = runCatching {
                DsmDesktopAppPrivilegesService.read(
                    api = baseApiClient,
                    profile = discovered.profile,
                    session = savedSession,
                    capabilities = discovered.capabilities,
                )
            }.getOrElse { error ->
                if (error is DsmFailure && error.isAuthenticationFailure) {
                    profileStore.clearSessionIfCurrent(profile.id, savedSession)
                    if (canUseSavedPassword) {
                        connect(profile, savedPassword!!, null, rememberPassword = true, autoLogin = autoLogin)
                        return
                    }
                    throw DsmFailure(
                        error.code,
                        "The saved sign-in has expired",
                        "Sign in again.",
                        isAuthenticationFailure = true,
                        kind = DsmErrorKind.SAVED_SESSION_EXPIRED,
                    )
                }
                null
            }
            val route = discovered.route
            val workspace = installWorkspace(
                attempt = attempt,
                profile = profile,
                resolvedProfile = discovered.profile,
                session = savedSession,
                password = savedPassword,
                autoLogin = autoLogin,
                capabilities = discovered.capabilities,
                privileges = privileges,
                route = route,
            )
            _state.update { current ->
                current.copy(
                    profiles = profileStore.profiles(),
                    activeProfileId = workspace.profile.id,
                    workspaces = current.workspaces + (workspace.profile.id to workspace),
                    isConnecting = false,
                    connectingProfileId = null,
                    connectingProfileName = null,
                    connectionStatus = null,
                    failure = null,
                    showAddNasForm = false,
                )
            }
        } catch (error: CancellationException) {
            _state.update {
                it.copy(
                    isConnecting = false,
                    connectingProfileId = null,
                    connectingProfileName = null,
                    connectionStatus = null,
                )
            }
            throw error
        } catch (error: DsmFailure) {
            handleConnectionFailure(error, PendingAuthAction.Restore(profile))
        }
    }

    suspend fun connect(
        profile: NasProfile,
        password: String,
        otp: String?,
        rememberPassword: Boolean,
        autoLogin: Boolean,
    ) {
        if (profile.address.isBlank() || profile.username.isBlank() || password.isBlank()) {
            _state.update {
                it.copy(
                    failure = DsmFailure(
                        null,
                        "Enter the NAS address, account, and password",
                        "Complete the sign-in information and connect again.",
                        kind = DsmErrorKind.MISSING_LOGIN_FIELDS,
                    ),
                )
            }
            return
        }
        val normalizedProfile = profile.copy(
            id = profile.id.ifBlank { UUID.randomUUID().toString() },
            name = profile.name.trim().ifBlank { profile.address.trim() },
            address = profile.address.trim(),
            username = profile.username.trim(),
        )
        val attempt = profileStore.connectionAttempt(normalizedProfile.id)
        _state.update {
            it.copy(
                isConnecting = true,
                connectingProfileId = normalizedProfile.id,
                connectingProfileName = normalizedProfile.name,
                connectionStatus = ConnectionStatus.PREPARING,
                failure = null,
                certificatePrompt = null,
            )
        }
        try {
            val resolver = DsmConnectionResolver(baseApiClient)
            val discovered = resolver.discover(normalizedProfile) { status ->
                _state.update { it.copy(connectionStatus = status) }
            }
            _state.update { it.copy(connectionStatus = ConnectionStatus.AUTHENTICATING) }
            val previousDeviceId = profileStore.session(normalizedProfile.id)?.deviceId
            val session = baseApiClient.login(
                profile = discovered.profile,
                password = password,
                otp = otp,
                deviceId = previousDeviceId,
                capability = discovered.capabilities["SYNO.API.Auth"],
            ).copy(profileId = normalizedProfile.id)

            val privileges = runCatching {
                DsmDesktopAppPrivilegesService.read(
                    api = baseApiClient,
                    profile = discovered.profile,
                    session = session,
                    capabilities = discovered.capabilities,
                )
            }.getOrNull()

            val route = discovered.route
            val workspace = installWorkspace(
                attempt = attempt,
                profile = normalizedProfile,
                resolvedProfile = discovered.profile,
                session = session,
                password = if (rememberPassword) password else null,
                autoLogin = rememberPassword && autoLogin,
                capabilities = discovered.capabilities,
                privileges = privileges,
                route = route,
            )
            _state.update { current ->
                current.copy(
                    profiles = profileStore.profiles(),
                    activeProfileId = workspace.profile.id,
                    workspaces = current.workspaces + (workspace.profile.id to workspace),
                    isConnecting = false,
                    connectingProfileId = null,
                    connectingProfileName = null,
                    connectionStatus = null,
                    failure = null,
                    otpRequiredForProfileId = null,
                    showAddNasForm = false,
                )
            }
        } catch (error: CancellationException) {
            _state.update {
                it.copy(
                    isConnecting = false,
                    connectingProfileId = null,
                    connectingProfileName = null,
                    connectionStatus = null,
                )
            }
            throw error
        } catch (error: DsmFailure) {
            handleConnectionFailure(
                error,
                PendingAuthAction.Connect(normalizedProfile, password, otp, rememberPassword, autoLogin),
            )
        }
    }

    suspend fun approveCertificateAndRetry() {
        val prompt = _state.value.certificatePrompt ?: return
        certificateStore.trust(prompt.review.host, prompt.review.sha256Fingerprint)
        _state.update { it.copy(certificatePrompt = null) }
        when (val action = prompt.pendingAction) {
            is PendingAuthAction.Connect -> connect(
                profile = action.profile,
                password = action.password,
                otp = action.otp,
                rememberPassword = action.rememberPassword,
                autoLogin = action.autoLogin,
            )
            is PendingAuthAction.Restore -> restoreSavedConnection(action.profile, allowSavedPasswordFallback = true)
        }
    }

    fun cancelConnectingState() {
        _state.update {
            it.copy(
                isConnecting = false,
                connectingProfileId = null,
                connectingProfileName = null,
                connectionStatus = null,
            )
        }
    }

    fun dismissCertificatePrompt() {
        _state.update { it.copy(certificatePrompt = null) }
    }

    suspend fun signOut(profileId: String) {
        val workspace = _state.value.workspaces[profileId]
        taskCenter.cancelAllForProfile(profileId)
        transferCoordinator?.onWorkspaceDisconnected(profileId)
        if (workspace != null) {
            runCatching {
                workspace.api.logout(
                    workspace.resolvedProfile,
                    workspace.session,
                    workspace.capabilities["SYNO.API.Auth"],
                )
            }
            profileStore.signOut(workspace.owner)
            workspace.cacheDirectories.clearPreviews()
        } else {
            profileStore.clearSession(profileId)
        }
        _state.update { current ->
            val remaining = current.workspaces - profileId
            val nextActive = if (current.activeProfileId == profileId) remaining.keys.firstOrNull() else current.activeProfileId
            current.copy(
                profiles = profileStore.profiles(),
                activeProfileId = nextActive,
                workspaces = remaining,
                showAddNasForm = remaining.isEmpty(),
            )
        }
    }

    fun renameProfile(profile: NasProfile, newName: String): Boolean {
        val renamed = profileStore.renameProfile(profile, newName)
        if (renamed) {
            _state.update { current ->
                val updatedProfiles = profileStore.profiles()
                val existing = current.workspaces[profile.id]
                val updatedWorkspaces = if (existing != null) {
                    val freshProfile = updatedProfiles.firstOrNull { it.id == profile.id } ?: existing.profile
                    current.workspaces + (profile.id to ConnectedWorkspace(
                        profile = freshProfile,
                        resolvedProfile = existing.resolvedProfile.copy(name = freshProfile.name),
                        session = existing.session,
                        owner = existing.owner,
                        lease = existing.lease,
                        capabilities = existing.capabilities,
                        privileges = existing.privileges,
                        route = existing.route,
                        api = existing.api,
                        cacheDirectories = existing.cacheDirectories,
                    ))
                } else {
                    current.workspaces
                }
                current.copy(profiles = updatedProfiles, workspaces = updatedWorkspaces)
            }
        }
        return renamed
    }

    suspend fun removeProfile(profileId: String) {
        signOut(profileId)
        profileStore.removeProfile(profileId)
        _state.update { it.copy(profiles = profileStore.profiles()) }
    }

    fun clearActiveWorkspaceCache() {
        _state.value.activeWorkspace?.cacheDirectories?.clearPreviews()
    }

    /**
     * 对所有已连接的 NAS 工作区执行轻量保活心跳，防止后台多台 NAS 会话因长时间静默而失效。
     * 仅使用只读轻量端点，单台失败不会影响其他设备。
     */
    suspend fun keepAliveAllConnectedWorkspaces() {
        val snapshot = _state.value.workspaces.values.toList()
        for (ws in snapshot) {
            val cap = ws.capability("SYNO.FileStation.Info")
                ?: ws.capability("SYNO.Core.System")
                ?: continue
            val method = if (cap.name == "SYNO.FileStation.Info") "get" else "info"
            runCatching {
                ws.api.call(ws.resolvedProfile, ws.session, cap, method, preferredVersion = 1)
            }
        }
    }

    /**
     * 网络环境发生变化时（如 Wi-Fi ↔ 移动数据、切换不同路由器 Wi-Fi），为所有已连接的 QuickConnect 设备
     * 无感重新探测并热切换至最优连接路径：
     * - 切回同局域网 Wi-Fi/以太网时，自动从公网/中转升级回局域网直连；
     * - 离开局域网切至移动数据或其他 Wi-Fi 时，自动回落至公网直连或 QuickConnect 中转；
     * - 切换在原工作区实例内原地完成，不重置当前目录、标签页和浏览状态。
     */
    suspend fun reevaluateConnectedRoutes(networkState: NetworkTransportState): Boolean =
        reevaluateConnectedRoutesInternal(networkState)

    internal suspend fun reevaluateConnectedRoutesInternal(
        networkState: NetworkTransportState,
        resolverFactory: () -> DsmConnectionResolver = { DsmConnectionResolver(baseApiClient) },
    ): Boolean = routeReevaluationMutex.withLock {
        if (networkState == NetworkTransportState.OFFLINE) return@withLock false
        val snapshot = _state.value.workspaces.values.toList()
        if (snapshot.isEmpty() || _state.value.isConnecting) return@withLock false

        val isLanEligible = networkState == NetworkTransportState.WIFI_UNMETERED ||
            networkState == NetworkTransportState.WIFI_METERED ||
            networkState == NetworkTransportState.ETHERNET
        var anyUpdated = false

        for (ws in snapshot) {
            // 仅已移除的工作区跳过
            if (_state.value.workspaces[ws.profile.id] !== ws) continue
            val parsed = NasAddressParser.parse(ws.profile.address, ws.profile.port)
            if (parsed.kind != NasAddressKind.QUICK_CONNECT) continue

            val previousRoute = ws.route
            val previousAddress = ws.resolvedProfile.address
            val previousPort = ws.resolvedProfile.port
            val resolver = resolverFactory()

            val candidate = when {
                // 场景 1：当前非局域网，且切入 Wi-Fi/以太网 -> 优先快探局域网，成功即升级回局域网直连。
                previousRoute != ConnectionRoute.QUICK_CONNECT_LAN && isLanEligible -> {
                    val localHit = runCatching { resolver.probeLocalOnly(ws.profile) }.getOrNull()
                    if (localHit != null && verifySessionReachableOnEndpoint(ws, localHit.profile)) {
                        localHit
                    } else if (isEndpointReachable(ws.resolvedProfile, CURRENT_ROUTE_PING_TIMEOUT_MS)) {
                        null
                    } else {
                        runCatching { resolver.discover(ws.profile, skipLocal = true) }.getOrNull()
                    }
                }
                // 场景 2：当前为局域网，但切到移动数据 -> 跳过局域网探测，直接切至公网直连/中转。
                previousRoute == ConnectionRoute.QUICK_CONNECT_LAN && networkState == NetworkTransportState.CELLULAR -> {
                    runCatching { resolver.discover(ws.profile, skipLocal = true) }.getOrNull()
                }
                // 场景 3：当前为局域网，且在 Wi-Fi/以太网间切换 -> 先快探当前局域网地址是否仍可达，不可达再重新解析。
                previousRoute == ConnectionRoute.QUICK_CONNECT_LAN -> {
                    if (isEndpointReachable(ws.resolvedProfile, LOCAL_ROUTE_PING_TIMEOUT_MS)) {
                        null
                    } else {
                        runCatching { resolver.discover(ws.profile, skipLocal = false) }.getOrNull()
                    }
                }
                // 场景 4：当前为远程路线且仍在移动网络 -> 确认当前路线仍可用，否则自动重寻远程路线。
                else -> {
                    if (isEndpointReachable(ws.resolvedProfile, CURRENT_ROUTE_PING_TIMEOUT_MS)) {
                        null
                    } else {
                        runCatching { resolver.discover(ws.profile, skipLocal = true) }.getOrNull()
                    }
                }
            }

            if (candidate != null &&
                (candidate.route != previousRoute ||
                    candidate.profile.address != previousAddress ||
                    candidate.profile.port != previousPort)
            ) {
                if (verifySessionReachableOnEndpoint(ws, candidate.profile)) {
                    ws.updateRoute(candidate.profile, candidate.route)
                    anyUpdated = true
                    transferCoordinator?.onWorkspaceRouteUpdated(ws, previousRoute, candidate.route)
                }
            }
        }

        if (anyUpdated) {
            _state.update { it.copy(routeRevision = it.routeRevision + 1L) }
        }
        anyUpdated
    }

    private suspend fun isEndpointReachable(profile: NasProfile, timeoutMs: Long): Boolean =
        withTimeoutOrNull(timeoutMs) {
            runCatching { baseApiClient.discover(profile) }.isSuccess
        } == true

    private suspend fun verifySessionReachableOnEndpoint(
        ws: ConnectedWorkspace,
        targetProfile: NasProfile,
    ): Boolean = withTimeoutOrNull(SESSION_VERIFY_TIMEOUT_MS) {
        val cap = ws.capability("SYNO.FileStation.Info") ?: ws.capability("SYNO.Core.System")
        if (cap == null) {
            return@withTimeoutOrNull runCatching { baseApiClient.discover(targetProfile) }.isSuccess
        }
        val method = if (cap.name == "SYNO.FileStation.Info") "get" else "info"
        runCatching {
            ws.api.call(targetProfile, ws.session, cap, method, preferredVersion = 1)
            true
        }.getOrElse { err ->
            // 仅网络/认证失败判定不可达；权限拒绝说明主机与会话均已连通。
            err is DsmFailure && !err.isAuthenticationFailure && err.kind == DsmErrorKind.PERMISSION_DENIED
        }
    } == true

    /** 仅断开内存中的单台 NAS 连接（保留本地保存的凭据方便下次一键重连）。 */
    suspend fun disconnectWorkspace(profileId: String) {
        val workspace = _state.value.workspaces[profileId] ?: return
        taskCenter.cancelAllForProfile(profileId)
        transferCoordinator?.onWorkspaceDisconnected(profileId)
        _state.update { current ->
            val remaining = current.workspaces - profileId
            val nextActive = if (current.activeProfileId == profileId) remaining.keys.firstOrNull() else current.activeProfileId
            current.copy(
                activeProfileId = nextActive,
                workspaces = remaining,
            )
        }
    }

    /**
     * 在不切换当前主工作区、不污染全局登录错误的前提下，按需静默连接已保存的其他 NAS（用于跨设备复制目的地选择）。
     * 优先复用本地会话，会话失效时若有已保存密码则自动登录；失败返回 null 由调用方友好提示。
     */
    suspend fun ensureProfileConnectedInBackground(profile: NasProfile): ConnectedWorkspace? {
        _state.value.workspaces[profile.id]?.let { return it }
        val savedSession = profileStore.session(profile.id)
        val savedPassword = profileStore.password(profile.id)
        val autoLogin = profileStore.isAutoLoginEnabled(profile.id)
        if (savedSession == null && savedPassword.isNullOrEmpty()) return null

        val attempt = profileStore.connectionAttempt(profile.id)
        return try {
            val resolver = DsmConnectionResolver(baseApiClient)
            val discovered = resolver.discover(profile) {}
            var activeSession = savedSession
            var privileges: DsmDesktopAppPrivileges? = null

            val candidateSession = activeSession
            if (candidateSession != null) {
                val validated = runCatching {
                    DsmDesktopAppPrivilegesService.read(
                        api = baseApiClient,
                        profile = discovered.profile,
                        session = candidateSession,
                        capabilities = discovered.capabilities,
                    )
                }.onFailure { err ->
                    if (err is DsmFailure && err.isAuthenticationFailure) {
                        profileStore.clearSessionIfCurrent(profile.id, candidateSession)
                        activeSession = null
                    }
                }.getOrNull()
                val verifiedSession = activeSession
                if (verifiedSession != null) {
                    privileges = validated
                    // 若未支持桌面权限端点，再轻量验证 FileStation 会话有效性。
                    if (privileges == null) {
                        val fsCap = discovered.capabilities["SYNO.FileStation.Info"]
                        if (fsCap != null) {
                            runCatching {
                                baseApiClient.call(discovered.profile, verifiedSession, fsCap, "get", preferredVersion = 1)
                            }.onFailure { err ->
                                if (err is DsmFailure && err.isAuthenticationFailure) {
                                    profileStore.clearSessionIfCurrent(profile.id, verifiedSession)
                                    activeSession = null
                                }
                            }
                        }
                    }
                }
            }

            if (activeSession == null) {
                if (savedPassword.isNullOrEmpty()) return null
                val previousDeviceId = profileStore.session(profile.id)?.deviceId
                activeSession = baseApiClient.login(
                    profile = discovered.profile,
                    password = savedPassword,
                    otp = null,
                    deviceId = previousDeviceId,
                    capability = discovered.capabilities["SYNO.API.Auth"],
                ).copy(profileId = profile.id)
                privileges = runCatching {
                    DsmDesktopAppPrivilegesService.read(
                        api = baseApiClient,
                        profile = discovered.profile,
                        session = activeSession,
                        capabilities = discovered.capabilities,
                    )
                }.getOrNull()
            }

            val finalSession = activeSession ?: return null
            val workspace = installWorkspace(
                attempt = attempt,
                profile = profile,
                resolvedProfile = discovered.profile,
                session = finalSession,
                password = savedPassword,
                autoLogin = autoLogin,
                capabilities = discovered.capabilities,
                privileges = privileges,
                route = discovered.route,
                makeLastProfile = false,
            )
            if (!workspace.isModuleAllowed(WorkspaceSection.FILES)) return null
            _state.update { current ->
                current.copy(
                    profiles = profileStore.profiles(),
                    workspaces = current.workspaces + (workspace.profile.id to workspace),
                )
            }
            workspace
        } catch (e: CancellationException) {
            throw e
        } catch (_: Throwable) {
            null
        }
    }

    private fun installWorkspace(
        attempt: io.github.qwertyuiop1995.dsmnativeclient.storage.WorkspaceConnectionAttempt,
        profile: NasProfile,
        resolvedProfile: NasProfile,
        session: DsmSession,
        password: String?,
        autoLogin: Boolean,
        capabilities: Map<String, ApiCapability>,
        privileges: DsmDesktopAppPrivileges?,
        route: ConnectionRoute,
        makeLastProfile: Boolean = true,
    ): ConnectedWorkspace {
        val owner = profileStore.commitConnection(
            attempt = attempt,
            profile = profile,
            session = session,
            password = password,
            autoLogin = autoLogin,
            persistSession = profile.rememberSession,
            makeLastProfile = makeLastProfile,
        )
        val lease = profileStore.lease(owner)
        val authorizedApi = baseApiClient.authorized(
            check = { lease.requireCurrent() },
            onFailure = {
                profileStore.clearSessionIfCurrent(profile.id, session)
            },
        )
        val cacheDirs = WorkspaceCacheDirectories(cacheRoot).apply { bind(owner) }
        val workspace = ConnectedWorkspace(
            profile = profile,
            resolvedProfile = resolvedProfile,
            session = session,
            owner = owner,
            lease = lease,
            capabilities = capabilities,
            privileges = privileges,
            route = route,
            api = authorizedApi,
            cacheDirectories = cacheDirs,
        )
        transferCoordinator?.onWorkspaceConnected(workspace)
        return workspace
    }

    private fun handleConnectionFailure(error: DsmFailure, action: PendingAuthAction) {
        val review = error.certificateReview
        if (review != null) {
            val previous = certificateStore.pinnedFingerprint(review.host)
            _state.update {
                it.copy(
                    isConnecting = false,
                    connectingProfileId = null,
                    connectingProfileName = null,
                    connectionStatus = null,
                    failure = error,
                    certificatePrompt = CertificatePromptState(review, previous, action),
                )
            }
            return
        }
        val otpNeeded = error.kind == DsmErrorKind.OTP_REQUIRED || error.kind == DsmErrorKind.OTP_INVALID
        val profileId = when (action) {
            is PendingAuthAction.Connect -> action.profile.id
            is PendingAuthAction.Restore -> action.profile.id
        }
        _state.update {
            it.copy(
                isConnecting = false,
                connectingProfileId = null,
                connectingProfileName = null,
                connectionStatus = null,
                failure = error,
                otpRequiredForProfileId = if (otpNeeded) profileId else null,
            )
        }
    }

    companion object {
        private const val LOCAL_ROUTE_PING_TIMEOUT_MS = 2_000L
        private const val CURRENT_ROUTE_PING_TIMEOUT_MS = 3_000L
        private const val SESSION_VERIFY_TIMEOUT_MS = 3_500L

        private fun buildDefaultOkHttpClient(context: Context): OkHttpClient {
            // 提升单主机并发上限（默认仅 5），避免缩略图/传输任务阻塞目录列表等轻量请求。
            val dispatcher = Dispatcher().apply {
                maxRequests = 32
                maxRequestsPerHost = 12
            }
            return LocalNetworkAccess(context).httpClient().newBuilder()
                .dispatcher(dispatcher)
                .connectTimeout(20, TimeUnit.SECONDS)
                .readTimeout(60, TimeUnit.SECONDS)
                .writeTimeout(60, TimeUnit.SECONDS)
                .build()
        }
    }
}
