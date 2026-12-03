package io.github.qwertyuiop1995.dsmnativeclient.feature.settings

import io.github.qwertyuiop1995.dsmnativeclient.core.model.WorkspaceSection
import org.junit.Assert.assertEquals
import org.junit.Test

class BottomNavResolutionTest {
    @Test
    fun `default bottom nav keeps only Files plus fixed Settings without auto-padding`() {
        val allowed = listOf(
            WorkspaceSection.FILES,
            WorkspaceSection.PHOTOS,
            WorkspaceSection.CHAT,
            WorkspaceSection.DOWNLOADS,
            WorkspaceSection.NAS_ADMIN,
        )
        val resolved = resolvePrimaryBottomTabs(DEFAULT_BOTTOM_NAV_TABS, allowed)
        assertEquals(listOf(WorkspaceSection.FILES), resolved)
    }

    @Test
    fun `user-added bottom tabs respect NAS permissions and order up to 4`() {
        val allowed = listOf(
            WorkspaceSection.FILES,
            WorkspaceSection.CHAT,
            WorkspaceSection.NAS_ADMIN,
        )
        val preferred = listOf(
            WorkspaceSection.FILES,
            WorkspaceSection.PHOTOS, // 无权限，应过滤
            WorkspaceSection.CHAT,
            WorkspaceSection.NAS_ADMIN,
        )
        val resolved = resolvePrimaryBottomTabs(preferred, allowed)
        assertEquals(
            listOf(WorkspaceSection.FILES, WorkspaceSection.CHAT, WorkspaceSection.NAS_ADMIN),
            resolved,
        )
    }

    @Test
    fun `bottom nav caps custom tabs at 3 when overflow More tab is needed`() {
        val allowed = listOf(
            WorkspaceSection.FILES,
            WorkspaceSection.PHOTOS,
            WorkspaceSection.CHAT,
            WorkspaceSection.DOWNLOADS,
            WorkspaceSection.NAS_ADMIN,
        )
        val preferred = listOf(
            WorkspaceSection.FILES,
            WorkspaceSection.PHOTOS,
            WorkspaceSection.CHAT,
            WorkspaceSection.DOWNLOADS,
        )
        assertEquals(3, maxCustomBottomNavSlots(allowed.size))
        assertEquals(
            listOf(WorkspaceSection.FILES, WorkspaceSection.PHOTOS, WorkspaceSection.CHAT),
            resolvePrimaryBottomTabs(preferred, allowed),
        )
        assertEquals(4, maxCustomBottomNavSlots(4))
    }
}
