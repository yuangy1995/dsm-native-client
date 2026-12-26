package io.github.qwertyuiop1995.dsmnativeclient.feature.downloads.ui

import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.feature.downloads.data.RssFeedItem

internal sealed interface RssSiteFeedState {
    data object Loading : RssSiteFeedState
    data class Loaded(val items: List<RssFeedItem>) : RssSiteFeedState
    data class Error(val failure: DsmFailure) : RssSiteFeedState
}

internal fun formatDownloadDestinationDisplay(raw: String): String? {
    val trimmed = raw.trim()
    if (trimmed.isEmpty()) return null
    return if (trimmed.startsWith('/')) trimmed else "/$trimmed"
}

internal fun isUnlimitedSpeedKbps(limitKbps: Int): Boolean = limitKbps <= 0

internal fun toggleExpandedRssSite(expandedIds: Set<Int>, siteId: Int): Set<Int> =
    if (siteId in expandedIds) expandedIds - siteId else expandedIds + siteId
