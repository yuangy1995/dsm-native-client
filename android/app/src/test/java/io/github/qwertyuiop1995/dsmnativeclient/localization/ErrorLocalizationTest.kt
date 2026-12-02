package io.github.qwertyuiop1995.dsmnativeclient.localization

import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmErrorKind
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import org.junit.Assert.assertTrue
import org.junit.Test

class ErrorLocalizationTest {
    @Test
    fun `所有核心错误类型均映射到有效双语资源`() {
        DsmErrorKind.entries.forEach { kind ->
            val failure = DsmFailure(null, "synthetic", "synthetic", kind = kind)
            val (messageRes, recoveryRes) = failure.localizedResources()
            assertTrue("Missing message resource for $kind", messageRes != 0)
            assertTrue("Missing recovery resource for $kind", recoveryRes != 0)
        }
    }
}
