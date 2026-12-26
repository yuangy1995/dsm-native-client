package io.github.qwertyuiop1995.dsmnativeclient.network

import io.github.qwertyuiop1995.dsmnativeclient.domain.ApiCapability
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmErrorKind
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmSession
import io.github.qwertyuiop1995.dsmnativeclient.domain.NasProfile
import java.io.ByteArrayOutputStream
import java.io.IOException
import java.io.InputStream
import java.io.File
import java.io.OutputStream
import java.net.URI
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.intOrNull
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import okhttp3.Call
import okhttp3.Callback
import okhttp3.FormBody
import okhttp3.HttpUrl.Companion.toHttpUrl
import okhttp3.MultipartBody
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener

/**
 * DSM WebAPI 的统一传输层。请求正文、SID、令牌和用户数据不会写入日志。
 */
class DsmApiClient(
    private val http: OkHttpClient = OkHttpClient.Builder()
        .followRedirects(false)
        .followSslRedirects(false)
        // 写请求结果未知时必须先回读，不能由传输层自动重放。
        .retryOnConnectionFailure(false)
        .build(),
    private val json: Json = Json { ignoreUnknownKeys = true },
    private val authorizeRequest: (String) -> Unit = {},
    private val onAccessFailure: () -> Unit = {},
) {
    internal fun quickConnectResolver() = DsmQuickConnectResolver(http)
    internal fun authorized(check: (String) -> Unit, onFailure: () -> Unit = {}): DsmApiClient =
        DsmApiClient(http, json, { name -> authorizeRequest(name); check(name) },
            { onAccessFailure(); onFailure() })

    internal fun openWebSocket(
        request: Request,
        listener: WebSocketListener,
        apiName: String = "SYNO.Chat.Channel",
    ): WebSocket {
        authorizeRequest(apiName)
        return http.newWebSocket(request, listener)
    }

    /** 仅向受控控制台资源拉取静态资源；凭据仅走请求头且绝不跟随重定向。 */
    internal suspend fun readProtectedConsoleResource(
        profile: NasProfile,
        session: DsmSession,
        url: String,
        acceptMediaType: String,
        maxBytes: Long,
        apiName: String = "SYNO.Virtualization.Guest",
    ): ConsoleHttpResponse = withContext(Dispatchers.IO) {
        authorizeRequest(apiName)
        require(maxBytes > 0) { "Max console resource bytes must be positive" }
        val expectedBase = endpoint(profile).toHttpUrl()
        val parsedUrl = url.toHttpUrl()
        if (parsedUrl.scheme != "https" ||
            parsedUrl.host != expectedBase.host ||
            parsedUrl.port != expectedBase.port
        ) {
            throw DsmFailure(
                null,
                "The console resource address is not allowed",
                "Close the console and try again.",
                kind = DsmErrorKind.INVALID_RESPONSE,
            )
        }
        val request = Request.Builder()
            .url(parsedUrl)
            .get()
            .header("Accept", acceptMediaType)
            .header("Cache-Control", "no-store")
            .header("User-Agent", "LanStash-Android/0.1")
            .header("Cookie", "id=${session.sid}")
            .apply {
                session.synoToken?.takeIf { it.isNotBlank() }?.let { header("X-SYNO-TOKEN", it) }
            }
            .build()
        http.newCall(request).await().use { response ->
            if (response.code in 300..399) {
                throw DsmFailure(
                    response.code,
                    "The NAS returned an unexpected redirect",
                    "Close the console and try again.",
                    kind = DsmErrorKind.INVALID_RESPONSE,
                )
            }
            if (!response.isSuccessful) {
                throw reportAccessFailure(httpFailure(response.code))
            }
            val body = response.body ?: throw invalidBinaryResponse()
            val declared = body.contentLength()
            if (declared > maxBytes) {
                throw invalidBinaryResponse()
            }
            val output = ByteArrayOutputStream()
            var total = 0L
            body.byteStream().use { input ->
                val buffer = ByteArray(DEFAULT_BUFFER_SIZE)
                while (true) {
                    currentCoroutineContext().ensureActive()
                    val count = input.read(buffer)
                    if (count < 0) break
                    val nextTotal = total + count
                    if (nextTotal > maxBytes) {
                        throw invalidBinaryResponse()
                    }
                    output.write(buffer, 0, count)
                    total = nextTotal
                }
            }
            val mediaType = response.header("Content-Type")
                ?.substringBefore(';')
                ?.trim()
                ?.lowercase()
            val csp = response.header("Content-Security-Policy")
            ConsoleHttpResponse(
                statusCode = response.code,
                mediaType = mediaType,
                serverPolicy = csp,
                bytes = output.toByteArray(),
            )
        }
    }

    fun endpoint(profile: NasProfile): String {
        val raw = profile.address.trim()
        if (raw.endsWith("://")) {
            throw DsmFailure(
                null,
                "NAS host is missing",
                "Enter a complete NAS address.",
                kind = DsmErrorKind.INVALID_ADDRESS,
            )
        }
        val uri = runCatching {
            URI(if ("://" in raw) raw else "https://$raw")
        }.getOrElse {
            throw DsmFailure(
                null,
                "NAS address is invalid",
                "Check the address and try again.",
                kind = DsmErrorKind.INVALID_ADDRESS,
            )
        }
        val scheme = uri.scheme?.lowercase()
        if (scheme != "https" && !(BuildPolicy.allowCleartext && scheme == "http")) {
            throw DsmFailure(
                null,
                "Only HTTPS connections are supported",
                "Use the HTTPS address of the NAS.",
                kind = DsmErrorKind.INSECURE_ADDRESS,
            )
        }
        val host = uri.host?.takeIf { it.isNotBlank() }
            ?: throw DsmFailure(
                null,
                "NAS host is missing",
                "Enter a complete NAS address.",
                kind = DsmErrorKind.INVALID_ADDRESS,
            )
        val port = profile.port ?: if (uri.port > 0) uri.port else -1
        val authority = if (port > 0) "$host:$port" else host
        val basePath = uri.path?.trimEnd('/').orEmpty()
        return "$scheme://$authority$basePath"
    }

    suspend fun discover(profile: NasProfile): Map<String, ApiCapability> {
        val parameters = mapOf(
            "api" to "SYNO.API.Info",
            "version" to "1",
            "method" to "query",
            "query" to "all",
        )
        val data = try {
            requireSuccess(request(profile = profile, path = "/webapi/entry.cgi", parameters = parameters))
        } catch (error: DsmFailure) {
            if (error.code in setOf(102, 103, 404, 410)) {
                requireSuccess(request(profile = profile, path = "/webapi/query.cgi", parameters = parameters))
            } else {
                throw error
            }
        }
        return data.entries.mapNotNull { (name, element) ->
            val value = element as? JsonObject ?: return@mapNotNull null
            val path = value.string("path")?.takeIf { it.isNotBlank() && !it.startsWith('/') && !it.contains("..") }
                ?: return@mapNotNull null
            val min = value.int("minVersion") ?: 1
            val max = value.int("maxVersion") ?: min
            if (min > max) return@mapNotNull null
            name to ApiCapability(name, path, min, max, value.string("requestFormat").orEmpty())
        }.toMap()
    }

    suspend fun login(
        profile: NasProfile,
        password: String,
        otp: String? = null,
        deviceName: String = "LanStash Android",
        deviceId: String? = null,
        capability: ApiCapability? = null,
    ): DsmSession {
        val resolvedVersion = capability?.version(7)?.coerceIn(3, 7) ?: 7
        val resolvedPath = capability?.resolvedApiPath() ?: "/webapi/auth.cgi"
        val normalizedOtp = otp?.trim()?.takeIf { it.isNotEmpty() }
        val parameters = buildMap {
            put("api", "SYNO.API.Auth")
            put("version", resolvedVersion.toString())
            put("method", "login")
            put("account", profile.username)
            put("passwd", password)
            put("session", "FileStation")
            put("format", "sid")
            if (resolvedVersion >= 6) {
                put("enable_syno_token", "yes")
                put("enable_device_token", "yes")
                put("device_name", deviceName)
                deviceId?.takeIf { it.isNotBlank() }?.let { put("device_id", it) }
            }
            normalizedOtp?.let { put("otp_code", it) }
        }
        val result = request(profile, resolvedPath, parameters)
        val data = requireSuccess(result, authenticationRequest = true, otpSubmitted = normalizedOtp != null)
        val sid = data.string("sid")
            ?: throw DsmFailure(
                null,
                "The NAS did not return a session",
                "Sign in again.",
                true,
                DsmErrorKind.SESSION_EXPIRED,
            )
        return DsmSession(
            profileId = profile.id,
            sid = sid,
            synoToken = data.string("synotoken"),
            deviceId = data.string("did") ?: deviceId,
        )
    }

    suspend fun logout(profile: NasProfile, session: DsmSession, capability: ApiCapability? = null) {
        val resolvedVersion = capability?.version(7)?.coerceIn(3, 7) ?: 7
        val resolvedPath = capability?.resolvedApiPath() ?: "/webapi/auth.cgi"
        runCatching {
            request(
                profile,
                resolvedPath,
                mapOf(
                    "api" to "SYNO.API.Auth",
                    "version" to resolvedVersion.toString(),
                    "method" to "logout",
                    "session" to "FileStation",
                ),
                session,
            )
        }
    }

    suspend fun call(
        profile: NasProfile,
        session: DsmSession,
        capability: ApiCapability,
        method: String,
        parameters: Map<String, String> = emptyMap(),
        oneShot: Boolean = false,
        preferredVersion: Int = capability.maxVersion,
    ): JsonObject {
        authorizeRequest(capability.name)
        val resolvedVersion = capability.version(preferredVersion)
        val requestParameters = buildMap {
            put("api", capability.name)
            put("version", resolvedVersion.toString())
            put("method", method)
            putAll(parameters)
        }
        val path = capability.resolvedApiPath()
        val reply = request(profile, path, requestParameters, session, oneShot = oneShot)
        if (oneShot && reply["success"]?.jsonPrimitive?.booleanOrNull == true && reply["error"] != null && reply["error"] != kotlinx.serialization.json.JsonNull) {
            throw DsmFailure(null, "The NAS returned a conflicting response", "Refresh the operation status.", kind = DsmErrorKind.INVALID_RESPONSE)
        }
        return requireSuccess(reply)
    }

    /**
     * 读取原始 DSM JSON 响应信封（适用于 SYNO.Core.Package.Installation.status 等顶层直接返回
     * finished/progress/success 且无 data 包裹的接口）；存在显式 DSM error 对象时仍按常规抛错。
     */
    internal suspend fun callEnvelope(
        profile: NasProfile,
        session: DsmSession,
        capability: ApiCapability,
        method: String,
        parameters: Map<String, String> = emptyMap(),
        oneShot: Boolean = false,
        preferredVersion: Int = capability.maxVersion,
    ): JsonObject {
        authorizeRequest(capability.name)
        val resolvedVersion = capability.version(preferredVersion)
        val requestParameters = buildMap {
            put("api", capability.name)
            put("version", resolvedVersion.toString())
            put("method", method)
            putAll(parameters)
        }
        val path = capability.resolvedApiPath()
        val reply = request(profile, path, requestParameters, session, oneShot = oneShot)
        val errorObj = reply["error"] as? JsonObject
        if (errorObj != null && reply["success"]?.jsonPrimitive?.booleanOrNull != true) {
            throw mapFailure(errorObj.int("code"))
        }
        return reply
    }

    /** 内部只读摘要使用已记录的 GET；凭据仅放请求头。 */
    internal suspend fun get(
        profile: NasProfile,
        session: DsmSession,
        capability: ApiCapability,
        method: String,
        parameters: Map<String, String>,
        preferredVersion: Int = capability.maxVersion,
    ): JsonObject {
        authorizeRequest(capability.name)
        val resolvedVersion = capability.version(preferredVersion)
        val path = capability.resolvedApiPath()
        return requireSuccess(request(profile, path, mapOf(
            "api" to capability.name, "version" to resolvedVersion.toString(), "method" to method,
        ) + parameters, session, get = true))
    }

    /** 通用一次性 multipart 上传（文件/照片/聊天附件/种子/SPK），凭据不进 URL。 */
    internal suspend fun uploadMultipart(
        profile: NasProfile,
        session: DsmSession,
        capability: ApiCapability,
        version: Int,
        method: String,
        formFields: Map<String, String>,
        filePartName: String,
        filename: String,
        contentType: String?,
        contentLength: Long,
        openInputStream: () -> InputStream,
        onProgress: (Long, Long) -> Unit = { _, _ -> },
        onContentRead: (UploadContentFingerprint) -> Unit = {},
        includeSidInForm: Boolean = true,
    ): JsonObject = withContext(Dispatchers.IO) {
        authorizeRequest(capability.name)
        require(contentLength >= 0) { "Upload content length must be non-negative" }
        val safeFilename = filename.replace(Regex("[\\r\\n\"]"), "_")
        val body = InputStreamRequestBody(contentType, contentLength, openInputStream, onProgress, onContentRead)
        val multipart = MultipartBody.Builder()
            .setType(MultipartBody.FORM)
            .addFormDataPart("api", capability.name)
            .addFormDataPart("version", version.toString())
            .addFormDataPart("method", method)
            .apply {
                if (includeSidInForm) {
                    addFormDataPart("_sid", session.sid)
                    session.synoToken?.takeIf(String::isNotBlank)?.let {
                        addFormDataPart("SynoToken", it)
                    }
                }
                formFields.forEach { (k, v) -> addFormDataPart(k, v) }
            }
            .addFormDataPart(filePartName, safeFilename, body)
            .build()
        val url = "${endpoint(profile)}${capability.resolvedApiPath()}".toHttpUrl().newBuilder()
            .addQueryParameter("api", capability.name)
            .addQueryParameter("version", version.toString())
            .addQueryParameter("method", method)
            .build()
        val request = Request.Builder()
            .url(url)
            .post(OneShotRequestBody(multipart))
            .header("Accept", "application/json")
            .header("User-Agent", "LanStash-Android/0.1")
            .header("Cookie", "id=${session.sid}")
            .apply {
                session.synoToken?.takeIf(String::isNotBlank)?.let { header("X-SYNO-TOKEN", it) }
            }
            .build()
        http.newCall(request).await().use { response ->
            val text = response.body?.string().orEmpty()
            if (!response.isSuccessful) throw reportAccessFailure(httpFailure(response.code))
            val envelope = runCatching { json.parseToJsonElement(text).jsonObject }
                .getOrElse { throw invalidBinaryResponse() }
            if (envelope["success"]?.jsonPrimitive?.booleanOrNull == true &&
                envelope["error"] != null && envelope["error"] != kotlinx.serialization.json.JsonNull
            ) {
                throw invalidBinaryResponse()
            }
            requireSuccess(envelope)
        }
    }

    suspend fun upload(
        profile: NasProfile,
        session: DsmSession,
        capability: ApiCapability,
        destinationPath: String,
        filename: String,
        contentType: String?,
        contentLength: Long,
        overwrite: Boolean,
        openInputStream: () -> InputStream,
        onProgress: (Long, Long) -> Unit,
        onContentRead: (UploadContentFingerprint) -> Unit = {},
        isCancelled: () -> Boolean = { false },
    ): JsonObject = withContext(Dispatchers.IO) {
        authorizeRequest(capability.name)
        require(contentLength >= 0) { "Upload content length is required" }
        val resolvedVersion = capability.version(2)
        val fields = buildList {
            add("api" to capability.name)
            add("version" to resolvedVersion.toString())
            add("method" to "upload")
            add("_sid" to session.sid)
            add("path" to destinationPath)
            add("create_parents" to "false")
            add("overwrite" to overwrite.toString())
            session.synoToken?.takeIf { it.isNotBlank() }?.let {
                add("SynoToken" to it)
                add("synotoken" to it)
            }
        }
        // DSM 要求文件二进制部分位于 multipart 正文末尾，且不使用分片级 Content-Length。
        val multipart = ExactLengthMultipartRequestBody(
            fields = fields,
            filePartName = "file",
            filename = filename,
            fileLength = contentLength,
            openInputStream = openInputStream,
            onProgress = onProgress,
            onContentRead = onContentRead,
            isCancelled = isCancelled,
        )
        val relativePath = if (capability.path.startsWith('/')) {
            capability.path
        } else {
            "/webapi/${capability.path}"
        }
        val requestUrl = "${endpoint(profile)}$relativePath".toHttpUrl().newBuilder()
            .addQueryParameter("api", capability.name)
            .addQueryParameter("version", resolvedVersion.toString())
            .addQueryParameter("method", "upload")
            .build()
        val request = Request.Builder()
            .url(requestUrl)
            .post(multipart)
            .header("Accept", "application/json")
            .header("User-Agent", "LanStash-Android/0.1")
            .header("Cookie", "id=${session.sid}")
            .apply {
                session.synoToken?.takeIf { it.isNotBlank() }?.let {
                    header("X-SYNO-TOKEN", it)
                }
            }
            .build()
        http.newCall(request).await().use { response ->
            val text = response.body?.string().orEmpty()
            if (!response.isSuccessful) {
                throw reportAccessFailure(httpFailure(response.code))
            }
            requireSuccess(
                runCatching { json.parseToJsonElement(text).jsonObject }
                    .getOrElse {
                        throw DsmFailure(
                            null,
                            "The NAS returned an unrecognized upload response",
                            "Refresh the folder and check whether the file was uploaded.",
                            kind = DsmErrorKind.INVALID_RESPONSE,
                        )
                    },
            )
        }
    }

    suspend fun readBinary(
        profile: NasProfile,
        session: DsmSession,
        capability: ApiCapability,
        preferredVersion: Int,
        method: String,
        parameters: Map<String, String>,
        maximumBytes: Long,
        range: LongRange? = null,
    ): ByteArray = withContext(Dispatchers.IO) {
        authorizeRequest(capability.name)
        require(maximumBytes in 1..MAX_BINARY_RESPONSE_BYTES)
        val request = binaryRequest(
            profile = profile,
            session = session,
            capability = capability,
            preferredVersion = preferredVersion,
            method = method,
            parameters = parameters,
            range = range,
        )
        http.newCall(request).await().use { response ->
            val rangeBytes = validateBinaryResponse(response, maximumBytes, range)
            val body = response.body ?: throw invalidBinaryResponse()
            body.contentLength().takeIf { it >= 0 }?.let { length ->
                if (length > maximumBytes) throw binaryTooLarge()
                if (rangeBytes != null && length != rangeBytes) throw invalidBinaryResponse()
            }
            val output = java.io.ByteArrayOutputStream()
            var total = 0L
            body.byteStream().use { input ->
                val buffer = ByteArray(DEFAULT_BUFFER_SIZE)
                while (true) {
                    val count = input.read(buffer)
                    if (count < 0) break
                    val nextTotal = total + count
                    if (nextTotal > maximumBytes) throw binaryTooLarge()
                    if (rangeBytes != null && nextTotal > rangeBytes) {
                        throw invalidBinaryResponse()
                    }
                    output.write(buffer, 0, count)
                    total = nextTotal
                }
            }
            if (rangeBytes != null && total != rangeBytes) throw invalidBinaryResponse()
            output.toByteArray()
        }
    }

    /** 发送 Range: bytes=0-0 探测受保护二进制流的总长度，凭据仅走 Header。 */
    suspend fun probeBinaryTotalLength(
        profile: NasProfile,
        session: DsmSession,
        capability: ApiCapability,
        preferredVersion: Int,
        method: String,
        parameters: Map<String, String>,
    ): Long? = withContext(Dispatchers.IO) {
        authorizeRequest(capability.name)
        val request = binaryRequest(
            profile = profile,
            session = session,
            capability = capability,
            preferredVersion = preferredVersion,
            method = method,
            parameters = parameters,
            range = 0L..0L,
        )
        http.newCall(request).await().use { response ->
            if (!response.isSuccessful) throw reportAccessFailure(httpFailure(response.code))
            if (response.code == 206) {
                val contentRange = response.header("Content-Range")?.trim().orEmpty()
                val match = CONTENT_RANGE_PATTERN.matchEntire(contentRange)
                match?.groupValues?.getOrNull(3)?.takeIf { it != "*" }?.toLongOrNull()
            } else {
                response.body?.contentLength()?.takeIf { it > 0 }
            }
        }
    }

    suspend fun downloadBinaryToFile(
        profile: NasProfile,
        session: DsmSession,
        capability: ApiCapability,
        preferredVersion: Int,
        method: String,
        parameters: Map<String, String>,
        destination: File,
        expectedBytes: Long?,
        maximumBytes: Long,
        onProgress: (Long, Long?) -> Unit = { _, _ -> },
    ): Long {
        authorizeRequest(capability.name)
        try {
            destination.parentFile?.mkdirs()
            return destination.outputStream().buffered().use { output ->
                downloadBinaryToOutput(
                    profile = profile,
                    session = session,
                    capability = capability,
                    preferredVersion = preferredVersion,
                    method = method,
                    parameters = parameters,
                    output = output,
                    expectedBytes = expectedBytes,
                    maximumBytes = maximumBytes,
                    onProgress = onProgress,
                )
            }
        } catch (error: Throwable) {
            destination.delete()
            throw error
        }
    }

    suspend fun downloadBinaryToOutput(
        profile: NasProfile,
        session: DsmSession,
        capability: ApiCapability,
        preferredVersion: Int,
        method: String,
        parameters: Map<String, String>,
        output: OutputStream,
        expectedBytes: Long?,
        maximumBytes: Long? = null,
        range: LongRange? = null,
        initialBytes: Long = 0,
        onProgress: (Long, Long?) -> Unit = { _, _ -> },
    ): Long = withContext(Dispatchers.IO) {
        authorizeRequest(capability.name)
        maximumBytes?.let { require(it in 1..MAX_STREAM_RESPONSE_BYTES) }
        require(initialBytes >= 0)
        expectedBytes?.takeIf { it >= 0 }?.let { expected ->
            if (maximumBytes != null && expected > maximumBytes) throw binaryTooLarge()
            if (initialBytes > expected) throw downloadLengthMismatch()
        }
        val request = binaryRequest(
            profile = profile,
            session = session,
            capability = capability,
            preferredVersion = preferredVersion,
            method = method,
            parameters = parameters,
            range = range,
        )
        http.newCall(request).await().use { response ->
            val rangeBytes = validateBinaryResponse(
                response,
                maximumBytes ?: MAX_ERROR_RESPONSE_BYTES,
                range = range,
                expectedBytes = expectedBytes,
            )
            val body = response.body ?: throw invalidBinaryResponse()
            val declared = body.contentLength().takeIf { it >= 0 }
            val remainingExpected = expectedBytes
                ?.takeIf { it >= 0 }
                ?.let { it - initialBytes }
            val responseLimit = remainingExpected ?: rangeBytes
            if (declared != null && responseLimit != null && declared != responseLimit) {
                throw binaryBodyLengthMismatch(expectedBytes)
            }
            if (maximumBytes != null && declared != null && declared > maximumBytes) {
                throw binaryTooLarge()
            }
            var total = 0L
            var lastReportAt = 0L
            body.byteStream().use { input ->
                val buffer = ByteArray(STREAM_BUFFER_BYTES)
                while (true) {
                    currentCoroutineContext().ensureActive()
                    val count = input.read(buffer)
                    if (count < 0) break
                    val countBytes = count.toLong()
                    if (responseLimit != null &&
                        (total > responseLimit || countBytes > responseLimit - total)
                    ) {
                        throw binaryBodyLengthMismatch(expectedBytes)
                    }
                    if (maximumBytes != null &&
                        (total > maximumBytes || countBytes > maximumBytes - total)
                    ) {
                        throw binaryTooLarge()
                    }
                    val nextTotal = total + count
                    output.write(buffer, 0, count)
                    total = nextTotal
                    val now = System.currentTimeMillis()
                    val finalTotal = expectedBytes ?: declared?.let { initialBytes + it }
                    if (now - lastReportAt >= 120L || (finalTotal != null && initialBytes + total >= finalTotal)) {
                        lastReportAt = now
                        onProgress(initialBytes + total, finalTotal)
                    }
                }
            }
            output.flush()
            if (rangeBytes != null && total != rangeBytes) {
                throw binaryBodyLengthMismatch(expectedBytes)
            }
            if (remainingExpected != null && total != remainingExpected) throw downloadLengthMismatch()
            initialBytes + total
        }
    }

    private fun binaryRequest(
        profile: NasProfile,
        session: DsmSession,
        capability: ApiCapability,
        preferredVersion: Int,
        method: String,
        parameters: Map<String, String>,
        range: LongRange?,
    ): Request {
        val relativePath = if (capability.path.startsWith('/')) {
            capability.path
        } else {
            "/webapi/${capability.path}"
        }
        val url = "${endpoint(profile)}$relativePath".toHttpUrl().newBuilder()
            .addQueryParameter("api", capability.name)
            .addQueryParameter("version", capability.version(preferredVersion).toString())
            .addQueryParameter("method", method)
            .apply {
                parameters.forEach(::addQueryParameter)
            }
            .build()
        return Request.Builder()
            .url(url)
            .get()
            .header("Accept", "application/octet-stream, image/*, application/pdf, text/plain")
            .header("User-Agent", "LanStash-Android/0.1")
            .header("Cookie", "id=${session.sid}")
            .apply {
                session.synoToken?.takeIf { it.isNotBlank() }?.let {
                    header("X-SYNO-TOKEN", it)
                }
                range?.let { header("Range", "bytes=${it.first}-${it.last}") }
            }
            .build()
    }

    private fun validateBinaryResponse(
        response: Response,
        maximumBytes: Long,
        range: LongRange?,
        expectedBytes: Long? = null,
    ): Long? {
        if (!response.isSuccessful) throw reportAccessFailure(httpFailure(response.code))
        val contentType = response.header("Content-Type").orEmpty().lowercase()
        if (contentType.contains("application/json") || contentType.contains("text/html")) {
            val text = response.body?.source()?.let { source ->
                source.request(minOf(maximumBytes, 1_048_576L))
                source.buffer.clone().readUtf8(minOf(source.buffer.size, 1_048_576L))
            }.orEmpty()
            val envelope = runCatching { json.parseToJsonElement(text).jsonObject }.getOrNull()
            if (envelope != null) requireSuccess(envelope)
            throw invalidBinaryResponse()
        }
        if (range != null) {
            if (response.code != 206) throw invalidBinaryResponse()
            val contentRange = response.header("Content-Range")
                ?: throw invalidBinaryResponse()
            val match = CONTENT_RANGE_PATTERN.matchEntire(contentRange.trim())
                ?: throw invalidBinaryResponse()
            val start = match.groupValues[1].toLongOrNull() ?: throw invalidBinaryResponse()
            val end = match.groupValues[2].toLongOrNull() ?: throw invalidBinaryResponse()
            val totalToken = match.groupValues[3]
            val total = if (totalToken == "*") {
                null
            } else {
                totalToken.toLongOrNull() ?: throw invalidBinaryResponse()
            }
            if (start != range.first || end < start || end != range.last) {
                throw invalidBinaryResponse()
            }
            if (total != null && total <= end) throw invalidBinaryResponse()
            expectedBytes?.takeIf { it >= 0 }?.let { expected ->
                if (total != expected) throw invalidBinaryResponse()
            }
            val distance = end - start
            if (distance == Long.MAX_VALUE) throw invalidBinaryResponse()
            return distance + 1
        } else {
            if (response.code == 206 || response.header("Content-Range") != null) {
                throw invalidBinaryResponse()
            }
        }
        return null
    }

    private fun binaryTooLarge() = DsmFailure(
        null,
        "This file is too large to preview safely",
        "Download the file or use DSM to open it.",
        kind = DsmErrorKind.PREVIEW_TOO_LARGE,
    )

    private fun invalidBinaryResponse() = DsmFailure(
        null,
        "The NAS returned an invalid preview response",
        "Close the preview and try again.",
        kind = DsmErrorKind.INVALID_RESPONSE,
    )

    private fun binaryBodyLengthMismatch(expectedBytes: Long?) =
        if (expectedBytes != null && expectedBytes >= 0) {
            downloadLengthMismatch()
        } else {
            invalidBinaryResponse()
        }

    private fun downloadLengthMismatch() = DsmFailure(
        null,
        "The downloaded file size did not match",
        "Delete the incomplete file and try again.",
        kind = DsmErrorKind.DOWNLOAD_LENGTH_MISMATCH,
    )

    suspend fun call(
        profile: NasProfile,
        session: DsmSession,
        api: String,
        version: Int,
        method: String,
        parameters: Map<String, String> = emptyMap(),
        path: String = "/webapi/entry.cgi",
    ): JsonObject {
        authorizeRequest(api)
        val requestParameters = buildMap {
            put("api", api)
            put("version", version.toString())
            put("method", method)
            putAll(parameters)
        }
        return requireSuccess(request(profile, path, requestParameters, session))
    }

    private suspend fun request(
        profile: NasProfile,
        path: String,
        parameters: Map<String, String>,
        session: DsmSession? = null,
        get: Boolean = false,
        oneShot: Boolean = false,
    ): JsonObject = withContext(Dispatchers.IO) {
        val url = "${endpoint(profile)}$path".toHttpUrl().newBuilder().apply {
            if (get) parameters.forEach { (key, value) -> addQueryParameter(key, value) }
        }.build()
        val request = Request.Builder().url(url).apply {
            if (get) get() else post(FormBody.Builder().apply {
                parameters.forEach { (key, value) -> add(key, value) }
                session?.sid?.let { add("_sid", it) }
                session?.synoToken?.takeIf { it.isNotBlank() }?.let { add("SynoToken", it) }
            }.build().let { body ->
                if (oneShot) OneShotRequestBody(body) else body
            })
        }
            .header("Accept", "application/json")
            .header("User-Agent", "LanStash-Android/0.1")
            .apply {
                session?.sid?.let { header("Cookie", "id=$it") }
                session?.synoToken?.takeIf { it.isNotBlank() }?.let {
                    header("X-SYNO-TOKEN", it)
                }
            }
            .build()
        val response = http.newCall(request).await()
        response.use {
            val text = it.body?.string().orEmpty()
            if (!it.isSuccessful) {
                throw reportAccessFailure(httpFailure(it.code))
            }
            runCatching { json.parseToJsonElement(text).jsonObject }
                .getOrElse {
                    throw DsmFailure(
                        null,
                        "The NAS returned an unrecognized response",
                        "Make sure the address points to DSM and try again.",
                        kind = DsmErrorKind.INVALID_RESPONSE,
                    )
                }
        }
    }

    private fun requireSuccess(
        envelope: JsonObject,
        authenticationRequest: Boolean = false,
        otpSubmitted: Boolean = false,
    ): JsonObject {
        if (envelope["success"]?.jsonPrimitive?.booleanOrNull == true) {
            return when (val data = envelope["data"]) {
                is JsonObject -> data
                is kotlinx.serialization.json.JsonArray -> JsonObject(mapOf("_array" to data))
                else -> {
                    // 部分 DSM 接口（如套件安装 install/upgrade/status）将 taskid/progress/finished 直接放在顶层。
                    val topLevel = envelope.filterKeys { it != "success" }
                    if (topLevel.isEmpty()) JsonObject(emptyMap()) else JsonObject(topLevel)
                }
            }
        }
        val code = (envelope["error"] as? JsonObject)?.int("code")
        throw mapFailure(code, authenticationRequest, otpSubmitted)
    }

    private fun mapFailure(
        code: Int?,
        authenticationRequest: Boolean = false,
        otpSubmitted: Boolean = false,
    ): DsmFailure = reportAccessFailure(dsmApiFailure(code, authenticationRequest, otpSubmitted))

    private fun reportAccessFailure(failure: DsmFailure): DsmFailure = failure.also {
        if (it.kind == DsmErrorKind.PERMISSION_DENIED || it.kind == DsmErrorKind.SESSION_EXPIRED) onAccessFailure()
    }

    private suspend fun Call.await(): Response = suspendCancellableCoroutine { continuation ->
        continuation.invokeOnCancellation { cancel() }
        enqueue(object : Callback {
            override fun onFailure(call: Call, e: IOException) {
                if (continuation.isCancelled) return
                val review = e.findCertificateReview()
                continuation.resumeWithException(
                    DsmFailure(
                        null,
                        "Could not connect to the NAS",
                        "Check the network connection and NAS address.",
                        kind = when {
                            e is LocalNetworkPermissionException -> DsmErrorKind.LOCAL_NETWORK_PERMISSION_REQUIRED
                            review != null || e is javax.net.ssl.SSLException -> DsmErrorKind.TLS_UNTRUSTED
                            else -> DsmErrorKind.CONNECTION_FAILED
                        },
                        certificateReview = review,
                    )
                )
            }

            override fun onResponse(call: Call, response: Response) {
                continuation.resume(response)
            }
        })
    }

    private object BuildPolicy {
        // Debug 也保持 HTTPS，避免测试配置意外进入正式行为。
        const val allowCleartext = false
    }

    private companion object {
        const val MAX_BINARY_RESPONSE_BYTES = 256L * 1024L * 1024L
        const val MAX_STREAM_RESPONSE_BYTES = 1024L * 1024L * 1024L * 1024L
        const val MAX_ERROR_RESPONSE_BYTES = 1024L * 1024L
        const val STREAM_BUFFER_BYTES = 64 * 1024
        val CONTENT_RANGE_PATTERN = Regex("bytes\\s+(\\d+)-(\\d+)/(\\d+|\\*)", RegexOption.IGNORE_CASE)
    }
}

internal data class ConsoleHttpResponse(
    val statusCode: Int,
    val mediaType: String?,
    val serverPolicy: String?,
    val bytes: ByteArray,
)

internal fun JsonObject.string(key: String): String? =
    (this[key] as? JsonPrimitive)?.contentOrNull

internal fun JsonObject.int(key: String): Int? =
    (this[key] as? JsonPrimitive)?.intOrNull

internal fun JsonObject.long(key: String): Long? =
    (this[key] as? JsonPrimitive)?.contentOrNull?.toLongOrNull()

internal fun JsonObject.bool(key: String): Boolean? =
    (this[key] as? JsonPrimitive)?.booleanOrNull

internal fun JsonObject.objectValue(key: String): JsonObject? =
    this[key] as? JsonObject

internal fun JsonObject.arrayValue(key: String): List<JsonElement> =
    (this[key] as? JsonArray)?.toList().orEmpty()
