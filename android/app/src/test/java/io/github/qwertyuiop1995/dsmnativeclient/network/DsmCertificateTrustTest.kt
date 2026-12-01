package io.github.qwertyuiop1995.dsmnativeclient.network

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class DsmCertificateTrustTest {
    @Test
    fun `系统信任且未固定证书时直接放行`() {
        val decision = DsmCertificateTrustPolicy.decide(
            systemTrusted = true,
            pinnedFingerprint = null,
            presentedFingerprint = "AABBCCDD",
        )
        assertEquals(CertificateTrustDecision.USE_SYSTEM_TRUST, decision)
    }

    @Test
    fun `自签名未固定证书时阻断并要求显式核对`() {
        val decision = DsmCertificateTrustPolicy.decide(
            systemTrusted = false,
            pinnedFingerprint = null,
            presentedFingerprint = "AABBCCDD",
        )
        assertEquals(CertificateTrustDecision.REVIEW_UNTRUSTED, decision)
    }

    @Test
    fun `显式固定同指纹后允许连接`() {
        val decision = DsmCertificateTrustPolicy.decide(
            systemTrusted = false,
            pinnedFingerprint = "aa:bb:cc:dd",
            presentedFingerprint = "AABBCCDD",
        )
        assertEquals(CertificateTrustDecision.USE_PINNED_CERTIFICATE, decision)
    }

    @Test
    fun `已固定证书发生变更时即使系统信任也先阻断`() {
        val decision = DsmCertificateTrustPolicy.decide(
            systemTrusted = true,
            pinnedFingerprint = "AABBCCDD",
            presentedFingerprint = "11223344",
        )
        assertEquals(CertificateTrustDecision.REVIEW_CHANGED, decision)
    }

    @Test
    fun `主机与指纹规范化保持大小写和冒号无关`() {
        assertEquals("nas.local", DsmCertificateTrustStore.normalizeHost(" NAS.LOCAL. "))
        assertEquals("AABB1122", DsmCertificateTrustStore.normalizeFingerprint("aa:bb:11:22"))
        assertNull(DsmCertificateTrustStore.normalizeHost("   ").takeIf { it.isNotEmpty() })
    }
}
