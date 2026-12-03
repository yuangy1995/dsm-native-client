package io.github.qwertyuiop1995.dsmnativeclient

import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.junit4.v2.createAndroidComposeRule
import androidx.compose.ui.test.onNodeWithContentDescription
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.test.ext.junit.runners.AndroidJUnit4
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith

@RunWith(AndroidJUnit4::class)
class MainActivityLaunchTest {
    @get:Rule
    val composeRule = createAndroidComposeRule<MainActivity>()

    @Test
    fun launchesLoginScreenAndSwitchesAppearanceDialog() {
        val appName = composeRule.activity.getString(R.string.app_name)
        val connect = composeRule.activity.getString(R.string.auth_connect)
        val prefButton = composeRule.activity.getString(R.string.auth_appearance_language)
        val inkLabel = composeRule.activity.getString(R.string.appearance_ink)
        val fogLabel = composeRule.activity.getString(R.string.appearance_fog)
        val closeLabel = composeRule.activity.getString(R.string.action_close)

        composeRule.onNodeWithText(appName).assertIsDisplayed()
        composeRule.onNodeWithText(connect).assertIsDisplayed()

        // 打开登录前外观与语言设置弹窗，依次测试墨黑与雾白外观切换
        composeRule.onNodeWithContentDescription(prefButton).performClick()
        composeRule.onNodeWithText(inkLabel).assertIsDisplayed().performClick()
        composeRule.onNodeWithText(fogLabel).assertIsDisplayed().performClick()
        composeRule.onNodeWithText(closeLabel).performClick()
        composeRule.onNodeWithText(connect).assertIsDisplayed()
    }
}
