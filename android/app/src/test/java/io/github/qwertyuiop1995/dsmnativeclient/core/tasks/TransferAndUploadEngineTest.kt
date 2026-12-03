package io.github.qwertyuiop1995.dsmnativeclient.core.tasks

import io.github.qwertyuiop1995.dsmnativeclient.network.ExactLengthMultipartRequestBody
import io.github.qwertyuiop1995.dsmnativeclient.network.UploadContentFingerprint
import java.io.ByteArrayInputStream
import java.io.File
import java.io.IOException
import java.nio.file.Files
import okio.Buffer
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Test

class TransferAndUploadEngineTest {
    @Test
    fun `exact length multipart body matches macOS and Windows wire format without per-part Content-Length`() {
        val payload = "hello-synology-upload-payload".toByteArray(Charsets.UTF_8)
        var fingerprint: UploadContentFingerprint? = null
        val progressEvents = mutableListOf<Pair<Long, Long>>()
        val body = ExactLengthMultipartRequestBody(
            fields = listOf(
                "api" to "SYNO.FileStation.Upload",
                "version" to "2",
                "method" to "upload",
                "path" to "/home/Drive/资源==/图片",
                "create_parents" to "false",
                "overwrite" to "false",
            ),
            filePartName = "file",
            filename = "test\"photo\n.jpg",
            fileLength = payload.size.toLong(),
            openInputStream = { ByteArrayInputStream(payload) },
            onProgress = { done, total -> progressEvents += done to total },
            onContentRead = { fingerprint = it },
            boundary = "LanStash-TestBoundary",
        )

        val sink = Buffer()
        body.writeTo(sink)
        val wireBytes = sink.readByteArray()
        val wireText = wireBytes.toString(Charsets.UTF_8)

        assertEquals(body.contentLength(), wireBytes.size.toLong())
        assertFalse(wireText.contains("Content-Length:"))
        assertTrue(wireText.contains("Content-Disposition: form-data; name=\"api\"\r\n\r\nSYNO.FileStation.Upload\r\n"))
        assertTrue(wireText.contains("Content-Disposition: form-data; name=\"path\"\r\n\r\n/home/Drive/资源==/图片\r\n"))
        assertTrue(wireText.contains("Content-Disposition: form-data; name=\"file\"; filename=\"test'photo.jpg\"\r\nContent-Type: application/octet-stream\r\n\r\nhello-synology-upload-payload\r\n--LanStash-TestBoundary--\r\n"))
        assertTrue(wireText.indexOf("name=\"path\"") < wireText.indexOf("name=\"file\""))
        assertNotNull(fingerprint)
        assertEquals(payload.size.toLong(), fingerprint!!.bytes)
        assertEquals(payload.size.toLong(), progressEvents.last().first)
    }

    @Test(expected = IOException::class)
    fun `exact length multipart body aborts immediately when cancelled`() {
        val payload = ByteArray(1024) { 1 }
        val body = ExactLengthMultipartRequestBody(
            fields = listOf("api" to "SYNO.FileStation.Upload"),
            filePartName = "file",
            filename = "a.bin",
            fileLength = payload.size.toLong(),
            openInputStream = { ByteArrayInputStream(payload) },
            isCancelled = { true },
        )
        body.writeTo(Buffer())
    }

    @Test
    fun `task center persists tasks and restores interrupted tasks as queued after process restart`() {
        val tempDir = Files.createTempDirectory("lanstash-task-test").toFile()
        try {
            val storageFile = File(tempDir, "tasks.json")
            val stagedUpload = File(tempDir, "upload_1.bin").apply { writeBytes(ByteArray(4096) { 7 }) }
            val partialDownload = File(tempDir, "download_2.part").apply { writeBytes(ByteArray(1536) { 3 }) }

            val center1 = WorkspaceTaskCenter(storageFile)
            center1.register(
                WorkspaceTask(
                    id = "u1",
                    profileId = "p1",
                    profileName = "NAS",
                    kind = WorkspaceTaskKind.UPLOAD,
                    title = "photo.jpg",
                    detail = "/home",
                    completedBytes = 1024L,
                    totalBytes = 4096L,
                    status = WorkspaceTaskStatus.RUNNING,
                    destinationFolder = "/home",
                    localStagingPath = stagedUpload.absolutePath,
                ),
            )
            center1.register(
                WorkspaceTask(
                    id = "d2",
                    profileId = "p1",
                    profileName = "NAS",
                    kind = WorkspaceTaskKind.DOWNLOAD,
                    title = "movie.mp4",
                    detail = "/video/movie.mp4",
                    completedBytes = 512L,
                    totalBytes = 8192L,
                    status = WorkspaceTaskStatus.RUNNING,
                    remotePaths = listOf("/video/movie.mp4"),
                    localStagingPath = partialDownload.absolutePath,
                ),
            )
            center1.register(
                WorkspaceTask(
                    id = "p3",
                    profileId = "p1",
                    profileName = "NAS",
                    kind = WorkspaceTaskKind.DOWNLOAD,
                    title = "paused.zip",
                    detail = "/home/paused.zip",
                    completedBytes = 100L,
                    totalBytes = 2000L,
                    status = WorkspaceTaskStatus.PAUSED,
                    remotePaths = listOf("/home/paused.zip"),
                    localStagingPath = partialDownload.absolutePath,
                ),
            )

            // 模拟进程被杀后重启，重新加载持久化队列
            val center2 = WorkspaceTaskCenter(storageFile)
            val restoredU1 = center2.taskById("u1")
            val restoredD2 = center2.taskById("d2")
            val restoredP3 = center2.taskById("p3")

            assertEquals(WorkspaceTaskStatus.QUEUED, restoredU1?.status)
            assertEquals(WorkspaceTaskStatus.QUEUED, restoredD2?.status)
            assertEquals(1536L, restoredD2?.completedBytes)
            assertEquals(WorkspaceTaskStatus.PAUSED, restoredP3?.status)

            // 批量删除同时清理本地暂存文件
            center2.deleteMany(setOf("u1", "p3"))
            assertEquals(1, center2.tasks.value.size)
            assertFalse(stagedUpload.exists())
        } finally {
            tempDir.deleteRecursively()
        }
    }

    @Test
    fun `cross-NAS tasks persist target metadata and restore as queued with staged progress after app kill`() {
        val tempDir = Files.createTempDirectory("lanstash-xnas-task-test").toFile()
        try {
            val storageFile = File(tempDir, "tasks.json")
            val partialCrossNas = File(tempDir, "xnas_1.part").apply { writeBytes(ByteArray(2048) { 9 }) }

            val center1 = WorkspaceTaskCenter(storageFile)
            val task = WorkspaceTask(
                id = "x1",
                profileId = "nas-src",
                profileName = "Source NAS",
                kind = WorkspaceTaskKind.CROSS_NAS,
                title = "archive.7z",
                detail = "Source NAS → Target NAS",
                completedBytes = 512L,
                totalBytes = 8192L,
                status = WorkspaceTaskStatus.RUNNING,
                remotePaths = listOf("/home/archive.7z"),
                destinationFolder = "/backup",
                localStagingPath = partialCrossNas.absolutePath,
                targetProfileId = "nas-dst",
                targetProfileName = "Target NAS",
            )
            assertTrue(task.isManagedTransfer)
            assertTrue(task.canPause)
            center1.register(task)

            // 模拟划掉应用强杀重启
            val center2 = WorkspaceTaskCenter(storageFile)
            val restored = center2.taskById("x1")
            assertNotNull(restored)
            assertEquals(WorkspaceTaskStatus.QUEUED, restored?.status)
            assertEquals("nas-dst", restored?.targetProfileId)
            assertEquals("Target NAS", restored?.targetProfileName)
            assertEquals("/backup", restored?.destinationFolder)
            assertEquals(listOf("/home/archive.7z"), restored?.remotePaths)
            // 阶段 A 已下载 2048B，占双阶段总进度的 1024B
            assertEquals(1024L, restored?.completedBytes)
            assertTrue(restored!!.isManagedTransfer)

            // 切移动网络自动暂停原因写入与清理
            center2.markPaused("x1", completedBytes = 1024L, pauseReason = "Paused on cellular")
            assertEquals(WorkspaceTaskStatus.PAUSED, center2.taskById("x1")?.status)
            assertEquals("Paused on cellular", center2.taskById("x1")?.errorMessage)
            center2.markQueued("x1", clearError = true)
            assertEquals(null, center2.taskById("x1")?.errorMessage)

            // 删除任务同步清理跨 NAS 暂存分片
            center2.delete("x1")
            assertFalse(partialCrossNas.exists())
        } finally {
            tempDir.deleteRecursively()
        }
    }
}
