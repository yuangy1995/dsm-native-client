package io.github.qwertyuiop1995.dsmnativeclient.network

import android.content.Context
import android.content.SharedPreferences
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmCertificateReview
import io.github.qwertyuiop1995.dsmnativeclient.storage.AppEncryptedPreferences
import okhttp3.OkHttpClient
import okhttp3.internal.tls.OkHostnameVerifier
import java.net.Socket
import java.security.KeyStore
import java.security.MessageDigest
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import java.util.Locale
import javax.net.ssl.HostnameVerifier
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLEngine
import javax.net.ssl.SSLException
import javax.net.ssl.SSLSession
import javax.net.ssl.SSLSocket
import javax.net.ssl.TrustManagerFactory
import javax.net.ssl.X509ExtendedTrustManager
import javax.net.ssl.X509TrustManager

/**
 * 持久化按主机固定的自签名/私有证书 SHA-256 指纹，供连接与变更检测复核。
 */
internal class DsmCertificateTrustStore internal constructor(
    private val preferences: SharedPreferences,
) {
    constructor(context: Context) : this(AppEncryptedPreferences.get(context, PREFS_NAME))

    fun pinnedFingerprint(host: String): String? {
        val normalized = normalizeHost(host)
        if (normalized.isEmpty()) return null
        return preferences.getString(keyFor(normalized), null)?.takeIf { it.isNotBlank() }
    }

    fun trust(host: String, sha256Fingerprint: String) {
        val normalized = normalizeHost(host)
        val fingerprint = normalizeFingerprint(sha256Fingerprint)
        if (normalized.isEmpty() || fingerprint.isEmpty()) return
        preferences.edit().putString(keyFor(normalized), fingerprint).commit()
    }

    fun clear(host: String) {
        val normalized = normalizeHost(host)
        if (normalized.isEmpty()) return
        preferences.edit().remove(keyFor(normalized)).commit()
    }

    companion object {
        private const val PREFS_NAME = "lanstash_certificate_trust"
        private const val KEY_PREFIX = "pin:"

        internal fun normalizeHost(host: String): String =
            host.trim().trimEnd('.').lowercase(Locale.ROOT)

        internal fun normalizeFingerprint(value: String): String =
            value.trim().replace(":", "").uppercase(Locale.ROOT)

        private fun keyFor(normalizedHost: String): String = "$KEY_PREFIX$normalizedHost"
    }
}

internal class DsmCertificateTrustException(
    val review: DsmCertificateReview,
    cause: Throwable? = null,
) : CertificateException(
    if (review.isChanged) "NAS certificate changed for ${review.host}"
    else "NAS certificate is not trusted for ${review.host}",
    cause,
)

internal enum class CertificateTrustDecision {
    USE_SYSTEM_TRUST,
    USE_PINNED_CERTIFICATE,
    REVIEW_UNTRUSTED,
    REVIEW_CHANGED,
}

internal object DsmCertificateTrustPolicy {
    fun decide(
        systemTrusted: Boolean,
        pinnedFingerprint: String?,
        presentedFingerprint: String,
    ): CertificateTrustDecision {
        val normalizedPinned = pinnedFingerprint?.let(DsmCertificateTrustStore::normalizeFingerprint)?.takeIf { it.isNotEmpty() }
        val normalizedPresented = DsmCertificateTrustStore.normalizeFingerprint(presentedFingerprint)
        if (normalizedPinned != null && normalizedPinned != normalizedPresented) {
            return CertificateTrustDecision.REVIEW_CHANGED
        }
        if (systemTrusted) {
            return CertificateTrustDecision.USE_SYSTEM_TRUST
        }
        if (normalizedPinned != null) {
            return CertificateTrustDecision.USE_PINNED_CERTIFICATE
        }
        return CertificateTrustDecision.REVIEW_UNTRUSTED
    }

    fun sha256Fingerprint(certificate: X509Certificate): String {
        val digest = MessageDigest.getInstance("SHA-256").digest(certificate.encoded)
        return digest.joinToString("") { byte -> "%02X".format(Locale.ROOT, byte) }
    }

    fun subjectSummary(certificate: X509Certificate): String =
        certificate.subjectX500Principal?.name?.takeIf { it.isNotBlank() } ?: "NAS"
}

/**
 * 与 macOS DsmCertificateTrust 对齐：
 * 1. 已固定指纹若发生变更，即使新证书受系统信任也先阻断并要求显式确认；
 * 2. 未固定且不受系统信任的证书阻断连接，返回指纹交由用户显式核对与信任；
 * 3. 用户显式固定同一指纹后放行有效证书，绝不全局忽略证书校验。
 */
internal class DsmCertificateTrustManager(
    private val systemTrustManager: X509TrustManager,
    private val store: DsmCertificateTrustStore,
) : X509ExtendedTrustManager() {

    override fun checkClientTrusted(chain: Array<out X509Certificate>?, authType: String?) {
        systemTrustManager.checkClientTrusted(chain, authType)
    }

    override fun checkClientTrusted(chain: Array<out X509Certificate>?, authType: String?, socket: Socket?) {
        systemTrustManager.checkClientTrusted(chain, authType)
    }

    override fun checkClientTrusted(chain: Array<out X509Certificate>?, authType: String?, engine: SSLEngine?) {
        systemTrustManager.checkClientTrusted(chain, authType)
    }

    override fun checkServerTrusted(chain: Array<out X509Certificate>?, authType: String?) {
        verifyServer(chain, authType, host = "")
    }

    override fun checkServerTrusted(chain: Array<out X509Certificate>?, authType: String?, socket: Socket?) {
        val host = (socket as? SSLSocket)?.handshakeSession?.peerHost
            ?: socket?.inetAddress?.hostName
            ?: ""
        verifyServer(chain, authType, host)
    }

    override fun checkServerTrusted(chain: Array<out X509Certificate>?, authType: String?, engine: SSLEngine?) {
        val host = engine?.handshakeSession?.peerHost ?: engine?.peerHost.orEmpty()
        verifyServer(chain, authType, host)
    }

    override fun getAcceptedIssuers(): Array<X509Certificate> = systemTrustManager.acceptedIssuers

    internal fun verifyServer(chain: Array<out X509Certificate>?, authType: String?, host: String) {
        if (chain.isNullOrEmpty()) {
            throw CertificateException("Empty server certificate chain")
        }
        val leaf = chain[0]
        val fingerprint = DsmCertificateTrustPolicy.sha256Fingerprint(leaf)
        val pinned = store.pinnedFingerprint(host)
        var systemError: CertificateException? = null
        val systemTrusted = try {
            systemTrustManager.checkServerTrusted(chain, authType)
            true
        } catch (error: CertificateException) {
            systemError = error
            false
        }
        when (DsmCertificateTrustPolicy.decide(systemTrusted, pinned, fingerprint)) {
            CertificateTrustDecision.USE_SYSTEM_TRUST -> return
            CertificateTrustDecision.USE_PINNED_CERTIFICATE -> {
                leaf.checkValidity()
                return
            }
            CertificateTrustDecision.REVIEW_CHANGED -> throw DsmCertificateTrustException(
                DsmCertificateReview(
                    host = DsmCertificateTrustStore.normalizeHost(host),
                    subjectSummary = DsmCertificateTrustPolicy.subjectSummary(leaf),
                    sha256Fingerprint = fingerprint,
                    isChanged = true,
                ),
                cause = systemError,
            )
            CertificateTrustDecision.REVIEW_UNTRUSTED -> throw DsmCertificateTrustException(
                DsmCertificateReview(
                    host = DsmCertificateTrustStore.normalizeHost(host),
                    subjectSummary = DsmCertificateTrustPolicy.subjectSummary(leaf),
                    sha256Fingerprint = fingerprint,
                    isChanged = false,
                ),
                cause = systemError,
            )
        }
    }
}

internal class DsmCertificateHostnameVerifier(
    private val store: DsmCertificateTrustStore,
    private val delegate: HostnameVerifier = OkHostnameVerifier,
) : HostnameVerifier {
    override fun verify(hostname: String, session: SSLSession): Boolean {
        if (delegate.verify(hostname, session)) return true
        val pinned = store.pinnedFingerprint(hostname) ?: return false
        val leaf = session.peerCertificates.firstOrNull() as? X509Certificate ?: return false
        return DsmCertificateTrustPolicy.sha256Fingerprint(leaf) ==
            DsmCertificateTrustStore.normalizeFingerprint(pinned)
    }
}

internal fun Throwable.findCertificateReview(): DsmCertificateReview? {
    var current: Throwable? = this
    var depth = 0
    while (current != null && depth < 12) {
        if (current is DsmCertificateTrustException) return current.review
        current = current.cause
        depth++
    }
    return null
}

internal fun OkHttpClient.Builder.applyCertificateTrust(store: DsmCertificateTrustStore): OkHttpClient.Builder {
    val factory = TrustManagerFactory.getInstance(TrustManagerFactory.getDefaultAlgorithm()).apply {
        init(null as KeyStore?)
    }
    val systemTrust = factory.trustManagers.filterIsInstance<X509TrustManager>().firstOrNull()
        ?: return this
    val customTrust = DsmCertificateTrustManager(systemTrust, store)
    val sslContext = SSLContext.getInstance("TLS").apply {
        init(null, arrayOf(customTrust), null)
    }
    return sslSocketFactory(sslContext.socketFactory, customTrust)
        .hostnameVerifier(DsmCertificateHostnameVerifier(store))
}
