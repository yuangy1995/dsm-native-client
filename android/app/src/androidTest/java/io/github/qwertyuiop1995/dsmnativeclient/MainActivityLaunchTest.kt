package io.github.qwertyuiop1995.dsmnativeclient

import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.junit4.v2.createAndroidComposeRule
import androidx.compose.ui.test.onNodeWithText
import androidx.test.ext.junit.runners.AndroidJUnit4
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith

@RunWith(AndroidJUnit4::class)
class MainActivityLaunchTest {
    @get:Rule
    val composeRule = createAndroidComposeRule<MainActivity>()

    @Test
    fun launchesLoginScreenWithAppNameAndConnectButton() {
        val appName = composeRule.activity.getString(R.string.app_name)
        val connect = composeRule.activity.getString(R.string.auth_connect)
        composeRule.onNodeWithText(appName).assertIsDisplayed()
        composeRule.onNodeWithText(connect).assertIsDisplayed()
    }
}
