package io.github.qwertyuiop1995.dsmnativeclient.feature.chat.ui

import android.graphics.Bitmap
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.calculateCentroidSize
import androidx.compose.foundation.gestures.calculatePan
import androidx.compose.foundation.gestures.calculateZoom
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.pager.HorizontalPager
import androidx.compose.foundation.pager.rememberPagerState
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.BrokenImage
import androidx.compose.material.icons.outlined.Close
import androidx.compose.material.icons.outlined.Download
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.input.pointer.positionChanged
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import androidx.compose.ui.window.DialogWindowProvider
import androidx.core.view.WindowCompat
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.media.DsmVideoPlayerView
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.data.ChatRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.model.ChatPost
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.ui.decodeSampledBitmap
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

@Composable
internal fun ChatMediaPreviewDialog(
    mediaPosts: List<ChatPost>,
    initialPostId: String,
    workspace: ConnectedWorkspace,
    repository: ChatRepository,
    onDownload: (ChatPost) -> Unit,
    onDismiss: () -> Unit,
) {
    if (mediaPosts.isEmpty()) return
    val initialIndex = remember(mediaPosts, initialPostId) {
        mediaPosts.indexOfFirst { it.postId == initialPostId }.coerceAtLeast(0)
    }
    val pagerState = rememberPagerState(initialPage = initialIndex, pageCount = { mediaPosts.size })
    var chromeVisible by remember { mutableStateOf(true) }
    val currentPost = mediaPosts[pagerState.currentPage.coerceIn(0, mediaPosts.lastIndex)]

    Dialog(
        onDismissRequest = onDismiss,
        properties = DialogProperties(
            usePlatformDefaultWidth = false,
            decorFitsSystemWindows = false,
        ),
    ) {
        val dialogView = LocalView.current
        SideEffect {
            val dialogWindow = (dialogView.parent as? DialogWindowProvider)?.window ?: return@SideEffect
            val controller = WindowCompat.getInsetsController(dialogWindow, dialogView)
            controller.isAppearanceLightStatusBars = false
            controller.isAppearanceLightNavigationBars = false
        }

        Box(
            modifier = Modifier
                .fillMaxSize()
                .background(Color.Black),
        ) {
            HorizontalPager(
                state = pagerState,
                modifier = Modifier.fillMaxSize(),
                key = { idx -> mediaPosts[idx].postId },
            ) { page ->
                val post = mediaPosts[page]
                ChatMediaPreviewPage(
                    post = post,
                    isCurrentPage = page == pagerState.currentPage,
                    chromeVisible = chromeVisible,
                    workspace = workspace,
                    repository = repository,
                    onToggleChrome = { chromeVisible = !chromeVisible },
                )
            }

            AnimatedVisibility(
                visible = chromeVisible,
                enter = fadeIn(),
                exit = fadeOut(),
                modifier = Modifier
                    .align(Alignment.TopCenter)
                    .fillMaxWidth(),
            ) {
                Box(
                    modifier = Modifier
                        .fillMaxWidth()
                        .background(
                            Brush.verticalGradient(
                                colors = listOf(Color.Black.copy(alpha = 0.78f), Color.Transparent),
                            ),
                        )
                        .statusBarsPadding()
                        .padding(horizontal = 8.dp, vertical = 8.dp),
                ) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        IconButton(onClick = onDismiss) {
                            Icon(
                                imageVector = Icons.Outlined.Close,
                                contentDescription = stringResource(R.string.action_close),
                                tint = Color.White,
                            )
                        }
                        Column(modifier = Modifier.weight(1f)) {
                            Text(
                                text = currentPost.fileName.orEmpty(),
                                style = MaterialTheme.typography.titleSmall,
                                color = Color.White,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                            )
                            if (mediaPosts.size > 1) {
                                Text(
                                    text = "${pagerState.currentPage + 1} / ${mediaPosts.size}",
                                    style = MaterialTheme.typography.labelSmall,
                                    color = Color.White.copy(alpha = 0.75f),
                                )
                            }
                        }
                        IconButton(onClick = { onDownload(currentPost) }) {
                            Icon(
                                imageVector = Icons.Outlined.Download,
                                contentDescription = stringResource(R.string.action_download),
                                tint = Color.White,
                            )
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun ChatMediaPreviewPage(
    post: ChatPost,
    isCurrentPage: Boolean,
    chromeVisible: Boolean,
    workspace: ConnectedWorkspace,
    repository: ChatRepository,
    onToggleChrome: () -> Unit,
) {
    if (post.isVideoAttachment) {
        val spec = remember(post.postId, post.fileSizeBytes) {
            repository.videoStreamSpec(post.postId, post.fileSizeBytes)
        }
        Box(
            modifier = Modifier
                .fillMaxSize()
                .background(Color.Black),
            contentAlignment = Alignment.Center,
        ) {
            if (spec != null && isCurrentPage) {
                DsmVideoPlayerView(
                    workspace = workspace,
                    spec = spec,
                    autoPlay = true,
                    controlsVisible = chromeVisible,
                    onToggleChrome = onToggleChrome,
                    modifier = Modifier.fillMaxSize(),
                )
            } else if (spec == null) {
                Text(
                    text = stringResource(R.string.chat_media_preview_failed),
                    style = MaterialTheme.typography.bodyMedium,
                    color = Color.White.copy(alpha = 0.78f),
                )
            }
        }
        return
    }

    var loading by remember(post.postId) { mutableStateOf(true) }
    var failed by remember(post.postId) { mutableStateOf(false) }
    var bitmap by remember(post.postId) { mutableStateOf<Bitmap?>(null) }
    var scale by remember(post.postId) { mutableFloatStateOf(1f) }
    var panOffset by remember(post.postId) { mutableStateOf(Offset.Zero) }

    LaunchedEffect(isCurrentPage) {
        if (!isCurrentPage && scale != 1f) {
            scale = 1f
            panOffset = Offset.Zero
        }
    }

    LaunchedEffect(post.postId) {
        loading = true
        failed = false
        val decoded = withContext(Dispatchers.IO) {
            val fullBytes = runCatching { repository.loadAttachmentBytes(post.postId) }.getOrNull()
            val fullBitmap = fullBytes?.let { decodeSampledBitmap(it, 2048) }
            if (fullBitmap != null) {
                fullBitmap
            } else {
                val thumbBytes = repository.loadAttachmentThumbnail(post.postId, size = "lg")
                thumbBytes?.let { decodeSampledBitmap(it, 1280) }
            }
        }
        bitmap = decoded
        failed = decoded == null
        loading = false
    }

    Box(
        modifier = Modifier
            .fillMaxSize()
            .pointerInput(post.postId) {
                detectTapGestures(
                    onTap = { onToggleChrome() },
                    onDoubleTap = {
                        if (scale > 1.05f) {
                            scale = 1f
                            panOffset = Offset.Zero
                        } else {
                            scale = 2.5f
                        }
                    },
                )
            }
            .pointerInput(post.postId) {
                awaitEachGesture {
                    awaitFirstDown(requireUnconsumed = false)
                    var zoom = 1f
                    var pan = Offset.Zero
                    var pastTouchSlop = false
                    val touchSlop = viewConfiguration.touchSlop
                    do {
                        val event = awaitPointerEvent()
                        val canceled = event.changes.any { it.isConsumed }
                        if (!canceled) {
                            val zoomChange = event.calculateZoom()
                            val panChange = event.calculatePan()
                            val activePointers = event.changes.count { it.pressed }
                            if (!pastTouchSlop) {
                                zoom *= zoomChange
                                pan += panChange
                                val centroidSize = event.calculateCentroidSize(useCurrent = false)
                                val zoomMotion = kotlin.math.abs(1 - zoom) * centroidSize
                                val panMotion = pan.getDistance()
                                if (zoomMotion > touchSlop || (panMotion > touchSlop && (scale > 1.01f || activePointers >= 2))) {
                                    pastTouchSlop = true
                                }
                            }
                            if (pastTouchSlop) {
                                val nextScale = (scale * zoomChange).coerceIn(1f, 5f)
                                if (activePointers >= 2 || nextScale > 1.01f || scale > 1.01f) {
                                    scale = nextScale
                                    panOffset = if (nextScale <= 1.01f) {
                                        Offset.Zero
                                    } else {
                                        val maxX = (size.width * (nextScale - 1f)) / 2f
                                        val maxY = (size.height * (nextScale - 1f)) / 2f
                                        Offset(
                                            x = (panOffset.x + panChange.x).coerceIn(-maxX, maxX),
                                            y = (panOffset.y + panChange.y).coerceIn(-maxY, maxY),
                                        )
                                    }
                                    event.changes.forEach {
                                        if (it.positionChanged()) it.consume()
                                    }
                                }
                            }
                        }
                    } while (!canceled && event.changes.any { it.pressed })
                }
            },
        contentAlignment = Alignment.Center,
    ) {
        when {
            loading -> CircularProgressIndicator(color = Color.White, modifier = Modifier.size(36.dp))
            bitmap != null -> {
                Image(
                    bitmap = bitmap!!.asImageBitmap(),
                    contentDescription = post.fileName,
                    contentScale = ContentScale.Fit,
                    modifier = Modifier
                        .fillMaxSize()
                        .graphicsLayer {
                            scaleX = scale
                            scaleY = scale
                            translationX = panOffset.x
                            translationY = panOffset.y
                        },
                )
            }
            failed -> {
                Column(
                    horizontalAlignment = Alignment.CenterHorizontally,
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    Icon(
                        imageVector = Icons.Outlined.BrokenImage,
                        contentDescription = null,
                        tint = Color.White.copy(alpha = 0.7f),
                        modifier = Modifier.size(40.dp),
                    )
                    Text(
                        text = stringResource(R.string.chat_media_preview_failed),
                        style = MaterialTheme.typography.bodyMedium,
                        color = Color.White.copy(alpha = 0.78f),
                    )
                }
            }
        }
    }
}
