package io.github.qwertyuiop1995.dsmnativeclient.feature

import io.github.qwertyuiop1995.dsmnativeclient.core.model.ConnectionRoute
import io.github.qwertyuiop1995.dsmnativeclient.core.model.MutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.domain.ApiCapability
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmErrorKind
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmSession
import io.github.qwertyuiop1995.dsmnativeclient.domain.NasProfile
import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.data.ChatRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.model.ChatChannel
import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.model.ChatPost
import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.ui.ChatMutationOutcome
import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.ui.canForwardPost
import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.ui.canOpenThread
import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.ui.classifyChatMutationOutcome
import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.ui.extractThreadReplies
import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.ui.selectableForwardTargets
import io.github.qwertyuiop1995.dsmnativeclient.feature.downloads.data.DownloadStationRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.downloads.ui.formatDownloadDestinationDisplay
import io.github.qwertyuiop1995.dsmnativeclient.feature.downloads.ui.isUnlimitedSpeedKbps
import io.github.qwertyuiop1995.dsmnativeclient.feature.downloads.ui.toggleExpandedRssSite
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.data.FileStationRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.ui.BandwidthOwnerDisplay
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.ui.BandwidthPolicyDisplay
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.ui.classifyBandwidthOwner
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.ui.classifyBandwidthPolicy
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.ui.parseHexColorArgbOrNull
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data.NasAdminRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.ui.ExclusiveSubmissionGuard
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.ui.SpkValidationError
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.ui.validateSpkFileSelection
import io.github.qwertyuiop1995.dsmnativeclient.feature.photos.data.SynologyPhotosRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.photos.model.PhotoAlbum
import io.github.qwertyuiop1995.dsmnativeclient.feature.photos.model.PhotoItem
import io.github.qwertyuiop1995.dsmnativeclient.feature.photos.model.PhotoSpace
import io.github.qwertyuiop1995.dsmnativeclient.feature.photos.ui.LocalDateTimeParts
import io.github.qwertyuiop1995.dsmnativeclient.feature.photos.ui.PhotoMutationOutcome
import io.github.qwertyuiop1995.dsmnativeclient.feature.photos.ui.buildPhotoMetadataEditPayload
import io.github.qwertyuiop1995.dsmnativeclient.feature.photos.ui.classifyPhotoMutationOutcome
import io.github.qwertyuiop1995.dsmnativeclient.feature.photos.ui.dateTimePartsToEpochSeconds
import io.github.qwertyuiop1995.dsmnativeclient.feature.photos.ui.epochSecondsToDateTimeParts
import io.github.qwertyuiop1995.dsmnativeclient.feature.photos.ui.isDeletableNormalAlbum
import io.github.qwertyuiop1995.dsmnativeclient.network.DsmApiClient
import io.github.qwertyuiop1995.dsmnativeclient.storage.WorkspaceCacheDirectories
import io.github.qwertyuiop1995.dsmnativeclient.storage.WorkspaceOwner
import io.github.qwertyuiop1995.dsmnativeclient.storage.WorkspaceOwnerLease
import java.io.ByteArrayInputStream
import java.io.IOException
import java.net.URLDecoder
import java.nio.file.Files
import java.util.TimeZone
import kotlinx.coroutines.runBlocking
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Protocol
import okhttp3.Request
import okhttp3.Response
import okhttp3.ResponseBody.Companion.toResponseBody
import okio.Buffer
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class AndroidUiCapabilitiesTest {
    private val profile = NasProfile("p1", "Lab NAS", "https://nas.example.invalid:5001", "tester")
    private val session = DsmSession("p1", "synthetic-sid", "synthetic-token")

    private fun workspaceWith(
        caps: Map<String, ApiCapability>,
        handler: (Request, String) -> String,
    ): ConnectedWorkspace {
        val http = OkHttpClient.Builder()
            .followRedirects(false)
            .followSslRedirects(false)
            .retryOnConnectionFailure(false)
            .addInterceptor { chain ->
                val req = chain.request()
                val body = Buffer().also { req.body?.writeTo(it) }.readUtf8()
                val reply = handler(req, body)
                Response.Builder()
                    .request(req)
                    .protocol(Protocol.HTTP_1_1)
                    .code(200)
                    .message("OK")
                    .body(reply.toResponseBody("application/json".toMediaType()))
                    .build()
            }
            .build()
        val cache = WorkspaceCacheDirectories(Files.createTempDirectory("lanstash-ui-test").toFile())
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

    private fun parseForm(body: String): Map<String, String> =
        body.split('&')
            .filter { it.contains('=') }
            .associate { pair ->
                val idx = pair.indexOf('=')
                URLDecoder.decode(pair.substring(0, idx), "UTF-8") to
                    URLDecoder.decode(pair.substring(idx + 1), "UTF-8")
            }

    // 1. File Station: 限速策略分类、分享页颜色解析与仓储读取
    @Test
    fun fileStationSettingsHelpers_preserveNotexistAndParseColorsSafely() {
        assertEquals(BandwidthPolicyDisplay.INHERITED, classifyBandwidthPolicy("notexist"))
        assertEquals(BandwidthPolicyDisplay.DISABLED, classifyBandwidthPolicy("disabled"))
        assertEquals(BandwidthPolicyDisplay.ENABLED, classifyBandwidthPolicy("enabled"))
        assertEquals(BandwidthPolicyDisplay.SCHEDULED, classifyBandwidthPolicy("scheduled"))
        assertEquals(BandwidthPolicyDisplay.CUSTOM, classifyBandwidthPolicy("other"))

        assertEquals(BandwidthOwnerDisplay.USER, classifyBandwidthOwner("local_user"))
        assertEquals(BandwidthOwnerDisplay.GROUP, classifyBandwidthOwner("local_group"))
        assertEquals(BandwidthOwnerDisplay.OTHER, classifyBandwidthOwner("domain_user"))

        assertEquals(0xFF1A2B3C.toInt(), parseHexColorArgbOrNull("#1A2B3C"))
        assertEquals(0xFF1A2B3C.toInt(), parseHexColorArgbOrNull("1a2b3c"))
        assertEquals(0x801A2B3C.toInt(), parseHexColorArgbOrNull("#801A2B3C"))
        assertNull(parseHexColorArgbOrNull(""))
        assertNull(parseHexColorArgbOrNull("#XYZ"))
    }

    @Test
    fun fileStationRepository_readsShareThemeAndGroupBandwidthRules() = runBlocking {
        val captured = mutableListOf<Map<String, String>>()
        val ws = workspaceWith(
            mapOf(
                "SYNO.Core.BandwidthControl" to ApiCapability("SYNO.Core.BandwidthControl", "entry.cgi", 1, 2, "JSON"),
                "SYNO.Core.Theme.FileSharingLogin" to ApiCapability("SYNO.Core.Theme.FileSharingLogin", "entry.cgi", 1, 1, "JSON"),
            ),
        ) { _, body ->
            val params = parseForm(body)
            captured += params
            when (params["api"]) {
                "SYNO.Core.BandwidthControl" -> """{"success":true,"data":{"bandwidths":[{"name":"users","owner_type":"local_group","policy":"notexist","upload_limit_1":0,"download_limit_1":512,"schedule_plan":""}]}}"""
                "SYNO.Core.Theme.FileSharingLogin" -> """{"success":true,"data":{"enable_logo_customize":true,"enable_background_customize":false,"background_color":"#223344","footer_msg":"Family NAS"}}"""
                else -> """{"success":true,"data":{}}"""
            }
        }
        val repo = FileStationRepository(ws)
        val groupRules = repo.listBandwidthRules("local_group")
        assertEquals(1, groupRules.size)
        assertEquals("notexist", groupRules.single().policy)
        assertEquals("\"local_group\"", captured.first()["owner_type"])

        val theme = repo.getShareTheme()
        assertTrue(theme.enableLogoCustomize)
        assertFalse(theme.enableBackgroundCustomize)
        assertEquals("#223344", theme.backgroundColor)
        assertEquals("Family NAS", theme.footerMessage)
    }

    // 2. Synology Photos: 主题浏览下钻、删除普通相册、日期绝对时间戳与 MutationResult 分类
    @Test
    fun photosHelpers_filterDeletableAlbumsAndBuildAbsoluteTimestampPayload() {
        val normal = PhotoAlbum(1, "Trip", 10, "normal", false, null, isFrozen = false, isTemporaryShared = false)
        val condition = PhotoAlbum(2, "Auto", 10, "condition", false, null, isFrozen = false, isTemporaryShared = false)
        val frozen = PhotoAlbum(3, "Frozen", 10, "normal", false, null, isFrozen = true, isTemporaryShared = false)
        val tempShared = PhotoAlbum(4, "Temp", 10, "normal", true, "abc", isFrozen = false, isTemporaryShared = true)
        assertTrue(isDeletableNormalAlbum(normal))
        assertFalse(isDeletableNormalAlbum(condition))
        assertFalse(isDeletableNormalAlbum(frozen))
        assertFalse(isDeletableNormalAlbum(tempShared))

        val utc = TimeZone.getTimeZone("UTC")
        val parts = LocalDateTimeParts(2026, 7, 15, 14, 30, 0)
        val epoch = dateTimePartsToEpochSeconds(parts, utc)
        assertEquals(parts, epochSecondsToDateTimeParts(epoch, utc))

        val item = PhotoItem(
            id = 10,
            unitId = 10,
            space = PhotoSpace.PERSONAL,
            filename = "IMG_001.JPG",
            filesize = 1024L,
            takenEpochSeconds = 1_700_000_000L,
            indexedEpochMillis = 1_700_000_000_000L,
            ownerUserId = 1026,
            folderId = 1,
            mediaType = "photo",
            cacheKey = "10_1",
            description = "Old",
        )
        val noChange = buildPhotoMetadataEditPayload(item, "Old", null)
        assertFalse(noChange.hasChanges)

        val changed = buildPhotoMetadataEditPayload(item, "  New caption  ", epoch)
        assertTrue(changed.hasChanges)
        assertEquals("New caption", changed.description)
        assertEquals(epoch, changed.absoluteTimeEpochSeconds)

        // SubmittedButUnverified 绝不能被归类为成功
        val unverified = MutationResult.SubmittedButUnverified(
            DsmFailure(null, "Unverified", "Refresh to check.", kind = DsmErrorKind.CONNECTION_FAILED),
        )
        assertEquals(PhotoMutationOutcome.UNCONFIRMED, classifyPhotoMutationOutcome(unverified))
        assertEquals(PhotoMutationOutcome.SUCCESS, classifyPhotoMutationOutcome(MutationResult.ConfirmedSuccess(Unit)))
        assertEquals(
            PhotoMutationOutcome.FAILURE,
            classifyPhotoMutationOutcome(
                MutationResult.PermissionDenied(DsmFailure(105, "Denied", "Check account permissions.", kind = DsmErrorKind.PERMISSION_DENIED)),
            ),
        )
    }

    @Test
    fun photosRepository_listsConceptsWithThumbnailsAndQueriesItemsByConceptId() = runBlocking {
        val captured = mutableListOf<Map<String, String>>()
        val ws = workspaceWith(
            mapOf(
                "SYNO.Foto.Browse.Concept" to ApiCapability("SYNO.Foto.Browse.Concept", "entry.cgi", 1, 2, "JSON"),
                "SYNO.Foto.Browse.Item" to ApiCapability("SYNO.Foto.Browse.Item", "entry.cgi", 1, 6, "JSON"),
                "SYNO.Foto.Browse.Album" to ApiCapability("SYNO.Foto.Browse.Album", "entry.cgi", 1, 5, "JSON"),
            ),
        ) { _, body ->
            val params = parseForm(body)
            captured += params
            when (params["api"]) {
                "SYNO.Foto.Browse.Concept" -> """{"success":true,"data":{"list":[{"id":42,"name":"Beach","item_count":18,"additional":{"thumbnail":{"unit_id":900,"cache_key":"900_1"}}}]}}"""
                "SYNO.Foto.Browse.Item" -> """{"success":true,"data":{"list":[{"id":900,"filename":"SEA.JPG","filesize":500,"time":1760688000,"indexed_time":1760688000500,"owner_user_id":1026,"folder_id":3,"type":"photo"}]}}"""
                "SYNO.Foto.Browse.Album" -> """{"success":true,"data":{}}"""
                else -> """{"success":true,"data":{}}"""
            }
        }
        val repo = SynologyPhotosRepository(ws)
        val concepts = repo.listConcepts(PhotoSpace.PERSONAL)
        assertEquals(1, concepts.size)
        assertEquals(42, concepts.single().id)
        assertEquals(900, concepts.single().coverUnitId)
        assertEquals("900_1", concepts.single().coverCacheKey)

        val conceptItems = repo.listItems(PhotoSpace.PERSONAL, conceptId = 42)
        assertEquals(1, conceptItems.size)
        val itemQueryParams = captured.first { it["api"] == "SYNO.Foto.Browse.Item" && it["method"] == "list" }
        assertEquals("42", itemQueryParams["concept_id"])

        val deleteRes = repo.deleteAlbum(77)
        assertTrue(deleteRes is MutationResult.ConfirmedSuccess)
        val deleteParams = captured.first { it["api"] == "SYNO.Foto.Browse.Album" && it["method"] == "delete" }
        assertEquals("[77]", deleteParams["id"])

        val metaRes = repo.updateItemMetadata(conceptItems.single(), absoluteTimeEpochSeconds = 1765000000L)
        assertTrue(metaRes is MutationResult.ConfirmedSuccess)
        val setParams = captured.first { it["api"] == "SYNO.Foto.Browse.Item" && it["method"] == "set" }
        assertEquals("1765000000", setParams["time"])
        assertNull(setParams["description"])
    }

    // 3. Synology Chat: 转发目标过滤、线程回复提取与仓储调用契约
    @Test
    fun chatHelpers_filterForwardTargetsExtractThreadRepliesAndClassifyMutation() {
        val current = ChatChannel("10", "General", encrypted = false)
        val validTarget = ChatChannel("11", "Dev", encrypted = false)
        val encryptedTarget = ChatChannel("12", "Secret", encrypted = true)
        val invalidIdTarget = ChatChannel("non-numeric", "Odd", encrypted = false)

        val targets = selectableForwardTargets(listOf(current, validTarget, encryptedTarget, invalidIdTarget), "10")
        assertEquals(listOf(validTarget), targets)

        val normalPost = ChatPost("100", "10", 1, "Root", createAt = 1000L)
        val encryptedPost = ChatPost("101", "10", 1, "", encrypted = true)
        assertTrue(canForwardPost(current, normalPost))
        assertFalse(canForwardPost(current, encryptedPost))
        assertFalse(canForwardPost(encryptedTarget, normalPost))
        assertTrue(canOpenThread(current, normalPost))
        assertFalse(canOpenThread(encryptedTarget, normalPost))

        val r2 = ChatPost("103", "10", 2, "Second", createAt = 3000L, threadId = "100")
        val r1 = ChatPost("102", "10", 3, "First", createAt = 2000L, threadId = "100")
        val replies = extractThreadReplies("100", listOf(r2, normalPost, r1))
        assertEquals(listOf(r1, r2), replies)

        val unverified = MutationResult.SubmittedButUnverified(
            DsmFailure(null, "Timeout", "Refresh the conversation.", kind = DsmErrorKind.CONNECTION_FAILED),
        )
        assertEquals(ChatMutationOutcome.UNCONFIRMED, classifyChatMutationOutcome(unverified))
    }

    @Test
    fun chatRepository_supportsThreadListReplyForwardAndCloseChannel() = runBlocking {
        val captured = mutableListOf<Map<String, String>>()
        val ws = workspaceWith(
            mapOf(
                "SYNO.Chat.Post" to ApiCapability("SYNO.Chat.Post", "entry.cgi", 1, 8, "JSON"),
                "SYNO.Chat.Channel" to ApiCapability("SYNO.Chat.Channel", "entry.cgi", 1, 5, "JSON"),
            ),
        ) { _, body ->
            val params = parseForm(body)
            captured += params
            when (params["method"]) {
                "list" -> """{"success":true,"data":{"posts":[{"post_id":"201","channel_id":"10","creator_id":2,"message":"Reply 1","create_at":2000,"thread_id":"100"}]}}"""
                "create" -> """{"success":true,"data":{"post_id":"202"}}"""
                "forward", "close" -> """{"success":true,"data":{}}"""
                else -> """{"success":true,"data":{}}"""
            }
        }
        val repo = ChatRepository(ws)
        val replies = repo.listPosts(channelId = "10", threadId = "100")
        assertEquals(1, replies.size)
        val listParams = captured.first { it["method"] == "list" }
        assertEquals("\"100\"", listParams["thread_id"])
        assertNull(listParams["post_id"])

        val sendRes = repo.sendMessage(channelId = "10", message = "Reply 2", threadId = "100")
        assertTrue(sendRes is MutationResult.ConfirmedSuccess)
        val sendParams = captured.first { it["method"] == "create" }
        assertEquals("\"100\"", sendParams["thread_id"])
        assertEquals("false", sendParams["is_thread"])

        val fwdRes = repo.forwardMessage(postId = "100", targetChannelIds = listOf("11", "12"))
        assertTrue(fwdRes is MutationResult.ConfirmedSuccess)
        val fwdParams = captured.first { it["method"] == "forward" }
        assertEquals("[11,12]", fwdParams["channel_ids"])

        val closeRes = repo.closeChannel("10")
        assertTrue(closeRes is MutationResult.ConfirmedSuccess)
        val closeParams = captured.first { it["method"] == "close" }
        assertEquals("\"10\"", closeParams["channel_id"])
    }

    // 4. Download Station: 设置展示格式化、RSS 展开切换与仓储调用
    @Test
    fun downloadUiHelpers_formatDestinationSpeedAndToggleRssExpansion() {
        assertEquals("/downloads/media", formatDownloadDestinationDisplay("downloads/media"))
        assertEquals("/downloads", formatDownloadDestinationDisplay("/downloads"))
        assertNull(formatDownloadDestinationDisplay("   "))

        assertTrue(isUnlimitedSpeedKbps(0))
        assertTrue(isUnlimitedSpeedKbps(-5))
        assertFalse(isUnlimitedSpeedKbps(512))

        val expanded1 = toggleExpandedRssSite(emptySet(), 5)
        assertEquals(setOf(5), expanded1)
        val expanded2 = toggleExpandedRssSite(expanded1, 9)
        assertEquals(setOf(5, 9), expanded2)
        assertEquals(setOf(9), toggleExpandedRssSite(expanded2, 5))
    }

    @Test
    fun downloadStationRepository_readsSettingsAndRssFeedsAndCreatesTask() = runBlocking {
        val captured = mutableListOf<Map<String, String>>()
        val ws = workspaceWith(
            mapOf(
                "SYNO.DownloadStation.Info" to ApiCapability("SYNO.DownloadStation.Info", "DownloadStation/info.cgi", 1, 2, "form"),
                "SYNO.DownloadStation.RSS.Feed" to ApiCapability("SYNO.DownloadStation.RSS.Feed", "DownloadStation/RSSfeed.cgi", 1, 1, "form"),
                "SYNO.DownloadStation.Task" to ApiCapability("SYNO.DownloadStation.Task", "DownloadStation/task.cgi", 1, 3, "form"),
            ),
        ) { _, body ->
            val params = parseForm(body)
            captured += params
            when (params["api"]) {
                "SYNO.DownloadStation.Info" -> """{"success":true,"data":{"default_destination":"downloads/tv","bt_max_download":2048,"bt_max_upload":0,"http_max_download":4096,"unzip_service_enabled":true}}"""
                "SYNO.DownloadStation.RSS.Feed" -> """{"success":true,"data":{"feeds":[{"title":"Episode 1","download_uri":"https://example.invalid/ep1.torrent","size":"1.2 GB"}]}}"""
                "SYNO.DownloadStation.Task" -> """{"success":true,"data":{}}"""
                else -> """{"success":true,"data":{}}"""
            }
        }
        val repo = DownloadStationRepository(ws)
        val settings = repo.getSettings()
        assertEquals("downloads/tv", settings.defaultDestination)
        assertEquals(2048, settings.btMaxDownload)
        assertEquals(0, settings.btMaxUpload)
        assertEquals(4096, settings.httpMaxDownload)
        assertTrue(settings.unzipEnabled)
        assertFalse(settings.scheduleEnabled)

        val feeds = repo.listRssFeeds(siteId = 3)
        assertEquals(1, feeds.size)
        assertEquals("Episode 1", feeds.single().title)

        val createRes = repo.createFromUri(feeds.single().downloadUri, "downloads/tv")
        assertTrue(createRes is MutationResult.ConfirmedSuccess)
        val createParams = captured.first { it["api"] == "SYNO.DownloadStation.Task" }
        assertEquals("https://example.invalid/ep1.torrent", createParams["uri"])
        assertEquals("downloads/tv", createParams["destination"])
    }

    // 5. NAS 套件中心: SPK 文件校验、防重互斥锁与流式上传结果语义
    @Test
    fun manualSpkUploadHelpers_validateExtensionSizeAndEnforceMutualExclusion() {
        assertNull(validateSpkFileSelection("DemoPackage-1.2.spk", 4096L))
        assertNull(validateSpkFileSelection("ARCHIVE.SPK", 1L))
        assertEquals(SpkValidationError.INVALID_EXTENSION, validateSpkFileSelection("archive.zip", 1024L))
        assertEquals(SpkValidationError.INVALID_EXTENSION, validateSpkFileSelection(".spk", 1024L))
        assertEquals(SpkValidationError.INVALID_SIZE, validateSpkFileSelection("demo.spk", 0L))
        assertEquals(SpkValidationError.INVALID_SIZE, validateSpkFileSelection("demo.spk", -1L))

        val guard = ExclusiveSubmissionGuard()
        assertFalse(guard.isBusy)
        assertTrue(guard.tryAcquire())
        assertTrue(guard.isBusy)
        assertFalse(guard.tryAcquire())
        guard.release()
        assertFalse(guard.isBusy)
        assertTrue(guard.tryAcquire())
    }

    @Test
    fun nasAdminRepository_uploadSpkPackage_handlesSuccessAndPostSubmitNetworkUncertainty() = runBlocking {
        var uploadedRequest: Request? = null
        val successWs = workspaceWith(
            mapOf(
                "SYNO.Core.Package.Installation" to ApiCapability("SYNO.Core.Package.Installation", "entry.cgi", 1, 2, "JSON"),
            ),
        ) { req, _ ->
            uploadedRequest = req
            """{"success":true,"data":{}}"""
        }
        val payload = "SPK_BINARY_SAMPLE".toByteArray()
        val okRes = NasAdminRepository(successWs).uploadSpkPackage(payload.size.toLong()) {
            ByteArrayInputStream(payload)
        }
        assertTrue(okRes is MutationResult.ConfirmedSuccess)
        assertNotNull(uploadedRequest)
        assertTrue(uploadedRequest!!.url.queryParameter("method") == "upload")

        val failingHttp = OkHttpClient.Builder()
            .retryOnConnectionFailure(false)
            .addInterceptor { throw IOException("Connection reset after upload") }
            .build()
        val failingWs = ConnectedWorkspace(
            profile = profile,
            resolvedProfile = profile,
            session = session,
            owner = WorkspaceOwner("p1", "rev1", "gen1"),
            lease = WorkspaceOwnerLease({}),
            capabilities = mapOf(
                "SYNO.Core.Package.Installation" to ApiCapability("SYNO.Core.Package.Installation", "entry.cgi", 1, 2, "JSON"),
            ),
            privileges = null,
            route = ConnectionRoute.LOCAL_DIRECT,
            api = DsmApiClient(failingHttp),
            cacheDirectories = WorkspaceCacheDirectories(Files.createTempDirectory("lanstash-spk-fail").toFile()),
        )
        val uncertainRes = NasAdminRepository(failingWs).uploadSpkPackage(payload.size.toLong()) {
            ByteArrayInputStream(payload)
        }
        assertTrue(uncertainRes is MutationResult.SubmittedButUnverified)
    }
}
