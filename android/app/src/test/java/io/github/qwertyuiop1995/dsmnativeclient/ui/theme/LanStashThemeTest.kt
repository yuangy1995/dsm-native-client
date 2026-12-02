package io.github.qwertyuiop1995.dsmnativeclient.ui.theme

import androidx.compose.ui.graphics.Color
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class LanStashThemeTest {
    @Test
    fun `雾白与墨黑语义色板对齐 macOS 外观定义`() {
        assertFalse(FogPalette.isDark)
        assertTrue(InkPalette.isDark)
        assertEquals(Color(0xFFF9FAFC), FogPalette.content)
        assertEquals(Color(0xFFE3EEFC), FogPalette.glassTint)
        assertEquals(Color(0xFF007AFF), FogPalette.accent)
        assertEquals(Color(0xFF1B2026), InkPalette.content)
        assertEquals(Color(0xFF1F2934), InkPalette.glassTint)
        assertEquals(Color(0xFF0F1318), InkPalette.previewCanvas)
        assertNotEquals(FogPalette.surface, InkPalette.surface)
    }

    @Test
    fun `外观模式包含跟随系统雾白与墨黑三项`() {
        assertEquals(
            listOf(
                LanStashAppearanceMode.SYSTEM,
                LanStashAppearanceMode.FOG,
                LanStashAppearanceMode.INK,
            ),
            LanStashAppearanceMode.entries,
        )
    }
}
