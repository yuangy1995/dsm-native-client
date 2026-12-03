package io.github.qwertyuiop1995.dsmnativeclient.core.ui

import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class TabRefreshPolicyTest {
    @Test
    fun `short-term tab switches skip redundant refresh while stale tabs silently revalidate`() {
        // 从未加载过时不触发切回静默刷新（交由首次进入的正常加载流程）
        assertFalse(TabRefreshPolicy.shouldSilentRefresh(lastLoadedAtMillis = 0L, nowMillis = 100_000L))

        val loadedAt = 1_000_000L
        // 45 秒内频繁切换文件/照片，不触发重新加载
        assertFalse(TabRefreshPolicy.shouldSilentRefresh(loadedAt, nowMillis = loadedAt + 1_000L))
        assertFalse(TabRefreshPolicy.shouldSilentRefresh(loadedAt, nowMillis = loadedAt + 44_999L))

        // 达到或超过 45 秒后再切回，触发后台静默保鲜
        assertTrue(TabRefreshPolicy.shouldSilentRefresh(loadedAt, nowMillis = loadedAt + 45_000L))
        assertTrue(TabRefreshPolicy.shouldSilentRefresh(loadedAt, nowMillis = loadedAt + 90_000L))

        // 聊天页使用 15 秒高频保鲜窗口
        assertFalse(
            TabRefreshPolicy.shouldSilentRefresh(
                lastLoadedAtMillis = loadedAt,
                nowMillis = loadedAt + 10_000L,
                freshWindowMillis = TabRefreshPolicy.REALTIME_FRESH_WINDOW_MS,
            ),
        )
        assertTrue(
            TabRefreshPolicy.shouldSilentRefresh(
                lastLoadedAtMillis = loadedAt,
                nowMillis = loadedAt + 15_000L,
                freshWindowMillis = TabRefreshPolicy.REALTIME_FRESH_WINDOW_MS,
            ),
        )
    }
}
