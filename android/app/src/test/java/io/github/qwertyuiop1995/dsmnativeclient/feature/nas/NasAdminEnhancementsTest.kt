package io.github.qwertyuiop1995.dsmnativeclient.feature.nas

import io.github.qwertyuiop1995.dsmnativeclient.core.model.ConnectionRoute
import io.github.qwertyuiop1995.dsmnativeclient.core.model.MutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.domain.ApiCapability
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmSession
import io.github.qwertyuiop1995.dsmnativeclient.domain.NasProfile
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data.NasAdminRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data.NasLogItem
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data.NasLogSeverity
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data.NasLogTimeRange
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data.NasPackageCatalogItem
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data.NasStoragePoolItem
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data.NasVolumeItem
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data.PackageInstallPhase
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data.PackageOpProgress
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data.classifyLogSeverity
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data.filterNasLogs
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data.filterNasLogsByTime
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data.parseNasLogEpochMillis
import io.github.qwertyuiop1995.dsmnativeclient.network.DsmApiClient
import io.github.qwertyuiop1995.dsmnativeclient.storage.WorkspaceCacheDirectories
import io.github.qwertyuiop1995.dsmnativeclient.storage.WorkspaceOwner
import io.github.qwertyuiop1995.dsmnativeclient.storage.WorkspaceOwnerLease
import java.net.URLDecoder
import java.nio.file.Files
import java.util.Calendar
import kotlinx.coroutines.runBlocking
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Protocol
import okhttp3.Response
import okhttp3.ResponseBody.Companion.toResponseBody
import okio.Buffer
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class NasAdminEnhancementsTest {

    @Test
    fun parseNasLogEpochMillis_parsesSlashAndDashFormats() {
        val slash = parseNasLogEpochMillis("2026/12/03 09:30:15")
        val dash = parseNasLogEpochMillis("2026-12-03 09:30:15")
        assertNotNull(slash)
        assertEquals(slash, dash)
        assertNull(parseNasLogEpochMillis("not-a-date"))
        assertNull(parseNasLogEpochMillis(""))
    }

    @Test
    fun classifyLogSeverity_mapsStandardDsmLevels() {
        assertEquals(NasLogSeverity.ERROR, classifyLogSeverity("err"))
        assertEquals(NasLogSeverity.ERROR, classifyLogSeverity("Error"))
        assertEquals(NasLogSeverity.ERROR, classifyLogSeverity("crit"))
        assertEquals(NasLogSeverity.WARNING, classifyLogSeverity("warn"))
        assertEquals(NasLogSeverity.WARNING, classifyLogSeverity("Warning"))
        assertEquals(NasLogSeverity.INFO, classifyLogSeverity("info"))
        assertEquals(NasLogSeverity.INFO, classifyLogSeverity(""))
    }

    @Test
    fun filterNasLogs_filtersByTimeSeverityAndKeyword() {
        val now = Calendar.getInstance().apply {
            set(2026, Calendar.DECEMBER, 3, 15, 0, 0)
            set(Calendar.MILLISECOND, 0)
        }.timeInMillis

        val todayLog = NasLogItem(
            time = "2026/12/03 10:00:00",
            level = "err",
            who = "SYSTEM",
            description = "Drive 2 I/O error detected",
            source = "System",
            epochMillis = now - 5L * 3_600_000L,
            severity = NasLogSeverity.ERROR,
        )
        val threeDaysAgoLog = NasLogItem(
            time = "2026/11/30 08:00:00",
            level = "warn",
            who = "alice",
            description = "Failed login attempt",
            source = "Connection",
            epochMillis = now - 3L * 86_400_000L,
            severity = NasLogSeverity.WARNING,
        )
        val twentyDaysAgoLog = NasLogItem(
            time = "2026/11/13 12:00:00",
            level = "info",
            who = "bob",
            description = "Backup completed",
            source = "Backup",
            epochMillis = now - 20L * 86_400_000L,
            severity = NasLogSeverity.INFO,
        )
        val fortyDaysAgoLog = NasLogItem(
            time = "2026/10/20 12:00:00",
            level = "info",
            who = "SYSTEM",
            description = "Old system boot",
            source = "System",
            epochMillis = now - 44L * 86_400_000L,
            severity = NasLogSeverity.INFO,
        )
        val all = listOf(todayLog, threeDaysAgoLog, twentyDaysAgoLog, fortyDaysAgoLog)

        assertEquals(4, filterNasLogsByTime(all, NasLogTimeRange.ALL, now).size)
        assertEquals(listOf(todayLog), filterNasLogsByTime(all, NasLogTimeRange.TODAY, now))
        assertEquals(listOf(todayLog, threeDaysAgoLog), filterNasLogsByTime(all, NasLogTimeRange.LAST_7_DAYS, now))
        assertEquals(listOf(todayLog, threeDaysAgoLog, twentyDaysAgoLog), filterNasLogsByTime(all, NasLogTimeRange.LAST_30_DAYS, now))

        assertEquals(
            listOf(threeDaysAgoLog),
            filterNasLogs(all, NasLogTimeRange.LAST_7_DAYS, NasLogSeverity.WARNING, "", now),
        )
        assertEquals(
            listOf(twentyDaysAgoLog),
            filterNasLogs(all, NasLogTimeRange.LAST_30_DAYS, null, "backup", now),
        )
        assertEquals(
            listOf(threeDaysAgoLog),
            filterNasLogs(all, NasLogTimeRange.ALL, null, "ALICE", now),
        )
    }

    @Test
    fun storagePoolAndVolume_computeUsageAndFreeBytesSafely() {
        val pool = NasStoragePoolItem(
            id = "reuse_1",
            name = "reuse_1",
            raidType = "shr_1",
            status = "normal",
            totalBytes = 10_000L,
            usedBytes = 2_500L,
            diskIds = listOf("sata1", "sata2"),
        )
        assertEquals(0.25f, pool.usageFraction, 0.0001f)

        val volume = NasVolumeItem(
            id = "volume_1",
            status = "normal",
            totalBytes = 10_000L,
            usedBytes = 4_000L,
            fileSystem = "btrfs",
            isEncrypted = true,
        )
        assertEquals(6_000L, volume.freeBytes)
        assertEquals(0.4f, volume.usageFraction, 0.0001f)

        val emptyVolume = NasVolumeItem(
            id = "volume_2",
            status = "normal",
            totalBytes = 0L,
            usedBytes = 500L,
        )
        assertEquals(0L, emptyVolume.freeBytes)
        assertEquals(0f, emptyVolume.usageFraction, 0.0001f)
    }

    @Test
    fun packageOpProgress_isActiveOnlyForInFlightPhases() {
        val activePhases = listOf(
            PackageInstallPhase.CHECKING,
            PackageInstallPhase.DOWNLOADING,
            PackageInstallPhase.INSTALLING,
            PackageInstallPhase.VERIFYING,
        )
        activePhases.forEach { phase ->
            assertTrue(
                PackageOpProgress("p1", "pkg1", "Pkg", true, phase, 0.5f).isActive,
            )
        }
        assertFalse(PackageOpProgress("p1", "pkg1", "Pkg", true, PackageInstallPhase.COMPLETED, 1f).isActive)
        assertFalse(PackageOpProgress("p1", "pkg1", "Pkg", true, PackageInstallPhase.FAILED, null).isActive)
    }

    @Test
    fun installOrUpgradePackage_nonQuickPackage_executesTwoStageDownloadCheckInstallAndVerify() = runBlocking {
        val calls = mutableListOf<Map<String, String>>()
        var statusPolls = 0
        var finalInstallSubmitted = false
        val ws = mockPackageWorkspace { params ->
            calls += params
            val api = params["api"]
            val method = params["method"]
            when {
                api == "SYNO.Core.Package" && method == "feasibility_check" -> """{"success":true}"""
                api == "SYNO.Core.Package.Installation" && method == "check" ->
                    """{"success":true,"data":{"is_occupied":false,"volume_path":"/volume1","volume_list":[{"mount_point":"/volume1","display":"Volume 1"}]}}"""
                api == "SYNO.Core.Package.Installation" && method == "upgrade" && params["blqinst"] == "false" ->
                    // 顶层无 data 包裹的真实 DSM 响应格式
                    """{"success":true,"taskid":"@SYNOPKG_DOWNLOAD_DemoThirdParty","progress":0}"""
                api == "SYNO.Core.Package.Installation" && method == "status" -> {
                    statusPolls++
                    if (statusPolls == 1) {
                        """{"finished":false,"success":true,"progress":0.5}"""
                    } else {
                        """{"finished":true,"success":true,"progress":1}"""
                    }
                }
                api == "SYNO.Core.Package.Installation.Download" && method == "check" ->
                    """{"success":true,"data":{"id":"DemoThirdParty","version":"2.0.0","type":0,"task_id":"@SYNOPKG_UPLOAD_123","additional":{"startable":true,"install_reboot":false}}}"""
                api == "SYNO.Core.Package.Installation" && method == "upgrade" && params["task_id"] != null -> {
                    finalInstallSubmitted = true
                    """{"success":true}"""
                }
                api == "SYNO.Core.Package" && method == "list" ->
                    """{"success":true,"data":{"packages":[{"id":"DemoThirdParty","name":"Demo Third Party","version":"${if (finalInstallSubmitted) "2.0.0" else "1.0.0"}","additional":{"status":"running","startable":true}}]}}"""
                else -> error("Unexpected API call: $params")
            }
        }
        val repo = NasAdminRepository(ws)
        val phases = mutableListOf<PackageInstallPhase>()
        val result = repo.installOrUpgradePackage(
            entry = NasPackageCatalogItem(
                id = "DemoThirdParty",
                name = "Demo Third Party",
                version = "2.0.0",
                description = "",
                isOfficial = false,
                installedVersion = "1.0.0",
                isUpdateAvailable = true,
                isQuickInstall = false,
                link = "https://packages.example.invalid/demo-2.0.0.spk",
                md5 = "0123456789abcdef",
                sizeBytes = 2048L,
                installTypeInt = 0,
            ),
            onProgress = { phase, _ -> phases += phase },
        )

        assertTrue("Expected ConfirmedSuccess, got $result", result is MutationResult.ConfirmedSuccess)
        assertTrue(finalInstallSubmitted)
        assertEquals(2, statusPolls)
        assertTrue(phases.contains(PackageInstallPhase.CHECKING))
        assertTrue(phases.contains(PackageInstallPhase.DOWNLOADING))
        assertTrue(phases.contains(PackageInstallPhase.INSTALLING))
        assertTrue(phases.contains(PackageInstallPhase.VERIFYING))

        val downloadCall = calls.first { it["api"] == "SYNO.Core.Package.Installation" && it["blqinst"] == "false" }
        assertNull("Stage 1 download must not pass volume_path", downloadCall["volume_path"])
        val checkDownloadCall = calls.first { it["api"] == "SYNO.Core.Package.Installation.Download" && it["method"] == "check" }
        assertEquals("\"@SYNOPKG_DOWNLOAD_DemoThirdParty\"", checkDownloadCall["taskid"])
        val finalInstallCall = calls.first { it["api"] == "SYNO.Core.Package.Installation" && it["task_id"] == "\"@SYNOPKG_UPLOAD_123\"" }
        assertEquals("\"\\u002fvolume1\"".replace("\\u002f", "/"), finalInstallCall["volume_path"])
        assertEquals("true", finalInstallCall["check_codesign"])
        assertEquals("true", finalInstallCall["force"])
    }

    @Test
    fun installOrUpgradePackage_doesNotReportSuccessWhenDownloadStatusFails() = runBlocking {
        val ws = mockPackageWorkspace { params ->
            when {
                params["api"] == "SYNO.Core.Package" && params["method"] == "feasibility_check" -> """{"success":true}"""
                params["api"] == "SYNO.Core.Package.Installation" && params["method"] == "check" ->
                    """{"success":true,"data":{"is_occupied":false,"volume_path":"/volume1"}}"""
                params["api"] == "SYNO.Core.Package.Installation" && params["method"] == "upgrade" ->
                    """{"success":true,"taskid":"@SYNOPKG_DOWNLOAD_DemoThirdParty","progress":0}"""
                params["api"] == "SYNO.Core.Package.Installation" && params["method"] == "status" ->
                    """{"finished":true,"success":false}"""
                else -> error("Unexpected API call: $params")
            }
        }
        val repo = NasAdminRepository(ws)
        val result = repo.installOrUpgradePackage(
            entry = NasPackageCatalogItem(
                id = "DemoThirdParty",
                name = "Demo Third Party",
                version = "2.0.0",
                description = "",
                isOfficial = false,
                installedVersion = "1.0.0",
                isUpdateAvailable = true,
                isQuickInstall = false,
                link = "https://packages.example.invalid/demo-2.0.0.spk",
                sizeBytes = 2048L,
            ),
        )
        assertTrue("Expected ConfirmedFailure, got $result", result is MutationResult.ConfirmedFailure)
    }

    private fun mockPackageWorkspace(handler: (Map<String, String>) -> String): ConnectedWorkspace {
        val profile = NasProfile("p1", "Test NAS", "https://nas.example.invalid:5001", "admin")
        val session = DsmSession("p1", "synthetic-sid", "synthetic-token")
        val http = OkHttpClient.Builder()
            .followRedirects(false)
            .followSslRedirects(false)
            .retryOnConnectionFailure(false)
            .addInterceptor { chain ->
                val req = chain.request()
                val rawBody = Buffer().also { req.body?.writeTo(it) }.readUtf8()
                val parsed = rawBody.split("&").mapNotNull { pair ->
                    val idx = pair.indexOf('=')
                    if (idx <= 0) null else URLDecoder.decode(pair.substring(0, idx), "UTF-8") to URLDecoder.decode(pair.substring(idx + 1), "UTF-8")
                }.toMap()
                val reply = handler(parsed)
                Response.Builder()
                    .request(req)
                    .protocol(Protocol.HTTP_1_1)
                    .code(200)
                    .message("OK")
                    .body(reply.toResponseBody("application/json".toMediaType()))
                    .build()
            }
            .build()
        val caps = mapOf(
            "SYNO.Core.Package" to ApiCapability("SYNO.Core.Package", "entry.cgi", 1, 2, "JSON"),
            "SYNO.Core.Package.Installation" to ApiCapability("SYNO.Core.Package.Installation", "entry.cgi", 1, 2, "JSON"),
            "SYNO.Core.Package.Installation.Download" to ApiCapability("SYNO.Core.Package.Installation.Download", "entry.cgi", 1, 1, "JSON"),
        )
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
            cacheDirectories = WorkspaceCacheDirectories(Files.createTempDirectory("lanstash-pkg-test").toFile()),
        )
    }
}
