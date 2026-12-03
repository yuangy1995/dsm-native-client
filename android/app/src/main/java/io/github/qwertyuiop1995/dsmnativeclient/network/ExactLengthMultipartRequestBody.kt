package io.github.qwertyuiop1995.dsmnativeclient.network

import java.io.ByteArrayOutputStream
import java.io.IOException
import java.io.InputStream
import java.security.MessageDigest
import java.util.UUID
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.RequestBody
import okio.BufferedSink

/**
 * 与 macOS/Windows 一致的精确长度 multipart/form-data 请求体：
 * 不在每个表单分片上附加 Content-Length，确保 DSM SYNO.FileStation.Upload CGI 稳定解析，
 * 且仅流式读取一次文件，支持实时进度回调与即时取消中断。
 */
internal class ExactLengthMultipartRequestBody(
    fields: List<Pair<String, String>>,
    filePartName: String,
    filename: String,
    private val fileLength: Long,
    private val openInputStream: () -> InputStream,
    private val onProgress: (Long, Long) -> Unit = { _, _ -> },
    private val onContentRead: (UploadContentFingerprint) -> Unit = {},
    private val isCancelled: () -> Boolean = { false },
    boundary: String = "LanStash-${UUID.randomUUID().toString().replace("-", "")}",
) : RequestBody() {
    private val mediaType = "multipart/form-data; boundary=$boundary".toMediaType()
    private val prefixBytes: ByteArray
    private val suffixBytes: ByteArray

    init {
        require(fileLength >= 0L) { "Upload content length must be non-negative" }
        val safeFilename = filename
            .replace("\r", "")
            .replace("\n", "")
            .replace("\"", "'")
            .ifBlank { "upload.bin" }
        val prefix = ByteArrayOutputStream()
        fun writeUtf8(text: String) {
            prefix.write(text.toByteArray(Charsets.UTF_8))
        }
        fields.forEach { (name, value) ->
            if (value.isNotEmpty()) {
                writeUtf8("--$boundary\r\n")
                writeUtf8("Content-Disposition: form-data; name=\"$name\"\r\n\r\n")
                writeUtf8("$value\r\n")
            }
        }
        writeUtf8("--$boundary\r\n")
        writeUtf8("Content-Disposition: form-data; name=\"$filePartName\"; filename=\"$safeFilename\"\r\n")
        writeUtf8("Content-Type: application/octet-stream\r\n\r\n")
        prefixBytes = prefix.toByteArray()
        suffixBytes = "\r\n--$boundary--\r\n".toByteArray(Charsets.UTF_8)
    }

    override fun contentType() = mediaType

    override fun contentLength(): Long =
        prefixBytes.size.toLong() + fileLength + suffixBytes.size.toLong()

    override fun isOneShot(): Boolean = true

    override fun writeTo(sink: BufferedSink) {
        if (isCancelled()) throw IOException("Upload cancelled")
        sink.write(prefixBytes)
        var completed = 0L
        val digest = MessageDigest.getInstance("SHA-256")
        val buffer = ByteArray(UPLOAD_BUFFER_BYTES)
        var lastReportAt = 0L
        openInputStream().use { input ->
            while (true) {
                if (isCancelled()) throw IOException("Upload cancelled")
                val count = input.read(buffer)
                if (count < 0) break
                if (count == 0) continue
                digest.update(buffer, 0, count)
                sink.write(buffer, 0, count)
                completed += count
                val now = System.currentTimeMillis()
                if (completed >= fileLength || now - lastReportAt >= 120L) {
                    lastReportAt = now
                    onProgress(completed, fileLength)
                }
            }
        }
        if (completed != fileLength) {
            throw IOException("Upload source length changed: expected=$fileLength actual=$completed")
        }
        sink.write(suffixBytes)
        sink.flush()
        onProgress(completed, fileLength)
        val sha256 = digest.digest().joinToString("") { "%02x".format(it) }
        onContentRead(UploadContentFingerprint(completed, sha256))
    }

    private companion object {
        const val UPLOAD_BUFFER_BYTES = 64 * 1024
    }
}
