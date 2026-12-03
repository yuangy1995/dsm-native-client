package io.github.qwertyuiop1995.dsmnativeclient.core.network

import android.content.Context
import android.net.ConnectivityManager
import android.net.LinkProperties
import android.net.Network
import android.net.NetworkCapabilities
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

/**
 * 监听系统默认网络及子网切换（含 Wi-Fi 切换至不同路由器、Wi-Fi 与移动数据互切）：
 * - 切至移动数据/计费热点时立刻回调 [onImmediateTransportChange]，第一时间保护正在进行的传输任务不偷跑流量；
 * - 网络拓扑（接口/IP/网关）稳定后防抖触发 [onNetworkSettled]，供会话管理器平滑升降级局域网/远程连接路径。
 */
class NetworkRouteMonitor(
    context: Context,
    private val onImmediateTransportChange: (NetworkTransportState) -> Unit,
    private val onNetworkSettled: suspend (NetworkTransportState) -> Unit,
) {
    private val appContext = context.applicationContext
    private val connectivityManager =
        appContext.getSystemService(Context.CONNECTIVITY_SERVICE) as? ConnectivityManager
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)

    @Volatile
    private var started = false

    @Volatile
    private var lastSignature: String? = null

    @Volatile
    private var lastTransport: NetworkTransportState = NetworkTransferGuard.currentTransportState(appContext)

    private var debounceJob: Job? = null

    private val callback = object : ConnectivityManager.NetworkCallback() {
        override fun onAvailable(network: Network) {
            handleChange(network)
        }

        override fun onLost(network: Network) {
            val state = NetworkTransferGuard.currentTransportState(appContext)
            lastTransport = state
            lastSignature = "lost:${state.name}"
            onImmediateTransportChange(state)
        }

        override fun onCapabilitiesChanged(network: Network, networkCapabilities: NetworkCapabilities) {
            handleChange(network, capabilities = networkCapabilities)
        }

        override fun onLinkPropertiesChanged(network: Network, linkProperties: LinkProperties) {
            handleChange(network, linkProperties = linkProperties)
        }
    }

    fun start() {
        if (started) return
        val cm = connectivityManager ?: return
        started = true
        val active = cm.activeNetwork
        lastTransport = NetworkTransferGuard.currentTransportState(appContext)
        lastSignature = buildSignature(
            network = active,
            transport = lastTransport,
            linkProperties = active?.let { runCatching { cm.getLinkProperties(it) }.getOrNull() },
        )
        runCatching { cm.registerDefaultNetworkCallback(callback) }
    }

    fun stop() {
        if (!started) return
        started = false
        debounceJob?.cancel()
        debounceJob = null
        runCatching { connectivityManager?.unregisterNetworkCallback(callback) }
        scope.cancel()
    }

    private fun handleChange(
        network: Network,
        capabilities: NetworkCapabilities? = null,
        linkProperties: LinkProperties? = null,
    ) {
        val cm = connectivityManager ?: return
        val caps = capabilities ?: runCatching { cm.getNetworkCapabilities(network) }.getOrNull()
        val props = linkProperties ?: runCatching { cm.getLinkProperties(network) }.getOrNull()
        val transport = classifyCapabilities(caps)
        val signature = buildSignature(network, transport, props)

        val previousTransport = lastTransport
        val previousSignature = lastSignature
        if (signature == previousSignature) return

        lastTransport = transport
        lastSignature = signature

        if (transport != previousTransport) {
            onImmediateTransportChange(transport)
        }

        debounceJob?.cancel()
        if (transport == NetworkTransportState.OFFLINE) return
        debounceJob = scope.launch {
            delay(SETTLE_DELAY_MS)
            onNetworkSettled(transport)
        }
    }

    private fun classifyCapabilities(caps: NetworkCapabilities?): NetworkTransportState {
        if (caps == null || !caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)) {
            return NetworkTransportState.OFFLINE
        }
        val unmetered = caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_NOT_METERED)
        return when {
            caps.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET) -> NetworkTransportState.ETHERNET
            caps.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) ->
                if (unmetered) NetworkTransportState.WIFI_UNMETERED else NetworkTransportState.WIFI_METERED
            caps.hasTransport(NetworkCapabilities.TRANSPORT_CELLULAR) -> NetworkTransportState.CELLULAR
            else -> NetworkTransportState.OTHER
        }
    }

    private fun buildSignature(
        network: Network?,
        transport: NetworkTransportState,
        linkProperties: LinkProperties?,
    ): String {
        val handle = network?.networkHandle ?: 0L
        val iface = linkProperties?.interfaceName.orEmpty()
        val addresses = linkProperties?.linkAddresses
            ?.mapNotNull { it.address?.hostAddress }
            ?.sorted()
            ?.joinToString(",")
            .orEmpty()
        val dns = linkProperties?.dnsServers
            ?.mapNotNull { it.hostAddress }
            ?.sorted()
            ?.joinToString(",")
            .orEmpty()
        return "$handle|${transport.name}|$iface|$addresses|$dns"
    }

    private companion object {
        const val SETTLE_DELAY_MS = 1_200L
    }
}
