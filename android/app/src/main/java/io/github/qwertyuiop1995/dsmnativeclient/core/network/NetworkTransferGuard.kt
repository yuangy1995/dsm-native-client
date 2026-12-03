package io.github.qwertyuiop1995.dsmnativeclient.core.network

import android.content.Context
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import io.github.qwertyuiop1995.dsmnativeclient.core.model.ConnectionRoute

/** 当前本机网络类型（只读状态，不触发额外网络请求）。 */
enum class NetworkTransportState {
    WIFI_UNMETERED,
    WIFI_METERED,
    CELLULAR,
    ETHERNET,
    OFFLINE,
    OTHER,
}

/** 传输前网络提示分级。 */
enum class TransferNetworkWarningKind {
    NONE,
    OFFLINE_BLOCK,
    CELLULAR_CROSS_NAS,
    CELLULAR_TRANSFER,
    METERED_WIFI,
    RELAY_SLOW,
}

data class TransferNetworkAdvice(
    val kind: TransferNetworkWarningKind,
    val estimatedBytes: Long,
    val itemCount: Int,
) {
    val requiresConfirmation: Boolean
        get() = kind != TransferNetworkWarningKind.NONE && kind != TransferNetworkWarningKind.OFFLINE_BLOCK

    val isBlocked: Boolean
        get() = kind == TransferNetworkWarningKind.OFFLINE_BLOCK
}

object NetworkTransferGuard {
    /** 移动网络下触发单机传输提示的默认阈值（10 MB）。 */
    const val CELLULAR_WARN_THRESHOLD_BYTES: Long = 10L * 1024L * 1024L

    /** 热点/计费 Wi-Fi 下触发单机传输提示的默认阈值（20 MB）。 */
    const val METERED_WIFI_WARN_THRESHOLD_BYTES: Long = 20L * 1024L * 1024L

    fun currentTransportState(context: Context): NetworkTransportState {
        val cm = context.applicationContext.getSystemService(Context.CONNECTIVITY_SERVICE) as? ConnectivityManager
            ?: return NetworkTransportState.OTHER
        val activeNetwork = cm.activeNetwork ?: return NetworkTransportState.OFFLINE
        val caps = cm.getNetworkCapabilities(activeNetwork) ?: return NetworkTransportState.OFFLINE
        if (!caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)) {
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

    /**
     * 按网络类型、跨 NAS 场景、文件体积与连接路径给出清晰温和的传输前提示。
     * 跨设备复制因为需要经本机中转，在移动数据下会消耗约双倍流量，因此无论大小都会提醒。
     */
    fun evaluateTransferAdvice(
        networkState: NetworkTransportState,
        isCrossNas: Boolean,
        totalBytes: Long,
        itemCount: Int = 1,
        sourceRoute: ConnectionRoute? = null,
        targetRoute: ConnectionRoute? = null,
        cellularWarningEnabled: Boolean = true,
    ): TransferNetworkAdvice {
        if (networkState == NetworkTransportState.OFFLINE) {
            return TransferNetworkAdvice(TransferNetworkWarningKind.OFFLINE_BLOCK, totalBytes, itemCount)
        }
        if (cellularWarningEnabled) {
            when (networkState) {
                NetworkTransportState.CELLULAR -> {
                    if (isCrossNas) {
                        // 跨 NAS 复制需先下载到本机再上传至目标 NAS，消耗约双倍流量。
                        return TransferNetworkAdvice(
                            kind = TransferNetworkWarningKind.CELLULAR_CROSS_NAS,
                            estimatedBytes = (totalBytes * 2L).coerceAtLeast(totalBytes),
                            itemCount = itemCount,
                        )
                    }
                    if (totalBytes >= CELLULAR_WARN_THRESHOLD_BYTES || itemCount >= 5) {
                        return TransferNetworkAdvice(
                            kind = TransferNetworkWarningKind.CELLULAR_TRANSFER,
                            estimatedBytes = totalBytes,
                            itemCount = itemCount,
                        )
                    }
                }
                NetworkTransportState.WIFI_METERED -> {
                    if (isCrossNas || totalBytes >= METERED_WIFI_WARN_THRESHOLD_BYTES) {
                        return TransferNetworkAdvice(
                            kind = TransferNetworkWarningKind.METERED_WIFI,
                            estimatedBytes = if (isCrossNas) (totalBytes * 2L).coerceAtLeast(totalBytes) else totalBytes,
                            itemCount = itemCount,
                        )
                    }
                }
                else -> Unit
            }
        }
        val usesRelay = sourceRoute == ConnectionRoute.QUICK_CONNECT_RELAY ||
            targetRoute == ConnectionRoute.QUICK_CONNECT_RELAY
        if (isCrossNas && usesRelay) {
            return TransferNetworkAdvice(
                kind = TransferNetworkWarningKind.RELAY_SLOW,
                estimatedBytes = totalBytes,
                itemCount = itemCount,
            )
        }
        return TransferNetworkAdvice(TransferNetworkWarningKind.NONE, totalBytes, itemCount)
    }
}
