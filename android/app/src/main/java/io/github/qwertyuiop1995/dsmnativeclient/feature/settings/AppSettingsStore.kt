package io.github.qwertyuiop1995.dsmnativeclient.feature.settings

import android.content.Context
import android.content.SharedPreferences
import androidx.appcompat.app.AppCompatDelegate
import androidx.core.os.LocaleListCompat
import io.github.qwertyuiop1995.dsmnativeclient.core.model.WorkspaceSection
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.model.FileSortField
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.model.FileViewMode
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
    val fileViewMode: FileViewMode = FileViewMode.LIST,
    val fileGridColumns: Int = 3,
    val fileSortField: FileSortField = FileSortField.NAME,
    val fileSortAscending: Boolean = true,
    val photosGridColumns: Int = 3,
    val bottomNavTabs: List<WorkspaceSection> = DEFAULT_BOTTOM_NAV_TABS,
    val cellularDataWarningEnabled: Boolean = true,
)

val CONFIGURABLE_WORKSPACE_SECTIONS: List<WorkspaceSection> = listOf(
    WorkspaceSection.FILES,
    WorkspaceSection.PHOTOS,
    WorkspaceSection.CHAT,
    WorkspaceSection.DOWNLOADS,
    WorkspaceSection.NAS_ADMIN,
    WorkspaceSection.CONTAINERS,
    WorkspaceSection.VMS,
)

val DEFAULT_BOTTOM_NAV_TABS: List<WorkspaceSection> = listOf(
    WorkspaceSection.FILES,
)

/**
 * 底部导航栏最多允许自定义固定的项数：
 * - 当账号可用模块不超过 4 项时，全部均可直接放进底栏（加上末尾“设置”最多 5 项，无需“更多”入口）；
 * - 当可用模块超过 4 项时，底栏预留“更多”与“设置”两个固定位置，最多可自定义 3 项，确保底栏所见即所得。
 */
fun maxCustomBottomNavSlots(allowedModuleCount: Int): Int =
    if (allowedModuleCount > 4) 3 else allowedModuleCount.coerceAtLeast(1)

/** 按当前账号权限列表解析底部可自定义项（不含固定末尾的“更多”与“设置”，默认仅显示“文件”）。 */
fun resolvePrimaryBottomTabs(
    preferred: List<WorkspaceSection>,
    allowedModules: List<WorkspaceSection>,
): List<WorkspaceSection> {
    val allowedSet = allowedModules.filter { it != WorkspaceSection.SETTINGS }
    if (allowedSet.isEmpty()) return emptyList()
    val maxSlots = maxCustomBottomNavSlots(allowedSet.size)
    val kept = preferred.filter { it in allowedSet }.distinct().take(maxSlots)
    if (kept.isNotEmpty()) return kept
    return listOf(allowedSet.first())
}

/**
 * 本机外观、语言与浏览视图偏好持久化：与 NAS 配置和账号凭据完全隔离。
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

    fun setFileViewMode(mode: FileViewMode) {
        preferences.edit().putString(KEY_FILE_VIEW_MODE, mode.name).apply()
        _state.value = _state.value.copy(fileViewMode = mode)
    }

    fun setFileGridColumns(columns: Int) {
        val clamped = columns.coerceIn(2, 4)
        preferences.edit().putInt(KEY_FILE_GRID_COLUMNS, clamped).apply()
        _state.value = _state.value.copy(fileGridColumns = clamped)
    }

    fun setFileSort(field: FileSortField, ascending: Boolean) {
        preferences.edit()
            .putString(KEY_FILE_SORT_FIELD, field.name)
            .putBoolean(KEY_FILE_SORT_ASC, ascending)
            .apply()
        _state.value = _state.value.copy(fileSortField = field, fileSortAscending = ascending)
    }

    fun setPhotosGridColumns(columns: Int) {
        val clamped = columns.coerceIn(2, 5)
        preferences.edit().putInt(KEY_PHOTOS_GRID_COLUMNS, clamped).apply()
        _state.value = _state.value.copy(photosGridColumns = clamped)
    }

    fun setBottomNavTabs(tabs: List<WorkspaceSection>) {
        val sanitized = tabs
            .filter { it in CONFIGURABLE_WORKSPACE_SECTIONS }
            .distinct()
            .take(4)
            .ifEmpty { DEFAULT_BOTTOM_NAV_TABS }
        preferences.edit().putString(KEY_BOTTOM_NAV_TABS, sanitized.joinToString(",") { it.name }).apply()
        _state.value = _state.value.copy(bottomNavTabs = sanitized)
    }

    fun resetBottomNavTabs() {
        setBottomNavTabs(DEFAULT_BOTTOM_NAV_TABS)
    }

    fun setCellularDataWarningEnabled(enabled: Boolean) {
        preferences.edit().putBoolean(KEY_CELLULAR_WARNING, enabled).apply()
        _state.value = _state.value.copy(cellularDataWarningEnabled = enabled)
    }

    private fun load(): AppSettingsState {
        val appearance = preferences.getString(KEY_APPEARANCE, null)
            ?.let { raw -> LanStashAppearanceMode.entries.firstOrNull { it.name == raw } }
            ?: LanStashAppearanceMode.SYSTEM
        val language = preferences.getString(KEY_LANGUAGE, null)
            ?.let { raw -> AppLanguage.entries.firstOrNull { it.name == raw } }
            ?: AppLanguage.SYSTEM
        val viewMode = preferences.getString(KEY_FILE_VIEW_MODE, null)
            ?.let { raw -> FileViewMode.entries.firstOrNull { it.name == raw } }
            ?: FileViewMode.LIST
        val fileGridCols = preferences.getInt(KEY_FILE_GRID_COLUMNS, 3).coerceIn(2, 4)
        val sortField = preferences.getString(KEY_FILE_SORT_FIELD, null)
            ?.let { raw -> FileSortField.entries.firstOrNull { it.name == raw } }
            ?: FileSortField.NAME
        val sortAsc = preferences.getBoolean(KEY_FILE_SORT_ASC, true)
        val photoCols = preferences.getInt(KEY_PHOTOS_GRID_COLUMNS, 3).coerceIn(2, 5)
        val bottomTabs = preferences.getString(KEY_BOTTOM_NAV_TABS, null)
            ?.split(",")
            ?.mapNotNull { raw -> CONFIGURABLE_WORKSPACE_SECTIONS.firstOrNull { it.name == raw.trim() } }
            ?.distinct()
            ?.take(4)
            ?.takeIf { it.isNotEmpty() }
            ?: DEFAULT_BOTTOM_NAV_TABS
        val cellularWarning = preferences.getBoolean(KEY_CELLULAR_WARNING, true)
        return AppSettingsState(
            appearanceMode = appearance,
            language = language,
            fileViewMode = viewMode,
            fileGridColumns = fileGridCols,
            fileSortField = sortField,
            fileSortAscending = sortAsc,
            photosGridColumns = photoCols,
            bottomNavTabs = bottomTabs,
            cellularDataWarningEnabled = cellularWarning,
        )
    }

    private companion object {
        const val PREFS_NAME = "lanstash_app_settings"
        const val KEY_APPEARANCE = "appearance_mode"
        const val KEY_LANGUAGE = "language"
        const val KEY_FILE_VIEW_MODE = "file_view_mode"
        const val KEY_FILE_GRID_COLUMNS = "file_grid_columns"
        const val KEY_FILE_SORT_FIELD = "file_sort_field"
        const val KEY_FILE_SORT_ASC = "file_sort_asc"
        const val KEY_PHOTOS_GRID_COLUMNS = "photos_grid_columns"
        const val KEY_BOTTOM_NAV_TABS = "bottom_nav_tabs"
        const val KEY_CELLULAR_WARNING = "cellular_data_warning"
    }
}
