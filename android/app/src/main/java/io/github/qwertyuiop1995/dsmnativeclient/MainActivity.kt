package io.github.qwertyuiop1995.dsmnativeclient

import android.os.Bundle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.appcompat.app.AppCompatActivity
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.rememberCoroutineScope
import androidx.lifecycle.ViewModel
import androidx.lifecycle.ViewModelProvider
import androidx.lifecycle.viewmodel.compose.viewModel
import io.github.qwertyuiop1995.dsmnativeclient.core.model.WorkspaceSection
import io.github.qwertyuiop1995.dsmnativeclient.core.session.SessionManager
import io.github.qwertyuiop1995.dsmnativeclient.feature.auth.LoginScreen
import io.github.qwertyuiop1995.dsmnativeclient.feature.chat.ui.ChatScreen
import io.github.qwertyuiop1995.dsmnativeclient.feature.containers.ui.ContainersScreen
import io.github.qwertyuiop1995.dsmnativeclient.feature.downloads.ui.DownloadsScreen
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.ui.FilesScreen
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.ui.NasAdminScreen
import io.github.qwertyuiop1995.dsmnativeclient.feature.photos.ui.PhotosScreen
import io.github.qwertyuiop1995.dsmnativeclient.feature.settings.AppSettingsStore
import io.github.qwertyuiop1995.dsmnativeclient.feature.settings.SettingsScreen
import io.github.qwertyuiop1995.dsmnativeclient.feature.shell.AdaptiveShellScreen
import io.github.qwertyuiop1995.dsmnativeclient.feature.vms.ui.VmmScreen
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme
import kotlinx.coroutines.launch

class LanStashHostViewModel(
    val sessionManager: SessionManager,
    val settingsStore: AppSettingsStore,
) : ViewModel()

class MainActivity : AppCompatActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        val appContext = applicationContext
        val factory = object : ViewModelProvider.Factory {
            @Suppress("UNCHECKED_CAST")
            override fun <T : ViewModel> create(modelClass: Class<T>): T =
                LanStashHostViewModel(
                    sessionManager = SessionManager(appContext),
                    settingsStore = AppSettingsStore(appContext),
                ) as T
        }
        setContent {
            val host: LanStashHostViewModel = viewModel(factory = factory)
            LanStashRootApp(host)
        }
    }
}

@Composable
private fun LanStashRootApp(host: LanStashHostViewModel) {
    val settings by host.settingsStore.state.collectAsState()
    val uiState by host.sessionManager.state.collectAsState()
    val scope = rememberCoroutineScope()

    LaunchedEffect(Unit) {
        host.sessionManager.restoreInitialConnection()
    }

    LanStashTheme(mode = settings.appearanceMode) {
        val activeWorkspace = uiState.activeWorkspace
        if (activeWorkspace == null || uiState.showAddNasForm) {
            LoginScreen(
                sessionManager = host.sessionManager,
                uiState = uiState,
                canDismiss = activeWorkspace != null,
                onDismiss = { host.sessionManager.closeAddNasForm() },
            )
        } else {
            AdaptiveShellScreen(
                sessionManager = host.sessionManager,
                uiState = uiState,
                workspace = activeWorkspace,
            ) { section, workspace ->
                val otherWorkspaces = uiState.workspaces.values.filter { it.profile.id != workspace.profile.id }
                when (section) {
                    WorkspaceSection.FILES -> FilesScreen(
                        workspace = workspace,
                        otherWorkspaces = otherWorkspaces,
                        taskCenter = host.sessionManager.taskCenter,
                    )
                    WorkspaceSection.PHOTOS -> PhotosScreen(
                        workspace = workspace,
                        taskCenter = host.sessionManager.taskCenter,
                    )
                    WorkspaceSection.CHAT -> ChatScreen(workspace = workspace)
                    WorkspaceSection.DOWNLOADS -> DownloadsScreen(workspace = workspace)
                    WorkspaceSection.CONTAINERS -> ContainersScreen(workspace = workspace)
                    WorkspaceSection.VMS -> VmmScreen(workspace = workspace)
                    WorkspaceSection.NAS_ADMIN -> NasAdminScreen(workspace = workspace)
                    WorkspaceSection.SETTINGS -> SettingsScreen(
                        settingsStore = host.settingsStore,
                        workspace = workspace,
                        onClearCache = { host.sessionManager.clearActiveWorkspaceCache() },
                        onSignOut = { scope.launch { host.sessionManager.signOut(workspace.profile.id) } },
                    )
                }
            }
        }
    }
}
