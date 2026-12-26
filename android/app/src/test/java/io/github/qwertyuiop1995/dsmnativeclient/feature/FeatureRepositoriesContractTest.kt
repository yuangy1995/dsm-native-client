package io.github.qwertyuiop1995.dsmnativeclient.feature

import io.github.qwertyuiop1995.dsmnativeclient.core.media.formatDurationMs
import io.github.qwertyuiop1995.dsmnativeclient.core.model.ConnectionRoute
import io.github.qwertyuiop1995.dsmnativeclient.core.model.DsmDesktopAppPrivileges
import io.github.qwertyuiop1995.dsmnativeclient.core.model.DsmDesktopApplication
import io.github.qwertyuiop1995.dsmnativeclient.core.model.MutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.model.WorkspaceSection
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.core.ui.normalizeNasFolderPath
import io.github.qwertyuiop1995.dsmnativeclient.domain.ApiCapability
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmErrorKind
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmSession
import io.github.qwertyuiop1995.dsmnativeclient.domain.NasProfile
import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.data.ChatRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.containers.data.ContainerRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.downloads.data.DownloadStationRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.data.FileStationRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.model.isSafeArchiveEntryPath
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data.NasAdminRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data.NasScheduledTask
import io.github.qwertyuiop1995.dsmnativeclient.feature.photos.data.SynologyPhotosRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.photos.model.PhotoItem
import io.github.qwertyuiop1995.dsmnativeclient.feature.photos.model.PhotoSpace
import io.github.qwertyuiop1995.dsmnativeclient.feature.vms.data.VmmRepository
import io.github.qwertyuiop1995.dsmnativeclient.network.DsmApiClient
import io.github.qwertyuiop1995.dsmnativeclient.network.dsmApiFailure
import io.github.qwertyuiop1995.dsmnativeclient.storage.WorkspaceCacheDirectories
import io.github.qwertyuiop1995.dsmnativeclient.storage.WorkspaceOwner
import io.github.qwertyuiop1995.dsmnativeclient.storage.WorkspaceOwnerLease
import java.net.URLDecoder
import java.nio.file.Files
import kotlinx.coroutines.runBlocking
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Protocol
import okhttp3.Request
import okhttp3.Response
import okhttp3.ResponseBody.Companion.toResponseBody
import okio.Buffer
import org.junit.Assert.*
import org.junit.Test

class FeatureRepositoriesContractTest {
    private val profile = NasProfile("p1", "Test NAS", "https://nas.example.invalid:5001", "admin")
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
        val cache = WorkspaceCacheDirectories(Files.createTempDirectory("lanstash-test").toFile())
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
    fun `归档路径逃逸检测拒绝越界条目`() {
        assertTrue(isSafeArchiveEntryPath("docs/report.pdf"))
        assertFalse(isSafeArchiveEntryPath("../escape.sh"))
        assertFalse(isSafeArchiveEntryPath("/etc/passwd"))
        assertFalse(isSafeArchiveEntryPath("a\\..\\b.txt"))
    }

    @Test
    fun `FileStation 限速查询使用 list 与首字母大写 FileStation 且权限传 real_path`() = runBlocking {
        val bodies = mutableListOf<String>()
        val ws = workspaceWith(
            mapOf(
                "SYNO.Core.BandwidthControl" to ApiCapability("SYNO.Core.BandwidthControl", "entry.cgi", 1, 2, "JSON"),
                "SYNO.FileStation.Property.ACLOwner" to ApiCapability("SYNO.FileStation.Property.ACLOwner", "entry.cgi", 1, 1, "JSON"),
                "SYNO.Core.ACL" to ApiCapability("SYNO.Core.ACL", "entry.cgi", 1, 2, "JSON"),
            ),
        ) { _, body ->
            bodies += body
            when {
                body.contains("BandwidthControl") -> """{"success":true,"data":{"bandwidths":[{"name":"alice","owner_type":"local_user","policy":"custom","upload_limit_1":100,"download_limit_1":200,"schedule_plan":""}],"total":1}}"""
                body.contains("ACLOwner") -> """{"success":true,"data":{"name":"alice","type":"user"}}"""
                else -> """{"success":true,"data":{"acl":[],"acl_editable":true,"change_permission":true,"is_acl":true,"is_inherited":false}}"""
            }
        }
        val repo = FileStationRepository(ws)
        val rules = repo.listBandwidthRules()
        assertEquals(1, rules.size)
        assertTrue(bodies.first().contains("method=list"))
        assertTrue(bodies.first().contains("FileStation"))

        val perm = repo.getPermissions("/volume1/share/a.txt")
        assertEquals("alice", perm.ownerName)
        assertTrue(bodies.any { it.contains("%2Fvolume1%2Fshare%2Fa.txt") })
    }

    @Test
    fun `Photos 正确解析 Unix 秒与毫秒时间并区分 801 共享空间关闭`() = runBlocking {
        val ws = workspaceWith(
            mapOf(
                "SYNO.Foto.UserInfo" to ApiCapability("SYNO.Foto.UserInfo", "entry.cgi", 1, 1, "JSON"),
                "SYNO.Foto.Setting.TeamSpace" to ApiCapability("SYNO.Foto.Setting.TeamSpace", "entry.cgi", 1, 1, "JSON"),
                "SYNO.FotoTeam.Browse.Item" to ApiCapability("SYNO.FotoTeam.Browse.Item", "entry.cgi", 1, 6, "JSON"),
                "SYNO.Foto.Browse.Item" to ApiCapability("SYNO.Foto.Browse.Item", "entry.cgi", 1, 6, "JSON"),
            ),
        ) { _, body ->
            when {
                body.contains("UserInfo") -> """{"success":true,"data":{"enabled":true,"name":"alice"}}"""
                body.contains("TeamSpace") -> """{"success":false,"error":{"code":801}}"""
                else -> """{"success":true,"data":{"list":[{"id":9,"filename":"IMG_1.HEIC","filesize":1234,"time":1760688000,"indexed_time":1760688001500,"owner_user_id":1026,"folder_id":1,"type":"photo","additional":{"thumbnail":{"unit_id":9,"cache_key":"9_1"}}}]}}"""
            }
        }
        val repo = SynologyPhotosRepository(ws)
        val summary = repo.probeAvailability()
        assertTrue(summary.personalAvailable)
        assertFalse(summary.sharedAvailable)
        assertTrue(summary.sharedDisabledByServer)

        val items = repo.listItems(PhotoSpace.PERSONAL)
        assertEquals(1, items.size)
        assertEquals(1760688000L, items.single().takenEpochSeconds)
        assertEquals(1760688001500L, items.single().indexedEpochMillis)
    }

    @Test
    fun `DownloadStation2 备用读取单数 task 与整数状态，Container 兼容 data null 与单数 network`() = runBlocking {
        val ws = workspaceWith(
            mapOf(
                "SYNO.DownloadStation2.Task" to ApiCapability("SYNO.DownloadStation2.Task", "entry.cgi", 1, 2, "JSON"),
                "SYNO.Docker.Network" to ApiCapability("SYNO.Docker.Network", "entry.cgi", 1, 1, "JSON"),
                "SYNO.Docker.Project" to ApiCapability("SYNO.Docker.Project", "entry.cgi", 1, 1, "JSON"),
                "SYNO.Docker.Registry" to ApiCapability("SYNO.Docker.Registry", "entry.cgi", 1, 2, "JSON"),
            ),
        ) { _, body ->
            when {
                body.contains("DownloadStation2.Task") -> """{"success":true,"data":{"task":[{"id":"dbid_1","title":"iso","size":1000,"status":2,"type":"http","username":"admin"}]}}"""
                body.contains("Docker.Network") -> """{"success":true,"data":{"network":[{"id":"n1","name":"bridge","driver":"bridge","subnet":"172.17.0.0/16","gateway":"172.17.0.1"}]}}"""
                body.contains("Docker.Project") -> """{"success":true,"data":null}"""
                body.contains("Docker.Registry") -> {
                    assertTrue(body.contains("version=1"))
                    """{"success":true,"data":[{"tag":"latest"},{"tag":"alpine"}]}"""
                }
                else -> """{"success":true,"data":{}}"""
            }
        }
        val dsTasks = DownloadStationRepository(ws).listTasks()
        assertEquals("downloading", dsTasks.single().status)

        val containerRepo = ContainerRepository(ws)
        assertEquals("bridge", containerRepo.listNetworks().single().name)
        assertTrue(containerRepo.listProjects().isEmpty())
        assertEquals(listOf("latest", "alpine"), containerRepo.listRegistryTags("nginx"))
    }

    @Test
    fun `Chat、NAS 与 VMM 正确处理内部 KiB 换算与空 protect_ids`() = runBlocking {
        val ws = workspaceWith(
            mapOf(
                "SYNO.Chat.Channel" to ApiCapability("SYNO.Chat.Channel", "entry.cgi", 1, 5, "JSON"),
                "SYNO.Core.System" to ApiCapability("SYNO.Core.System", "entry.cgi", 1, 3, "JSON"),
                "SYNO.Virtualization.Guest" to ApiCapability("SYNO.Virtualization.Guest", "entry.cgi", 1, 2, "JSON"),
                "SYNO.Virtualization.GuestProtect.Plan" to ApiCapability("SYNO.Virtualization.GuestProtect.Plan", "entry.cgi", 1, 2, "JSON"),
            ),
        ) { _, body ->
            when {
                body.contains("Chat.Channel") -> """{"success":true,"data":{"channels":[{"channel_id":"7","name":"General","unread":3,"last_post_at":100}]}}"""
                body.contains("Core.System") -> """{"success":true,"data":{"model":"DS923+","firmware_ver":"DSM 7.2.1","ram_size":8192,"cpu_cores":4,"sys_temp":41,"up_time":"12:00:00"}}"""
                body.contains("GuestProtect.Plan") -> """{"success":true,"data":{"protect_ids":[]}}"""
                else -> """{"success":true,"data":{"guests":[{"guest_id":"vm-1","name":"Ubuntu","status":"running","vcpu_num":2,"vram_size":2097152}]}}"""
            }
        }
        assertEquals(3, ChatRepository(ws).listChannels().single().unreadCount)
        assertEquals("DS923+", NasAdminRepository(ws).getOverview().model)
        val vmm = VmmRepository(ws)
        assertEquals(2048L, vmm.listGuests().single().vramSizeMb)
        assertTrue(vmm.listProtectionPlans().protectIds.isEmpty())
    }

    @Test
    fun `Photos 视频流解析按画质优先级选择 Streaming v2，无转码版时回退无 force_download 的 Download v2`() = runBlocking {
        val videoItem = PhotoItem(
            id = 42,
            unitId = 42,
            space = PhotoSpace.PERSONAL,
            filename = "clip.mp4",
            filesize = 8_388_608L,
            takenEpochSeconds = 1760688000L,
            indexedEpochMillis = 1760688000000L,
            ownerUserId = 1026,
            folderId = 1,
            mediaType = "video",
            cacheKey = "42_1",
        )
        val caps = mapOf(
            "SYNO.Foto.Browse.Item" to ApiCapability("SYNO.Foto.Browse.Item", "entry.cgi", 1, 6, "JSON"),
            "SYNO.Foto.Streaming" to ApiCapability("SYNO.Foto.Streaming", "entry.cgi", 1, 2, "JSON"),
            "SYNO.Foto.Download" to ApiCapability("SYNO.Foto.Download", "entry.cgi", 1, 2, "JSON"),
        )
        val wsStreaming = workspaceWith(caps) { _, _ ->
            """{"success":true,"data":{"list":[{"id":42,"filename":"clip.mp4","type":"video","additional":{"video_convert":[{"quality":"low"},{"quality":"high"},{"quality":"orig_h264"}]}}]}}"""
        }
        val streamSpec = SynologyPhotosRepository(wsStreaming).resolveVideoStream(videoItem)
        assertEquals("SYNO.Foto.Streaming", streamSpec.capability.name)
        assertEquals("streaming", streamSpec.method)
        assertEquals("42", streamSpec.parameters["id"])
        assertEquals("\"item\"", streamSpec.parameters["type"])
        assertEquals("\"orig_h264\"", streamSpec.parameters["quality"])
        assertEquals("true", streamSpec.parameters["use_mov"])
        assertFalse(streamSpec.preferLocalTempFile)

        val wsRaw = workspaceWith(caps) { _, _ ->
            """{"success":true,"data":{"list":[{"id":42,"filename":"clip.mp4","type":"video","additional":{"video_convert":[]}}]}}"""
        }
        val rawSpec = SynologyPhotosRepository(wsRaw).resolveVideoStream(videoItem)
        assertEquals("SYNO.Foto.Download", rawSpec.capability.name)
        assertEquals("download", rawSpec.method)
        assertEquals("[42]", rawSpec.parameters["item_id"])
        assertFalse(rawSpec.parameters.containsKey("force_download"))
    }

    @Test
    fun `Photos 实况照片定位 live_type video 单元且缺失时绝不回退主照片 ID`() = runBlocking {
        val liveItem = PhotoItem(
            id = 88,
            unitId = 88,
            space = PhotoSpace.SHARED,
            filename = "IMG_0088.HEIC",
            filesize = 3_145_728L,
            takenEpochSeconds = 1760688000L,
            indexedEpochMillis = 1760688000000L,
            ownerUserId = 0,
            folderId = 2,
            mediaType = "live",
            cacheKey = "88_1",
        )
        val caps = mapOf(
            "SYNO.FotoTeam.Browse.Unit" to ApiCapability("SYNO.FotoTeam.Browse.Unit", "entry.cgi", 1, 1, "JSON"),
            "SYNO.FotoTeam.Streaming" to ApiCapability("SYNO.FotoTeam.Streaming", "entry.cgi", 1, 2, "JSON"),
            "SYNO.FotoTeam.Download" to ApiCapability("SYNO.FotoTeam.Download", "entry.cgi", 1, 2, "JSON"),
        )
        val wsLive = workspaceWith(caps) { _, _ ->
            """{"success":true,"data":{"list":[{"id_item":88,"unit":[{"id":8801,"live_type":"photo"},{"id":8802,"live_type":"video","filename":"IMG_0088.MOV","additional":{"video_convert":[{"quality":"high"}]}}]}]}}"""
        }
        val liveSpec = SynologyPhotosRepository(wsLive).resolveVideoStream(liveItem)
        assertEquals("SYNO.FotoTeam.Streaming", liveSpec.capability.name)
        assertEquals("8802", liveSpec.parameters["id"])
        assertEquals("\"unit\"", liveSpec.parameters["type"])
        assertEquals("\"high\"", liveSpec.parameters["quality"])
        assertTrue(liveSpec.preferLocalTempFile)

        val wsMissingVideoUnit = workspaceWith(caps) { _, _ ->
            """{"success":true,"data":{"list":[{"id_item":88,"unit":[{"id":8801,"live_type":"photo"}]}]}}"""
        }
        var threw = false
        try {
            SynologyPhotosRepository(wsMissingVideoUnit).resolveVideoStream(liveItem)
        } catch (_: DsmFailure) {
            threw = true
        }
        assertTrue("Expected failure when live_type=video unit is missing", threw)
    }

    @Test
    fun `Range 探测解析 HTTP 206 Content-Range 与目录路径规范化及格式化正确`() = runBlocking {
        val http = OkHttpClient.Builder()
            .addInterceptor { chain ->
                val req = chain.request()
                assertEquals("bytes=0-0", req.header("Range"))
                Response.Builder()
                    .request(req)
                    .protocol(Protocol.HTTP_1_1)
                    .code(206)
                    .message("Partial Content")
                    .header("Content-Range", "bytes 0-0/12345678")
                    .body(byteArrayOf(0).toResponseBody("video/mp4".toMediaType()))
                    .build()
            }
            .build()
        val api = DsmApiClient(http)
        val cap = ApiCapability("SYNO.FileStation.Download", "entry.cgi", 1, 2, "JSON")
        val probed = api.probeBinaryTotalLength(profile, session, cap, 2, "download", mapOf("path" to "\"/video/a.mp4\""))
        assertEquals(12345678L, probed)

        assertEquals("/downloads/movies", normalizeNasFolderPath("downloads//movies/", stripLeadingSlash = false))
        assertEquals("downloads/movies", normalizeNasFolderPath("/downloads/movies/", stripLeadingSlash = true))
        assertEquals("", normalizeNasFolderPath(" / ", stripLeadingSlash = false))
        assertEquals("00:00", formatDurationMs(-100))
        assertEquals("02:05", formatDurationMs(125_000))
        assertEquals("1:01:05", formatDurationMs(3_665_000))
    }

    @Test
    fun `FileStation 设置正确解析枚举字符串，Chat 私聊正确解析对方昵称，Photos 视频时长按毫秒解析`() = runBlocking {
        val ws = workspaceWith(
            mapOf(
                "SYNO.FileStation.Settings" to ApiCapability("SYNO.FileStation.Settings", "entry.cgi", 1, 1, "JSON"),
                "SYNO.Chat.User" to ApiCapability("SYNO.Chat.User", "entry.cgi", 1, 2, "JSON"),
                "SYNO.Chat.Channel" to ApiCapability("SYNO.Chat.Channel", "entry.cgi", 1, 5, "JSON"),
                "SYNO.Foto.Browse.Item" to ApiCapability("SYNO.Foto.Browse.Item", "entry.cgi", 1, 6, "JSON"),
            ),
        ) { _, body ->
            when {
                body.contains("FileStation.Settings") ->
                    """{"success":true,"data":{"bandwidth_enable":"bandwidth_enable","sharing_allow":"all","file_request_allow":"none","transfer_log_enable":true,"use_unix_default_perm":false}}"""
                body.contains("Chat.User") ->
                    """{"success":true,"data":{"users":[{"user_id":1,"username":"admin","nickname":"Admin"},{"user_id":2,"username":"alice","nickname":"Alice"}]}}"""
                body.contains("Chat.Channel") ->
                    """{"success":true,"data":{"channels":[{"channel_id":"10","name":"","type":"direct","members":[1,2],"unread":1,"last_post":{"message":"hello","create_at":1760688000}}]}}"""
                else ->
                    """{"success":true,"data":{"list":[{"id":5,"filename":"clip.mp4","filesize":1024,"time":1760688000,"indexed_time":1760688000000,"owner_user_id":1,"folder_id":1,"type":"video","additional":{"video_meta":{"duration":30000}}}]}}"""
            }
        }
        val settings = FileStationRepository(ws).getSettings()
        assertTrue(settings.bandwidthEnable)
        assertTrue(settings.sharingAllow)
        assertFalse(settings.fileRequestAllow)
        assertTrue(settings.transferLogEnable)

        val dm = ChatRepository(ws).listChannels().single()
        assertEquals("Alice", dm.name)
        assertEquals("hello", dm.lastMessageSummary)

        val video = SynologyPhotosRepository(ws).listItems(PhotoSpace.PERSONAL).single()
        assertEquals(30_000L, video.durationMillis)
        assertEquals("00:30", formatDurationMs(video.durationMillis!!.toInt()))
    }

    @Test
    fun `Container 列表兼容对象型 State 字段不崩溃且正确识别运行态`() = runBlocking {
        val ws = workspaceWith(
            mapOf("SYNO.Docker.Container" to ApiCapability("SYNO.Docker.Container", "entry.cgi", 1, 1, "JSON")),
        ) { _, _ ->
            """{"success":true,"data":{"containers":[{"Id":"c1","Name":"/nginx","Image":"nginx:latest","State":{"Running":true,"Status":"running"},"Status":"Up 2 hours"}]}}"""
        }
        val list = ContainerRepository(ws).listContainers()
        assertEquals(1, list.size)
        assertEquals("nginx", list.single().name)
        assertTrue(list.single().isRunning)
    }

    @Test
    fun `Photos 删除携带 folder_id 空数组、统一轮询 BackgroundTask_Info 并以 Item_get 空回读确认`() = runBlocking {
        val requests = mutableListOf<String>()
        var statusPollCount = 0
        val ws = workspaceWith(
            mapOf(
                "SYNO.FotoTeam.BackgroundTask.File" to ApiCapability("SYNO.FotoTeam.BackgroundTask.File", "entry.cgi", 1, 1, "JSON"),
                "SYNO.Foto.BackgroundTask.Info" to ApiCapability("SYNO.Foto.BackgroundTask.Info", "entry.cgi", 1, 1, "JSON"),
                "SYNO.FotoTeam.Browse.Item" to ApiCapability("SYNO.FotoTeam.Browse.Item", "entry.cgi", 1, 6, "JSON"),
            ),
        ) { _, body ->
            requests += body
            when {
                body.contains("SYNO.FotoTeam.BackgroundTask.File") && body.contains("method=delete") ->
                    """{"success":true,"data":{"task_info":{"id":42}}}"""
                body.contains("SYNO.Foto.BackgroundTask.Info") && body.contains("method=get_status") -> {
                    statusPollCount++
                    if (statusPollCount == 1) {
                        """{"success":true,"data":{"list":[{"id":42,"status":"waiting","completion":0,"total":2,"error":0,"skip":0}]}}"""
                    } else {
                        """{"success":true,"data":{"list":[{"id":42,"status":"done","completion":2,"total":2,"error":0,"skip":0}]}}"""
                    }
                }
                body.contains("SYNO.FotoTeam.Browse.Item") && body.contains("method=get") ->
                    """{"success":true,"data":{"list":[]}}"""
                else -> """{"success":false,"error":{"code":101}}"""
            }
        }
        val repo = SynologyPhotosRepository(ws, deletionPollIntervalMs = 0L)
        val result = repo.deleteItems(PhotoSpace.SHARED, listOf(11, 12))
        assertTrue("Expected ConfirmedSuccess but got $result", result is MutationResult.ConfirmedSuccess)
        val deleteReq = requests.single { it.contains("method=delete") }
        assertTrue(deleteReq.contains("api=SYNO.FotoTeam.BackgroundTask.File"))
        assertTrue(deleteReq.contains("item_id=%5B11%2C12%5D"))
        assertTrue(deleteReq.contains("folder_id=%5B%5D"))
        assertEquals(2, statusPollCount)
        assertTrue(requests.any { it.contains("api=SYNO.Foto.BackgroundTask.Info") && it.contains("method=get_status") && it.contains("id=%5B42%5D") })
        assertTrue(requests.any { it.contains("api=SYNO.FotoTeam.Browse.Item") && it.contains("method=get") && it.contains("version=5") })
    }

    @Test
    fun `Photos 删除任务有错误或权限拒绝时不误报成功且不重发删除`() = runBlocking {
        val deleteCallsOnError = mutableListOf<String>()
        val wsTaskError = workspaceWith(
            mapOf(
                "SYNO.Foto.BackgroundTask.File" to ApiCapability("SYNO.Foto.BackgroundTask.File", "entry.cgi", 1, 1, "JSON"),
                "SYNO.Foto.BackgroundTask.Info" to ApiCapability("SYNO.Foto.BackgroundTask.Info", "entry.cgi", 1, 1, "JSON"),
                "SYNO.Foto.Browse.Item" to ApiCapability("SYNO.Foto.Browse.Item", "entry.cgi", 1, 6, "JSON"),
            ),
        ) { _, body ->
            if (body.contains("method=delete")) deleteCallsOnError += body
            when {
                body.contains("method=delete") -> """{"success":true,"data":{"task_info":{"id":7}}}"""
                body.contains("method=get_status") ->
                    """{"success":true,"data":{"list":[{"id":7,"status":"done","completion":1,"total":1,"error":1,"skip":0}]}}"""
                else -> """{"success":true,"data":{"list":[]}}"""
            }
        }
        val errRes = SynologyPhotosRepository(wsTaskError, deletionPollIntervalMs = 0L).deleteItems(PhotoSpace.PERSONAL, listOf(99))
        assertTrue(errRes is MutationResult.ConfirmedFailure)
        assertEquals(1, deleteCallsOnError.size)

        val deleteCallsOnDenied = mutableListOf<String>()
        val wsDenied = workspaceWith(
            mapOf(
                "SYNO.Foto.BackgroundTask.File" to ApiCapability("SYNO.Foto.BackgroundTask.File", "entry.cgi", 1, 1, "JSON"),
                "SYNO.Foto.Browse.Item" to ApiCapability("SYNO.Foto.Browse.Item", "entry.cgi", 1, 6, "JSON"),
            ),
        ) { _, body ->
            if (body.contains("method=delete")) deleteCallsOnDenied += body
            """{"success":false,"error":{"code":105}}"""
        }
        val deniedRes = SynologyPhotosRepository(wsDenied, deletionPollIntervalMs = 0L).deleteItems(PhotoSpace.PERSONAL, listOf(99))
        assertTrue(deniedRes is MutationResult.PermissionDenied)
        assertEquals(1, deleteCallsOnDenied.size)
    }

    @Test
    fun `Photos 相册列表固定走 SYNO_Foto_Browse_Item 并按 owner_user_id 准确区分共享与个人空间`() = runBlocking {
        val requests = mutableListOf<String>()
        val ws = workspaceWith(
            mapOf(
                "SYNO.Foto.Browse.Item" to ApiCapability("SYNO.Foto.Browse.Item", "entry.cgi", 1, 6, "JSON"),
                "SYNO.FotoTeam.Browse.Item" to ApiCapability("SYNO.FotoTeam.Browse.Item", "entry.cgi", 1, 6, "JSON"),
            ),
        ) { _, body ->
            requests += body
            """{"success":true,"data":{"list":[
                {"id":1,"filename":"shared.jpg","filesize":100,"time":1760688000,"indexed_time":1760688000000,"owner_user_id":0,"folder_id":2,"type":"photo"},
                {"id":2,"filename":"personal.jpg","filesize":200,"time":1760688000,"indexed_time":1760688000000,"owner_user_id":1026,"folder_id":3,"type":"photo"}
            ]}}"""
        }
        val items = SynologyPhotosRepository(ws).listItems(space = PhotoSpace.SHARED, albumId = 55)
        assertTrue(requests.single().contains("api=SYNO.Foto.Browse.Item"))
        assertEquals(PhotoSpace.SHARED, items.first { it.id == 1 }.space)
        assertEquals(PhotoSpace.PERSONAL, items.first { it.id == 2 }.space)
    }

    @Test
    fun `FileItem 正确将 jfif 识别为可预览图片格式`() {
        val lower = io.github.qwertyuiop1995.dsmnativeclient.feature.files.model.FileItem(
            name = "sample.jfif",
            path = "/share/sample.jfif",
            isDir = false,
            extension = "jfif",
        )
        val upper = lower.copy(name = "SAMPLE.JFIF", path = "/share/SAMPLE.JFIF", extension = "JFIF")
        assertTrue(lower.isImage)
        assertTrue(upper.isImage)
    }

    private fun parseForm(body: String): Map<String, String> =
        body.split('&')
            .filter { it.isNotBlank() }
            .associate { pair ->
                val idx = pair.indexOf('=')
                if (idx < 0) {
                    URLDecoder.decode(pair, "UTF-8") to ""
                } else {
                    URLDecoder.decode(pair.substring(0, idx), "UTF-8") to URLDecoder.decode(pair.substring(idx + 1), "UTF-8")
                }
            }

    @Test
    fun `FileStation Settings 读取保留真实枚举并按合法枚举差量提交`() = runBlocking {
        val captured = mutableListOf<Map<String, String>>()
        val ws = workspaceWith(
            mapOf("SYNO.FileStation.Settings" to ApiCapability("SYNO.FileStation.Settings", "entry.cgi", 1, 1, "JSON")),
        ) { _, body ->
            val form = parseForm(body)
            captured += form
            if (form["method"] == "get") {
                """{"success":true,"data":{"bandwidth_enable":"bandwidth_schedule","sharing_allow":"per_user","file_request_allow":"admin","transfer_log_enable":false,"use_unix_default_perm":true}}"""
            } else {
                """{"success":true}"""
            }
        }
        val repo = FileStationRepository(ws)
        val baseline = repo.getSettings()
        assertEquals("bandwidth_schedule", baseline.bandwidthMode)
        assertEquals("per_user", baseline.sharingAllowMode)
        assertEquals("admin", baseline.fileRequestAllowMode)
        assertTrue(baseline.bandwidthEnable)
        assertTrue(baseline.sharingAllow)
        assertFalse(baseline.fileRequestAllow)

        val logRes = repo.updateSettings(baseline.copy(transferLogEnable = true), baseline = baseline)
        assertTrue(logRes is MutationResult.ConfirmedSuccess)
        val logForm = captured.last()
        assertEquals("set", logForm["method"])
        assertEquals("true", logForm["transfer_log_enable"])
        assertNull("Delta update must not resend unchanged sharing_allow", logForm["sharing_allow"])
        assertNull("Delta update must not resend unchanged bandwidth_enable", logForm["bandwidth_enable"])

        val shareRes = repo.updateSettings(
            baseline.copy(sharingAllow = false, sharingAllowMode = "admin", fileRequestAllow = true, fileRequestAllowMode = "everyone"),
            baseline = baseline,
        )
        assertTrue(shareRes is MutationResult.ConfirmedSuccess)
        val shareForm = captured.last()
        assertEquals("\"admin\"", shareForm["sharing_allow"])
        assertEquals("\"everyone\"", shareForm["file_request_allow"])
    }

    @Test
    fun `FileStation BackgroundTask Sharing Mount 与 Extract 严格遵循协议参数格式`() = runBlocking {
        val captured = mutableListOf<Map<String, String>>()
        val ws = workspaceWith(
            mapOf(
                "SYNO.FileStation.BackgroundTask" to ApiCapability("SYNO.FileStation.BackgroundTask", "entry.cgi", 1, 3, "JSON"),
                "SYNO.FileStation.CopyMove" to ApiCapability("SYNO.FileStation.CopyMove", "entry.cgi", 1, 3, "JSON"),
                "SYNO.FileStation.Sharing" to ApiCapability("SYNO.FileStation.Sharing", "entry.cgi", 1, 3, "JSON"),
                "SYNO.FileStation.Mount.List" to ApiCapability("SYNO.FileStation.Mount.List", "entry.cgi", 1, 1, "JSON"),
                "SYNO.FileStation.Extract" to ApiCapability("SYNO.FileStation.Extract", "entry.cgi", 1, 2, "JSON"),
            ),
        ) { _, body ->
            val form = parseForm(body)
            captured += form
            when {
                form["api"] == "SYNO.FileStation.Sharing" && form["method"] == "create" ->
                    """{"success":true,"data":{"links":[{"id":"lnk1","name":"dir","path":"/share/dir","url":"https://nas.example.invalid/s/lnk1","isFolder":true}]}}"""
                form["api"] == "SYNO.FileStation.Mount.List" && form["method"] == "get" ->
                    """{"success":true,"data":{"remoteList":[{"mount_point":"/share/remote","source":"//srv/data","type":"cifs"}],"isoList":[{"mount_point":"/share/iso","source":"/share/a.iso","type":"iso"}]}}"""
                form["api"] == "SYNO.FileStation.Extract" && form["method"] == "list" ->
                    """{"success":true,"data":{"items":[{"itemid":7,"name":"doc.txt","path":"doc.txt","is_dir":false,"size":42}]}}"""
                form["api"] == "SYNO.FileStation.Extract" && form["method"] == "start" ->
                    """{"success":true,"data":{"taskid":"ext_1"}}"""
                form["api"] == "SYNO.FileStation.Extract" && form["method"] == "status" ->
                    """{"success":true,"data":{"finished":true}}"""
                else -> """{"success":true,"data":{}}"""
            }
        }
        val repo = FileStationRepository(ws)

        assertTrue(repo.stopOrCleanBackgroundTask("bg_1", clean = true) is MutationResult.ConfirmedSuccess)
        val clearForm = captured.last()
        assertEquals("SYNO.FileStation.BackgroundTask", clearForm["api"])
        assertEquals("clear_finished", clearForm["method"])
        assertEquals("""["bg_1"]""", clearForm["taskid"])

        assertTrue(repo.stopOrCleanBackgroundTask("bg_2", clean = false, taskApi = "SYNO.FileStation.CopyMove") is MutationResult.ConfirmedSuccess)
        val stopForm = captured.last()
        assertEquals("SYNO.FileStation.CopyMove", stopForm["api"])
        assertEquals("stop", stopForm["method"])
        assertEquals("\"bg_2\"", stopForm["taskid"])

        assertTrue(repo.stopOrCleanBackgroundTask("bg_3", clean = false, taskApi = "SYNO.FileStation.Unknown") is MutationResult.Unsupported)

        val shareCreated = repo.createShareLink("/share/dir", enableUpload = true)
        assertTrue(shareCreated is MutationResult.ConfirmedSuccess)
        val createShareForm = captured.last()
        assertEquals("""["/share/dir"]""", createShareForm["path"])
        assertEquals("true", createShareForm["file_request"])
        assertNull(createShareForm["enable_upload"])

        assertTrue(repo.deleteShareLink("lnk1") is MutationResult.ConfirmedSuccess)
        assertEquals("""["lnk1"]""", captured.last()["id"])

        val mounts = repo.listMounts()
        assertEquals(2, mounts.size)
        assertEquals("//srv/data", mounts[0].remotePath)
        assertEquals("cifs", mounts[0].protocol)
        assertEquals("/share/a.iso", mounts[1].remotePath)

        assertTrue(repo.unmount("/share/remote") is MutationResult.ConfirmedSuccess)
        val unmountForm = captured.last()
        assertEquals("SYNO.FileStation.Mount.List", unmountForm["api"])
        assertEquals("unmount", unmountForm["method"])
        assertEquals("""["/share/remote"]""", unmountForm["mount_point"])

        val archiveItems = repo.listArchive("/share/pack.zip")
        assertEquals(7, archiveItems.single().itemId)

        assertTrue(repo.extract("/share/pack.zip", "/share/out", overwrite = false, itemIds = listOf(8, 3, 3)) is MutationResult.ConfirmedSuccess)
        val extractStartForm = captured.first { it["api"] == "SYNO.FileStation.Extract" && it["method"] == "start" }
        assertEquals("\"3,8\"", extractStartForm["item_id"])
    }

    @Test
    fun `Chat 线程回复置顶转发与编辑时间解析对齐最新契约`() = runBlocking {
        val captured = mutableListOf<Map<String, String>>()
        val ws = workspaceWith(
            mapOf("SYNO.Chat.Post" to ApiCapability("SYNO.Chat.Post", "entry.cgi", 1, 8, "JSON")),
        ) { _, body ->
            val form = parseForm(body)
            captured += form
            when (form["method"]) {
                "create" -> """{"success":true,"data":{"post_id":"9001"}}"""
                "list" -> """{"success":true,"data":{"posts":[{"post_id":"101","channel_id":"7","creator_id":2,"message":"edited","create_at":1700000000000,"update_at":1700000005000}]}}"""
                else -> """{"success":true,"data":{}}"""
            }
        }
        val repo = ChatRepository(ws)

        assertTrue(repo.sendMessage("7", "reply", threadId = "100") is MutationResult.ConfirmedSuccess)
        val replyForm = captured.last()
        assertEquals("false", replyForm["is_thread"])
        assertEquals("\"100\"", replyForm["thread_id"])

        assertTrue(repo.setPin("7", "101", pin = true) is MutationResult.ConfirmedSuccess)
        val pinForm = captured.last()
        assertEquals("pin", pinForm["method"])
        assertEquals("\"101\"", pinForm["post_id"])
        assertNull("pin must not send channel_id", pinForm["channel_id"])

        assertTrue(repo.forwardMessage("101", listOf("12", "34")) is MutationResult.ConfirmedSuccess)
        assertEquals("[12,34]", captured.last()["channel_ids"])
        assertTrue(repo.forwardMessage("101", listOf("not-a-number")) is MutationResult.ConfirmedFailure)

        val posts = repo.listPosts("7")
        assertEquals(1700000005000L, posts.single().editAt)
    }

    @Test
    fun `DownloadStation 校验逐项错误码且完整映射 DS2 整数状态`() = runBlocking {
        val ws = workspaceWith(
            mapOf(
                "SYNO.DownloadStation.Task" to ApiCapability("SYNO.DownloadStation.Task", "DownloadStation/task.cgi", 1, 3, "form"),
            ),
        ) { _, body ->
            val form = parseForm(body)
            when (form["method"]) {
                "pause" -> """{"success":true,"data":[{"id":"dbid_1","error":105}]}"""
                "delete" -> """{"success":true,"data":[{"id":"dbid_1","error":400}]}"""
                "edit" -> """{"success":true,"data":[{"id":"dbid_1","error":0}]}"""
                else -> """{"success":true,"data":{}}"""
            }
        }
        val repo = DownloadStationRepository(ws)
        assertTrue(repo.pauseOrResume(listOf("dbid_1"), pause = true) is MutationResult.PermissionDenied)
        assertTrue(repo.deleteTasks(listOf("dbid_1"), moveIncompleteFiles = false) is MutationResult.ConfirmedFailure)
        assertTrue(repo.editDestination("dbid_1", "/downloads") is MutationResult.ConfirmedSuccess)

        val wsDs2 = workspaceWith(
            mapOf("SYNO.DownloadStation2.Task" to ApiCapability("SYNO.DownloadStation2.Task", "entry.cgi", 1, 2, "JSON")),
        ) { _, _ ->
            """{"success":true,"data":{"task":[
                {"id":"t6","title":"a","size":10,"status":6,"type":"bt","username":"u"},
                {"id":"t10","title":"b","size":10,"status":10,"type":"bt","username":"u"},
                {"id":"t102","title":"c","size":10,"status":102,"type":"http","username":"u"},
                {"id":"t103","title":"d","size":10,"status":103,"type":"http","username":"u"},
                {"id":"t109","title":"e","size":10,"status":109,"type":"http","username":"u"}
            ]}}"""
        }
        val statuses = DownloadStationRepository(wsDs2).listTasks().associate { it.id to it.status }
        assertEquals("hash_checking", statuses["t6"])
        assertEquals("extracting", statuses["t10"])
        assertEquals("broken_link", statuses["t102"])
        assertEquals("dest_not_exist", statuses["t103"])
        assertEquals("error", statuses["t109"])
    }

    @Test
    fun `Photos 解析真实收集请求字段且时间线上传携带必需元数据`() = runBlocking {
        var uploadBody = ""
        val ws = workspaceWith(
            mapOf(
                "SYNO.Foto.PhotoRequest" to ApiCapability("SYNO.Foto.PhotoRequest", "entry.cgi", 1, 1, "JSON"),
                "SYNO.Foto.Upload.Item" to ApiCapability("SYNO.Foto.Upload.Item", "entry.cgi", 1, 8, "JSON"),
            ),
        ) { _, body ->
            if (body.contains("Upload.Item")) {
                uploadBody = body
                """{"success":true,"data":{"id":77}}"""
            } else {
                """{"success":true,"data":{"list":[{"passphrase":"req_abc","subject":"Family Trip","is_folder_valid":true,"sharing_link":"https://nas.example.invalid/mo/r/req_abc"}]}}"""
            }
        }
        val repo = SynologyPhotosRepository(ws)
        val reqs = repo.listPhotoRequests()
        assertEquals(1, reqs.size)
        assertEquals("Family Trip", reqs.single().name)
        assertEquals("req_abc", reqs.single().passphrase)
        assertTrue(reqs.single().enabled)

        val payload = byteArrayOf(1, 2, 3)
        val uploadRes = repo.uploadItem(
            space = PhotoSpace.PERSONAL,
            filename = "pic.jpg",
            contentType = "image/jpeg",
            contentLength = payload.size.toLong(),
            targetFolderId = null,
            openInputStream = { payload.inputStream() },
            mtimeEpochSeconds = 1760688000L,
        )
        assertTrue(uploadRes is MutationResult.ConfirmedSuccess)
        assertTrue(uploadBody.contains("name=\"folder\""))
        assertTrue(uploadBody.contains("[\"PhotoLibrary\"]"))
        assertTrue(uploadBody.contains("name=\"uploadDestination\""))
        assertTrue(uploadBody.contains("\"timeline\""))
        assertTrue(uploadBody.contains("name=\"mtime\""))
        assertTrue(uploadBody.contains("1760688000"))
    }

    @Test
    fun `NAS 套件控制与计划任务遵循官方协议，Storage 与 Container 兼容真机结构，权限门禁与错误映射正确`() = runBlocking {
        val captured = mutableListOf<Map<String, String>>()
        val ws = workspaceWith(
            mapOf(
                "SYNO.Core.Package" to ApiCapability("SYNO.Core.Package", "entry.cgi", 1, 2, "JSON"),
                "SYNO.Core.Package.Control" to ApiCapability("SYNO.Core.Package.Control", "entry.cgi", 1, 1, "JSON"),
                "SYNO.Core.TaskScheduler" to ApiCapability("SYNO.Core.TaskScheduler", "entry.cgi", 1, 4, "JSON"),
                "SYNO.Storage.CGI.Storage" to ApiCapability("SYNO.Storage.CGI.Storage", "entry.cgi", 1, 1, "JSON"),
                "SYNO.Docker.Container" to ApiCapability("SYNO.Docker.Container", "entry.cgi", 1, 1, "JSON"),
            ),
        ) { _, body ->
            val form = parseForm(body)
            captured += form
            when (form["api"]) {
                "SYNO.Storage.CGI.Storage" ->
                    """{"success":true,"data":{"storagePools":[{"id":"reuse_1","data_scrubbing":{"status":"running"},"is_actioning":false}],"volumes":[],"disks":[]}}"""
                "SYNO.Docker.Container" ->
                    """{"success":true,"data":{"containers":[{"id":"abc","name":"/app","image":"demo:1","status":"running","up_status":"Up 3 days","State":{"ExitCode":0}}]}}"""
                else -> """{"success":true,"data":{}}"""
            }
        }
        val nas = NasAdminRepository(ws)
        assertTrue(nas.controlPackage("Chat", start = true, dsmApps = listOf("SYNO.SDS.Chat.Application")) is MutationResult.ConfirmedSuccess)
        val checkForm = captured[captured.size - 2]
        val startForm = captured.last()
        assertEquals("SYNO.Core.Package", checkForm["api"])
        assertEquals("feasibility_check", checkForm["method"])
        assertEquals("\"start_check\"", checkForm["type"])
        assertEquals("""["Chat"]""", checkForm["packages"])
        assertEquals("SYNO.Core.Package.Control", startForm["api"])
        assertEquals("start", startForm["method"])
        assertEquals("""["SYNO.SDS.Chat.Application"]""", startForm["dsm_apps"])

        val task = NasScheduledTask(id = 5, name = "backup", owner = "root", realOwner = "root", enabled = false, canRun = true)
        assertTrue(nas.setScheduledTaskEnabled(task, enabled = true) is MutationResult.ConfirmedSuccess)
        val enableForm = captured.last()
        assertEquals("2", enableForm["version"])
        assertEquals("set_enable", enableForm["method"])
        assertEquals("""[{"id":5,"real_owner":"root","enable":true}]""", enableForm["status"])

        assertTrue(nas.runScheduledTask(5, "root") is MutationResult.ConfirmedSuccess)
        val runForm = captured.last()
        assertEquals("2", runForm["version"])
        assertEquals("run", runForm["method"])
        assertEquals("""[{"id":5,"real_owner":"root"}]""", runForm["tasks"])

        val storage = nas.getStorageSnapshot()
        assertTrue(storage.pools.single().isScrubbing)

        val container = ContainerRepository(ws).listContainers().single()
        assertEquals("abc", container.id)
        assertEquals("app", container.name)
        assertTrue(container.isRunning)
        assertEquals("Up 3 days", container.status)

        val deniedAdminWs = ConnectedWorkspace(
            profile = profile,
            resolvedProfile = profile,
            session = session,
            owner = ws.owner,
            lease = ws.lease,
            capabilities = mapOf("SYNO.Docker.Container" to ApiCapability("SYNO.Docker.Container", "entry.cgi", 1, 1, "JSON")),
            privileges = DsmDesktopAppPrivileges(
                applications = mapOf(
                    DsmDesktopApplication.CONTAINERS to false,
                    DsmDesktopApplication.NAS_ADMIN to false,
                ),
                isAdministrator = true,
            ),
            route = ConnectionRoute.LOCAL_DIRECT,
            api = ws.api,
            cacheDirectories = ws.cacheDirectories,
        )
        assertFalse(deniedAdminWs.isModuleAllowed(WorkspaceSection.CONTAINERS))
        assertFalse(deniedAdminWs.isModuleAllowed(WorkspaceSection.NAS_ADMIN))

        assertEquals(DsmErrorKind.PERMISSION_DENIED, dsmApiFailure(402, authenticationRequest = true).kind)
        assertEquals(DsmErrorKind.AUTHENTICATION_FAILED, dsmApiFailure(408, authenticationRequest = true).kind)
        assertEquals(DsmErrorKind.AUTHENTICATION_FAILED, dsmApiFailure(410, authenticationRequest = true).kind)
    }

    @Test
    fun `DownloadStation finishSeeding 遵循 start status stop 链路、失败清理与回读核实`() = runBlocking {
        // 1. 完整成功：start -> 轮询 status(false -> true) -> stop -> 回读任务变为 finished
        val forms = mutableListOf<Map<String, String>>()
        var statusPoll = 0
        var listCall = 0
        val caps = mapOf(
            "SYNO.DownloadStation2.Task" to ApiCapability("SYNO.DownloadStation2.Task", "entry.cgi", 1, 2, "JSON"),
            "SYNO.DownloadStation2.Task.Complete" to ApiCapability("SYNO.DownloadStation2.Task.Complete", "entry.cgi", 1, 1, "JSON"),
        )
        val wsSuccess = workspaceWith(caps) { _, body ->
            val form = parseForm(body)
            forms += form
            when {
                form["api"] == "SYNO.DownloadStation2.Task" && form["method"] == "list" -> {
                    listCall++
                    val statusCode = if (listCall == 1) 8 else 5
                    """{"success":true,"data":{"task":[{"id":"dbid_1","title":"ubuntu.iso","size":1000,"status":$statusCode,"type":"bt","username":"u","additional":{"transfer":{"size_downloaded":1000}}}]}}"""
                }
                form["api"] == "SYNO.DownloadStation2.Task.Complete" && form["method"] == "start" ->
                    """{"success":true,"data":{"task_id":"async_99"}}"""
                form["api"] == "SYNO.DownloadStation2.Task.Complete" && form["method"] == "status" -> {
                    statusPoll++
                    if (statusPoll == 1) {
                        """{"success":true,"data":{"finish":false}}"""
                    } else {
                        """{"success":true,"data":{"finish":true,"success":true}}"""
                    }
                }
                form["api"] == "SYNO.DownloadStation2.Task.Complete" && form["method"] == "stop" ->
                    """{"success":true,"data":{}}"""
                else -> """{"success":false,"error":{"code":101}}"""
            }
        }
        val repoSuccess = DownloadStationRepository(wsSuccess, completePollIntervalMs = 0L)
        assertTrue(repoSuccess.supportsFinishSeeding())
        val successRes = repoSuccess.finishSeeding(listOf("dbid_1"))
        assertTrue("Expected ConfirmedSuccess but got $successRes", successRes is MutationResult.ConfirmedSuccess)
        val startForm = forms.single { it["method"] == "start" }
        assertEquals("""["dbid_1"]""", startForm["id"])
        assertEquals(2, forms.count { it["method"] == "status" })
        val stopForm = forms.single { it["method"] == "stop" }
        assertEquals("\"async_99\"", stopForm["task_id"])

        // 2. status 报错时仍调用 stop 清理后台句柄，且保留原始错误
        val errForms = mutableListOf<Map<String, String>>()
        val wsStatusFail = workspaceWith(caps) { _, body ->
            val form = parseForm(body)
            errForms += form
            when {
                form["api"] == "SYNO.DownloadStation2.Task" && form["method"] == "list" ->
                    """{"success":true,"data":{"task":[{"id":"dbid_1","title":"ubuntu.iso","size":1000,"status":8,"type":"bt","username":"u","additional":{"transfer":{"size_downloaded":1000}}}]}}"""
                form["method"] == "start" -> """{"success":true,"data":{"task_id":"async_err"}}"""
                form["method"] == "status" -> """{"success":false,"error":{"code":105}}"""
                form["method"] == "stop" -> """{"success":true,"data":{}}"""
                else -> """{"success":true,"data":{}}"""
            }
        }
        val deniedRes = DownloadStationRepository(wsStatusFail, completePollIntervalMs = 0L).finishSeeding(listOf("dbid_1"))
        assertTrue(deniedRes is MutationResult.PermissionDenied)
        assertEquals(1, errForms.count { it["method"] == "stop" })

        // 3. 回读后任务仍处于 seeding 时返回 SubmittedButUnverified
        val wsStillSeeding = workspaceWith(caps) { _, body ->
            val form = parseForm(body)
            when {
                form["api"] == "SYNO.DownloadStation2.Task" && form["method"] == "list" ->
                    """{"success":true,"data":{"task":[{"id":"dbid_1","title":"ubuntu.iso","size":1000,"status":8,"type":"bt","username":"u","additional":{"transfer":{"size_downloaded":1000}}}]}}"""
                form["method"] == "start" -> """{"success":true,"data":{"task_id":"async_unverified"}}"""
                form["method"] == "status" -> """{"success":true,"data":{"finish":true,"success":true}}"""
                form["method"] == "stop" -> """{"success":true,"data":{}}"""
                else -> """{"success":true,"data":{}}"""
            }
        }
        val unverifiedRes = DownloadStationRepository(wsStillSeeding, completePollIntervalMs = 0L).finishSeeding(listOf("dbid_1"))
        assertTrue(unverifiedRes is MutationResult.SubmittedButUnverified)

        // 4. 非 seeding 或已下载字节为 0 必须在提交 start 前拒绝；缺失能力返回 Unsupported
        val precheckForms = mutableListOf<Map<String, String>>()
        val wsZeroBytes = workspaceWith(caps) { _, body ->
            val form = parseForm(body)
            precheckForms += form
            """{"success":true,"data":{"task":[{"id":"dbid_1","title":"ubuntu.iso","size":1000,"status":8,"type":"bt","username":"u","additional":{"transfer":{"size_downloaded":0}}}]}}"""
        }
        val zeroRes = DownloadStationRepository(wsZeroBytes, completePollIntervalMs = 0L).finishSeeding(listOf("dbid_1"))
        assertTrue(zeroRes is MutationResult.ConfirmedFailure)
        assertEquals(0, precheckForms.count { it["method"] == "start" })

        val wsUnsupported = workspaceWith(
            mapOf("SYNO.DownloadStation2.Task" to ApiCapability("SYNO.DownloadStation2.Task", "entry.cgi", 1, 2, "JSON")),
        ) { _, _ -> """{"success":true,"data":{}}""" }
        val repoUnsupported = DownloadStationRepository(wsUnsupported)
        assertFalse(repoUnsupported.supportsFinishSeeding())
        assertTrue(repoUnsupported.finishSeeding(listOf("dbid_1")) is MutationResult.Unsupported)

        // 5. 非 JSON requestFormat 时拒绝开放及提交
        val wsFormFormat = workspaceWith(
            mapOf(
                "SYNO.DownloadStation2.Task" to ApiCapability("SYNO.DownloadStation2.Task", "entry.cgi", 1, 2, "JSON"),
                "SYNO.DownloadStation2.Task.Complete" to ApiCapability("SYNO.DownloadStation2.Task.Complete", "entry.cgi", 1, 1, "form"),
            ),
        ) { _, _ -> """{"success":true,"data":{}}""" }
        val repoFormFormat = DownloadStationRepository(wsFormFormat, completePollIntervalMs = 0L)
        assertFalse(repoFormFormat.supportsFinishSeeding())
        assertTrue(repoFormFormat.finishSeeding(listOf("dbid_1")) is MutationResult.Unsupported)

        // 6. status 返回 finish=true 且带 error.code=400（即便顶层未置 success=false）时失败且仍触发 stop 清理
        val statusErrorForms = mutableListOf<Map<String, String>>()
        val wsStatusPayloadErr = workspaceWith(caps) { _, body ->
            val form = parseForm(body)
            statusErrorForms += form
            when {
                form["api"] == "SYNO.DownloadStation2.Task" && form["method"] == "list" ->
                    """{"success":true,"data":{"task":[{"id":"dbid_1","title":"ubuntu.iso","size":1000,"status":8,"type":"bt","username":"u","additional":{"transfer":{"size_downloaded":1000}}}]}}"""
                form["method"] == "start" -> """{"success":true,"data":{"task_id":"async_err_payload"}}"""
                form["method"] == "status" -> """{"success":true,"data":{"finish":true,"error":{"code":400}}}"""
                form["method"] == "stop" -> """{"success":true,"data":{}}"""
                else -> """{"success":true,"data":{}}"""
            }
        }
        val payloadErrRes = DownloadStationRepository(wsStatusPayloadErr, completePollIntervalMs = 0L).finishSeeding(listOf("dbid_1"))
        assertTrue(payloadErrRes is MutationResult.ConfirmedFailure)
        assertEquals(400, (payloadErrRes as MutationResult.ConfirmedFailure).failure.code)
        assertEquals(1, statusErrorForms.count { it["method"] == "stop" })

        // 7. status 完成(finish=true)后 stop 返回 404：严禁直接报 ConfirmedFailure，必须仍回读 listTasks 确认
        var listAfterStop404Verified = 0
        val wsStop404Verified = workspaceWith(caps) { _, body ->
            val form = parseForm(body)
            when {
                form["api"] == "SYNO.DownloadStation2.Task" && form["method"] == "list" -> {
                    listAfterStop404Verified++
                    val code = if (listAfterStop404Verified == 1) 8 else 5
                    """{"success":true,"data":{"task":[{"id":"dbid_1","title":"ubuntu.iso","size":1000,"status":$code,"type":"bt","username":"u","additional":{"transfer":{"size_downloaded":1000}}}]}}"""
                }
                form["method"] == "start" -> """{"success":true,"data":{"task_id":"async_404_ok"}}"""
                form["method"] == "status" -> """{"success":true,"data":{"finish":true,"success":true}}"""
                form["method"] == "stop" -> """{"success":false,"error":{"code":404}}"""
                else -> """{"success":true,"data":{}}"""
            }
        }
        val stop404OkRes = DownloadStationRepository(wsStop404Verified, completePollIntervalMs = 0L).finishSeeding(listOf("dbid_1"))
        assertTrue("Expected ConfirmedSuccess when readback confirms finished despite stop 404, got $stop404OkRes", stop404OkRes is MutationResult.ConfirmedSuccess)
        assertEquals(2, listAfterStop404Verified)

        var listAfterStop404Unverified = 0
        val wsStop404Unverified = workspaceWith(caps) { _, body ->
            val form = parseForm(body)
            when {
                form["api"] == "SYNO.DownloadStation2.Task" && form["method"] == "list" -> {
                    listAfterStop404Unverified++
                    """{"success":true,"data":{"task":[{"id":"dbid_1","title":"ubuntu.iso","size":1000,"status":8,"type":"bt","username":"u","additional":{"transfer":{"size_downloaded":1000}}}]}}"""
                }
                form["method"] == "start" -> """{"success":true,"data":{"task_id":"async_404_unverified"}}"""
                form["method"] == "status" -> """{"success":true,"data":{"finish":true,"success":true}}"""
                form["method"] == "stop" -> """{"success":false,"error":{"code":404}}"""
                else -> """{"success":true,"data":{}}"""
            }
        }
        val stop404UnverifiedRes = DownloadStationRepository(wsStop404Unverified, completePollIntervalMs = 0L).finishSeeding(listOf("dbid_1"))
        assertTrue("Expected SubmittedButUnverified when stop returns 404 and readback is not finished, got $stop404UnverifiedRes", stop404UnverifiedRes is MutationResult.SubmittedButUnverified)
        assertEquals(404, (stop404UnverifiedRes as MutationResult.SubmittedButUnverified).failure.code)
        assertEquals(2, listAfterStop404Unverified)
    }
}
