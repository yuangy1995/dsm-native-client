package io.github.qwertyuiop1995.dsmnativeclient.core.media

import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.model.ConnectionRoute
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.domain.ApiCapability
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmSession
import io.github.qwertyuiop1995.dsmnativeclient.domain.NasProfile
import io.github.qwertyuiop1995.dsmnativeclient.feature.photos.data.SynologyPhotosRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.photos.model.PhotoItem
import io.github.qwertyuiop1995.dsmnativeclient.feature.photos.model.PhotoSpace
import io.github.qwertyuiop1995.dsmnativeclient.network.DsmApiClient
import io.github.qwertyuiop1995.dsmnativeclient.storage.WorkspaceCacheDirectories
import io.github.qwertyuiop1995.dsmnativeclient.storage.WorkspaceOwner
import io.github.qwertyuiop1995.dsmnativeclient.storage.WorkspaceOwnerLease
import java.nio.file.Files
import kotlinx.coroutines.runBlocking
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Protocol
import okhttp3.Response
import okhttp3.ResponseBody.Companion.toResponseBody
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Test

class DsmVideoPlayerPolicyTest {
    private val profile = NasProfile("p1", "Test NAS", "https://nas.example.invalid:5001", "admin")
    private val session = DsmSession("p1", "synthetic-sid", "synthetic-token")

    private val sampleVideo = PhotoItem(
        id = 101,
        unitId = 101,
        space = PhotoSpace.PERSONAL,
        filename = "trip.mp4",
        filesize = 16_777_216L,
        takenEpochSeconds = 1760688000L,
        indexedEpochMillis = 1760688000000L,
        ownerUserId = 1026,
        folderId = 1,
        mediaType = "video",
        cacheKey = "101_1",
    )

    private fun workspaceWith(
        caps: Map<String, ApiCapability>,
        responseJson: String,
    ): ConnectedWorkspace {
        val http = OkHttpClient.Builder()
            .followRedirects(false)
            .followSslRedirects(false)
            .retryOnConnectionFailure(false)
            .addInterceptor { chain ->
                Response.Builder()
                    .request(chain.request())
                    .protocol(Protocol.HTTP_1_1)
                    .code(200)
                    .message("OK")
                    .body(responseJson.toResponseBody("application/json".toMediaType()))
                    .build()
            }
            .build()
        val cache = WorkspaceCacheDirectories(Files.createTempDirectory("lanstash-video-test").toFile())
        return ConnectedWorkspace(
            profile = profile,
            resolvedProfile = profile,
            session = session,
            owner = WorkspaceOwner("p1", "rev1", "gen1"),
            lease = WorkspaceOwnerLease({}),
            capabilities = caps,
            privileges = null,
            route = ConnectionRoute.LOCAL_DIRECT,
            api = DsmApiClient(http),
            cacheDirectories = cache,
        )
    }

    @Test
    fun `倍速预设覆盖 0_5 到 2_0 且展示文本与画质标签映射正确`() {
        assertEquals(listOf(0.5f, 0.75f, 1.0f, 1.25f, 1.5f, 2.0f), DSM_VIDEO_PLAYBACK_SPEEDS)
        assertEquals(
            listOf("0.5", "0.75", "1.0", "1.25", "1.5", "2.0"),
            DSM_VIDEO_PLAYBACK_SPEEDS.map(::formatPlaybackSpeedNumber),
        )
        assertEquals(R.string.media_quality_original, qualityLabelResId("original"))
        assertEquals(R.string.media_quality_orig_h264, qualityLabelResId("orig_h264"))
        assertEquals(R.string.media_quality_high, qualityLabelResId("high"))
        assertEquals(R.string.media_quality_medium, qualityLabelResId("medium"))
        assertEquals(R.string.media_quality_low, qualityLabelResId("low"))
        assertEquals(R.string.media_quality_mobile, qualityLabelResId("mobile"))
    }

    @Test
    fun `Photos 画质列表始终以 original 开头并按清晰度顺序跳过 raw 与重复项`() = runBlocking {
        val caps = mapOf(
            "SYNO.Foto.Browse.Item" to ApiCapability("SYNO.Foto.Browse.Item", "entry.cgi", 1, 6, "JSON"),
            "SYNO.Foto.Streaming" to ApiCapability("SYNO.Foto.Streaming", "entry.cgi", 1, 2, "JSON"),
            "SYNO.Foto.Download" to ApiCapability("SYNO.Foto.Download", "entry.cgi", 1, 2, "JSON"),
        )
        val ws = workspaceWith(
            caps,
            """{"success":true,"data":{"list":[{"id":101,"filename":"trip.mp4","type":"video","additional":{"video_convert":[{"quality":"mobile"},{"quality":"raw"},{"quality":"high"},{"quality":"orig_h264"},{"quality":"high"},{"quality":"unknown"}]}}]}}""",
        )

        val options = SynologyPhotosRepository(ws).resolveVideoQualities(sampleVideo)
        assertEquals(listOf("original", "orig_h264", "high", "mobile"), options.map { it.key })

        val originalSpec = options.first().spec
        assertEquals("SYNO.Foto.Download", originalSpec.capability.name)
        assertEquals("download", originalSpec.method)
        assertEquals("[101]", originalSpec.parameters["item_id"])
        assertFalse(originalSpec.parameters.containsKey("force_download"))
        assertEquals(16_777_216L, originalSpec.expectedTotalBytes)

        val highSpec = options[2].spec
        assertEquals("SYNO.Foto.Streaming", highSpec.capability.name)
        assertEquals("streaming", highSpec.method)
        assertEquals("101", highSpec.parameters["id"])
        assertEquals("\"item\"", highSpec.parameters["type"])
        assertEquals("\"high\"", highSpec.parameters["quality"])
        assertEquals("true", highSpec.parameters["use_mov"])
    }

    @Test
    fun `无转码版本或缺少 Streaming 能力时仅返回 original 画质`() = runBlocking {
        val capsWithoutStreaming = mapOf(
            "SYNO.Foto.Browse.Item" to ApiCapability("SYNO.Foto.Browse.Item", "entry.cgi", 1, 6, "JSON"),
            "SYNO.Foto.Download" to ApiCapability("SYNO.Foto.Download", "entry.cgi", 1, 2, "JSON"),
        )
        val ws = workspaceWith(
            capsWithoutStreaming,
            """{"success":true,"data":{"list":[{"id":101,"filename":"trip.mp4","type":"video","additional":{"video_convert":[{"quality":"high"},{"quality":"low"}]}}]}}""",
        )

        val options = SynologyPhotosRepository(ws).resolveVideoQualities(sampleVideo)
        assertEquals(listOf("original"), options.map { it.key })
    }
}
