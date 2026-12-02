package io.github.qwertyuiop1995.dsmnativeclient.network

import java.io.IOException
import java.io.InputStream
import java.security.MessageDigest
import okhttp3.MediaType.Companion.toMediaTypeOrNull
import okhttp3.RequestBody
import okio.BufferedSink

data class UploadContentFingerprint(
    val bytes: Long,
    val sha256: String,
)

internal class InputStreamRequestBody(
    contentType: String?,
    private val contentLength: Long,
    private val openInputStream: () -> InputStream,
    private val onProgress: (Long, Long) -> Unit,
    private val onContentRead: (UploadContentFingerprint) -> Unit = {},
) : RequestBody() {
    private val mediaType = contentType?.toMediaTypeOrNull()

    override fun contentType() = mediaType

    override fun contentLength() = contentLength

    // ContentResolver、跨 NAS 管道等上传源均不可倒带，禁止 OkHttp 自动重放正文。
    override fun isOneShot() = true

    override fun writeTo(sink: BufferedSink) {
        var completed = 0L
        val digest = MessageDigest.getInstance("SHA-256")
        val buffer = ByteArray(DEFAULT_BUFFER_SIZE)
        openInputStream().use { input ->
            while (true) {
                val count = input.read(buffer)
                if (count < 0) break
                digest.update(buffer, 0, count)
                sink.write(buffer, 0, count)
                completed += count
                onProgress(completed, contentLength)
            }
        }
        if (completed != contentLength) {
            throw IOException("Upload source length changed")
        }
        val sha256 = digest.digest().joinToString("") { "%02x".format(it) }
        onContentRead(UploadContentFingerprint(completed, sha256))
    }
}
