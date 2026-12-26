package io.github.qwertyuiop1995.dsmnativeclient.feature.vms

import io.github.qwertyuiop1995.dsmnativeclient.core.model.ConnectionRoute
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.domain.ApiCapability
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmErrorKind
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmSession
import io.github.qwertyuiop1995.dsmnativeclient.domain.NasProfile
import io.github.qwertyuiop1995.dsmnativeclient.feature.vms.console.DsmVmmConsoleTransport
import io.github.qwertyuiop1995.dsmnativeclient.feature.vms.console.VmmConsoleBridgeScript
import io.github.qwertyuiop1995.dsmnativeclient.feature.vms.console.VmmConsoleController
import io.github.qwertyuiop1995.dsmnativeclient.feature.vms.console.VmmConsoleError
import io.github.qwertyuiop1995.dsmnativeclient.feature.vms.console.VmmConsoleException
import io.github.qwertyuiop1995.dsmnativeclient.feature.vms.console.VmmConsolePolicy
import io.github.qwertyuiop1995.dsmnativeclient.feature.vms.console.VmmConsoleResourceLoader
import io.github.qwertyuiop1995.dsmnativeclient.feature.vms.console.VmmConsoleShortcut
import io.github.qwertyuiop1995.dsmnativeclient.feature.vms.console.VmmConsoleSocketFactory
import io.github.qwertyuiop1995.dsmnativeclient.feature.vms.console.VmmConsoleSocketHandle
import io.github.qwertyuiop1995.dsmnativeclient.feature.vms.console.VmmConsoleTransport
import io.github.qwertyuiop1995.dsmnativeclient.feature.vms.console.VmmRfbKeyEncoder
import io.github.qwertyuiop1995.dsmnativeclient.feature.vms.data.VmmGuestItem
import io.github.qwertyuiop1995.dsmnativeclient.feature.vms.data.VmmRepository
import io.github.qwertyuiop1995.dsmnativeclient.network.ConsoleHttpResponse
import io.github.qwertyuiop1995.dsmnativeclient.network.DsmApiClient
import io.github.qwertyuiop1995.dsmnativeclient.storage.WorkspaceCacheDirectories
import io.github.qwertyuiop1995.dsmnativeclient.storage.WorkspaceOwner
import io.github.qwertyuiop1995.dsmnativeclient.storage.WorkspaceOwnerLease
import java.nio.file.Files
import kotlinx.coroutines.async
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.runBlocking
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Protocol
import okhttp3.Request
import okhttp3.Response
import okhttp3.ResponseBody.Companion.toResponseBody
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import okio.Buffer
import okio.ByteString
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test

class VmmConsoleTest {
    private val profile = NasProfile("p1", "Test NAS", "https://nas.example.invalid:5001", "admin")
    private val session = DsmSession("p1", "SYNTHETIC_SID", "SYNTHETIC_TOKEN")

    private fun workspaceWith(
        caps: Map<String, ApiCapability>,
        handler: (Request, String) -> String,
    ): ConnectedWorkspace {
        val http = OkHttpClient.Builder()
            .followRedirects(false)
            .followSslRedirects(false)
            .retryOnConnectionFailure(false)
            .addInterceptor { chain ->
                val req = chain.request()
                val body = Buffer().also { req.body?.writeTo(it) }.readUtf8()
                val reply = handler(req, body)
                Response.Builder()
                    .request(req)
                    .protocol(Protocol.HTTP_1_1)
                    .code(200)
                    .message("OK")
                    .body(reply.toResponseBody("application/json".toMediaType()))
                    .build()
            }
            .build()
        val cache = WorkspaceCacheDirectories(Files.createTempDirectory("lanstash-vmm-test").toFile())
        return ConnectedWorkspace(
            profile = profile,
            resolvedProfile = profile,
            session = session,
            owner = WorkspaceOwner("p1", "rev1", "gen1"),
            lease = WorkspaceOwnerLease({}),
            capabilities = caps,
            privileges = null,
            route = ConnectionRoute.LOCAL_DIRECT,
            api = DsmApiClient(http),
            cacheDirectories = cache,
        )
    }

    @Test
    fun `VmmConsolePolicy 严格绑定单窗口单虚拟机与路径白名单`() {
        val policy = VmmConsolePolicy(
            baseUrl = "https://example.invalid:5001/virtual",
            machineId = "vm-1",
            name = "Ubuntu VM",
            keyboardLayout = "en-us",
        )
        assertTrue(policy.documentUrl.startsWith("https://example.invalid:5001/virtual/webman/3rdparty/Virtualization/noVNC/vnc.html?"))
        assertTrue(policy.socketUrl == "wss://example.invalid:5001/virtual/synovirtualization/ws/vm-1?app_id=${policy.idString}")
        assertEquals("${policy.idString}.dsm-console.invalid", policy.localOriginHost)
        assertEquals(policy.documentUrl, policy.remoteResource(policy.localDocumentUrl))
        assertTrue(policy.allowsNavigation(policy.localDocumentUrl))
        assertFalse(policy.allowsNavigation("${policy.localDocumentUrl}#extra"))
        assertFalse(policy.allowsNavigation("https://example.invalid:5001/"))

        // 白名单资源与图标
        assertEquals("text/html", policy.mediaType(policy.documentUrl))
        assertEquals("text/javascript", policy.mediaType("https://example.invalid:5001/virtual/webman/3rdparty/Virtualization/noVNC/app.js?v=2.6.5-12202"))
        assertEquals("application/json", policy.mediaType("https://example.invalid:5001/virtual/webman/3rdparty/Virtualization/noVNC/app/locale/zh.json"))
        assertEquals("audio/ogg", policy.mediaType("https://example.invalid:5001/virtual/webman/3rdparty/Virtualization/noVNC/app/sounds/bell.oga"))
        assertEquals("audio/mpeg", policy.mediaType("https://example.invalid:5001/virtual/webman/3rdparty/Virtualization/noVNC/app/sounds/bell.mp3"))
        assertEquals("image/png", policy.mediaType("https://example.invalid:5001/virtual/webman/3rdparty/Virtualization/images/VirtualManagement_32.png"))

        // 非白名单资源与越界路径拒绝
        listOf(
            "https://example.invalid:5001/webapi/entry.cgi",
            "https://example.invalid:5001/virtual/webman/3rdparty/Virtualization/noVNC/vnc.html?x=1",
            "https://example.invalid:5001/virtual/webman/3rdparty/Virtualization/noVNC/app.js?api=delete",
            "https://example.invalid:5001/virtual/webman/3rdparty/Virtualization/noVNC/%2e%2e/secret.js",
            "https://example.invalid:5001/virtual/webman/3rdparty/Virtualization/images/VirtualManagement_128.png",
            "https://other.invalid:5001/virtual/webman/3rdparty/Virtualization/noVNC/app.js",
        ).forEach { candidate ->
            assertNull("Expected null mediaType for $candidate", policy.mediaType(candidate))
        }

        // Socket 校验
        val validLocalSocket = "wss://${policy.localOriginHost}/virtual/synovirtualization/ws/vm-1?app_id=${policy.idString}"
        assertTrue(policy.allowsSocket(validLocalSocket))
        assertFalse(policy.allowsSocket("$validLocalSocket&_sid=bad"))
        assertFalse(policy.allowsSocket("wss://${policy.localOriginHost}/virtual/synovirtualization/ws/other?app_id=${policy.idString}"))
        assertFalse(policy.allowsSocket("wss://example.invalid:5001/virtual/synovirtualization/ws/vm-1?app_id=${policy.idString}"))

        // 非法构造参数拒绝
        listOf(
            "http://example.invalid",
            "https://user@example.invalid",
            "https://example.invalid/?sid=bad",
            "https://example.invalid/a/b",
            "https://example.invalid/#frag",
        ).forEach { origin ->
            try {
                VmmConsolePolicy(origin, "vm-1", "VM", "en-us")
                fail("Expected invalid target for $origin")
            } catch (ex: VmmConsoleException) {
                assertEquals(VmmConsoleError.INVALID_TARGET, ex.error)
            }
        }
        try {
            VmmConsolePolicy("https://example.invalid", "vm-1", "VM", "Default")
            fail("Expected rejection for Default kb_layout")
        } catch (ex: VmmConsoleException) {
            assertEquals(VmmConsoleError.INVALID_TARGET, ex.error)
        }
    }

    @Test
    fun `VmmRfbKeyEncoder 精确编码 RFB Type 4 键盘帧与反序抬起`() {
        val esc = VmmRfbKeyEncoder.framesFor(VmmConsoleShortcut.ESC)
        assertEquals(2, esc.size)
        assertArrayEquals(byteArrayOf(4, 1, 0, 0, 0, 0, 0xFF.toByte(), 0x1B), esc[0])
        assertArrayEquals(byteArrayOf(4, 0, 0, 0, 0, 0, 0xFF.toByte(), 0x1B), esc[1])

        val tab = VmmRfbKeyEncoder.framesFor(VmmConsoleShortcut.TAB)
        assertEquals(2, tab.size)
        assertArrayEquals(byteArrayOf(4, 1, 0, 0, 0, 0, 0xFF.toByte(), 0x09), tab[0])
        assertArrayEquals(byteArrayOf(4, 0, 0, 0, 0, 0, 0xFF.toByte(), 0x09), tab[1])

        val win = VmmRfbKeyEncoder.framesFor(VmmConsoleShortcut.WIN)
        assertEquals(2, win.size)
        assertArrayEquals(byteArrayOf(4, 1, 0, 0, 0, 0, 0xFF.toByte(), 0xEB.toByte()), win[0])
        assertArrayEquals(byteArrayOf(4, 0, 0, 0, 0, 0, 0xFF.toByte(), 0xEB.toByte()), win[1])

        val cad = VmmRfbKeyEncoder.framesFor(VmmConsoleShortcut.CTRL_ALT_DEL)
        assertEquals(6, cad.size)
        assertArrayEquals(byteArrayOf(4, 1, 0, 0, 0, 0, 0xFF.toByte(), 0xE3.toByte()), cad[0])
        assertArrayEquals(byteArrayOf(4, 1, 0, 0, 0, 0, 0xFF.toByte(), 0xE9.toByte()), cad[1])
        assertArrayEquals(byteArrayOf(4, 1, 0, 0, 0, 0, 0xFF.toByte(), 0xFF.toByte()), cad[2])
        assertArrayEquals(byteArrayOf(4, 0, 0, 0, 0, 0, 0xFF.toByte(), 0xFF.toByte()), cad[3])
        assertArrayEquals(byteArrayOf(4, 0, 0, 0, 0, 0, 0xFF.toByte(), 0xE9.toByte()), cad[4])
        assertArrayEquals(byteArrayOf(4, 0, 0, 0, 0, 0, 0xFF.toByte(), 0xE3.toByte()), cad[5])
    }

    @Test
    fun `VmmConsoleBridgeScript 注入启动脚本至 head 起始位置`() {
        val policy = VmmConsolePolicy("https://nas.example.invalid:5001", "vm-1", "VM", "en-us")
        val script = VmmConsoleBridgeScript.make(policy)
        assertTrue(script.contains("wss://${policy.localOriginHost}/synovirtualization/ws/vm-1?app_id=${policy.idString}"))
        val html = "<html><head><title>noVNC</title></head><body></body></html>".toByteArray()
        val injected = VmmConsoleBridgeScript.injectIntoHtml(html, script).toString(Charsets.UTF_8)
        val scriptIdx = injected.indexOf("<script>")
        val titleIdx = injected.indexOf("<title>")
        assertTrue(scriptIdx in 0 until titleIdx)
    }

    @Test
    fun `DsmVmmConsoleTransport 验证资源白名单、CSP 清洗、分片交付与缓冲硬上限`() = runBlocking {
        val policy = VmmConsolePolicy("https://nas.example.invalid:5001", "vm-1", "VM", "en-us")

        // 无效 Cookie 拒绝构造
        listOf("", "a;b", "a\nb", "a,b", "a\\b").forEach { badCookie ->
            try {
                DsmVmmConsoleTransport(
                    policy = policy,
                    cookie = badCookie,
                    resourceLoader = VmmConsoleResourceLoader { _, _, _ -> error("unreachable") },
                    socketFactory = VmmConsoleSocketFactory { _, _ -> error("unreachable") },
                )
                fail("Expected invalid cookie failure")
            } catch (ex: VmmConsoleException) {
                assertEquals(VmmConsoleError.INVALID_TARGET, ex.error)
            }
        }

        var loaderResponse = ConsoleHttpResponse(200, "text/html", "frame-ancestors 'self'", "<html></html>".toByteArray())
        val loadedUrls = mutableListOf<String>()
        var capturedListener: WebSocketListener? = null
        val sentFrames = mutableListOf<ByteArray>()
        var socketClosed = false

        val fakeWebSocket = object : WebSocket {
            override fun request(): Request = Request.Builder().url("https://nas.example.invalid:5001").build()
            override fun queueSize(): Long = 0L
            override fun send(text: String): Boolean = false
            override fun send(bytes: ByteString): Boolean = true
            override fun close(code: Int, reason: String?): Boolean { socketClosed = true; return true }
            override fun cancel() { socketClosed = true }
        }

        val transport = DsmVmmConsoleTransport(
            policy = policy,
            cookie = "SYNTHETIC_SID",
            resourceLoader = VmmConsoleResourceLoader { url, _, _ ->
                loadedUrls += url
                loaderResponse
            },
            socketFactory = VmmConsoleSocketFactory { request, listener ->
                assertEquals("id=SYNTHETIC_SID", request.header("Cookie"))
                assertEquals("https://nas.example.invalid:5001", request.header("Origin"))
                assertEquals("binary", request.header("Sec-WebSocket-Protocol"))
                capturedListener = listener
                object : VmmConsoleSocketHandle {
                    override fun sendBinary(bytes: ByteArray): Boolean {
                        sentFrames += bytes
                        return true
                    }

                    override fun close(code: Int, reason: String?): Boolean {
                        socketClosed = true
                        return true
                    }
                }
            },
        )

        // 正常拉取 HTML 与合并 CSP
        val docRes = transport.fetchResource(policy.documentUrl)
        assertEquals("text/html", docRes.mediaType)
        assertTrue(docRes.contentSecurityPolicy.contains("frame-ancestors 'self'"))
        assertTrue(docRes.contentSecurityPolicy.contains("connect-src 'none'"))
        assertEquals(1, loadedUrls.size)

        // 越界 URL 在触发 loader 前被拦截
        try {
            transport.fetchResource("https://nas.example.invalid:5001/webapi/entry.cgi")
            fail("Expected FORBIDDEN_RESOURCE")
        } catch (ex: VmmConsoleException) {
            assertEquals(VmmConsoleError.FORBIDDEN_RESOURCE, ex.error)
        }
        assertEquals(1, loadedUrls.size)

        // 异常响应类型与含换行符 CSP 被拒绝
        loaderResponse = ConsoleHttpResponse(200, "application/json", null, "{}".toByteArray())
        try {
            transport.fetchResource(policy.documentUrl)
            fail("Expected INVALID_RESPONSE on MIME mismatch")
        } catch (ex: VmmConsoleException) {
            assertEquals(VmmConsoleError.INVALID_RESPONSE, ex.error)
        }

        loaderResponse = ConsoleHttpResponse(200, "text/html", "bad\r\nheader", "<html></html>".toByteArray())
        try {
            transport.fetchResource(policy.documentUrl)
            fail("Expected INVALID_RESPONSE on newline CSP")
        } catch (ex: VmmConsoleException) {
            assertEquals(VmmConsoleError.INVALID_RESPONSE, ex.error)
        }

        // 建立 WebSocket，测试 256 KiB 分片交付与 4 帧未确认触发关闭
        var opened = false
        val receivedChunks = mutableListOf<Pair<ByteArray, Boolean>>()
        var lastFailure: Throwable? = null
        val okHttpResp = Response.Builder()
            .request(Request.Builder().url("https://nas.example.invalid:5001").build())
            .protocol(Protocol.HTTP_1_1)
            .code(101)
            .message("Switching Protocols")
            .header("Sec-WebSocket-Protocol", "binary")
            .build()

        transport.connect(object : VmmConsoleTransport.Listener {
            override fun onOpen() { opened = true }
            override fun onChunk(chunk: ByteArray, isLastChunkOfFrame: Boolean) {
                receivedChunks += chunk to isLastChunkOfFrame
            }
            override fun onClosed(wasClean: Boolean) {}
            override fun onFailure(error: Throwable) { lastFailure = error }
        })
        assertNotNull(capturedListener)
        capturedListener!!.onOpen(fakeWebSocket, okHttpResp)
        assertTrue(opened)

        // 上行发送正常 & 超过 1 MiB 触发拒发与关闭？先测正常发送，再测下行分片
        transport.send(byteArrayOf(1, 2, 3))
        assertEquals(1, sentFrames.size)

        // 下行 600 KiB 帧 -> 256 KiB + 256 KiB + 88 KiB
        val bigFrame = ByteArray(600 * 1024) { (it % 127).toByte() }
        capturedListener!!.onMessage(fakeWebSocket, ByteString.of(*bigFrame))
        assertEquals(3, receivedChunks.size)
        assertEquals(262_144, receivedChunks[0].first.size)
        assertFalse(receivedChunks[0].second)
        assertEquals(262_144, receivedChunks[1].first.size)
        assertFalse(receivedChunks[1].second)
        assertEquals(bigFrame.size - 524_288, receivedChunks[2].first.size)
        assertTrue(receivedChunks[2].second)

        // 确认分片释放计数
        receivedChunks.forEach { (chunk, isLast) ->
            transport.acknowledgeReceivedChunk(chunk.size, isLast)
        }

        // 连续未确认达到第 5 帧（超过 4 帧硬限制）主动关闭连接
        repeat(4) {
            capturedListener!!.onMessage(fakeWebSocket, ByteString.of(1, 2))
        }
        assertNull(lastFailure)
        capturedListener!!.onMessage(fakeWebSocket, ByteString.of(3, 4))
        assertTrue(socketClosed)
        assertEquals(VmmConsoleError.QUEUE_FULL, (lastFailure as? VmmConsoleException)?.error)

        // 关闭后拒绝发送和再次拉取资源
        try {
            transport.send(byteArrayOf(9))
            fail("Expected CLOSED after close")
        } catch (ex: VmmConsoleException) {
            assertEquals(VmmConsoleError.CLOSED, ex.error)
        }
        try {
            transport.fetchResource(policy.documentUrl)
            fail("Expected CLOSED on fetchResource after close")
        } catch (ex: VmmConsoleException) {
            assertEquals(VmmConsoleError.CLOSED, ex.error)
        }

        // 单条上行超过 1 MiB 与单帧下行超过 32 MiB 均拒绝并关闭
        var oversizedListener: WebSocketListener? = null
        var oversizedClosed = false
        val oversizedTransport = DsmVmmConsoleTransport(
            policy = policy,
            cookie = "SYNTHETIC_SID",
            resourceLoader = VmmConsoleResourceLoader { _, _, _ -> loaderResponse },
            socketFactory = VmmConsoleSocketFactory { _, listener ->
                oversizedListener = listener
                object : VmmConsoleSocketHandle {
                    override fun sendBinary(bytes: ByteArray): Boolean = true
                    override fun close(code: Int, reason: String?): Boolean {
                        oversizedClosed = true
                        return true
                    }
                }
            },
        )
        var oversizedFailure: Throwable? = null
        oversizedTransport.connect(object : VmmConsoleTransport.Listener {
            override fun onOpen() {}
            override fun onChunk(chunk: ByteArray, isLastChunkOfFrame: Boolean) {}
            override fun onClosed(wasClean: Boolean) {}
            override fun onFailure(error: Throwable) { oversizedFailure = error }
        })
        oversizedListener!!.onOpen(fakeWebSocket, okHttpResp)
        try {
            oversizedTransport.send(ByteArray(1_048_577))
            fail("Expected QUEUE_FULL for >1 MiB uplink")
        } catch (ex: VmmConsoleException) {
            assertEquals(VmmConsoleError.QUEUE_FULL, ex.error)
        }
        assertTrue(oversizedClosed)

        oversizedClosed = false
        oversizedFailure = null
        var largeDownListener: WebSocketListener? = null
        val largeDownTransport = DsmVmmConsoleTransport(
            policy = policy,
            cookie = "SYNTHETIC_SID",
            resourceLoader = VmmConsoleResourceLoader { _, _, _ -> loaderResponse },
            socketFactory = VmmConsoleSocketFactory { _, listener ->
                largeDownListener = listener
                object : VmmConsoleSocketHandle {
                    override fun sendBinary(bytes: ByteArray): Boolean = true
                    override fun close(code: Int, reason: String?): Boolean {
                        oversizedClosed = true
                        return true
                    }
                }
            },
        )
        largeDownTransport.connect(object : VmmConsoleTransport.Listener {
            override fun onOpen() {}
            override fun onChunk(chunk: ByteArray, isLastChunkOfFrame: Boolean) {}
            override fun onClosed(wasClean: Boolean) {}
            override fun onFailure(error: Throwable) { oversizedFailure = error }
        })
        largeDownListener!!.onOpen(fakeWebSocket, okHttpResp)
        largeDownListener!!.onMessage(fakeWebSocket, ByteString.of(*ByteArray(32 * 1024 * 1024 + 1)))
        assertTrue(oversizedClosed)
        assertEquals(VmmConsoleError.QUEUE_FULL, (oversizedFailure as? VmmConsoleException)?.error)
    }

    @Test
    fun `VmmRepository openConsole 校验运行态、is_online 与 Default 键盘布局回退`() = runBlocking {
        val caps = mapOf(
            "SYNO.Virtualization.Guest" to ApiCapability("SYNO.Virtualization.Guest", "entry.cgi", 1, 2, "JSON"),
            "SYNO.Virtualization.Setting.General" to ApiCapability("SYNO.Virtualization.Setting.General", "entry.cgi", 1, 1, "JSON"),
        )
        val guest = VmmGuestItem("vm-1", "LinuxBox", "running", 2, 2048L, "")

        // Default 键盘布局解析为 Setting.General.get v1
        val wsDefaultKb = workspaceWith(caps) { _, body ->
            when {
                body.contains("method=list") ->
                    """{"success":true,"data":{"guests":[{"guest_id":"vm-1","name":"LinuxBox","status":"running","vcpu_num":2,"vram_size":2097152}]}}"""
                body.contains("SYNO.Virtualization.Guest") && body.contains("method=get") ->
                    """{"success":true,"data":{"guest_id":"vm-1","name":"LinuxBox","is_online":true,"kb_layout":"Default"}}"""
                body.contains("SYNO.Virtualization.Setting.General") && body.contains("method=get") ->
                    """{"success":true,"data":{"kb_layout":"en-us"}}"""
                else -> """{"success":false,"error":{"code":101}}"""
            }
        }
        val repo = VmmRepository(wsDefaultKb)
        assertTrue(repo.supportsConsole())
        val consoleSession = repo.openConsole(guest)
        assertTrue(consoleSession.policy.documentUrl.contains("kb_layout=en-us"))
        consoleSession.transport.close()

        // 缺少 Setting.General 且 kb_layout=Default 时失败
        val wsMissingGeneral = workspaceWith(
            mapOf("SYNO.Virtualization.Guest" to ApiCapability("SYNO.Virtualization.Guest", "entry.cgi", 1, 2, "JSON")),
        ) { _, body ->
            if (body.contains("method=list")) {
                """{"success":true,"data":{"guests":[{"guest_id":"vm-1","name":"LinuxBox","status":"running","vcpu_num":2,"vram_size":2097152}]}}"""
            } else {
                """{"success":true,"data":{"guest_id":"vm-1","name":"LinuxBox","is_online":true,"kb_layout":"Default"}}"""
            }
        }
        try {
            VmmRepository(wsMissingGeneral).openConsole(guest)
            fail("Expected failure when Setting.General is missing")
        } catch (ex: DsmFailure) {
            assertEquals(DsmErrorKind.FEATURE_UNSUPPORTED, ex.kind)
        }

        // is_online=false 时拒绝打开
        val wsOffline = workspaceWith(caps) { _, body ->
            if (body.contains("method=list")) {
                """{"success":true,"data":{"guests":[{"guest_id":"vm-1","name":"LinuxBox","status":"running","vcpu_num":2,"vram_size":2097152}]}}"""
            } else {
                """{"success":true,"data":{"guest_id":"vm-1","name":"LinuxBox","is_online":false,"kb_layout":"en-us"}}"""
            }
        }
        try {
            VmmRepository(wsOffline).openConsole(guest)
            fail("Expected failure when VM is offline")
        } catch (ex: DsmFailure) {
            assertEquals(DsmErrorKind.INVALID_RESPONSE, ex.kind)
        }
    }

    @Test
    fun `超过16个并发静态资源排队完成且404非致命错误不中断控制台`() = runBlocking {
        val policy = VmmConsolePolicy(
            baseUrl = "https://example.invalid:5001",
            machineId = "vm-1",
            name = "Synthetic",
            keyboardLayout = "en-us",
        )
        val transport = DsmVmmConsoleTransport(
            policy = policy,
            cookie = "SYNTHETIC_COOKIE",
            resourceLoader = VmmConsoleResourceLoader { _, accept, _ ->
                delay(5)
                ConsoleHttpResponse(
                    statusCode = 200,
                    mediaType = accept,
                    bytes = byteArrayOf(1, 2, 3, 4),
                    serverPolicy = null,
                )
            },
            socketFactory = VmmConsoleSocketFactory { _, _ ->
                object : VmmConsoleSocketHandle {
                    override fun sendBinary(bytes: ByteArray): Boolean = true
                    override fun close(code: Int, reason: String?): Boolean = true
                }
            },
        )
        try {
            val urls = (0 until 24).map { idx ->
                val rel = if (idx == 0) "app/sounds/bell.mp3" else "app/images/icon-$idx.png"
                "https://example.invalid:5001/webman/3rdparty/Virtualization/noVNC/$rel"
            }
            val loaded = coroutineScope {
                urls.map { url -> async { transport.fetchResource(url) } }
                    .map { deferred -> deferred.await() }
            }
            assertEquals(24, loaded.size)
            assertTrue(loaded.any { it.mediaType == "audio/mpeg" })
        } finally {
            transport.close()
        }

        // 404 资源缺失不是致命错误，认证失效与证书不受信任仍判定为致命错误
        assertFalse(
            VmmConsoleController.isFatalResourceError(
                VmmConsoleException(
                    VmmConsoleError.UNAVAILABLE,
                    DsmFailure(404, "Not found", "Retry", kind = DsmErrorKind.CONNECTION_FAILED),
                ),
            ),
        )
        assertTrue(
            VmmConsoleController.isFatalResourceError(
                VmmConsoleException(
                    VmmConsoleError.UNAVAILABLE,
                    DsmFailure(401, "Session expired", "Sign in", isAuthenticationFailure = true, kind = DsmErrorKind.SESSION_EXPIRED),
                ),
            ),
        )
        assertTrue(
            VmmConsoleController.isFatalResourceError(
                VmmConsoleException(
                    VmmConsoleError.UNAVAILABLE,
                    DsmFailure(null, "Untrusted", "Trust", kind = DsmErrorKind.TLS_UNTRUSTED),
                ),
            ),
        )
    }
}
