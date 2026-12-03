package io.github.qwertyuiop1995.dsmnativeclient.core.designsystem

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNull
import org.junit.Test

class AppToastControllerTest {
    @Test
    fun `repeated identical toast messages receive unique ids and dismiss respects expected id`() {
        val controller = AppToastController()

        controller.showSuccess("操作已完成")
        val first = controller.current.value!!
        assertEquals(LanStashToastStyle.SUCCESS, first.style)
        assertEquals(LanStashToastEvent.DEFAULT_DURATION_MS, first.durationMillis)

        controller.showSuccess("操作已完成")
        val second = controller.current.value!!
        assertNotEquals(first.id, second.id)

        // 旧事件的自动过期回调不能误关新弹出的 Toast
        controller.dismiss(expectedId = first.id)
        assertEquals(second.id, controller.current.value?.id)

        controller.dismiss(expectedId = second.id)
        assertNull(controller.current.value)

        controller.showError("网络异常")
        val err = controller.current.value!!
        assertEquals(LanStashToastStyle.ERROR, err.style)
        assertEquals(LanStashToastEvent.ERROR_DURATION_MS, err.durationMillis)
    }
}
