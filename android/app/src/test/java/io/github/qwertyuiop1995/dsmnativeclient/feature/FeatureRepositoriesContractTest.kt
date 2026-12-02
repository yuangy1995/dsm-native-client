package io.github.qwertyuiop1995.dsmnativeclient.feature

import io.github.qwertyuiop1995.dsmnativeclient.core.model.ConnectionRoute
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.domain.ApiCapability
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmSession
import io.github.qwertyuiop1995.dsmnativeclient.domain.NasProfile
import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.data.ChatRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.containers.data.ContainerRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.downloads.data.DownloadStationRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.data.FileStationRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.model.isSafeArchiveEntryPath
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data.NasAdminRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.photos.data.SynologyPhotosRepository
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
            route = ConnectionRoute.LOCAL,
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
}
