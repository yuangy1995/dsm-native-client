package io.github.qwertyuiop1995.dsmnativeclient.feature.vms.console

import java.net.URI
import java.net.URLEncoder
import java.util.Locale
import java.util.UUID

/**
 * 固定原虚拟机与单窗口虚拟同源地址；不包含登录凭据，也不接受跨源资源或外部导航。
 */
class VmmConsolePolicy(
    baseUrl: String,
    machineId: String,
    name: String,
    keyboardLayout: String,
    val id: UUID = UUID.randomUUID(),
) {
    val idString: String = id.toString().lowercase(Locale.ROOT)
    val localOriginHost: String = "$idString.$LOCAL_HOST_SUFFIX"
    val documentOrigin: String
    val documentUrl: String
    val socketUrl: String
    val localDocumentUrl: String

    private val prefix: String
    private val docHost: String
    private val docPort: Int
    private val expectedSocketPath: String

    init {
        val origin = runCatching { URI(baseUrl.trim()) }.getOrNull()
            ?: throw VmmConsoleException(VmmConsoleError.INVALID_TARGET)
        val scheme = origin.scheme?.lowercase(Locale.ROOT)
        val host = origin.host?.takeIf { it.isNotBlank() }
        if (scheme != "https" ||
            host == null ||
            origin.rawUserInfo != null ||
            origin.rawQuery != null ||
            origin.rawFragment != null ||
            !isSegment(machineId) ||
            name.isEmpty() ||
            name.any { Character.isISOControl(it) } ||
            !isSegment(keyboardLayout) ||
            keyboardLayout == "Default"
        ) {
            throw VmmConsoleException(VmmConsoleError.INVALID_TARGET)
        }
        val alias = origin.rawPath?.trim('/').orEmpty()
        if (alias.isNotEmpty() && !isSegment(alias)) {
            throw VmmConsoleException(VmmConsoleError.INVALID_TARGET)
        }

        docHost = host
        docPort = origin.port
        val portSuffix = if (docPort > 0) ":$docPort" else ""
        documentOrigin = "https://$docHost$portSuffix"
        prefix = if (alias.isEmpty()) "" else "/$alias"

        val query = buildDocumentQuery(
            machineId = machineId,
            title = name,
            appId = idString,
            keyboardLayout = keyboardLayout,
            alias = alias,
        )
        val docPath = "$prefix/webman/3rdparty/Virtualization/noVNC/vnc.html"
        documentUrl = "$documentOrigin$docPath?$query"
        expectedSocketPath = "$prefix/synovirtualization/ws/$machineId"
        socketUrl = "wss://$docHost$portSuffix$expectedSocketPath?app_id=$idString"
        localDocumentUrl = "https://$localOriginHost$docPath?$query"
    }

    fun allowsNavigation(url: String): Boolean = url == localDocumentUrl

    fun remoteResource(localUrl: String): String {
        val parts = runCatching { URI(localUrl) }.getOrNull()
            ?: throw VmmConsoleException(VmmConsoleError.FORBIDDEN_RESOURCE)
        if (parts.scheme?.lowercase(Locale.ROOT) != "https" ||
            parts.host != localOriginHost ||
            parts.port != -1 ||
            parts.rawUserInfo != null ||
            parts.rawFragment != null
        ) {
            throw VmmConsoleException(VmmConsoleError.FORBIDDEN_RESOURCE)
        }
        val path = parts.rawPath.orEmpty()
        val query = parts.rawQuery?.let { "?$it" }.orEmpty()
        val remote = "$documentOrigin$path$query"
        if (mediaType(remote) == null) {
            throw VmmConsoleException(VmmConsoleError.FORBIDDEN_RESOURCE)
        }
        return remote
    }

    fun allowsSocket(candidateUrl: String): Boolean {
        val parts = runCatching { URI(candidateUrl) }.getOrNull() ?: return false
        val scheme = parts.scheme?.lowercase(Locale.ROOT)
        if (scheme !in SOCKET_SCHEMES ||
            parts.host != localOriginHost ||
            parts.rawUserInfo != null ||
            parts.rawFragment != null
        ) {
            return false
        }
        val expectedDefaultPort = if (scheme == "wss") 443 else 80
        if (parts.port != -1 && parts.port != expectedDefaultPort) {
            return false
        }
        return parts.rawPath == expectedSocketPath && parts.rawQuery == "app_id=$idString"
    }

    fun mediaType(url: String): String? {
        if (url == documentUrl) return "text/html"
        val parts = runCatching { URI(url) }.getOrNull() ?: return null
        val scheme = parts.scheme?.lowercase(Locale.ROOT)
        val effectivePort = if (parts.port > 0) parts.port else 443
        val docEffectivePort = if (docPort > 0) docPort else 443
        val rawPath = parts.rawPath ?: return null
        if (scheme != "https" ||
            parts.host != docHost ||
            effectivePort != docEffectivePort ||
            parts.rawUserInfo != null ||
            parts.rawFragment != null ||
            '%' in rawPath ||
            '\\' in rawPath ||
            rawPath.split('/').any { it == "." || it == ".." }
        ) {
            return null
        }
        val rawQuery = parts.rawQuery
        if (rawQuery != null) {
            if (!rawQuery.startsWith("v=") || '&' in rawQuery) return null
            val versionValue = rawQuery.removePrefix("v=")
            if (versionValue.length > 128 || !versionValue.all(::isVersionChar)) {
                return null
            }
        }

        val iconPrefix = "$prefix/webman/3rdparty/Virtualization/images/VirtualManagement_"
        if (rawPath.startsWith(iconPrefix) && rawPath.endsWith(".png")) {
            val sizeToken = rawPath.removePrefix(iconPrefix).removeSuffix(".png")
            return if (sizeToken in ALLOWED_ICON_SIZES) "image/png" else null
        }

        val root = "$prefix/webman/3rdparty/Virtualization/noVNC/"
        if (!rawPath.startsWith(root)) return null
        val relative = rawPath.removePrefix(root)
        if (relative == "app/sounds/bell.oga") return "audio/ogg"
        if (relative == "app/sounds/bell.mp3") return "audio/mpeg"
        if (relative.startsWith("app/locale/") && relative.endsWith(".json")) {
            val locale = relative.removePrefix("app/locale/").removeSuffix(".json")
            return if (isSegment(locale) && locale.length <= 16) "application/json" else null
        }
        val ext = relative.substringAfterLast('.', "").lowercase(Locale.ROOT)
        return STATIC_MEDIA_TYPES[ext]
    }

    fun maxBytesFor(mediaType: String): Long = when (mediaType) {
        "text/html" -> MAX_HTML_BYTES
        "application/json" -> MAX_LOCALE_BYTES
        else -> MAX_ASSET_BYTES
    }

    fun isAcceptedServerMediaType(expectedMediaType: String, serverMediaType: String?): Boolean {
        val actual = serverMediaType?.substringBefore(';')?.trim()?.lowercase(Locale.ROOT) ?: return false
        return actual == expectedMediaType ||
            (expectedMediaType == "text/javascript" && actual in JS_COMPAT_TYPES) ||
            (expectedMediaType == "audio/ogg" && actual == "application/octet-stream") ||
            (expectedMediaType == "audio/mpeg" && (actual == "audio/mp3" || actual == "application/octet-stream")) ||
            (expectedMediaType == "font/ttf" && actual in setOf("application/octet-stream", "application/x-font-ttf", "font/sfnt")) ||
            ((expectedMediaType == "font/woff" || expectedMediaType == "font/woff2") && actual in setOf("application/font-woff", "application/octet-stream"))
    }

    fun buildCsp(serverPolicy: String?): String {
        if (serverPolicy != null && serverPolicy.any { it == '\r' || it == '\n' || it == '\u0000' }) {
            throw VmmConsoleException(VmmConsoleError.INVALID_RESPONSE)
        }
        val trimmed = serverPolicy?.trim()?.takeIf { it.isNotEmpty() }
        return if (trimmed != null) "$trimmed, $STRICT_CSP" else STRICT_CSP
    }

    companion object {
        const val LOCAL_HOST_SUFFIX = "dsm-console.invalid"
        const val MAX_HTML_BYTES: Long = 4L * 1024L * 1024L
        const val MAX_LOCALE_BYTES: Long = 1L * 1024L * 1024L
        const val MAX_ASSET_BYTES: Long = 8L * 1024L * 1024L

        const val STRICT_CSP =
            "default-src 'none'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; " +
                "img-src 'self' data:; font-src 'self'; media-src 'self'; connect-src 'none'; " +
                "frame-src 'none'; object-src 'none'; worker-src 'none'; base-uri 'none'; form-action 'none'"

        private val SOCKET_SCHEMES = setOf("ws", "wss")
        private val ALLOWED_ICON_SIZES = setOf("16", "24", "32", "48", "64", "72", "256")
        private val JS_COMPAT_TYPES = setOf("application/javascript", "application/x-javascript")
        private val STATIC_MEDIA_TYPES = mapOf(
            "js" to "text/javascript",
            "css" to "text/css",
            "png" to "image/png",
            "jpg" to "image/jpeg",
            "jpeg" to "image/jpeg",
            "svg" to "image/svg+xml",
            "gif" to "image/gif",
            "woff" to "font/woff",
            "woff2" to "font/woff2",
            "ttf" to "font/ttf",
        )

        internal fun isSegment(value: String): Boolean =
            value.isNotEmpty() && value.all {
                it in 'a'..'z' || it in 'A'..'Z' || it in '0'..'9' || it == '-' || it == '_'
            }

        private fun isVersionChar(ch: Char): Boolean =
            ch in 'a'..'z' || ch in 'A'..'Z' || ch in '0'..'9' || ch == '.' || ch == '_' || ch == '-'

        private fun encodeQueryComponent(value: String): String =
            URLEncoder.encode(value, "UTF-8").replace("+", "%20")

        private fun buildDocumentQuery(
            machineId: String,
            title: String,
            appId: String,
            keyboardLayout: String,
            alias: String,
        ): String = listOf(
            "autoconnect" to "true",
            "reconnect" to "false",
            "path" to "synovirtualization/ws/$machineId",
            "title" to title,
            "app_id" to appId,
            "kb_layout" to keyboardLayout,
            "app_alias" to alias,
            "v" to "",
        ).joinToString("&") { (key, value) ->
            "${encodeQueryComponent(key)}=${encodeQueryComponent(value)}"
        }
    }
}
