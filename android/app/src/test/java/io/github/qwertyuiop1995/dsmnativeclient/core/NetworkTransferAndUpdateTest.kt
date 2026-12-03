package io.github.qwertyuiop1995.dsmnativeclient.core

import io.github.qwertyuiop1995.dsmnativeclient.core.model.ConnectionRoute
import io.github.qwertyuiop1995.dsmnativeclient.core.network.NetworkTransferGuard
import io.github.qwertyuiop1995.dsmnativeclient.core.network.NetworkTransportState
import io.github.qwertyuiop1995.dsmnativeclient.core.network.TransferNetworkWarningKind
import io.github.qwertyuiop1995.dsmnativeclient.core.update.AppUpdateManager
import io.github.qwertyuiop1995.dsmnativeclient.core.update.compareSemanticVersions
import io.github.qwertyuiop1995.dsmnativeclient.core.update.extractSemanticVersion
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class NetworkTransferAndUpdateTest {

    @Test
    fun networkTransferGuard_warnsOnCellularCrossNasWithDoubledTrafficEstimate() {
        val advice = NetworkTransferGuard.evaluateTransferAdvice(
            networkState = NetworkTransportState.CELLULAR,
            isCrossNas = true,
            totalBytes = 5L * 1024L * 1024L,
            itemCount = 2,
            sourceRoute = ConnectionRoute.EXTERNAL_DIRECT,
            targetRoute = ConnectionRoute.EXTERNAL_DIRECT,
            cellularWarningEnabled = true,
        )
        assertEquals(TransferNetworkWarningKind.CELLULAR_CROSS_NAS, advice.kind)
        assertEquals(10L * 1024L * 1024L, advice.estimatedBytes)
        assertTrue(advice.requiresConfirmation)
    }

    @Test
    fun networkTransferGuard_blocksOfflineAndProceedsOnUnmeteredLocalWifi() {
        val offline = NetworkTransferGuard.evaluateTransferAdvice(
            networkState = NetworkTransportState.OFFLINE,
            isCrossNas = false,
            totalBytes = 1024L,
        )
        assertTrue(offline.isBlocked)
        assertFalse(offline.requiresConfirmation)

        val wifiDirect = NetworkTransferGuard.evaluateTransferAdvice(
            networkState = NetworkTransportState.WIFI_UNMETERED,
            isCrossNas = true,
            totalBytes = 500L * 1024L * 1024L,
            sourceRoute = ConnectionRoute.LOCAL_DIRECT,
            targetRoute = ConnectionRoute.LOCAL_DIRECT,
        )
        assertEquals(TransferNetworkWarningKind.NONE, wifiDirect.kind)
        assertFalse(wifiDirect.requiresConfirmation)
    }

    @Test
    fun networkTransferGuard_warnsOnMeteredWifiAndRelayCrossNas() {
        val metered = NetworkTransferGuard.evaluateTransferAdvice(
            networkState = NetworkTransportState.WIFI_METERED,
            isCrossNas = true,
            totalBytes = 2L * 1024L * 1024L,
        )
        assertEquals(TransferNetworkWarningKind.METERED_WIFI, metered.kind)

        val relay = NetworkTransferGuard.evaluateTransferAdvice(
            networkState = NetworkTransportState.WIFI_UNMETERED,
            isCrossNas = true,
            totalBytes = 2L * 1024L * 1024L,
            sourceRoute = ConnectionRoute.LOCAL_DIRECT,
            targetRoute = ConnectionRoute.QUICK_CONNECT_RELAY,
        )
        assertEquals(TransferNetworkWarningKind.RELAY_SLOW, relay.kind)
    }

    @Test
    fun semanticVersionComparison_handlesStableAndPrereleaseOrder() {
        assertEquals("0.1.0", extractSemanticVersion("v0.1.0-debug"))
        assertEquals("0.2.0-beta.1", extractSemanticVersion("android-v0.2.0-beta.1"))
        assertTrue(compareSemanticVersions("0.2.0-beta.1", "0.1.0") > 0)
        assertTrue(compareSemanticVersions("0.2.0-beta.2", "0.2.0-beta.1") > 0)
        assertTrue(compareSemanticVersions("0.2.0", "0.2.0-beta.2") > 0)
        assertEquals(0, compareSemanticVersions("v0.1.0", "0.1.0-debug"))
    }

    @Test
    fun parseLatestEligibleRelease_ignoresPrereleaseAndNonAndroidAndSelectsStableApk() {
        val sampleJson = """
            [
              {
                "tag_name": "macos/v1.0.19",
                "name": "macOS 1.0.19",
                "body": "macOS release",
                "draft": false,
                "prerelease": false,
                "published_at": "2026-12-03T10:00:00Z",
                "html_url": "https://github.com/yuangy1995/dsm-native-client/releases/tag/macos/v1.0.19",
                "assets": [
                  {
                    "name": "LanStash-1.0.19.dmg",
                    "size": 12000000,
                    "browser_download_url": "https://github.com/yuangy1995/dsm-native-client/releases/download/macos/v1.0.19/LanStash-1.0.19.dmg"
                  }
                ]
              },
              {
                "tag_name": "android/v1.2.0-beta.1",
                "name": "Android 1.2.0 Beta 1",
                "body": "Test build notes",
                "draft": false,
                "prerelease": true,
                "published_at": "2026-12-03T11:00:00Z",
                "html_url": "https://github.com/yuangy1995/dsm-native-client/releases/tag/android/v1.2.0-beta.1",
                "assets": [
                  {
                    "name": "LanStash-Android-1.2.0-beta.1.apk",
                    "size": 6700000,
                    "browser_download_url": "https://github.com/yuangy1995/dsm-native-client/releases/download/android/v1.2.0-beta.1/LanStash-Android-1.2.0-beta.1.apk"
                  }
                ]
              },
              {
                "tag_name": "android/v1.1.0",
                "name": "Android 1.1.0",
                "body": "Stable release notes",
                "draft": false,
                "prerelease": false,
                "published_at": "2026-12-03T12:00:00Z",
                "html_url": "https://github.com/yuangy1995/dsm-native-client/releases/tag/android/v1.1.0",
                "assets": [
                  {
                    "name": "app-debug-androidTest.apk",
                    "size": 1000,
                    "browser_download_url": "https://github.com/yuangy1995/dsm-native-client/releases/download/android/v1.1.0/app-debug-androidTest.apk"
                  },
                  {
                    "name": "LanStash-Android-1.1.0.apk",
                    "size": 6900000,
                    "browser_download_url": "https://github.com/yuangy1995/dsm-native-client/releases/download/android/v1.1.0/LanStash-Android-1.1.0.apk"
                  },
                  {
                    "name": "LanStash-Android-1.1.0.apk.sha256",
                    "size": 96,
                    "browser_download_url": "https://github.com/yuangy1995/dsm-native-client/releases/download/android/v1.1.0/LanStash-Android-1.1.0.apk.sha256"
                  }
                ]
              }
            ]
        """.trimIndent()

        val selected = AppUpdateManager.parseLatestEligibleRelease(
            releasesJson = sampleJson,
            currentVersion = "1.0.0",
        )
        assertNotNull(selected)
        assertEquals("1.1.0", selected!!.versionName)
        assertEquals("LanStash-Android-1.1.0.apk", selected.apkFileName)
        assertNotNull(selected.sha256DownloadUrl)

        val upToDate = AppUpdateManager.parseLatestEligibleRelease(
            releasesJson = sampleJson,
            currentVersion = "1.1.0",
        )
        assertNull(upToDate)
    }
}
