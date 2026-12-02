package io.github.qwertyuiop1995.dsmnativeclient.core.session

import io.github.qwertyuiop1995.dsmnativeclient.core.model.DsmDesktopApplication
import io.github.qwertyuiop1995.dsmnativeclient.core.model.MutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.model.toMutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTask
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTaskCenter
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTaskKind
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTaskStatus
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmErrorKind
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.feature.settings.AppLanguage
import io.github.qwertyuiop1995.dsmnativeclient.feature.settings.AppSettingsStore
import io.github.qwertyuiop1995.dsmnativeclient.testing.MemoryPreferences
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashAppearanceMode
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.jsonObject
import org.junit.Assert.*
import org.junit.Test

class CoreKernelAndStage1Test {
    @Test
    fun `权限白名单拒绝未登录响应且不以管理员替代套件布尔值`() {
        val unauthenticated = Json.parseToJsonElement(
            """{"Session":{"is_admin":true,"isLogined":false},"AppPrivilege":{}}""",
        ).jsonObject
        val err = assertThrows(DsmFailure::class.java) {
            DsmDesktopAppPrivilegesService.decode(unauthenticated)
        }
        assertEquals(DsmErrorKind.SESSION_EXPIRED, err.kind)

        val valid = Json.parseToJsonElement(
            """{"Session":{"is_admin":true,"isLogined":true},"AppPrivilege":{"SYNO.SDS.App.FileStation3.Instance":true,"SYNO.SDS.Chat.Application":false}}""",
        ).jsonObject
        val decoded = DsmDesktopAppPrivilegesService.decode(valid)
        assertTrue(decoded.isAdministrator)
        assertTrue(decoded.isAllowed(DsmDesktopApplication.FILES))
        assertFalse(decoded.isAllowed(DsmDesktopApplication.CHAT))
        assertFalse(decoded.isAllowed(DsmDesktopApplication.DOWNLOADS))
    }

    @Test
    fun `提交后网络中断进入 SubmittedButUnverified 而不直接报失败`() {
        val networkErr = DsmFailure(null, "timeout", "retry", kind = DsmErrorKind.CONNECTION_FAILED)
        assertTrue(networkErr.toMutationResult(submitted = true) is MutationResult.SubmittedButUnverified)
        assertTrue(networkErr.toMutationResult(submitted = false) is MutationResult.ConfirmedFailure)

        val permErr = DsmFailure(105, "denied", "check", kind = DsmErrorKind.PERMISSION_DENIED)
        assertTrue(permErr.toMutationResult(submitted = true) is MutationResult.PermissionDenied)
    }

    @Test
    fun `任务中心按 profileId 隔离取消与清理`() {
        val center = WorkspaceTaskCenter()
        var cancelledA = false
        val idA = center.register(
            WorkspaceTask(profileId = "a", profileName = "NAS-A", kind = WorkspaceTaskKind.UPLOAD, title = "a.bin", detail = "/a", totalBytes = 100),
            onCancel = { cancelledA = true },
        )
        val idB = center.register(
            WorkspaceTask(profileId = "b", profileName = "NAS-B", kind = WorkspaceTaskKind.DOWNLOAD, title = "b.bin", detail = "/b", totalBytes = 100),
        )
        center.updateProgress(idA, 50, 100)
        assertEquals(0.5f, center.tasks.value.first { it.id == idA }.progress)
        center.cancelAllForProfile("a")
        assertTrue(cancelledA)
        assertEquals(WorkspaceTaskStatus.CANCELLED, center.tasks.value.first { it.id == idA }.status)
        assertEquals(WorkspaceTaskStatus.RUNNING, center.tasks.value.first { it.id == idB }.status)
        center.clearFinished("a")
        assertEquals(listOf(idB), center.tasks.value.map { it.id })
    }

    @Test
    fun `外观与语言设置持久化且独立于 NAS 配置`() {
        val prefs = MemoryPreferences()
        var appliedLocale: String? = "unset"
        val store = AppSettingsStore(prefs) { appliedLocale = it }
        store.setAppearanceMode(LanStashAppearanceMode.INK)
        store.setLanguage(AppLanguage.SIMPLIFIED_CHINESE)
        assertEquals(LanStashAppearanceMode.INK, store.state.value.appearanceMode)
        assertEquals("zh-CN", appliedLocale)

        val reloaded = AppSettingsStore(prefs) {}
        assertEquals(LanStashAppearanceMode.INK, reloaded.state.value.appearanceMode)
        assertEquals(AppLanguage.SIMPLIFIED_CHINESE, reloaded.state.value.language)
    }
}
