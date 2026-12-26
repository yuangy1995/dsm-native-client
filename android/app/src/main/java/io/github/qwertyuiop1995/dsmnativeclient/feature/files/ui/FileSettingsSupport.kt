package io.github.qwertyuiop1995.dsmnativeclient.feature.files.ui

/** File Station 只读附加配置区块的加载状态，确保非管理员或接口不可用时优雅降级。 */
internal sealed interface ReadOnlySettingsSection<out T> {
    data object Loading : ReadOnlySettingsSection<Nothing>
    data class Available<T>(val value: T) : ReadOnlySettingsSection<T>
    data object Unavailable : ReadOnlySettingsSection<Nothing>
}

internal enum class BandwidthPolicyDisplay {
    ENABLED,
    DISABLED,
    SCHEDULED,
    INHERITED,
    CUSTOM,
}

internal enum class BandwidthOwnerDisplay {
    USER,
    GROUP,
    OTHER,
}

/** 严格保留 notexist 为独立继承状态，不与 disabled 混淆。 */
internal fun classifyBandwidthPolicy(rawPolicy: String): BandwidthPolicyDisplay =
    when (rawPolicy.trim().lowercase()) {
        "enabled" -> BandwidthPolicyDisplay.ENABLED
        "disabled" -> BandwidthPolicyDisplay.DISABLED
        "scheduled" -> BandwidthPolicyDisplay.SCHEDULED
        "notexist" -> BandwidthPolicyDisplay.INHERITED
        else -> BandwidthPolicyDisplay.CUSTOM
    }

internal fun classifyBandwidthOwner(rawOwnerType: String): BandwidthOwnerDisplay =
    when (rawOwnerType.trim().lowercase()) {
        "local_user", "user" -> BandwidthOwnerDisplay.USER
        "local_group", "group" -> BandwidthOwnerDisplay.GROUP
        else -> BandwidthOwnerDisplay.OTHER
    }

/** 安全解析分享页背景色十六进制字符串（支持 #RRGGBB、RRGGBB、#AARRGGBB）。 */
internal fun parseHexColorArgbOrNull(raw: String): Int? {
    val cleaned = raw.trim().removePrefix("#")
    return when (cleaned.length) {
        6 -> cleaned.toLongOrNull(16)?.let { (0xFF000000L or it).toInt() }
        8 -> cleaned.toLongOrNull(16)?.toInt()
        else -> null
    }
}
