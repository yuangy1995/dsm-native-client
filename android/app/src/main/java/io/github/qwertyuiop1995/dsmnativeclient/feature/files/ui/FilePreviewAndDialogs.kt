package io.github.qwertyuiop1995.dsmnativeclient.feature.files.ui

import android.app.Activity
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.ContextWrapper
import android.widget.Toast
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Color as AndroidColor
import android.graphics.Matrix
import android.graphics.pdf.PdfRenderer
import android.media.ExifInterface
import android.os.ParcelFileDescriptor
import java.io.ByteArrayInputStream
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.calculatePan
import androidx.compose.foundation.gestures.calculateZoom
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.gestures.detectTransformGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.displayCutoutPadding
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.pager.HorizontalPager
import androidx.compose.foundation.pager.rememberPagerState
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.ChevronLeft
import androidx.compose.material.icons.outlined.ChevronRight
import androidx.compose.material.icons.outlined.Close
import androidx.compose.material.icons.outlined.ContentCopy
import androidx.compose.material.icons.outlined.Description
import androidx.compose.material.icons.outlined.Download
import androidx.compose.material.icons.outlined.Folder
import androidx.compose.material.icons.outlined.Save
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import androidx.compose.ui.window.DialogWindowProvider
import androidx.core.view.WindowCompat
import com.google.zxing.BarcodeFormat
import com.google.zxing.qrcode.QRCodeWriter
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.AppToastController
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashCard
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashToastOverlay
import io.github.qwertyuiop1995.dsmnativeclient.core.media.DsmVideoPlayerView
import io.github.qwertyuiop1995.dsmnativeclient.core.media.DsmVideoStreamSpec
import io.github.qwertyuiop1995.dsmnativeclient.core.model.MutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.data.FileStationRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.model.FileItem
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.model.FilePermissionSummary
import io.github.qwertyuiop1995.dsmnativeclient.network.encodeParameter
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme
import java.io.File
import java.text.NumberFormat
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

@Composable
fun FilePreviewDialog(
    item: FileItem,
    workspace: ConnectedWorkspace,
    repository: FileStationRepository,
    cacheDir: File,
    onSaved: (FileItem) -> Unit,
    onDismiss: () -> Unit,
    siblingItems: List<FileItem> = listOf(item),
    onDownload: ((FileItem) -> Unit)? = null,
) {
    if (item.isImage || item.isVideo) {
        val mediaItems = remember(siblingItems, item.path) {
            val filtered = siblingItems.filter { !it.isDir && (it.isImage || it.isVideo) }
            if (filtered.any { it.path == item.path }) filtered else listOf(item)
        }
        val initialIndex = remember(mediaItems, item.path) {
            mediaItems.indexOfFirst { it.path == item.path }.coerceAtLeast(0)
        }
        FileMediaGalleryDialog(
            items = mediaItems,
            initialIndex = initialIndex,
            workspace = workspace,
            repository = repository,
            onDownload = onDownload,
            onDismiss = onDismiss,
        )
        return
    }

    val scope = rememberCoroutineScope()
    var loading by remember { mutableStateOf(true) }
    var errorMessage by remember { mutableStateOf<String?>(null) }
    var bitmap by remember { mutableStateOf<Bitmap?>(null) }
    var pdfFile by remember { mutableStateOf<File?>(null) }
    var pdfPageIndex by remember { mutableIntStateOf(0) }
    var pdfPageCount by remember { mutableIntStateOf(0) }
    var textContent by remember { mutableStateOf<String?>(null) }
    var saving by remember { mutableStateOf(false) }
    var scale by remember { mutableFloatStateOf(1f) }

    DisposableEffect(item.path) {
        onDispose { pdfFile?.delete() }
    }

    suspend fun renderPdfPage(file: File, index: Int): Pair<Bitmap?, Int> = withContext(Dispatchers.IO) {
        ParcelFileDescriptor.open(file, ParcelFileDescriptor.MODE_READ_ONLY).use { pfd ->
            PdfRenderer(pfd).use { renderer ->
                val count = renderer.pageCount
                if (count <= 0) return@withContext null to 0
                val safeIndex = index.coerceIn(0, count - 1)
                renderer.openPage(safeIndex).use { page ->
                    val out = Bitmap.createBitmap(page.width * 2, page.height * 2, Bitmap.Config.ARGB_8888)
                    out.eraseColor(AndroidColor.WHITE)
                    page.render(out, null, null, PdfRenderer.Page.RENDER_MODE_FOR_DISPLAY)
                    out to count
                }
            }
        }
    }

    LaunchedEffect(item.path) {
        loading = true
        errorMessage = null
        try {
            val bytes = repository.readPreviewBytes(item.path)
            when {
                item.isPdf -> {
                    val temp = withContext(Dispatchers.IO) {
                        File(cacheDir.apply { mkdirs() }, "preview_${System.nanoTime()}.pdf").apply {
                            writeBytes(bytes)
                        }
                    }
                    pdfFile = temp
                    pdfPageIndex = 0
                    val (rendered, count) = renderPdfPage(temp, 0)
                    bitmap = rendered
                    pdfPageCount = count
                }
                item.isText -> {
                    textContent = bytes.toString(Charsets.UTF_8)
                }
                else -> errorMessage = null
            }
        } catch (error: Throwable) {
            errorMessage = error.message
        } finally {
            loading = false
        }
    }

    LaunchedEffect(pdfFile, pdfPageIndex) {
        val file = pdfFile ?: return@LaunchedEffect
        if (pdfPageCount > 1) {
            val (rendered, _) = renderPdfPage(file, pdfPageIndex)
            bitmap = rendered
        }
    }

    val dialogToast = remember { AppToastController() }
    val textSavedLabel = stringResource(R.string.files_text_saved)
    val operationNotCompletedLabel = stringResource(R.string.operation_not_completed)

    Dialog(
        onDismissRequest = onDismiss,
        properties = DialogProperties(
            usePlatformDefaultWidth = false,
            decorFitsSystemWindows = false,
        ),
    ) {
        Surface(
            modifier = Modifier.fillMaxSize(),
            color = LanStashTheme.palette.previewCanvas,
        ) {
            Box(modifier = Modifier.fillMaxSize()) {
                Column(modifier = Modifier.fillMaxSize().navigationBarsPadding()) {
                    Surface(color = LanStashTheme.palette.surface) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .statusBarsPadding()
                                .padding(horizontal = 12.dp, vertical = 10.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.SpaceBetween,
                        ) {
                            IconButton(onClick = onDismiss) {
                                Icon(Icons.Outlined.Close, contentDescription = stringResource(R.string.action_close))
                            }
                            Text(
                                text = item.name,
                                style = MaterialTheme.typography.titleMedium,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                                modifier = Modifier.weight(1f),
                            )
                            if (onDownload != null) {
                                IconButton(onClick = { onDownload(item) }) {
                                    Icon(Icons.Outlined.Download, contentDescription = stringResource(R.string.action_download))
                                }
                            }
                            if (item.isText && textContent != null) {
                                IconButton(
                                    enabled = !saving,
                                    onClick = {
                                        scope.launch {
                                            saving = true
                                            val result = repository.saveTextFile(item, textContent.orEmpty())
                                            saving = false
                                            when (result) {
                                                is MutationResult.ConfirmedSuccess -> {
                                                    onSaved(result.value)
                                                    dialogToast.showSuccess(textSavedLabel)
                                                }
                                                else -> dialogToast.showError(operationNotCompletedLabel)
                                            }
                                        }
                                    },
                                ) {
                                    Icon(Icons.Outlined.Save, contentDescription = stringResource(R.string.action_save))
                                }
                            }
                        }
                    }
                    Box(modifier = Modifier.weight(1f).fillMaxWidth(), contentAlignment = Alignment.Center) {
                    when {
                        loading -> CircularProgressIndicator(color = LanStashTheme.palette.accent)
                        errorMessage != null -> Text(
                            text = stringResource(R.string.files_preview_failed),
                            color = MaterialTheme.colorScheme.error,
                        )
                        bitmap != null -> Image(
                            bitmap = bitmap!!.asImageBitmap(),
                            contentDescription = item.name,
                            modifier = Modifier
                                .fillMaxSize()
                                .pointerInput(Unit) {
                                    detectTransformGestures { _, _, zoom, _ ->
                                        scale = (scale * zoom).coerceIn(1f, 5f)
                                    }
                                }
                                .graphicsLayer(scaleX = scale, scaleY = scale),
                        )
                        textContent != null -> OutlinedTextField(
                            value = textContent.orEmpty(),
                            onValueChange = { textContent = it },
                            modifier = Modifier
                                .fillMaxSize()
                                .padding(16.dp)
                                .verticalScroll(rememberScrollState()),
                            shape = RoundedCornerShape(12.dp),
                        )
                        else -> Text(
                            text = stringResource(R.string.files_preview_unsupported),
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                }
                if (pdfPageCount > 1) {
                    Surface(color = LanStashTheme.palette.surface) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(horizontal = 16.dp, vertical = 8.dp),
                            horizontalArrangement = Arrangement.Center,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            IconButton(enabled = pdfPageIndex > 0, onClick = { pdfPageIndex-- }) {
                                Icon(Icons.Outlined.ChevronLeft, contentDescription = stringResource(R.string.action_previous))
                            }
                            Text(
                                text = "${pdfPageIndex + 1} / $pdfPageCount",
                                style = MaterialTheme.typography.labelLarge,
                                modifier = Modifier.padding(horizontal = 12.dp),
                            )
                            IconButton(enabled = pdfPageIndex < pdfPageCount - 1, onClick = { pdfPageIndex++ }) {
                                Icon(Icons.Outlined.ChevronRight, contentDescription = stringResource(R.string.action_next))
                            }
                        }
                    }
                }
                }
                LanStashToastOverlay(
                    controller = dialogToast,
                    modifier = Modifier.align(Alignment.TopCenter),
                )
            }
        }
    }
}

/**
 * 文件夹内图片与视频全屏滑动图库：
 * - 支持左右滑动切换当前目录内的其他图片与视频（兼容 HEIC/JPG/PNG/MP4 等）
 * - 支持双指缩放与双击放大，未放大时单指滑动完全交给 HorizontalPager
 */
@Composable
private fun FileMediaGalleryDialog(
    items: List<FileItem>,
    initialIndex: Int,
    workspace: ConnectedWorkspace,
    repository: FileStationRepository,
    onDownload: ((FileItem) -> Unit)?,
    onDismiss: () -> Unit,
) {
    val view = LocalView.current
    val isDarkTheme = LanStashTheme.palette.isDark
    val pagerState = rememberPagerState(
        initialPage = initialIndex.coerceIn(0, items.lastIndex),
        pageCount = { items.size },
    )
    val currentItem = items[pagerState.currentPage.coerceIn(0, items.lastIndex)]
    var chromeVisible by remember { mutableStateOf(true) }
    var isLandscapeVideo by remember { mutableStateOf(false) }

    DisposableEffect(Unit) {
        var ctx = view.context
        while (ctx is ContextWrapper && ctx !is Activity) ctx = ctx.baseContext
        val window = (ctx as? Activity)?.window
        val controller = window?.let { WindowCompat.getInsetsController(it, view) }
        controller?.isAppearanceLightStatusBars = false
        controller?.isAppearanceLightNavigationBars = false
        onDispose {
            controller?.isAppearanceLightStatusBars = !isDarkTheme
            controller?.isAppearanceLightNavigationBars = !isDarkTheme
        }
    }

    LaunchedEffect(currentItem.path, chromeVisible, currentItem.isVideo) {
        if (currentItem.isVideo && chromeVisible) {
            delay(3500)
            chromeVisible = false
        }
    }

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
                userScrollEnabled = !isLandscapeVideo,
                key = { idx -> items[idx].path },
            ) { page ->
                val pageItem = items[page]
                FileMediaGalleryPage(
                    item = pageItem,
                    isCurrentPage = page == pagerState.currentPage,
                    chromeVisible = chromeVisible,
                    workspace = workspace,
                    repository = repository,
                    onToggleChrome = { chromeVisible = !chromeVisible },
                    onLandscapeChanged = { landscape -> isLandscapeVideo = landscape },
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
                        .then(if (isLandscapeVideo) Modifier.displayCutoutPadding() else Modifier)
                        .padding(horizontal = 8.dp, vertical = 8.dp),
                ) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        IconButton(onClick = onDismiss) {
                            Icon(Icons.Outlined.Close, contentDescription = stringResource(R.string.action_close), tint = Color.White)
                        }
                        Column(modifier = Modifier.weight(1f)) {
                            Text(
                                text = currentItem.name,
                                style = MaterialTheme.typography.titleSmall,
                                color = Color.White,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                            )
                            if (!isLandscapeVideo) {
                                Text(
                                    text = "${pagerState.currentPage + 1} / ${items.size}",
                                    style = MaterialTheme.typography.labelSmall,
                                    color = Color.White.copy(alpha = 0.75f),
                                )
                            }
                        }
                        if (onDownload != null && !isLandscapeVideo) {
                            IconButton(onClick = { onDownload(currentItem) }) {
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
}

@Composable
private fun FileMediaGalleryPage(
    item: FileItem,
    isCurrentPage: Boolean,
    chromeVisible: Boolean,
    workspace: ConnectedWorkspace,
    repository: FileStationRepository,
    onToggleChrome: () -> Unit,
    onLandscapeChanged: (Boolean) -> Unit,
) {
    var loading by remember(item.path) { mutableStateOf(!item.isVideo) }
    var failed by remember(item.path) { mutableStateOf(false) }
    var bitmap by remember(item.path) { mutableStateOf<Bitmap?>(null) }
    var scale by remember(item.path) { mutableFloatStateOf(1f) }
    var panOffset by remember(item.path) { mutableStateOf(Offset.Zero) }

    val videoSpec = remember(item.path) {
        if (!item.isVideo) return@remember null
        val cap = workspace.capability("SYNO.FileStation.Download") ?: return@remember null
        DsmVideoStreamSpec(
            capability = cap,
            preferredVersion = 2,
            method = "download",
            parameters = mapOf(
                "path" to Json.encodeToString(listOf(item.path)),
                "mode" to cap.encodeParameter("open"),
            ),
            expectedTotalBytes = item.size.takeIf { it > 0 },
        )
    }

    LaunchedEffect(item.path, isCurrentPage) {
        if (!isCurrentPage) {
            scale = 1f
            panOffset = Offset.Zero
            return@LaunchedEffect
        }
        if (item.isVideo || bitmap != null) return@LaunchedEffect
        loading = true
        failed = false
        val decoded = runCatching {
            val bytes = repository.readPreviewBytes(item.path, maxBytes = 24L * 1024L * 1024L)
            withContext(Dispatchers.Default) {
                decodeSampledBitmap(bytes, maxDimension = 2560)
            }
        }.getOrNull()
        bitmap = decoded
        failed = decoded == null
        loading = false
    }

    Box(
        modifier = Modifier
            .fillMaxSize()
            .background(Color.Black),
        contentAlignment = Alignment.Center,
    ) {
        when {
            item.isVideo && isCurrentPage && videoSpec != null -> {
                DsmVideoPlayerView(
                    workspace = workspace,
                    spec = videoSpec,
                    modifier = Modifier.fillMaxSize(),
                    autoPlay = true,
                    showControls = true,
                    controlsVisible = chromeVisible,
                    onToggleChrome = onToggleChrome,
                    qualityOptions = emptyList(),
                    allowFullscreenToggle = true,
                    onLandscapeChanged = onLandscapeChanged,
                )
            }
            loading -> CircularProgressIndicator(color = Color.White, strokeWidth = 2.5.dp)
            failed -> Text(
                text = stringResource(R.string.files_preview_failed),
                color = Color.White.copy(alpha = 0.8f),
                style = MaterialTheme.typography.bodyMedium,
            )
            bitmap != null -> Image(
                bitmap = bitmap!!.asImageBitmap(),
                contentDescription = item.name,
                contentScale = ContentScale.Fit,
                modifier = Modifier
                    .fillMaxSize()
                    .pointerInput(item.path) {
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
                    .pointerInput(item.path) {
                        awaitEachGesture {
                            awaitFirstDown(requireUnconsumed = false)
                            do {
                                val event = awaitPointerEvent()
                                val zoomChange = event.calculateZoom()
                                val panChange = event.calculatePan()
                                if (event.changes.size >= 2 || scale > 1.01f) {
                                    val nextScale = (scale * zoomChange).coerceIn(1f, 5f)
                                    scale = nextScale
                                    if (nextScale > 1.01f) {
                                        panOffset += panChange
                                        event.changes.forEach { it.consume() }
                                    } else {
                                        panOffset = Offset.Zero
                                        if (event.changes.size >= 2) {
                                            event.changes.forEach { it.consume() }
                                        }
                                    }
                                }
                            } while (event.changes.any { it.pressed })
                        }
                    }
                    .graphicsLayer(
                        scaleX = scale,
                        scaleY = scale,
                        translationX = panOffset.x,
                        translationY = panOffset.y,
                    ),
            )
        }
    }
}

internal fun decodeSampledBitmap(bytes: ByteArray, maxDimension: Int): Bitmap? {
    val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
    BitmapFactory.decodeByteArray(bytes, 0, bytes.size, bounds)
    val decoded = if (bounds.outWidth <= 0 || bounds.outHeight <= 0) {
        BitmapFactory.decodeByteArray(bytes, 0, bytes.size)
    } else {
        var sampleSize = 1
        var width = bounds.outWidth
        var height = bounds.outHeight
        while (width > maxDimension || height > maxDimension) {
            width /= 2
            height /= 2
            sampleSize *= 2
        }
        val decodeOptions = BitmapFactory.Options().apply { inSampleSize = sampleSize }
        BitmapFactory.decodeByteArray(bytes, 0, bytes.size, decodeOptions)
    } ?: return null
    val orientation = runCatching {
        ExifInterface(ByteArrayInputStream(bytes)).getAttributeInt(
            ExifInterface.TAG_ORIENTATION,
            ExifInterface.ORIENTATION_NORMAL,
        )
    }.getOrDefault(ExifInterface.ORIENTATION_NORMAL)
    val matrix = Matrix().apply {
        when (orientation) {
            ExifInterface.ORIENTATION_ROTATE_90 -> postRotate(90f)
            ExifInterface.ORIENTATION_ROTATE_180 -> postRotate(180f)
            ExifInterface.ORIENTATION_ROTATE_270 -> postRotate(270f)
            ExifInterface.ORIENTATION_FLIP_HORIZONTAL -> postScale(-1f, 1f)
            ExifInterface.ORIENTATION_FLIP_VERTICAL -> postScale(1f, -1f)
            ExifInterface.ORIENTATION_TRANSPOSE -> {
                postRotate(90f)
                postScale(-1f, 1f)
            }
            ExifInterface.ORIENTATION_TRANSVERSE -> {
                postRotate(270f)
                postScale(-1f, 1f)
            }
            else -> return decoded
        }
    }
    return runCatching {
        val rotated = Bitmap.createBitmap(decoded, 0, 0, decoded.width, decoded.height, matrix, true)
        if (rotated !== decoded) decoded.recycle()
        rotated
    }.getOrDefault(decoded)
}

@Composable
fun FileDetailsDialog(
    item: FileItem,
    repository: FileStationRepository,
    onDismiss: () -> Unit,
) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val copiedToast = stringResource(R.string.action_copied)
    var detailedItem by remember(item.path) { mutableStateOf(item) }
    var dirStats by remember(item.path) { mutableStateOf<Triple<Int, Int, Long>?>(null) }
    var dirSizeLoading by remember(item.path) { mutableStateOf(item.isDir) }
    var dirSizeFailed by remember(item.path) { mutableStateOf(false) }
    var permissionSummary by remember(item.path) { mutableStateOf<FilePermissionSummary?>(null) }
    var md5Hash by remember(item.path) { mutableStateOf<String?>(null) }
    var md5Loading by remember(item.path) { mutableStateOf(false) }

    val timeFmt = remember { SimpleDateFormat("yyyy-MM-dd HH:mm:ss", Locale.getDefault()) }
    val numberFmt = remember { NumberFormat.getIntegerInstance() }

    fun copyToClipboard(label: String, value: String) {
        val clipboard = context.getSystemService(Context.CLIPBOARD_SERVICE) as? ClipboardManager
        clipboard?.setPrimaryClip(ClipData.newPlainText(label, value))
        Toast.makeText(context, copiedToast, Toast.LENGTH_SHORT).show()
    }

    // 打开弹窗后自动并行获取完整元信息、文件夹大小、权限摘要，以及小文件校验值，无需手动点击计算。
    LaunchedEffect(item.path) {
        val infoJob = launch {
            val fetched = runCatching { repository.getInfo(listOf(item.path)).firstOrNull() }.getOrNull()
            if (fetched != null) {
                detailedItem = fetched
                val real = fetched.realPath?.takeIf(String::isNotBlank)
                if (real != null) {
                    permissionSummary = runCatching { repository.getPermissions(real) }.getOrNull()
                }
            }
        }
        if (item.isDir) {
            launch {
                dirSizeLoading = true
                dirSizeFailed = false
                val stats = runCatching { repository.calculateDirSize(listOf(item.path)) }.getOrNull()
                if (stats != null) {
                    dirStats = stats
                } else {
                    dirSizeFailed = true
                }
                dirSizeLoading = false
            }
        } else if (item.size in 1L..(32L * 1024L * 1024L)) {
            launch {
                md5Loading = true
                md5Hash = runCatching { repository.calculateMd5(item.path) }.getOrNull()
                md5Loading = false
            }
        }
        infoJob.join()
    }

    val typeText = when {
        detailedItem.isDir -> stringResource(R.string.files_type_folder)
        detailedItem.isImage -> stringResource(R.string.files_type_image_fmt, detailedItem.extension.uppercase().ifBlank { "IMG" })
        detailedItem.isVideo -> stringResource(R.string.files_type_video_fmt, detailedItem.extension.uppercase().ifBlank { "VIDEO" })
        detailedItem.isArchive -> stringResource(R.string.files_type_archive_fmt, detailedItem.extension.uppercase())
        detailedItem.extension.isNotBlank() -> detailedItem.extension.uppercase()
        else -> stringResource(R.string.files_type_file)
    }

    val permissionSummaryText = buildString {
        val caps = buildList {
            if (detailedItem.canRead == true) add(stringResource(R.string.files_perm_read))
            if (detailedItem.canWrite == true) add(stringResource(R.string.files_perm_write))
            if (detailedItem.canDelete == true) add(stringResource(R.string.files_perm_delete))
        }
        if (caps.isNotEmpty()) append(caps.joinToString(" / "))
        detailedItem.posixMode?.let { mode ->
            if (isNotEmpty()) append(" · ")
            append(stringResource(R.string.files_detail_mode_fmt, mode.toString().padStart(3, '0')))
        }
        permissionSummary?.let { summary ->
            if (summary.rules.isNotEmpty()) {
                if (isNotEmpty()) append(" · ")
                append(stringResource(R.string.files_detail_perm_rules_fmt, summary.rules.size))
            }
        }
    }

    AlertDialog(
        onDismissRequest = onDismiss,
        shape = RoundedCornerShape(20.dp),
        containerColor = LanStashTheme.palette.surface,
        title = {
            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                Icon(
                    imageVector = if (detailedItem.isDir) Icons.Outlined.Folder else Icons.Outlined.Description,
                    contentDescription = null,
                    tint = if (detailedItem.isDir) LanStashTheme.palette.folderIcon else LanStashTheme.palette.accent,
                    modifier = Modifier.size(24.dp),
                )
                Column(modifier = Modifier.weight(1f)) {
                    Text(
                        text = detailedItem.name,
                        style = MaterialTheme.typography.titleMedium,
                        maxLines = 2,
                        overflow = TextOverflow.Ellipsis,
                    )
                    Text(
                        text = typeText,
                        style = MaterialTheme.typography.labelSmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
            }
        },
        text = {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                // 大小（文件夹自动计算，文件显示格式化大小与精确字节数）
                if (detailedItem.isDir) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Text(
                            text = stringResource(R.string.files_detail_size),
                            style = MaterialTheme.typography.labelMedium,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                        when {
                            dirSizeLoading -> {
                                Row(
                                    verticalAlignment = Alignment.CenterVertically,
                                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                                ) {
                                    CircularProgressIndicator(modifier = Modifier.size(14.dp), strokeWidth = 2.dp)
                                    Text(
                                        text = stringResource(R.string.files_calculating_size),
                                        style = MaterialTheme.typography.bodySmall,
                                        color = LanStashTheme.palette.accent,
                                    )
                                }
                            }
                            dirStats != null -> {
                                val (dirs, files, total) = dirStats!!
                                Column(horizontalAlignment = Alignment.End) {
                                    Text(
                                        text = formatByteSize(total),
                                        style = MaterialTheme.typography.bodyMedium,
                                        color = LanStashTheme.palette.accent,
                                    )
                                    Text(
                                        text = stringResource(R.string.files_dir_contains_summary, files, dirs),
                                        style = MaterialTheme.typography.labelSmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    )
                                }
                            }
                            dirSizeFailed -> {
                                TextButton(
                                    onClick = {
                                        scope.launch {
                                            dirSizeLoading = true
                                            dirSizeFailed = false
                                            val stats = runCatching { repository.calculateDirSize(listOf(item.path)) }.getOrNull()
                                            if (stats != null) dirStats = stats else dirSizeFailed = true
                                            dirSizeLoading = false
                                        }
                                    },
                                ) {
                                    Text(stringResource(R.string.action_retry))
                                }
                            }
                        }
                    }
                } else {
                    FileDetailRow(
                        label = stringResource(R.string.files_detail_size),
                        value = "${formatByteSize(detailedItem.size)} (${numberFmt.format(detailedItem.size)} B)",
                    )
                }

                HorizontalDivider(color = LanStashTheme.palette.separator)

                FileDetailRow(
                    label = stringResource(R.string.files_detail_path),
                    value = detailedItem.path,
                    onCopy = { copyToClipboard(detailedItem.name, detailedItem.path) },
                )
                detailedItem.realPath?.takeIf { it.isNotBlank() && it != detailedItem.path }?.let { real ->
                    FileDetailRow(
                        label = stringResource(R.string.files_detail_real_path),
                        value = real,
                    )
                }

                HorizontalDivider(color = LanStashTheme.palette.separator)

                detailedItem.modifiedEpochSeconds?.takeIf { it > 0L }?.let { sec ->
                    FileDetailRow(
                        label = stringResource(R.string.files_detail_modified),
                        value = timeFmt.format(Date(sec * 1000L)),
                    )
                }
                detailedItem.createdEpochSeconds?.takeIf { it > 0L }?.let { sec ->
                    FileDetailRow(
                        label = stringResource(R.string.files_detail_created),
                        value = timeFmt.format(Date(sec * 1000L)),
                    )
                }
                detailedItem.accessedEpochSeconds?.takeIf { it > 0L }?.let { sec ->
                    FileDetailRow(
                        label = stringResource(R.string.files_detail_accessed),
                        value = timeFmt.format(Date(sec * 1000L)),
                    )
                }

                val ownerDisplay = buildString {
                    detailedItem.ownerUser?.takeIf(String::isNotBlank)?.let { append(it) }
                    detailedItem.ownerGroup?.takeIf(String::isNotBlank)?.let { grp ->
                        if (isNotEmpty()) append(" ($grp)") else append(grp)
                    }
                }
                if (ownerDisplay.isNotBlank()) {
                    FileDetailRow(
                        label = stringResource(R.string.files_detail_owner),
                        value = ownerDisplay,
                    )
                }
                if (permissionSummaryText.isNotBlank()) {
                    FileDetailRow(
                        label = stringResource(R.string.files_detail_permissions),
                        value = permissionSummaryText,
                    )
                }

                if (!detailedItem.isDir) {
                    HorizontalDivider(color = LanStashTheme.palette.separator)
                    when {
                        md5Hash != null -> {
                            FileDetailRow(
                                label = stringResource(R.string.files_detail_checksum),
                                value = md5Hash!!,
                                onCopy = { copyToClipboard("MD5", md5Hash!!) },
                            )
                        }
                        md5Loading -> {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Text(
                                    text = stringResource(R.string.files_detail_checksum),
                                    style = MaterialTheme.typography.labelMedium,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                                Row(
                                    verticalAlignment = Alignment.CenterVertically,
                                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                                ) {
                                    CircularProgressIndicator(modifier = Modifier.size(14.dp), strokeWidth = 2.dp)
                                    Text(
                                        text = stringResource(R.string.files_calculating_checksum),
                                        style = MaterialTheme.typography.bodySmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    )
                                }
                            }
                        }
                        else -> {
                            OutlinedButton(
                                onClick = {
                                    scope.launch {
                                        md5Loading = true
                                        md5Hash = runCatching { repository.calculateMd5(item.path) }.getOrNull()
                                        md5Loading = false
                                    }
                                },
                                shape = RoundedCornerShape(10.dp),
                                modifier = Modifier.fillMaxWidth(),
                            ) {
                                Text(stringResource(R.string.files_calculate_checksum))
                            }
                        }
                    }
                }
            }
        },
        confirmButton = {
            TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_close)) }
        },
    )
}

@Composable
private fun FileDetailRow(
    label: String,
    value: String,
    onCopy: (() -> Unit)? = null,
) {
    Column(
        modifier = Modifier.fillMaxWidth(),
        verticalArrangement = Arrangement.spacedBy(2.dp),
    ) {
        Text(
            text = label,
            style = MaterialTheme.typography.labelSmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
        Row(
            modifier = Modifier.fillMaxWidth(),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.SpaceBetween,
        ) {
            Text(
                text = value,
                style = MaterialTheme.typography.bodySmall,
                modifier = Modifier.weight(1f),
            )
            if (onCopy != null) {
                IconButton(onClick = onCopy, modifier = Modifier.size(28.dp)) {
                    Icon(
                        imageVector = Icons.Outlined.ContentCopy,
                        contentDescription = stringResource(R.string.action_copy),
                        modifier = Modifier.size(16.dp),
                        tint = LanStashTheme.palette.accent,
                    )
                }
            }
        }
    }
}

@Composable
fun ShareQrCodeDialog(
    url: String,
    title: String,
    onDismiss: () -> Unit,
) {
    val qrBitmap = remember(url) { generateQrBitmap(url, 512) }
    AlertDialog(
        onDismissRequest = onDismiss,
        shape = RoundedCornerShape(20.dp),
        containerColor = LanStashTheme.palette.surface,
        title = { Text(text = title, style = MaterialTheme.typography.titleMedium) },
        text = {
            Column(
                modifier = Modifier.fillMaxWidth(),
                horizontalAlignment = Alignment.CenterHorizontally,
                verticalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                if (qrBitmap != null) {
                    Box(
                        modifier = Modifier
                            .background(Color.White, RoundedCornerShape(12.dp))
                            .padding(12.dp),
                    ) {
                        Image(
                            bitmap = qrBitmap.asImageBitmap(),
                            contentDescription = title,
                            modifier = Modifier.size(200.dp),
                        )
                    }
                }
                LanStashCard(modifier = Modifier.fillMaxWidth()) {
                    Text(text = url, style = MaterialTheme.typography.bodySmall)
                }
            }
        },
        confirmButton = {
            Button(onClick = onDismiss, shape = RoundedCornerShape(10.dp)) {
                Text(text = stringResource(R.string.action_close))
            }
        },
    )
}

internal fun generateQrBitmap(content: String, sizePx: Int): Bitmap? = runCatching {
    val matrix = QRCodeWriter().encode(content, BarcodeFormat.QR_CODE, sizePx, sizePx)
    Bitmap.createBitmap(sizePx, sizePx, Bitmap.Config.ARGB_8888).apply {
        for (x in 0 until sizePx) {
            for (y in 0 until sizePx) {
                setPixel(x, y, if (matrix[x, y]) AndroidColor.BLACK else AndroidColor.WHITE)
            }
        }
    }
}.getOrNull()

fun formatByteSize(bytes: Long): String {
    if (bytes < 1024L) return "$bytes B"
    val units = arrayOf("KB", "MB", "GB", "TB")
    var value = bytes.toDouble()
    var idx = -1
    while (value >= 1024.0 && idx < units.lastIndex) {
        value /= 1024.0
        idx++
    }
    return "%.1f %s".format(value, units[idx.coerceAtLeast(0)])
}
