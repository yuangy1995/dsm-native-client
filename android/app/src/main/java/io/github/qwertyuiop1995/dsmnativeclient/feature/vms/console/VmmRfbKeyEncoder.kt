package io.github.qwertyuiop1995.dsmnativeclient.feature.vms.console

/**
 * 控制台快捷组合键（与移动端 RFB 快捷键严格对齐）。
 */
enum class VmmConsoleShortcut(
    val label: String,
    val keysyms: List<Int>,
) {
    ESC("Esc", listOf(0xFF1B)),
    TAB("Tab", listOf(0xFF09)),
    CTRL_ALT_DEL("Ctrl+Alt+Del", listOf(0xFFE3, 0xFFE9, 0xFFFF)),
    WIN("Win", listOf(0xFFEB)),
}

/**
 * RFB 键盘事件帧编码器（Message Type 4: KeyEvent，固定 8 字节大端序）。
 */
object VmmRfbKeyEncoder {
    fun keyEventFrame(keysym: Int, isDown: Boolean): ByteArray = byteArrayOf(
        4,
        if (isDown) 1 else 0,
        0,
        0,
        ((keysym ushr 24) and 0xFF).toByte(),
        ((keysym ushr 16) and 0xFF).toByte(),
        ((keysym ushr 8) and 0xFF).toByte(),
        (keysym and 0xFF).toByte(),
    )

    fun framesFor(shortcut: VmmConsoleShortcut): List<ByteArray> {
        val down = shortcut.keysyms.map { keyEventFrame(it, isDown = true) }
        val up = shortcut.keysyms.asReversed().map { keyEventFrame(it, isDown = false) }
        return down + up
    }
}
