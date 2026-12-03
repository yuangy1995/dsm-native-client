package io.github.qwertyuiop1995.dsmnativeclient.core.ui

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.compositionLocalOf
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.layout.layout

/**
 * 指示当前页面是否处于可见且激活的顶层页签。
 * 隐藏但保活的页签据此禁用 BackHandler 与周期轮询，并在重新切回时按新鲜度决定是否静默保鲜。
 */
val LocalTabActive = compositionLocalOf { true }

/**
 * 页签切回时的静默保鲜策略：
 * - 短时间内（默认 45 秒；聊天页 15 秒）互切页面直接复用内存数据，0 加载圈、0 冗余请求；
 * - 超过新鲜期再切回时，依然先 0 延迟展示现有界面，同时在后台静默刷新以保障数据及时性。
 */
object TabRefreshPolicy {
    const val DEFAULT_FRESH_WINDOW_MS: Long = 45_000L
    const val REALTIME_FRESH_WINDOW_MS: Long = 15_000L

    fun shouldSilentRefresh(
        lastLoadedAtMillis: Long,
        nowMillis: Long = System.currentTimeMillis(),
        freshWindowMillis: Long = DEFAULT_FRESH_WINDOW_MS,
    ): Boolean {
        if (lastLoadedAtMillis <= 0L) return false
        return (nowMillis - lastLoadedAtMillis) >= freshWindowMillis
    }
}

/**
 * 按工作区隔离的懒加载页签保活容器：
 * - 仅在首次访问某页签时创建其状态树，避免未访问页面占用内存与网络；
 * - 切离页签时保留完整内存列表、已解码缩略图与精确滚动位置，但通过跳过 place 使其既不绘制也不接收触摸/无障碍事件；
 * - 切换 NAS 工作区（scopeKey 变化）时自动释放旧工作区页签实例，维持严格隔离。
 */
@Composable
fun <K : Any> KeepAliveTabHost(
    scopeKey: Any,
    activeKey: K,
    modifier: Modifier = Modifier,
    content: @Composable (K) -> Unit,
) {
    val visitedKeys = remember(scopeKey) { mutableStateListOf<K>() }
    if (activeKey !in visitedKeys) {
        visitedKeys.add(activeKey)
    }

    Box(modifier = modifier.fillMaxSize()) {
        visitedKeys.forEach { tabKey ->
            key(scopeKey, tabKey) {
                val isActive = tabKey == activeKey
                CompositionLocalProvider(LocalTabActive provides isActive) {
                    Box(
                        modifier = Modifier
                            .fillMaxSize()
                            .layout { measurable, constraints ->
                                val placeable = measurable.measure(constraints)
                                layout(placeable.width, placeable.height) {
                                    if (isActive) {
                                        placeable.placeRelative(0, 0)
                                    }
                                }
                            },
                    ) {
                        content(tabKey)
                    }
                }
            }
        }
    }
}
