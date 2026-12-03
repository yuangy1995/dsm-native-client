package io.github.qwertyuiop1995.dsmnativeclient.core.media

import android.graphics.SurfaceTexture
import android.media.MediaDataSource
import android.media.MediaPlayer
import android.view.Surface
import android.view.TextureView
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectHorizontalDragGestures
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.outlined.VolumeOff
import androidx.compose.material.icons.automirrored.outlined.VolumeUp
import androidx.compose.material.icons.outlined.Forward10
import androidx.compose.material.icons.outlined.Pause
import androidx.compose.material.icons.outlined.PlayArrow
import androidx.compose.material.icons.outlined.Replay
import androidx.compose.material.icons.outlined.Replay10
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.domain.ApiCapability
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme
import java.io.File
import java.io.FileInputStream
import java.io.IOException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withContext

/** 描述一个受会话与证书保护的 NAS 视频/动态照片流源（绝不把凭据写入 URL）。 */
data class DsmVideoStreamSpec(
    val capability: ApiCapability,
    val preferredVersion: Int,
    val method: String,
    val parameters: Map<String, String>,
    val expectedTotalBytes: Long? = null,
    val preferLocalTempFile: Boolean = false,
)

/**
 * 基于 DsmApiClient 分段 HTTP 206 Range 读取的 MediaDataSource：
 * 凭据仅走 Header，复用证书钉扎与账号租约校验，切账号/退出后立即终止读取。
 */
internal class DsmRangeMediaDataSource(
    private val workspace: ConnectedWorkspace,
    private val spec: DsmVideoStreamSpec,
    private val totalSize: Long,
) : MediaDataSource() {
    private val chunkSize = 256 * 1024
    private val cacheLock = Any()
    private val chunkCache = object : LinkedHashMap<Long, ByteArray>(8, 0.75f, true) {
        override fun removeEldestEntry(eldest: MutableMap.MutableEntry<Long, ByteArray>?): Boolean = size > 8
    }

    @Volatile
    private var closed = false

    override fun getSize(): Long = totalSize

    override fun readAt(position: Long, buffer: ByteArray, offset: Int, size: Int): Int {
        if (closed || position >= totalSize) return -1
        if (size == 0) return 0
        val toRead = minOf(size.toLong(), totalSize - position).toInt()
        var copied = 0
        while (copied < toRead) {
            if (closed) return -1
            val currentPos = position + copied
            val chunkIndex = currentPos / chunkSize
            val chunkOffset = (currentPos % chunkSize).toInt()
            val chunk = loadChunk(chunkIndex)
            val available = chunk.size - chunkOffset
            if (available <= 0) break
            val step = minOf(toRead - copied, available)
            System.arraycopy(chunk, chunkOffset, buffer, offset + copied, step)
            copied += step
        }
        return if (copied == 0) -1 else copied
    }

    private fun loadChunk(chunkIndex: Long): ByteArray {
        synchronized(cacheLock) {
            chunkCache[chunkIndex]?.let { return it }
        }
        val start = chunkIndex * chunkSize
        val end = minOf(start + chunkSize - 1, totalSize - 1)
        val bytes = try {
            runBlocking {
                workspace.api.readBinary(
                    profile = workspace.resolvedProfile,
                    session = workspace.session,
                    capability = spec.capability,
                    preferredVersion = spec.preferredVersion,
                    method = spec.method,
                    parameters = spec.parameters,
                    maximumBytes = chunkSize.toLong() + 1024L,
                    range = start..end,
                )
            }
        } catch (error: Throwable) {
            throw IOException("Range stream read failed", error)
        }
        synchronized(cacheLock) {
            chunkCache[chunkIndex] = bytes
        }
        return bytes
    }

    override fun close() {
        closed = true
        synchronized(cacheLock) { chunkCache.clear() }
    }
}

/**
 * 沉浸式原生安全视频/实况照片播放器：
 * - 纯黑无界画布 + 点击画面淡入/淡出控制浮层（播放 3.5s 后自动隐藏）
 * - 画面中央半透明磨砂大播放钮 + ±10s 快退/快进
 * - 手绘 3dp 极简细轨进度条（支持点按与拖动跳转，绝无突兀粗滑块）
 */
@Composable
fun DsmVideoPlayerView(
    workspace: ConnectedWorkspace,
    spec: DsmVideoStreamSpec,
    modifier: Modifier = Modifier,
    autoPlay: Boolean = true,
    looping: Boolean = false,
    showControls: Boolean = true,
    controlsVisible: Boolean = true,
    onToggleChrome: () -> Unit = {},
    onCompleted: () -> Unit = {},
) {
    var loading by remember(spec) { mutableStateOf(true) }
    var failed by remember(spec) { mutableStateOf(false) }
    var isPlaying by remember(spec) { mutableStateOf(false) }
    var isMuted by remember(spec) { mutableStateOf(false) }
    var durationMs by remember(spec) { mutableIntStateOf(0) }
    var positionMs by remember(spec) { mutableIntStateOf(0) }
    var isScrubbing by remember(spec) { mutableStateOf(false) }
    var aspectRatio by remember(spec) { mutableFloatStateOf(16f / 9f) }
    var playbackKey by remember(spec) { mutableIntStateOf(0) }

    val playerHolder = remember(spec, playbackKey) { arrayOfNulls<MediaPlayer>(1) }
    val surfaceHolder = remember(spec, playbackKey) { arrayOfNulls<Surface>(1) }
    val tempFileHolder = remember(spec, playbackKey) { arrayOfNulls<File>(1) }
    val streamHolder = remember(spec, playbackKey) { arrayOfNulls<FileInputStream>(1) }
    val dataSourceHolder = remember(spec, playbackKey) { arrayOfNulls<DsmRangeMediaDataSource>(1) }

    fun releaseResources() {
        runCatching { playerHolder[0]?.stop() }
        runCatching { playerHolder[0]?.release() }
        playerHolder[0] = null
        runCatching { dataSourceHolder[0]?.close() }
        dataSourceHolder[0] = null
        runCatching { streamHolder[0]?.close() }
        streamHolder[0] = null
        runCatching { tempFileHolder[0]?.delete() }
        tempFileHolder[0] = null
        runCatching { surfaceHolder[0]?.release() }
        surfaceHolder[0] = null
    }

    fun seekBy(deltaMs: Int) {
        val mp = playerHolder[0] ?: return
        if (durationMs <= 0) return
        val target = (positionMs + deltaMs).coerceIn(0, durationMs)
        positionMs = target
        runCatching { mp.seekTo(target) }
    }

    fun togglePlayPause() {
        val mp = playerHolder[0] ?: return
        if (isPlaying) {
            runCatching { mp.pause() }
            isPlaying = false
        } else {
            if (durationMs > 0 && positionMs >= durationMs - 200) {
                runCatching { mp.seekTo(0) }
                positionMs = 0
            }
            runCatching { mp.start() }
            isPlaying = true
        }
    }

    DisposableEffect(spec, playbackKey) {
        onDispose { releaseResources() }
    }

    LaunchedEffect(spec, playbackKey) {
        loading = true
        failed = false
        isPlaying = false
        durationMs = 0
        positionMs = 0
        try {
            val player = MediaPlayer()
            playerHolder[0] = player
            player.isLooping = looping
            player.setOnVideoSizeChangedListener { _, w, h ->
                if (w > 0 && h > 0) aspectRatio = w.toFloat() / h.toFloat()
            }
            player.setOnCompletionListener {
                if (!looping) {
                    isPlaying = false
                    positionMs = durationMs
                    onCompleted()
                }
            }
            player.setOnErrorListener { _, _, _ ->
                loading = false
                failed = true
                isPlaying = false
                true
            }
            player.setOnPreparedListener { mp ->
                loading = false
                durationMs = mp.duration.coerceAtLeast(0)
                if (mp.videoWidth > 0 && mp.videoHeight > 0) {
                    aspectRatio = mp.videoWidth.toFloat() / mp.videoHeight.toFloat()
                }
                surfaceHolder[0]?.let { mp.setSurface(it) }
                if (autoPlay) {
                    mp.start()
                    isPlaying = true
                }
            }

            withContext(Dispatchers.IO) {
                val probedLength = if (spec.preferLocalTempFile) {
                    null
                } else {
                    runCatching {
                        workspace.api.probeBinaryTotalLength(
                            profile = workspace.resolvedProfile,
                            session = workspace.session,
                            capability = spec.capability,
                            preferredVersion = spec.preferredVersion,
                            method = spec.method,
                            parameters = spec.parameters,
                        )
                    }.getOrNull() ?: spec.expectedTotalBytes?.takeIf { it > 0 }
                }
                if (probedLength != null && probedLength > 0 && !spec.preferLocalTempFile) {
                    val source = DsmRangeMediaDataSource(workspace, spec, probedLength)
                    dataSourceHolder[0] = source
                    player.setDataSource(source)
                } else {
                    val temp = File(
                        workspace.cacheDirectories.previews.apply { mkdirs() },
                        "media_${System.nanoTime()}.mp4",
                    )
                    tempFileHolder[0] = temp
                    workspace.api.downloadBinaryToFile(
                        profile = workspace.resolvedProfile,
                        session = workspace.session,
                        capability = spec.capability,
                        preferredVersion = spec.preferredVersion,
                        method = spec.method,
                        parameters = spec.parameters,
                        destination = temp,
                        expectedBytes = null,
                        maximumBytes = 64L * 1024L * 1024L,
                    )
                    val fis = FileInputStream(temp)
                    streamHolder[0] = fis
                    player.setDataSource(fis.fd)
                }
                player.prepareAsync()
            }
        } catch (_: Throwable) {
            loading = false
            failed = true
        }
    }

    LaunchedEffect(isPlaying, isScrubbing, spec, playbackKey) {
        while (isPlaying) {
            if (!isScrubbing) {
                playerHolder[0]?.let { mp ->
                    runCatching { positionMs = mp.currentPosition.coerceAtLeast(0) }
                }
            }
            delay(200)
        }
    }

    BoxWithConstraints(
        modifier = modifier
            .fillMaxSize()
            .background(Color.Black)
            .clickable(
                interactionSource = remember { MutableInteractionSource() },
                indication = null,
                onClick = onToggleChrome,
            ),
        contentAlignment = Alignment.Center,
    ) {
        val safeAspect = aspectRatio.coerceIn(0.35f, 3.0f)
        val containerAspect = if (maxHeight.value > 0f) maxWidth.value / maxHeight.value else 1f
        val videoModifier = if (containerAspect > safeAspect) {
            Modifier
                .fillMaxHeight()
                .aspectRatio(safeAspect)
        } else {
            Modifier
                .fillMaxWidth()
                .aspectRatio(safeAspect)
        }
        AndroidView(
            modifier = videoModifier,
            factory = { ctx ->
                TextureView(ctx).apply {
                    surfaceTextureListener = object : TextureView.SurfaceTextureListener {
                        override fun onSurfaceTextureAvailable(st: SurfaceTexture, width: Int, height: Int) {
                            val surface = Surface(st)
                            surfaceHolder[0] = surface
                            runCatching { playerHolder[0]?.setSurface(surface) }
                        }

                        override fun onSurfaceTextureSizeChanged(st: SurfaceTexture, width: Int, height: Int) = Unit
                        override fun onSurfaceTextureDestroyed(st: SurfaceTexture): Boolean {
                            runCatching { playerHolder[0]?.setSurface(null) }
                            runCatching { surfaceHolder[0]?.release() }
                            surfaceHolder[0] = null
                            return true
                        }

                        override fun onSurfaceTextureUpdated(st: SurfaceTexture) = Unit
                    }
                }
            },
        )

        if (loading) {
            CircularProgressIndicator(
                color = Color.White,
                strokeWidth = 2.5.dp,
                modifier = Modifier.size(36.dp),
            )
        } else if (failed) {
            Column(
                horizontalAlignment = Alignment.CenterHorizontally,
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                Text(
                    text = stringResource(R.string.media_playback_failed),
                    color = Color.White.copy(alpha = 0.9f),
                    style = MaterialTheme.typography.bodyMedium,
                )
                Surface(
                    shape = CircleShape,
                    color = Color.White.copy(alpha = 0.16f),
                    border = BorderStroke(1.dp, Color.White.copy(alpha = 0.25f)),
                ) {
                    IconButton(onClick = { playbackKey++ }) {
                        Icon(
                            imageVector = Icons.Outlined.Replay,
                            contentDescription = stringResource(R.string.action_retry),
                            tint = Color.White,
                        )
                    }
                }
            }
        }

        // 中央沉浸控制簇：快退 10 秒 / 播放暂停大圆钮 / 快进 10 秒
        AnimatedVisibility(
            visible = showControls && controlsVisible && !loading && !failed,
            enter = fadeIn(),
            exit = fadeOut(),
        ) {
            Row(
                horizontalArrangement = Arrangement.spacedBy(28.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Surface(
                    shape = CircleShape,
                    color = Color.Black.copy(alpha = 0.48f),
                    border = BorderStroke(1.dp, Color.White.copy(alpha = 0.18f)),
                ) {
                    IconButton(onClick = { seekBy(-10_000) }, modifier = Modifier.size(48.dp)) {
                        Icon(
                            imageVector = Icons.Outlined.Replay10,
                            contentDescription = stringResource(R.string.media_rewind_10s),
                            tint = Color.White,
                            modifier = Modifier.size(26.dp),
                        )
                    }
                }
                Surface(
                    shape = CircleShape,
                    color = Color.Black.copy(alpha = 0.56f),
                    border = BorderStroke(1.dp, Color.White.copy(alpha = 0.28f)),
                ) {
                    IconButton(onClick = ::togglePlayPause, modifier = Modifier.size(64.dp)) {
                        Icon(
                            imageVector = if (isPlaying) Icons.Outlined.Pause else Icons.Outlined.PlayArrow,
                            contentDescription = stringResource(if (isPlaying) R.string.action_pause else R.string.action_resume),
                            tint = Color.White,
                            modifier = Modifier.size(36.dp),
                        )
                    }
                }
                Surface(
                    shape = CircleShape,
                    color = Color.Black.copy(alpha = 0.48f),
                    border = BorderStroke(1.dp, Color.White.copy(alpha = 0.18f)),
                ) {
                    IconButton(onClick = { seekBy(10_000) }, modifier = Modifier.size(48.dp)) {
                        Icon(
                            imageVector = Icons.Outlined.Forward10,
                            contentDescription = stringResource(R.string.media_forward_10s),
                            tint = Color.White,
                            modifier = Modifier.size(26.dp),
                        )
                    }
                }
            }
        }

        // 底部柔和渐变细轨控制条
        AnimatedVisibility(
            visible = showControls && controlsVisible && !loading && !failed,
            enter = fadeIn(),
            exit = fadeOut(),
            modifier = Modifier
                .align(Alignment.BottomCenter)
                .fillMaxWidth(),
        ) {
            Box(
                modifier = Modifier
                    .fillMaxWidth()
                    .background(
                        Brush.verticalGradient(
                            colors = listOf(Color.Transparent, Color.Black.copy(alpha = 0.82f)),
                        ),
                    )
                    .navigationBarsPadding()
                    .padding(horizontal = 20.dp, vertical = 14.dp),
            ) {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    if (durationMs > 0) {
                        SlimVideoScrubBar(
                            fraction = (positionMs.toFloat() / durationMs.toFloat()).coerceIn(0f, 1f),
                            isScrubbing = isScrubbing,
                            accentColor = LanStashTheme.palette.accent,
                            onScrubStart = { isScrubbing = true },
                            onScrubTo = { frac ->
                                val target = (frac * durationMs).toInt().coerceIn(0, durationMs)
                                positionMs = target
                                runCatching { playerHolder[0]?.seekTo(target) }
                            },
                            onScrubEnd = { isScrubbing = false },
                        )
                    }
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.SpaceBetween,
                    ) {
                        Row(
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(6.dp),
                        ) {
                            IconButton(onClick = ::togglePlayPause, modifier = Modifier.size(36.dp)) {
                                Icon(
                                    imageVector = if (isPlaying) Icons.Outlined.Pause else Icons.Outlined.PlayArrow,
                                    contentDescription = stringResource(if (isPlaying) R.string.action_pause else R.string.action_resume),
                                    tint = Color.White,
                                    modifier = Modifier.size(22.dp),
                                )
                            }
                            Text(
                                text = "${formatDurationMs(positionMs)} / ${formatDurationMs(durationMs)}",
                                color = Color.White.copy(alpha = 0.92f),
                                style = MaterialTheme.typography.labelMedium.copy(fontFamily = FontFamily.Monospace),
                            )
                        }
                        IconButton(
                            onClick = {
                                val nextMuted = !isMuted
                                isMuted = nextMuted
                                val vol = if (nextMuted) 0f else 1f
                                runCatching { playerHolder[0]?.setVolume(vol, vol) }
                            },
                            modifier = Modifier.size(36.dp),
                        ) {
                            Icon(
                                imageVector = if (isMuted) Icons.AutoMirrored.Outlined.VolumeOff else Icons.AutoMirrored.Outlined.VolumeUp,
                                contentDescription = stringResource(R.string.media_toggle_mute),
                                tint = Color.White,
                                modifier = Modifier.size(20.dp),
                            )
                        }
                    }
                }
            }
        }
    }
}

/** 极简 3dp 细轨视频进度条：支持点按与平滑拖动跳转，拖动时圆点优雅放大。 */
@Composable
private fun SlimVideoScrubBar(
    fraction: Float,
    isScrubbing: Boolean,
    accentColor: Color,
    onScrubStart: () -> Unit,
    onScrubTo: (Float) -> Unit,
    onScrubEnd: () -> Unit,
) {
    val thumbRadiusDp = if (isScrubbing) 7.5.dp else 5.dp
    val trackHeightDp = if (isScrubbing) 4.dp else 3.dp
    Box(
        modifier = Modifier
            .fillMaxWidth()
            .height(28.dp)
            .pointerInput(Unit) {
                detectTapGestures { offset ->
                    val frac = (offset.x / size.width.coerceAtLeast(1)).coerceIn(0f, 1f)
                    onScrubTo(frac)
                }
            }
            .pointerInput(Unit) {
                detectHorizontalDragGestures(
                    onDragStart = { offset ->
                        onScrubStart()
                        val frac = (offset.x / size.width.coerceAtLeast(1)).coerceIn(0f, 1f)
                        onScrubTo(frac)
                    },
                    onDragEnd = { onScrubEnd() },
                    onDragCancel = { onScrubEnd() },
                    onHorizontalDrag = { change, _ ->
                        change.consume()
                        val frac = (change.position.x / size.width.coerceAtLeast(1)).coerceIn(0f, 1f)
                        onScrubTo(frac)
                    },
                )
            },
        contentAlignment = Alignment.Center,
    ) {
        Canvas(modifier = Modifier.fillMaxSize()) {
            val trackH = trackHeightDp.toPx()
            val centerY = size.height / 2f
            val corner = CornerRadius(trackH / 2f, trackH / 2f)
            // 背景细轨
            drawRoundRect(
                color = Color.White.copy(alpha = 0.28f),
                topLeft = Offset(0f, centerY - trackH / 2f),
                size = Size(size.width, trackH),
                cornerRadius = corner,
            )
            // 已播放进度
            val playedW = (size.width * fraction.coerceIn(0f, 1f)).coerceIn(0f, size.width)
            if (playedW > 0f) {
                drawRoundRect(
                    color = accentColor,
                    topLeft = Offset(0f, centerY - trackH / 2f),
                    size = Size(playedW, trackH),
                    cornerRadius = corner,
                )
            }
            // 精致白圆点滑块
            val thumbR = thumbRadiusDp.toPx()
            val thumbX = playedW.coerceIn(thumbR, (size.width - thumbR).coerceAtLeast(thumbR))
            drawCircle(
                color = Color.White,
                radius = thumbR,
                center = Offset(thumbX, centerY),
            )
        }
    }
}

internal fun formatDurationMs(millis: Int): String {
    val totalSeconds = (millis / 1000).coerceAtLeast(0)
    val hours = totalSeconds / 3600
    val minutes = (totalSeconds % 3600) / 60
    val seconds = totalSeconds % 60
    return if (hours > 0) {
        "%d:%02d:%02d".format(hours, minutes, seconds)
    } else {
        "%02d:%02d".format(minutes, seconds)
    }
}
