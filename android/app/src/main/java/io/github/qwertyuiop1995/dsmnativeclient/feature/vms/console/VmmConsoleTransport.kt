package io.github.qwertyuiop1995.dsmnativeclient.feature.vms.console

import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmErrorKind
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmSession
import io.github.qwertyuiop1995.dsmnativeclient.domain.NasProfile
import io.github.qwertyuiop1995.dsmnativeclient.network.ConsoleHttpResponse
import io.github.qwertyuiop1995.dsmnativeclient.network.DsmApiClient
import io.github.qwertyuiop1995.dsmnativeclient.network.LocalNetworkPermissionException
import io.github.qwertyuiop1995.dsmnativeclient.network.findCertificateReview
import java.util.concurrent.atomic.AtomicInteger
import javax.net.ssl.SSLException
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.sync.Semaphore
import okhttp3.Request
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import okio.ByteString

enum class VmmConsoleError {
    INVALID_TARGET,
    FORBIDDEN_RESOURCE,
    INVALID_RESPONSE,
    CLOSED,
    UNAVAILABLE,
    QUEUE_FULL,
}

class VmmConsoleException(
    val error: VmmConsoleError,
    val failure: DsmFailure? = null,
    message: String = error.name,
    cause: Throwable? = null,
) : RuntimeException(message, cause ?: failure)

data class VmmConsoleResource(
    val data: ByteArray,
    val mediaType: String,
    val contentSecurityPolicy: String,
)

/** 控制台单次生命周期传输接口：网页与外部不接触原始凭据，关闭后不得重用。 */
interface VmmConsoleTransport {
    suspend fun fetchResource(remoteUrl: String): VmmConsoleResource
    fun connect(listener: Listener)
    fun send(data: ByteArray)
    fun acknowledgeReceivedChunk(byteCount: Int, isLastChunkOfFrame: Boolean)
    fun close()

    interface Listener {
        fun onOpen()
        fun onChunk(chunk: ByteArray, isLastChunkOfFrame: Boolean)
        fun onClosed(wasClean: Boolean)
        fun onFailure(error: Throwable)
    }
}

internal fun interface VmmConsoleResourceLoader {
    suspend fun load(url: String, acceptMediaType: String, maxBytes: Long): ConsoleHttpResponse
}

internal interface VmmConsoleSocketHandle {
    fun sendBinary(bytes: ByteArray): Boolean
    fun close(code: Int, reason: String?): Boolean
}

internal fun interface VmmConsoleSocketFactory {
    fun open(request: Request, listener: WebSocketListener): VmmConsoleSocketHandle
}

/**
 * 受控 VMM 控制台原生传输层：
 * - 所有 HTTP 资源与 WSS 连接均经受控网络栈发起，绝不在 URL 携带凭据；
 * - 下行按 256 KiB 分片有序交付，并在回调后检查 32 MiB / 4 帧缓冲上限；
 * - 上行限制单条 1 MiB 与在途排队 4 MiB，关闭后拒绝任何请求与发送。
 */
internal class DsmVmmConsoleTransport(
    private val policy: VmmConsolePolicy,
    private val cookie: String,
    private val synoToken: String? = null,
    private val resourceLoader: VmmConsoleResourceLoader,
    private val socketFactory: VmmConsoleSocketFactory,
) : VmmConsoleTransport {

    constructor(
        policy: VmmConsolePolicy,
        profile: NasProfile,
        session: DsmSession,
        api: DsmApiClient,
    ) : this(
        policy = policy,
        cookie = session.sid,
        synoToken = session.synoToken,
        resourceLoader = VmmConsoleResourceLoader { url, acceptMediaType, maxBytes ->
            api.readProtectedConsoleResource(
                profile = profile,
                session = session,
                url = url,
                acceptMediaType = acceptMediaType,
                maxBytes = maxBytes,
            )
        },
        socketFactory = VmmConsoleSocketFactory { request, listener ->
            val socket = api.openWebSocket(request, listener, apiName = "SYNO.Virtualization.Guest")
            object : VmmConsoleSocketHandle {
                override fun sendBinary(bytes: ByteArray): Boolean =
                    socket.send(ByteString.of(*bytes))

                override fun close(code: Int, reason: String?): Boolean =
                    socket.close(code, reason)
            }
        },
    )

    private val lock = Any()
    private val activeReads = AtomicInteger(0)
    private val readSemaphore = Semaphore(MAX_CONCURRENT_READS)

    @Volatile
    private var closed = false

    @Volatile
    private var started = false

    @Volatile
    private var connected = false

    @Volatile
    private var socketHandle: VmmConsoleSocketHandle? = null

    @Volatile
    private var activeListener: VmmConsoleTransport.Listener? = null

    private var pendingReceiveBytes: Long = 0L
    private var pendingReceiveFrames: Int = 0
    private var queuedUplinkBytes: Long = 0L

    init {
        if (!isValidCookieToken(cookie)) {
            throw VmmConsoleException(VmmConsoleError.INVALID_TARGET)
        }
    }

    override suspend fun fetchResource(remoteUrl: String): VmmConsoleResource {
        if (closed) throw VmmConsoleException(VmmConsoleError.CLOSED)
        val mediaType = policy.mediaType(remoteUrl)
            ?: throw VmmConsoleException(VmmConsoleError.FORBIDDEN_RESOURCE)
        val queued = activeReads.incrementAndGet()
        if (queued > MAX_QUEUED_READS) {
            activeReads.decrementAndGet()
            throw VmmConsoleException(VmmConsoleError.QUEUE_FULL)
        }
        var acquired = false
        try {
            readSemaphore.acquire()
            acquired = true
            if (closed) throw VmmConsoleException(VmmConsoleError.CLOSED)
            val maxBytes = policy.maxBytesFor(mediaType)
            val response = try {
                resourceLoader.load(remoteUrl, mediaType, maxBytes)
            } catch (error: CancellationException) {
                throw error
            } catch (error: DsmFailure) {
                throw VmmConsoleException(VmmConsoleError.UNAVAILABLE, failure = error, cause = error)
            } catch (error: Throwable) {
                throw VmmConsoleException(VmmConsoleError.UNAVAILABLE, cause = error)
            }
            if (closed) throw VmmConsoleException(VmmConsoleError.CLOSED)
            if (response.statusCode != 200 ||
                response.bytes.isEmpty() ||
                response.bytes.size.toLong() > maxBytes ||
                !policy.isAcceptedServerMediaType(mediaType, response.mediaType)
            ) {
                throw VmmConsoleException(VmmConsoleError.INVALID_RESPONSE)
            }
            val csp = policy.buildCsp(response.serverPolicy)
            if (closed) throw VmmConsoleException(VmmConsoleError.CLOSED)
            return VmmConsoleResource(
                data = response.bytes,
                mediaType = mediaType,
                contentSecurityPolicy = csp,
            )
        } finally {
            if (acquired) {
                readSemaphore.release()
            }
            activeReads.decrementAndGet()
        }
    }

    override fun connect(listener: VmmConsoleTransport.Listener) {
        synchronized(lock) {
            if (closed || started) {
                throw VmmConsoleException(VmmConsoleError.CLOSED)
            }
            started = true
            activeListener = listener
        }
        val request = Request.Builder()
            .url(policy.socketUrl)
            .header("Cookie", "id=$cookie")
            .header("Origin", policy.documentOrigin)
            .header("Sec-WebSocket-Protocol", "binary")
            .apply {
                synoToken?.takeIf { it.isNotBlank() }?.let { header("X-SYNO-TOKEN", it) }
            }
            .build()

        val wsListener = object : WebSocketListener() {
            override fun onOpen(webSocket: WebSocket, response: Response) {
                val negotiatedProtocol = response.header("Sec-WebSocket-Protocol")
                if (negotiatedProtocol != null && negotiatedProtocol != "binary") {
                    closeWithFailure(
                        VmmConsoleException(VmmConsoleError.INVALID_RESPONSE),
                        closeCode = 1002,
                    )
                    return
                }
                val notifyOpen = synchronized(lock) {
                    if (closed) false else {
                        connected = true
                        true
                    }
                }
                if (notifyOpen) {
                    activeListener?.onOpen()
                }
            }

            override fun onMessage(webSocket: WebSocket, text: String) {
                closeWithFailure(
                    VmmConsoleException(VmmConsoleError.INVALID_RESPONSE),
                    closeCode = 1003,
                )
            }

            override fun onMessage(webSocket: WebSocket, bytes: ByteString) {
                val payload = bytes.toByteArray()
                val accepted = synchronized(lock) {
                    if (closed || !connected) return
                    val nextBytes = pendingReceiveBytes + payload.size.toLong()
                    val nextFrames = pendingReceiveFrames + 1
                    if (payload.size.toLong() > MAX_RECEIVE_BYTES ||
                        nextBytes > MAX_RECEIVE_BYTES ||
                        nextFrames > MAX_RECEIVE_FRAMES
                    ) {
                        false
                    } else {
                        if (payload.isNotEmpty()) {
                            pendingReceiveBytes = nextBytes
                            pendingReceiveFrames = nextFrames
                        }
                        true
                    }
                }
                if (!accepted) {
                    closeWithFailure(
                        VmmConsoleException(VmmConsoleError.QUEUE_FULL),
                        closeCode = 1009,
                    )
                    return
                }
                if (payload.isEmpty()) return
                val targetListener = activeListener ?: return
                var offset = 0
                while (offset < payload.size) {
                    if (closed) return
                    val end = minOf(payload.size, offset + DOWNLINK_CHUNK_BYTES)
                    val chunk = payload.copyOfRange(offset, end)
                    targetListener.onChunk(chunk, isLastChunkOfFrame = end == payload.size)
                    offset = end
                }
            }

            override fun onClosing(webSocket: WebSocket, code: Int, reason: String) {
                webSocket.close(code, null)
            }

            override fun onClosed(webSocket: WebSocket, code: Int, reason: String) {
                val listenerToNotify = synchronized(lock) {
                    if (closed) null else {
                        closed = true
                        connected = false
                        socketHandle = null
                        activeListener.also { activeListener = null }
                    }
                }
                listenerToNotify?.onClosed(wasClean = code == 1000)
            }

            override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) {
                val mapped = mapSocketFailure(t, response)
                closeWithFailure(mapped, closeCode = 1006)
            }
        }

        try {
            val handle = socketFactory.open(request, wsListener)
            synchronized(lock) {
                if (closed) {
                    handle.close(1000, null)
                } else {
                    socketHandle = handle
                }
            }
        } catch (error: Throwable) {
            closeWithFailure(error, closeCode = 1006)
        }
    }

    override fun send(data: ByteArray) {
        if (data.isEmpty()) return
        val handle: VmmConsoleSocketHandle
        synchronized(lock) {
            if (closed || !connected || socketHandle == null) {
                throw VmmConsoleException(VmmConsoleError.CLOSED)
            }
            if (data.size > MAX_UPLINK_MESSAGE_BYTES ||
                queuedUplinkBytes + data.size.toLong() > MAX_UPLINK_QUEUE_BYTES
            ) {
                closeInternalLocked(1009)
                throw VmmConsoleException(VmmConsoleError.QUEUE_FULL)
            }
            queuedUplinkBytes += data.size.toLong()
            handle = socketHandle!!
        }
        val accepted = try {
            handle.sendBinary(data)
        } catch (error: Throwable) {
            synchronized(lock) {
                queuedUplinkBytes = (queuedUplinkBytes - data.size.toLong()).coerceAtLeast(0L)
            }
            close()
            throw VmmConsoleException(VmmConsoleError.UNAVAILABLE, cause = error)
        }
        synchronized(lock) {
            queuedUplinkBytes = (queuedUplinkBytes - data.size.toLong()).coerceAtLeast(0L)
        }
        if (!accepted) {
            close()
            throw VmmConsoleException(VmmConsoleError.QUEUE_FULL)
        }
    }

    override fun acknowledgeReceivedChunk(byteCount: Int, isLastChunkOfFrame: Boolean) {
        synchronized(lock) {
            pendingReceiveBytes = (pendingReceiveBytes - byteCount.coerceAtLeast(0).toLong()).coerceAtLeast(0L)
            if (isLastChunkOfFrame) {
                pendingReceiveFrames = (pendingReceiveFrames - 1).coerceAtLeast(0)
            }
        }
    }

    override fun close() {
        synchronized(lock) {
            closeInternalLocked(1000)
        }
    }

    private fun closeWithFailure(error: Throwable, closeCode: Int) {
        val listenerToNotify = synchronized(lock) {
            if (closed) null else {
                val listener = activeListener
                closeInternalLocked(closeCode)
                listener
            }
        }
        listenerToNotify?.onFailure(error)
    }

    private fun closeInternalLocked(closeCode: Int) {
        closed = true
        connected = false
        pendingReceiveBytes = 0L
        pendingReceiveFrames = 0
        queuedUplinkBytes = 0L
        activeListener = null
        val handle = socketHandle
        socketHandle = null
        if (handle != null) {
            runCatching { handle.close(closeCode, null) }
        }
    }

    private fun mapSocketFailure(error: Throwable, response: Response?): VmmConsoleException {
        if (error is VmmConsoleException) return error
        val review = error.findCertificateReview()
        val failure = when {
            error is LocalNetworkPermissionException -> DsmFailure(
                null,
                "Local network access is required",
                "Allow local network access and try again.",
                kind = DsmErrorKind.LOCAL_NETWORK_PERMISSION_REQUIRED,
            )
            review != null || error is SSLException -> DsmFailure(
                null,
                "The NAS certificate is not trusted",
                "Trust the NAS certificate and try again.",
                kind = DsmErrorKind.TLS_UNTRUSTED,
                certificateReview = review,
            )
            response?.code == 401 -> DsmFailure(
                401,
                "Session expired",
                "Sign in again.",
                isAuthenticationFailure = true,
                kind = DsmErrorKind.SESSION_EXPIRED,
            )
            response?.code == 403 -> DsmFailure(
                403,
                "Permission denied",
                "Use an account with permission to open this console.",
                kind = DsmErrorKind.PERMISSION_DENIED,
            )
            else -> DsmFailure(
                response?.code,
                "Could not connect to the NAS",
                "Check the connection and try again.",
                kind = DsmErrorKind.CONNECTION_FAILED,
            )
        }
        return VmmConsoleException(VmmConsoleError.UNAVAILABLE, failure = failure, cause = error)
    }

    companion object {
        const val MAX_CONCURRENT_READS = 16
        const val MAX_QUEUED_READS = 128
        const val DOWNLINK_CHUNK_BYTES = 262_144
        const val MAX_RECEIVE_BYTES = 32L * 1024L * 1024L
        const val MAX_RECEIVE_FRAMES = 4
        const val MAX_UPLINK_MESSAGE_BYTES = 1_048_576
        const val MAX_UPLINK_QUEUE_BYTES = 4_194_304L

        internal fun isValidCookieToken(value: String): Boolean {
            if (value.isEmpty()) return false
            val bytes = value.toByteArray(Charsets.UTF_8)
            return bytes.all { raw ->
                val code = raw.toInt() and 0xFF
                code in 33..126 && code != 34 && code != 44 && code != 59 && code != 92
            }
        }
    }
}
