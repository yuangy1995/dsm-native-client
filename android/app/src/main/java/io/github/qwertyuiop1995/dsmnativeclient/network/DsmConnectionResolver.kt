package io.github.qwertyuiop1995.dsmnativeclient.network

import io.github.qwertyuiop1995.dsmnativeclient.core.model.ConnectionRoute
import io.github.qwertyuiop1995.dsmnativeclient.domain.ApiCapability
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmErrorKind
import io.github.qwertyuiop1995.dsmnativeclient.domain.NasProfile
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.cancelChildren
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull

internal data class DiscoveredConnection(
    val profile: NasProfile,
    val capabilities: Map<String, ApiCapability>,
    val route: ConnectionRoute = ConnectionRoute.EXTERNAL_DIRECT,
)

enum class ConnectionStatus {
    PREPARING,
    CONNECTING_DIRECT,
    LOOKING_UP_QUICK_CONNECT,
    TRYING_LOCAL,
    TRYING_EXTERNAL,
    ESTABLISHING_RELAY,
    RESTORING_SESSION,
    AUTHENTICATING,
}

/**
 * 登录前只使用不含凭据的能力发现探测连接候选。
 * 找到可信连接后，调用方才可以提交账号、密码和验证码。
 */
internal class DsmConnectionResolver(
    private val api: DsmApiClient,
    private val quickConnect: DsmQuickConnectResolver = api.quickConnectResolver(),
    private val localProbeTimeoutMs: Long = DEFAULT_LOCAL_PROBE_TIMEOUT_MS,
    private val externalProbeTimeoutMs: Long = DEFAULT_EXTERNAL_PROBE_TIMEOUT_MS,
) {
    suspend fun discover(
        profile: NasProfile,
        skipLocal: Boolean = false,
        onStatus: (ConnectionStatus) -> Unit = {},
    ): DiscoveredConnection {
        val parsed = NasAddressParser.parse(profile.address, profile.port)
        if (parsed.kind == NasAddressKind.DIRECT) {
            onStatus(ConnectionStatus.CONNECTING_DIRECT)
            val connectionProfile = profile.copy(
                address = "https://${parsed.host}",
                port = parsed.port,
            )
            val directRoute = if (isLocalHost(parsed.host)) ConnectionRoute.LOCAL_DIRECT else ConnectionRoute.EXTERNAL_DIRECT
            return DiscoveredConnection(connectionProfile, api.discover(connectionProfile), route = directRoute)
        }

        onStatus(ConnectionStatus.LOOKING_UP_QUICK_CONNECT)
        val endpoints = try {
            quickConnect.resolve(parsed.host)
        } catch (error: DsmFailure) {
            if (error.kind == DsmErrorKind.QUICK_CONNECT_DIRECT_UNAVAILABLE) {
                emptyList()
            } else {
                throw error
            }
        }

        val localEndpoints = if (skipLocal) emptyList() else endpoints.filter { it.kind == QuickConnectEndpointKind.LOCAL }
        val externalEndpoints = endpoints.filter { it.kind != QuickConnectEndpointKind.LOCAL }
        var lastDirectFailure: DsmFailure? = null

        // 阶段 1：并发快探全部局域网候选地址（默认上限 2.5 秒），跨网段 Wi-Fi 时迅速跳过而不卡死数十秒。
        if (localEndpoints.isNotEmpty()) {
            onStatus(ConnectionStatus.TRYING_LOCAL)
            when (val localResult = probeGroupConcurrently(profile, localEndpoints, localProbeTimeoutMs)) {
                is GroupProbeResult.Success -> return localResult.connection
                is GroupProbeResult.Fatal -> throw localResult.failure
                is GroupProbeResult.Exhausted -> lastDirectFailure = localResult.lastFailure ?: lastDirectFailure
            }
        }

        // 阶段 2：并发探测公网直连候选地址（默认上限 5 秒），不可达时迅速回退至中转。
        if (externalEndpoints.isNotEmpty()) {
            onStatus(ConnectionStatus.TRYING_EXTERNAL)
            when (val externalResult = probeGroupConcurrently(profile, externalEndpoints, externalProbeTimeoutMs)) {
                is GroupProbeResult.Success -> return externalResult.connection
                is GroupProbeResult.Fatal -> throw externalResult.failure
                is GroupProbeResult.Exhausted -> lastDirectFailure = externalResult.lastFailure ?: lastDirectFailure
            }
        }

        onStatus(ConnectionStatus.ESTABLISHING_RELAY)
        return try {
            val relay = quickConnect.requestRelay(parsed.host)
            val connectionProfile = profile.copy(
                address = "https://${relay.host}",
                port = relay.port,
            )
            DiscoveredConnection(connectionProfile, api.discover(connectionProfile), route = ConnectionRoute.QUICK_CONNECT_RELAY)
        } catch (error: CancellationException) {
            throw error
        } catch (error: DsmFailure) {
            throw if (error.kind == DsmErrorKind.QUICK_CONNECT_RELAY_UNAVAILABLE) {
                lastDirectFailure ?: error
            } else {
                error
            }
        }
    }

    /**
     * 仅并发快探 QuickConnect 返回的局域网候选地址（用于切回同局域网 Wi-Fi 时无感升级为局域网直连）。
     * 不可达或发生非致命异常时返回 null，不影响当前已有远程连接。
     */
    suspend fun probeLocalOnly(profile: NasProfile): DiscoveredConnection? {
        val parsed = NasAddressParser.parse(profile.address, profile.port)
        if (parsed.kind != NasAddressKind.QUICK_CONNECT) return null
        val endpoints = runCatching { quickConnect.resolve(parsed.host) }.getOrNull().orEmpty()
        val localEndpoints = endpoints.filter { it.kind == QuickConnectEndpointKind.LOCAL }
        if (localEndpoints.isEmpty()) return null
        return when (val result = probeGroupConcurrently(profile, localEndpoints, localProbeTimeoutMs)) {
            is GroupProbeResult.Success -> result.connection
            else -> null
        }
    }

    private sealed interface ProbeOutcome {
        data class Connected(val connection: DiscoveredConnection) : ProbeOutcome
        data class Failed(val failure: DsmFailure) : ProbeOutcome
    }

    private sealed interface GroupProbeResult {
        data class Success(val connection: DiscoveredConnection) : GroupProbeResult
        data class Fatal(val failure: DsmFailure) : GroupProbeResult
        data class Exhausted(val lastFailure: DsmFailure?) : GroupProbeResult
    }

    private suspend fun probeGroupConcurrently(
        profile: NasProfile,
        endpoints: List<QuickConnectEndpoint>,
        timeoutMs: Long,
    ): GroupProbeResult {
        if (endpoints.isEmpty()) return GroupProbeResult.Exhausted(null)
        return coroutineScope {
            val results = Channel<ProbeOutcome>(endpoints.size)
            endpoints.forEach { endpoint ->
                launch {
                    val connectionProfile = profile.copy(
                        address = "https://${endpoint.host}",
                        port = profile.port ?: endpoint.port,
                    )
                    val route = if (endpoint.kind == QuickConnectEndpointKind.LOCAL) {
                        ConnectionRoute.QUICK_CONNECT_LAN
                    } else {
                        ConnectionRoute.QUICK_CONNECT_WAN
                    }
                    try {
                        val caps = api.discover(connectionProfile)
                        results.trySend(ProbeOutcome.Connected(DiscoveredConnection(connectionProfile, caps, route = route)))
                    } catch (error: CancellationException) {
                        throw error
                    } catch (error: DsmFailure) {
                        results.trySend(ProbeOutcome.Failed(error))
                    }
                }
            }

            var lastFailure: DsmFailure? = null
            var fatalFailure: DsmFailure? = null
            var winner: DiscoveredConnection? = null

            withTimeoutOrNull(timeoutMs) {
                repeat(endpoints.size) {
                    when (val outcome = results.receive()) {
                        is ProbeOutcome.Connected -> {
                            winner = outcome.connection
                            return@withTimeoutOrNull
                        }
                        is ProbeOutcome.Failed -> {
                            if (outcome.failure.stopsConnectionFallback()) {
                                fatalFailure = outcome.failure
                                return@withTimeoutOrNull
                            }
                            lastFailure = outcome.failure
                        }
                    }
                }
            }

            // 只要拿到首个可用连接、遇到必须阻断的证书/本地网络异常或超过时限，立即取消剩余悬挂探测。
            coroutineContext.cancelChildren()
            results.close()

            when {
                winner != null -> GroupProbeResult.Success(winner!!)
                fatalFailure != null -> GroupProbeResult.Fatal(fatalFailure!!)
                else -> GroupProbeResult.Exhausted(lastFailure)
            }
        }
    }

    private fun isLocalHost(host: String): Boolean {
        val clean = host.trim().lowercase()
        return clean.endsWith(".local") ||
            clean.startsWith("192.168.") ||
            clean.startsWith("10.") ||
            clean.startsWith("127.") ||
            Regex("^172\\.(1[6-9]|2\\d|3[0-1])\\.").containsMatchIn(clean)
    }

    private companion object {
        const val DEFAULT_LOCAL_PROBE_TIMEOUT_MS = 2_500L
        const val DEFAULT_EXTERNAL_PROBE_TIMEOUT_MS = 5_000L
    }
}
