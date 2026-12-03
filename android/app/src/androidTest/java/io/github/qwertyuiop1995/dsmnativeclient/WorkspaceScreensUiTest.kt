package io.github.qwertyuiop1995.dsmnativeclient

import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.material3.Surface
import androidx.compose.ui.Modifier
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.junit4.v2.createComposeRule
import androidx.compose.ui.test.onAllNodesWithContentDescription
import androidx.compose.ui.test.onAllNodesWithText
import androidx.compose.ui.test.onNodeWithContentDescription
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import io.github.qwertyuiop1995.dsmnativeclient.core.model.ConnectionRoute
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTaskCenter
import io.github.qwertyuiop1995.dsmnativeclient.domain.ApiCapability
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmSession
import io.github.qwertyuiop1995.dsmnativeclient.domain.NasProfile
import io.github.qwertyuiop1995.dsmnativeclient.feature.downloads.ui.DownloadsScreen
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.ui.FilesScreen
import io.github.qwertyuiop1995.dsmnativeclient.feature.photos.ui.PhotosScreen
import io.github.qwertyuiop1995.dsmnativeclient.network.DsmApiClient
import io.github.qwertyuiop1995.dsmnativeclient.storage.WorkspaceCacheDirectories
import io.github.qwertyuiop1995.dsmnativeclient.storage.WorkspaceOwner
import io.github.qwertyuiop1995.dsmnativeclient.storage.WorkspaceOwnerLease
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashAppearanceMode
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.FileOutputStream
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Protocol
import okhttp3.Response
import okhttp3.ResponseBody.Companion.toResponseBody
import okio.Buffer
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith

/**
 * 覆盖核心用户工作流的模拟器界面回归测试：
 * - 文件管理进入共享文件夹、可视化目录选择器选择复制路径
 * - 照片时间线视频/实况角标、实况照片灯箱播放入口与详情弹窗
 * - 下载中心新建任务弹出 NAS 目录选择器（替代手输路径）
 */
@RunWith(AndroidJUnit4::class)
class WorkspaceScreensUiTest {
    @get:Rule
    val composeRule = createComposeRule()

    private val targetContext
        get() = InstrumentationRegistry.getInstrumentation().targetContext

    private fun syntheticPngBytes(color: Int): ByteArray {
        val bmp = Bitmap.createBitmap(160, 160, Bitmap.Config.ARGB_8888)
        Canvas(bmp).drawColor(color)
        return ByteArrayOutputStream().use { out ->
            bmp.compress(Bitmap.CompressFormat.PNG, 90, out)
            out.toByteArray()
        }
    }

    private fun buildSimulatedWorkspace(): ConnectedWorkspace {
        val profile = NasProfile("sim-1", "Home NAS", "https://nas.example.invalid:5001", "admin")
        val session = DsmSession("sim-1", "synthetic-sid", "synthetic-token")
        val thumbBlue = syntheticPngBytes(Color.rgb(45, 118, 210))
        val thumbWarm = syntheticPngBytes(Color.rgb(212, 128, 72))

        val http = OkHttpClient.Builder()
            .followRedirects(false)
            .followSslRedirects(false)
            .addInterceptor { chain ->
                val req = chain.request()
                val body = Buffer().also { req.body?.writeTo(it) }.readUtf8()
                val url = req.url.toString()
                if (url.contains("Thumbnail") || body.contains("SYNO.FileStation.Thumb")) {
                    val bytes = if (body.contains("102") || url.contains("102")) thumbWarm else thumbBlue
                    return@addInterceptor Response.Builder()
                        .request(req)
                        .protocol(Protocol.HTTP_1_1)
                        .code(200)
                        .message("OK")
                        .body(bytes.toResponseBody("image/png".toMediaType()))
                        .build()
                }
                val json = when {
                    body.contains("SYNO.FileStation.List") && body.contains("method=list_share") ->
                        """{"success":true,"data":{"shares":[{"path":"/media","name":"media","isdir":true},{"path":"/downloads","name":"downloads","isdir":true}]}}"""
                    body.contains("SYNO.FileStation.List") && body.contains("folder_path=%22%2Fmedia%22") ->
                        """{"success":true,"data":{"files":[{"path":"/media/movies","name":"movies","isdir":true},{"path":"/media/holiday.mp4","name":"holiday.mp4","isdir":false,"additional":{"size":104857600,"time":{"mtime":1760688000}}}]}}"""
                    body.contains("SYNO.FileStation.List") ->
                        """{"success":true,"data":{"files":[{"path":"/downloads/incoming","name":"incoming","isdir":true}]}}"""
                    body.contains("SYNO.Foto.UserInfo") ->
                        """{"success":true,"data":{"enabled":true,"name":"admin"}}"""
                    body.contains("SYNO.Foto.Setting.TeamSpace") ->
                        """{"success":true,"data":{"enabled":true}}"""
                    body.contains("SYNO.Foto.Browse.Item") && body.contains("method=list") ->
                        """{"success":true,"data":{"list":[
                            {"id":101,"filename":"IMG_101.HEIC","filesize":2621440,"time":1760688000,"indexed_time":1760688000000,"owner_user_id":1026,"folder_id":1,"type":"live","additional":{"thumbnail":{"unit_id":101,"cache_key":"101_1"},"resolution":{"width":4032,"height":3024},"exif":{"camera":"Pixel 9 Pro","lens":"24mm f/1.7"},"description":"Weekend trip"}},
                            {"id":102,"filename":"CLIP_102.MP4","filesize":36700160,"time":1760689000,"indexed_time":1760689000000,"owner_user_id":1026,"folder_id":1,"type":"video","additional":{"thumbnail":{"unit_id":102,"cache_key":"102_1"},"resolution":{"width":1920,"height":1080},"video_meta":{"duration":27400}}}
                        ]}}"""
                    body.contains("SYNO.DownloadStation2.Task") ->
                        """{"success":true,"data":{"task":[{"id":"dbid_1","title":"ubuntu-24.04-desktop.iso","size":5242880000,"status":2,"type":"bt","username":"admin","additional":{"detail":{"destination":"downloads/incoming"},"transfer":{"size_downloaded":2621440000,"speed_download":12582912,"speed_upload":524288}}}]}}"""
                    body.contains("SYNO.DownloadStation.Statistic") ->
                        """{"success":true,"data":{"speed_download":12582912,"speed_upload":524288}}"""
                    else -> """{"success":true,"data":{}}"""
                }
                Response.Builder()
                    .request(req)
                    .protocol(Protocol.HTTP_1_1)
                    .code(200)
                    .message("OK")
                    .body(json.toResponseBody("application/json".toMediaType()))
                    .build()
            }
            .build()

        val caps = listOf(
            "SYNO.FileStation.List" to 2,
            "SYNO.FileStation.CopyMove" to 3,
            "SYNO.FileStation.CreateFolder" to 2,
            "SYNO.FileStation.Download" to 2,
            "SYNO.FileStation.Thumb" to 2,
            "SYNO.Foto.UserInfo" to 1,
            "SYNO.Foto.Setting.TeamSpace" to 1,
            "SYNO.Foto.Browse.Item" to 6,
            "SYNO.FotoTeam.Browse.Item" to 6,
            "SYNO.Foto.Browse.Unit" to 1,
            "SYNO.Foto.Streaming" to 2,
            "SYNO.Foto.Download" to 2,
            "SYNO.DownloadStation2.Task" to 2,
            "SYNO.DownloadStation.Statistic" to 1,
        ).associate { (name, maxV) -> name to ApiCapability(name, "entry.cgi", 1, maxV, "JSON") }

        val cacheDir = File(targetContext.cacheDir, "ui_test_cache").apply { mkdirs() }
        return ConnectedWorkspace(
            profile = profile,
            resolvedProfile = profile,
            session = session,
            owner = WorkspaceOwner("sim-1", "rev1", "gen1"),
            lease = WorkspaceOwnerLease({}),
            capabilities = caps,
            privileges = null,
            route = ConnectionRoute.LOCAL_DIRECT,
            api = DsmApiClient(http),
            cacheDirectories = WorkspaceCacheDirectories(cacheDir),
        )
    }

    private fun maybeCaptureScreenshot(name: String) {
        if (InstrumentationRegistry.getArguments().getString("captureShots") != "true") return
        val dir = targetContext.getExternalFilesDir("shots") ?: return
        dir.mkdirs()
        composeRule.waitForIdle()
        val bmp = InstrumentationRegistry.getInstrumentation().uiAutomation.takeScreenshot() ?: return
        FileOutputStream(File(dir, "$name.png")).use { out ->
            bmp.compress(Bitmap.CompressFormat.PNG, 95, out)
        }
    }

    @Test
    fun filesScreenOpensVisualFolderPickerInsteadOfManualPath() {
        val workspace = buildSimulatedWorkspace()
        val taskCenter = WorkspaceTaskCenter()
        composeRule.setContent {
            LanStashTheme(mode = LanStashAppearanceMode.FOG) {
                Surface(modifier = Modifier.fillMaxSize()) {
                    FilesScreen(
                        workspace = workspace,
                        otherWorkspaces = emptyList(),
                        taskCenter = taskCenter,
                        modifier = Modifier.statusBarsPadding().navigationBarsPadding(),
                    )
                }
            }
        }
        composeRule.waitUntil(5_000) {
            composeRule.onAllNodesWithText("media").fetchSemanticsNodes().isNotEmpty()
        }
        composeRule.onNodeWithText("media").performClick()
        composeRule.waitUntil(5_000) {
            composeRule.onAllNodesWithText("holiday.mp4").fetchSemanticsNodes().isNotEmpty()
        }
        maybeCaptureScreenshot("01_files_folder_fog")

        // 打开更多操作并进入「复制到…」可视化 NAS 目录选择器
        val moreLabel = targetContext.getString(R.string.nav_more)
        composeRule.onAllNodesWithContentDescription(moreLabel)[1].performClick()
        val copyToLabel = targetContext.getString(R.string.files_copy_to)
        composeRule.onNodeWithText(copyToLabel).assertIsDisplayed().performClick()

        val chooseHereLabel = targetContext.getString(R.string.folder_picker_choose_here)
        composeRule.onNodeWithText(chooseHereLabel).assertIsDisplayed()
        maybeCaptureScreenshot("02_folder_picker_fog")
    }

    @Test
    fun photosScreenShowsVideoAndLiveBadgesAndOpensLiveLightbox() {
        val workspace = buildSimulatedWorkspace()
        val taskCenter = WorkspaceTaskCenter()
        composeRule.setContent {
            LanStashTheme(mode = LanStashAppearanceMode.INK) {
                Surface(modifier = Modifier.fillMaxSize()) {
                    PhotosScreen(
                        workspace = workspace,
                        taskCenter = taskCenter,
                        modifier = Modifier.statusBarsPadding().navigationBarsPadding(),
                    )
                }
            }
        }
        val liveBadge = targetContext.getString(R.string.photos_live_badge)
        composeRule.waitUntil(5_000) {
            composeRule.onAllNodesWithText(liveBadge).fetchSemanticsNodes().isNotEmpty()
        }
        composeRule.onNodeWithText("00:27").assertIsDisplayed()
        maybeCaptureScreenshot("03_photos_grid_ink")

        // 点击实况照片进入灯箱，验证「播放实况」胶囊与照片详情弹窗
        composeRule.onNodeWithText(liveBadge).performClick()
        val playLiveLabel = targetContext.getString(R.string.photos_play_live)
        composeRule.onNodeWithText(playLiveLabel).assertIsDisplayed()
        maybeCaptureScreenshot("04_photo_live_lightbox_ink")

        val infoLabel = targetContext.getString(R.string.photos_info_title)
        composeRule.onNodeWithContentDescription(infoLabel).performClick()
        composeRule.onNodeWithText("Weekend trip").assertIsDisplayed()
        maybeCaptureScreenshot("05_photo_info_dialog_ink")
    }

    @Test
    fun downloadsScreenUsesNasFolderPickerForDestination() {
        val workspace = buildSimulatedWorkspace()
        composeRule.setContent {
            LanStashTheme(mode = LanStashAppearanceMode.FOG) {
                Surface(modifier = Modifier.fillMaxSize()) {
                    DownloadsScreen(
                        workspace = workspace,
                        modifier = Modifier.statusBarsPadding().navigationBarsPadding(),
                    )
                }
            }
        }
        composeRule.waitUntil(5_000) {
            composeRule.onAllNodesWithText("ubuntu-24.04-desktop.iso").fetchSemanticsNodes().isNotEmpty()
        }
        maybeCaptureScreenshot("06_downloads_fog")

        val addLinkLabel = targetContext.getString(R.string.downloads_add_link)
        composeRule.onNodeWithText(addLinkLabel).performClick()
        val defaultFolderLabel = targetContext.getString(R.string.downloads_default_folder)
        composeRule.onNodeWithText(defaultFolderLabel).assertIsDisplayed().performClick()

        val chooseHereLabel = targetContext.getString(R.string.folder_picker_choose_here)
        composeRule.onNodeWithText(chooseHereLabel).assertIsDisplayed()
        maybeCaptureScreenshot("07_downloads_folder_picker_fog")
    }
}
