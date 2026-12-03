package io.github.qwertyuiop1995.dsmnativeclient.core.designsystem

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.core.Spring
import androidx.compose.animation.core.spring
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.scaleIn
import androidx.compose.animation.scaleOut
import androidx.compose.animation.slideInVertically
import androidx.compose.animation.slideOutVertically
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Check
import androidx.compose.material.icons.outlined.ErrorOutline
import androidx.compose.material.icons.outlined.Info
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.compositionLocalOf
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme
import java.util.concurrent.atomic.AtomicLong
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

enum class LanStashToastStyle {
    SUCCESS,
    ERROR,
    INFO,
}

data class LanStashToastEvent(
    val id: Long,
    val message: String,
    val style: LanStashToastStyle = LanStashToastStyle.SUCCESS,
    val durationMillis: Long = DEFAULT_DURATION_MS,
) {
    companion object {
        const val DEFAULT_DURATION_MS: Long = 2_200L
        const val ERROR_DURATION_MS: Long = 3_400L
    }
}

/**
 * 全局悬浮 Toast 控制器：
 * - 每次触发分配递增事件 ID，连续弹出相同文案（如多次“操作已完成”）也会重新计时并流畅展示；
 * - 悬浮在顶栏之上，绝不挤压正文列表，超时自动优雅淡出，点击可立即收起。
 */
class AppToastController {
    private val idGenerator = AtomicLong(0L)
    private val _current = MutableStateFlow<LanStashToastEvent?>(null)
    val current: StateFlow<LanStashToastEvent?> = _current.asStateFlow()

    fun show(
        message: String,
        isError: Boolean = false,
        durationMillis: Long = if (isError) LanStashToastEvent.ERROR_DURATION_MS else LanStashToastEvent.DEFAULT_DURATION_MS,
    ) {
        val text = message.trim()
        if (text.isEmpty()) return
        val style = if (isError) LanStashToastStyle.ERROR else LanStashToastStyle.SUCCESS
        _current.value = LanStashToastEvent(
            id = idGenerator.incrementAndGet(),
            message = text,
            style = style,
            durationMillis = durationMillis,
        )
    }

    fun showSuccess(message: String) = show(message = message, isError = false)

    fun showError(message: String) = show(message = message, isError = true)

    fun showInfo(message: String) {
        val text = message.trim()
        if (text.isEmpty()) return
        _current.value = LanStashToastEvent(
            id = idGenerator.incrementAndGet(),
            message = text,
            style = LanStashToastStyle.INFO,
            durationMillis = LanStashToastEvent.DEFAULT_DURATION_MS,
        )
    }

    fun dismiss(expectedId: Long? = null) {
        val active = _current.value ?: return
        if (expectedId == null || active.id == expectedId) {
            _current.value = null
        }
    }
}

val LocalToastController = compositionLocalOf { AppToastController() }

/**
 * 将页面内局部状态反馈桥接到全局悬浮 Toast，并在触发后立即清空局部状态，避免重复触发或残留占位。
 */
@Composable
fun ToastFeedbackBridge(
    message: String?,
    isError: Boolean = false,
    onConsumed: () -> Unit,
) {
    val toast = LocalToastController.current
    LaunchedEffect(message, isError) {
        if (!message.isNullOrBlank()) {
            toast.show(message = message, isError = isError)
            onConsumed()
        }
    }
}

@Composable
fun LanStashToastOverlay(
    controller: AppToastController,
    modifier: Modifier = Modifier,
) {
    val event by controller.current.collectAsState()

    LaunchedEffect(event?.id) {
        val active = event ?: return@LaunchedEffect
        delay(active.durationMillis)
        controller.dismiss(expectedId = active.id)
    }

    Box(
        modifier = modifier
            .statusBarsPadding()
            .padding(top = 12.dp, start = 20.dp, end = 20.dp),
        contentAlignment = Alignment.TopCenter,
    ) {
        AnimatedVisibility(
            visible = event != null,
            enter = slideInVertically(
                animationSpec = spring(
                    dampingRatio = Spring.DampingRatioMediumBouncy,
                    stiffness = Spring.StiffnessMediumLow,
                ),
                initialOffsetY = { -it - 24 },
            ) + fadeIn() + scaleIn(initialScale = 0.92f),
            exit = slideOutVertically(targetOffsetY = { -it - 16 }) + fadeOut() + scaleOut(targetScale = 0.94f),
        ) {
            event?.let { active ->
                LanStashToastPill(
                    message = active.message,
                    style = active.style,
                    onClick = { controller.dismiss(expectedId = active.id) },
                )
            }
        }
    }
}

@Composable
fun LanStashToastPill(
    message: String,
    style: LanStashToastStyle,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val palette = LanStashTheme.palette
    val (icon, tint) = when (style) {
        LanStashToastStyle.SUCCESS -> Icons.Outlined.Check to Color(0xFF1E8E4E)
        LanStashToastStyle.ERROR -> Icons.Outlined.ErrorOutline to MaterialTheme.colorScheme.error
        LanStashToastStyle.INFO -> Icons.Outlined.Info to palette.accent
    }
    Surface(
        modifier = modifier
            .widthIn(min = 120.dp, max = 340.dp)
            .clip(RoundedCornerShape(24.dp))
            .clickable(onClick = onClick),
        shape = RoundedCornerShape(24.dp),
        color = palette.surface.copy(alpha = 0.96f),
        shadowElevation = 10.dp,
        tonalElevation = 4.dp,
        border = BorderStroke(
            width = 1.dp,
            color = if (style == LanStashToastStyle.ERROR) {
                MaterialTheme.colorScheme.error.copy(alpha = 0.28f)
            } else {
                palette.edge
            },
        ),
    ) {
        Row(
            modifier = Modifier.padding(start = 10.dp, end = 16.dp, top = 9.dp, bottom = 9.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Surface(
                shape = CircleShape,
                color = tint.copy(alpha = 0.14f),
                modifier = Modifier.size(26.dp),
            ) {
                Box(contentAlignment = Alignment.Center) {
                    Icon(
                        imageVector = icon,
                        contentDescription = null,
                        tint = tint,
                        modifier = Modifier.size(16.dp),
                    )
                }
            }
            Text(
                text = message,
                style = MaterialTheme.typography.bodyMedium.copy(fontWeight = FontWeight.Medium),
                color = MaterialTheme.colorScheme.onSurface,
                maxLines = 2,
                overflow = TextOverflow.Ellipsis,
            )
        }
    }
}
