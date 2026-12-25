package io.github.qwertyuiop1995.dsmnativeclient.feature

import io.github.qwertyuiop1995.dsmnativeclient.core.media.formatDurationMs
import io.github.qwertyuiop1995.dsmnativeclient.core.model.ConnectionRoute
import io.github.qwertyuiop1995.dsmnativeclient.core.model.MutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.core.ui.normalizeNasFolderPath
import io.github.qwertyuiop1995.dsmnativeclient.domain.ApiCapability
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmSession
import io.github.qwertyuiop1995.dsmnativeclient.domain.NasProfile
import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.data.ChatRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.containers.data.ContainerRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.downloads.data.DownloadStationRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.data.FileStationRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.model.isSafeArchiveEntryPath
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data.NasAdminRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.photos.data.SynologyPhotosRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.photos.model.PhotoItem
import io.github.qwertyuiop1995.dsmnativeclient.feature.photos.model.PhotoSpace
import io.github.qwertyuiop1995.dsmnativeclient.feature.vms.data.VmmRepository
import io.github.qwertyuiop1995.dsmnativeclient.network.DsmApiClient
import io.github.qwertyuiop1995.dsmnativeclient.storage.WorkspaceCacheDirectories
import io.github.qwertyuiop1995.dsmnativeclient.storage.WorkspaceOwner
import io.github.qwertyuiop1995.dsmnativeclient.storage.WorkspaceOwnerLease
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
}
