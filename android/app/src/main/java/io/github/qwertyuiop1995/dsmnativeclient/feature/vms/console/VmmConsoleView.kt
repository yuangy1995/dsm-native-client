package io.github.qwertyuiop1995.dsmnativeclient.feature.vms.console

import android.annotation.SuppressLint
import android.content.Context
import android.net.http.SslError
import android.os.Handler
import android.os.Looper
import android.view.ViewGroup
import android.webkit.CookieManager
import android.webkit.JavascriptInterface
import android.webkit.RenderProcessGoneDetail
import android.webkit.SslErrorHandler
import android.webkit.WebChromeClient
import android.webkit.WebResourceError
import android.webkit.WebResourceRequest
import android.webkit.WebResourceResponse
import android.webkit.WebSettings
import android.webkit.WebView
import android.webkit.WebViewClient
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.DesktopAccessDisabled
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmErrorKind
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.feature.vms.data.VmmConsoleSession
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme
import java.io.ByteArrayInputStream
import java.util.Base64
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.serialization.json.JsonPrimitive

enum class VmmConsoleConnectionState {
    LOADING,
    CONNECTED,
    DISCONNECTED,
    ACCESS_DENIED,
    TRUST_REQUIRED,
    FAILED,
}

/**
 * 隔离式系统 WebView 控制台控制器：
 * - 禁用 Cookie、DOM Storage、文件访问与弹窗；
 * - 所有 HTTP/WSS 数据均经原生受控传输层拉取，非白名单请求统一返回 403 空响应，绝不返回 null 放行直连。
 */
class VmmConsoleController(
    val session: VmmConsoleSession,
    private val coroutineScope: CoroutineScope,
    private val connectionTimeoutMs: Long = DEFAULT_CONNECTION_TIMEOUT_MS,
) {
    var state by mutableStateOf(VmmConsoleConnectionState.LOADING)
        private set

    @Volatile
    private var closed = false

    @Volatile
    private var hasOpenedSocket = false

    @Volatile
    private var webViewRef: WebView? = null

    private val sendLock = Any()
    private val mainHandler = Handler(Looper.getMainLooper())
    private var openingTimeoutJob: Job? = null

    @SuppressLint("SetJavaScriptEnabled")
    fun createWebView(context: Context): WebView {
        val cookieManager = CookieManager.getInstance()
        cookieManager.setAcceptCookie(false)

        val view = WebView(context).apply {
            layoutParams = ViewGroup.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT,
                ViewGroup.LayoutParams.MATCH_PARENT,
            )
            cookieManager.setAcceptThirdPartyCookies(this, false)
            settings.apply {
                javaScriptEnabled = true
                domStorageEnabled = false
                @Suppress("DEPRECATION")
                databaseEnabled = false
                allowFileAccess = false
                allowContentAccess = false
                setSupportMultipleWindows(false)
                javaScriptCanOpenWindowsAutomatically = false
                @Suppress("DEPRECATION")
                saveFormData = false
                cacheMode = WebSettings.LOAD_NO_CACHE
                setSupportZoom(true)
                builtInZoomControls = true
                displayZoomControls = false
                useWideViewPort = true
                loadWithOverviewMode = true
            }
            addJavascriptInterface(NativeConsoleBridge(), VmmConsoleBridgeScript.NATIVE_BRIDGE_NAME)
            webChromeClient = object : WebChromeClient() {
                override fun onCreateWindow(
                    view: WebView?,
                    isDialog: Boolean,
                    isUserGesture: Boolean,
                    resultMsg: android.os.Message?,
                ): Boolean = false
            }
            webViewClient = ConsoleWebViewClient()
        }
        webViewRef = view
        view.loadUrl(session.policy.localDocumentUrl)
        openingTimeoutJob?.cancel()
        openingTimeoutJob = coroutineScope.launch {
            delay(connectionTimeoutMs)
            if (!closed && state == VmmConsoleConnectionState.LOADING) {
                fail(null)
            }
        }
        return view
    }

    fun sendShortcut(shortcut: VmmConsoleShortcut): Boolean {
        if (closed || state != VmmConsoleConnectionState.CONNECTED) return false
        val frames = VmmRfbKeyEncoder.framesFor(shortcut)
        return try {
            synchronized(sendLock) {
                if (closed || state != VmmConsoleConnectionState.CONNECTED) return false
                frames.forEach { frame -> session.transport.send(frame) }
            }
            true
        } catch (error: Throwable) {
            fail(error)
            false
        }
    }

    fun disconnectOnBackground() {
        if (closed) return
        if (state == VmmConsoleConnectionState.LOADING || state == VmmConsoleConnectionState.CONNECTED) {
            state = VmmConsoleConnectionState.DISCONNECTED
        }
        close()
    }

    fun close() {
        if (closed) return
        closed = true
        openingTimeoutJob?.cancel()
        openingTimeoutJob = null
        val view = webViewRef
        webViewRef = null
        if (view != null) {
            runOnMain {
                runCatching {
                    view.stopLoading()
                    view.removeJavascriptInterface(VmmConsoleBridgeScript.NATIVE_BRIDGE_NAME)
                    view.loadUrl("about:blank")
                    view.clearHistory()
                    view.clearCache(true)
                    view.destroy()
                }
            }
        }
        session.transport.close()
    }

    private fun fail(error: Throwable?) {
        runOnMain {
            if (!closed) {
                val failure = (error as? VmmConsoleException)?.failure ?: error as? DsmFailure
                state = when (failure?.kind) {
                    DsmErrorKind.SESSION_EXPIRED,
                    DsmErrorKind.PERMISSION_DENIED,
                    -> VmmConsoleConnectionState.ACCESS_DENIED
                    DsmErrorKind.TLS_UNTRUSTED -> VmmConsoleConnectionState.TRUST_REQUIRED
                    else -> if (state == VmmConsoleConnectionState.CONNECTED) {
                        VmmConsoleConnectionState.DISCONNECTED
                    } else {
                        VmmConsoleConnectionState.FAILED
                    }
                }
            }
            close()
        }
    }

    private fun runOnMain(block: () -> Unit) {
        if (Looper.myLooper() == Looper.getMainLooper()) {
            block()
        } else {
            mainHandler.post(block)
        }
    }

    private fun evaluateJs(script: String) {
        runOnMain {
            val view = webViewRef
            if (!closed && view != null) {
                view.evaluateJavascript(script, null)
            }
        }
    }

    private inner class ConsoleWebViewClient : WebViewClient() {
        override fun shouldOverrideUrlLoading(view: WebView?, request: WebResourceRequest?): Boolean = true

        override fun shouldInterceptRequest(
            view: WebView?,
            request: WebResourceRequest?,
        ): WebResourceResponse {
            if (closed || request == null || !request.method.equals("GET", ignoreCase = true)) {
                return forbiddenResponse()
            }
            val localUrl = request.url?.toString() ?: return forbiddenResponse()
            val remoteUrl = runCatching { session.policy.remoteResource(localUrl) }.getOrNull()
                ?: return forbiddenResponse()
            val isDocument = remoteUrl == session.policy.documentUrl
            return try {
                val resource = runBlocking(Dispatchers.IO) {
                    session.transport.fetchResource(remoteUrl)
                }
                val bytes = if (isDocument) {
                    VmmConsoleBridgeScript.injectIntoHtml(
                        resource.data,
                        VmmConsoleBridgeScript.make(session.policy),
                    )
                } else {
                    resource.data
                }
                val encoding = if (resource.mediaType.startsWith("text/") || resource.mediaType == "application/json") {
                    "utf-8"
                } else {
                    null
                }
                WebResourceResponse(
                    resource.mediaType,
                    encoding,
                    200,
                    "OK",
                    mapOf(
                        "Content-Security-Policy" to resource.contentSecurityPolicy,
                        "Cache-Control" to "no-store",
                        "Referrer-Policy" to "no-referrer",
                        "X-Content-Type-Options" to "nosniff",
                    ),
                    ByteArrayInputStream(bytes),
                )
            } catch (error: Throwable) {
                if (isDocument || isFatalResourceError(error)) {
                    fail(error)
                    forbiddenResponse()
                } else {
                    notFoundResponse()
                }
            }
        }

        override fun onReceivedSslError(
            view: WebView?,
            handler: SslErrorHandler?,
            error: SslError?,
        ) {
            handler?.cancel()
            fail(
                VmmConsoleException(
                    VmmConsoleError.UNAVAILABLE,
                    DsmFailure(
                        null,
                        "The NAS certificate is not trusted",
                        "Trust the NAS certificate and try again.",
                        kind = DsmErrorKind.TLS_UNTRUSTED,
                    ),
                ),
            )
        }

        override fun onReceivedError(
            view: WebView?,
            request: WebResourceRequest?,
            error: WebResourceError?,
        ) {
            if (request?.isForMainFrame == true) {
                fail(null)
            }
        }

        override fun onRenderProcessGone(view: WebView?, detail: RenderProcessGoneDetail?): Boolean {
            fail(null)
            return true
        }
    }

    private inner class NativeConsoleBridge {
        @JavascriptInterface
        fun fetchLocale(reqId: Int, url: String) {
            if (closed) return
            coroutineScope.launch(Dispatchers.IO) {
                try {
                    val remoteUrl = session.policy.remoteResource(url)
                    if (session.policy.mediaType(remoteUrl) != "application/json") {
                        throw VmmConsoleException(VmmConsoleError.FORBIDDEN_RESOURCE)
                    }
                    val resource = session.transport.fetchResource(remoteUrl)
                    val text = resource.data.toString(Charsets.UTF_8)
                    val encodedText = JsonPrimitive(text).toString()
                    evaluateJs("window.__dsmConsoleCallback && window.__dsmConsoleCallback.onLocaleResult($reqId, true, $encodedText);")
                } catch (error: Throwable) {
                    evaluateJs("window.__dsmConsoleCallback && window.__dsmConsoleCallback.onLocaleResult($reqId, false, \"\");")
                    // noVNC 会按语言偏好依次探测多个 locale JSON，缺失的 404 由前端回退英文，仅认证或证书等致命错误才中断控制台。
                    if (isFatalResourceError(error)) {
                        fail(error)
                    }
                }
            }
        }

        @JavascriptInterface
        fun openSocket(url: String) {
            if (closed || hasOpenedSocket || !session.policy.allowsSocket(url)) {
                fail(VmmConsoleException(VmmConsoleError.FORBIDDEN_RESOURCE))
                return
            }
            hasOpenedSocket = true
            try {
                session.transport.connect(
                    object : VmmConsoleTransport.Listener {
                        override fun onOpen() {
                            runOnMain {
                                if (!closed) {
                                    openingTimeoutJob?.cancel()
                                    openingTimeoutJob = null
                                    state = VmmConsoleConnectionState.CONNECTED
                                }
                            }
                            evaluateJs("window.__dsmConsoleCallback && window.__dsmConsoleCallback.onSocketOpen();")
                        }

                        override fun onChunk(chunk: ByteArray, isLastChunkOfFrame: Boolean) {
                            if (closed) {
                                session.transport.acknowledgeReceivedChunk(chunk.size, isLastChunkOfFrame)
                                return
                            }
                            val encoded = JsonPrimitive(Base64.getEncoder().encodeToString(chunk)).toString()
                            evaluateJs("window.__dsmConsoleCallback && window.__dsmConsoleCallback.onSocketChunk($encoded, $isLastChunkOfFrame);")
                        }

                        override fun onClosed(wasClean: Boolean) {
                            runOnMain {
                                if (!closed) {
                                    state = VmmConsoleConnectionState.DISCONNECTED
                                    evaluateJs("window.__dsmConsoleCallback && window.__dsmConsoleCallback.onSocketClose($wasClean);")
                                    close()
                                }
                            }
                        }

                        override fun onFailure(error: Throwable) {
                            evaluateJs("window.__dsmConsoleCallback && window.__dsmConsoleCallback.onSocketError();")
                            fail(error)
                        }
                    },
                )
            } catch (error: Throwable) {
                fail(error)
            }
        }

        @JavascriptInterface
        fun ackChunk(byteCount: Int, isLastChunkOfFrame: Boolean) {
            session.transport.acknowledgeReceivedChunk(byteCount, isLastChunkOfFrame)
        }

        @JavascriptInterface
        fun sendBinary(base64Text: String) {
            if (closed || state != VmmConsoleConnectionState.CONNECTED) return
            if (base64Text.length > MAX_BASE64_UPLINK_LENGTH) {
                fail(VmmConsoleException(VmmConsoleError.QUEUE_FULL))
                return
            }
            val bytes = runCatching { Base64.getDecoder().decode(base64Text) }.getOrNull()
            if (bytes == null || bytes.isEmpty() || bytes.size > DsmVmmConsoleTransport.MAX_UPLINK_MESSAGE_BYTES) {
                fail(VmmConsoleException(VmmConsoleError.QUEUE_FULL))
                return
            }
            try {
                synchronized(sendLock) {
                    if (!closed && state == VmmConsoleConnectionState.CONNECTED) {
                        session.transport.send(bytes)
                    }
                }
            } catch (error: Throwable) {
                fail(error)
            }
        }

        @JavascriptInterface
        fun closeSocket() {
            runOnMain {
                if (!closed) {
                    state = VmmConsoleConnectionState.DISCONNECTED
                    close()
                }
            }
        }
    }

    companion object {
        const val DEFAULT_CONNECTION_TIMEOUT_MS = 30_000L
        private const val MAX_BASE64_UPLINK_LENGTH = 1_398_104

        internal fun forbiddenResponse(): WebResourceResponse = WebResourceResponse(
            "text/plain",
            "utf-8",
            403,
            "Forbidden",
            emptyMap(),
            ByteArrayInputStream(ByteArray(0)),
        )

        internal fun notFoundResponse(): WebResourceResponse = WebResourceResponse(
            "text/plain",
            "utf-8",
            404,
            "Not Found",
            mapOf("Cache-Control" to "no-store"),
            ByteArrayInputStream(ByteArray(0)),
        )

        internal fun isFatalResourceError(error: Throwable): Boolean {
            val failure = (error as? VmmConsoleException)?.failure ?: (error as? DsmFailure) ?: return false
            return failure.isAuthenticationFailure || failure.kind in setOf(
                DsmErrorKind.TLS_UNTRUSTED,
                DsmErrorKind.SESSION_EXPIRED,
                DsmErrorKind.PERMISSION_DENIED,
                DsmErrorKind.LOCAL_NETWORK_PERMISSION_REQUIRED,
            )
        }
    }
}

@Composable
fun VmmConsoleView(
    controller: VmmConsoleController,
    onReconnect: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val lifecycleOwner = LocalLifecycleOwner.current

    DisposableEffect(lifecycleOwner, controller) {
        val observer = LifecycleEventObserver { _, event ->
            if (event == Lifecycle.Event.ON_STOP) {
                controller.disconnectOnBackground()
            }
        }
        lifecycleOwner.lifecycle.addObserver(observer)
        onDispose {
            lifecycleOwner.lifecycle.removeObserver(observer)
            controller.close()
        }
    }

    Box(modifier = modifier.fillMaxSize()) {
        AndroidView(
            modifier = Modifier.fillMaxSize(),
            factory = { context -> controller.createWebView(context) },
        )

        if (controller.state != VmmConsoleConnectionState.CONNECTED) {
            Surface(
                modifier = Modifier.fillMaxSize(),
                color = LanStashTheme.palette.previewCanvas,
            ) {
                Column(
                    modifier = Modifier
                        .fillMaxSize()
                        .padding(24.dp),
                    verticalArrangement = Arrangement.spacedBy(12.dp, Alignment.CenterVertically),
                    horizontalAlignment = Alignment.CenterHorizontally,
                ) {
                    if (controller.state == VmmConsoleConnectionState.LOADING) {
                        CircularProgressIndicator(
                            modifier = Modifier.size(32.dp),
                            color = LanStashTheme.palette.accent,
                        )
                        Text(
                            text = stringResource(R.string.vms_console_connecting),
                            style = MaterialTheme.typography.bodyMedium,
                            color = MaterialTheme.colorScheme.onSurface,
                            textAlign = TextAlign.Center,
                        )
                    } else {
                        Icon(
                            imageVector = Icons.Outlined.DesktopAccessDisabled,
                            contentDescription = null,
                            modifier = Modifier.size(40.dp),
                            tint = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                        val messageRes = when (controller.state) {
                            VmmConsoleConnectionState.DISCONNECTED -> R.string.vms_console_disconnected
                            VmmConsoleConnectionState.ACCESS_DENIED -> R.string.vms_console_access_denied
                            VmmConsoleConnectionState.TRUST_REQUIRED -> R.string.vms_console_trust_required
                            else -> R.string.vms_console_failed
                        }
                        Text(
                            text = stringResource(messageRes),
                            style = MaterialTheme.typography.bodyMedium,
                            color = MaterialTheme.colorScheme.onSurface,
                            textAlign = TextAlign.Center,
                        )
                        Button(onClick = onReconnect) {
                            Text(text = stringResource(R.string.vms_console_reconnect))
                        }
                    }
                }
            }
        }
    }
}
