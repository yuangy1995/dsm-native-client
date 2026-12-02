package io.github.qwertyuiop1995.dsmnativeclient.feature.settings

import android.content.Context
import android.content.SharedPreferences
import androidx.appcompat.app.AppCompatDelegate
import androidx.core.os.LocaleListCompat
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashAppearanceMode
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

enum class AppLanguage(val tag: String?) {
    SYSTEM(null),
    ENGLISH("en"),
    SIMPLIFIED_CHINESE("zh-CN"),
}

data class AppSettingsState(
    val appearanceMode: LanStashAppearanceMode = LanStashAppearanceMode.SYSTEM,
    val language: AppLanguage = AppLanguage.SYSTEM,
)

/**
 * 本机外观与语言偏好：与 NAS 配置和账号完全隔离。
 */
class AppSettingsStore internal constructor(
    private val preferences: SharedPreferences,
    private val applyLocale: (String?) -> Unit = { tag ->
        val locales = if (tag == null) LocaleListCompat.getEmptyLocaleList() else LocaleListCompat.forLanguageTags(tag)
        AppCompatDelegate.setApplicationLocales(locales)
    },
) {
    constructor(context: Context) : this(
        context.getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE),
    )

    private val _state = MutableStateFlow(load())
    val state: StateFlow<AppSettingsState> = _state.asStateFlow()

    fun setAppearanceMode(mode: LanStashAppearanceMode) {
        preferences.edit().putString(KEY_APPEARANCE, mode.name).apply()
        _state.value = _state.value.copy(appearanceMode = mode)
    }

    fun setLanguage(language: AppLanguage) {
        preferences.edit().putString(KEY_LANGUAGE, language.name).apply()
        _state.value = _state.value.copy(language = language)
        applyLocale(language.tag)
    }

    private fun load(): AppSettingsState {
        val appearance = preferences.getString(KEY_APPEARANCE, null)
            ?.let { raw -> LanStashAppearanceMode.entries.firstOrNull { it.name == raw } }
            ?: LanStashAppearanceMode.SYSTEM
        val language = preferences.getString(KEY_LANGUAGE, null)
            ?.let { raw -> AppLanguage.entries.firstOrNull { it.name == raw } }
            ?: AppLanguage.SYSTEM
        return AppSettingsState(appearanceMode = appearance, language = language)
    }

    private companion object {
        const val PREFS_NAME = "lanstash_app_settings"
        const val KEY_APPEARANCE = "appearance_mode"
        const val KEY_LANGUAGE = "language"
    }
}
