package io.github.qwertyuiop1995.dsmnativeclient.ui

import androidx.compose.foundation.Image as FoundationImage
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.material.icons.outlined.Image
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.saveable.LocalSaveableStateRegistry
import androidx.compose.runtime.saveable.rememberSaveableStateHolder
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import io.github.qwertyuiop1995.dsmnativeclient.AppViewModel
import io.github.qwertyuiop1995.dsmnativeclient.WorkspaceHostModel
import io.github.qwertyuiop1995.dsmnativeclient.WorkspaceState
import io.github.qwertyuiop1995.dsmnativeclient.allows
import io.github.qwertyuiop1995.dsmnativeclient.domain.Module
import io.github.qwertyuiop1995.dsmnativeclient.ui.downloads.DownloadsScreen
import io.github.qwertyuiop1995.dsmnativeclient.ui.login.LoginScreen
import io.github.qwertyuiop1995.dsmnativeclient.ui.nas.NasSettingsScreen
import io.github.qwertyuiop1995.dsmnativeclient.ui.settings.SettingsScreen
import io.github.qwertyuiop1995.dsmnativeclient.ui.services.ContainersScreen
import io.github.qwertyuiop1995.dsmnativeclient.ui.services.VirtualMachinesScreen
import io.github.qwertyuiop1995.dsmnativeclient.ui.services.VirtualMachineGuestDetailsScreen
import io.github.qwertyuiop1995.dsmnativeclient.ui.transfers.TransfersScreen

@Composable
fun LanStashApp(model: AppViewModel) {
    val login by model.login.collectAsStateWithLifecycle()
    val workspace by model.workspace.collectAsStateWithLifecycle()
    if (workspace == null) {
        LoginScreen(login, model)
    } else {
        ClientWorkspace(workspace!!, model)
    }
}

@Composable
internal fun LanStashApp(host: WorkspaceHostModel) {
    val selection by host.active.collectAsStateWithLifecycle()
    val connections by host.connections.collectAsStateWithLifecycle()
    val picker by host.pickerVisible.collectAsStateWithLifecycle()
    val taskHistory by host.taskHistoryVisible.collectAsStateWithLifecycle()
    val canReturn by host.canReturn.collectAsStateWithLifecycle()
    val model = selection.model
    val login by model.login.collectAsStateWithLifecycle()
    val workspace by model.workspace.collectAsStateWithLifecycle()
    val stateHolder = rememberSaveableStateHolder()
    val owner = model.workspaceOwner
    val stateKey = "${selection.key}:${owner?.identityRevision.orEmpty()}:${owner?.sessionGeneration.orEmpty()}"
    androidx.compose.runtime.DisposableEffect(model, stateKey) {
        onDispose { if (owner != null && (model.workspace.value == null || model.workspaceOwner != owner)) stateHolder.removeState(stateKey) }
    }
    CompositionLocalProvider(LocalWorkspaceHost provides host) {
        if (taskHistory) io.github.qwertyuiop1995.dsmnativeclient.ui.transfers.GlobalTaskHistoryScreen(host)
        else stateHolder.SaveableStateProvider(stateKey) {
            if (workspace == null) LoginScreen(login, model,
                initiallyShowForm = selection.showConnectionForm,
                onSelectProfile = { host.select(it.id, edit = true) },
                onConnectProfile = { host.select(it.id) },
                onAddProfile = { host.newConnection() },
                onRemoveProfile = host::removeConnection,
                onTaskHistory = { host.showTaskHistory(); Unit },
                onReturn = if (canReturn) ({ host.returnToPreviousWorkspace(); Unit }) else null)
            else ClientWorkspace(workspace!!, model)
        }
        if (picker) WorkspaceConnectionPicker(connections, host)
        SharedInputSurface(host.sharedInput, connections)
        SystemFileSettingsDialog(host.systemFiles)
    }
}
@Composable
internal fun WorkspaceModuleSaveableState(
    profileId: String,
    selectedModule: Module,
    content: @Composable () -> Unit,
) {
    val stateHolder = rememberSaveableStateHolder()
    if (isWorkspaceModuleSaveable(selectedModule)) {
        stateHolder.SaveableStateProvider("$profileId:${selectedModule.name}", content)
    } else {
        CompositionLocalProvider(LocalSaveableStateRegistry provides null) {
            key(profileId, selectedModule) { content() }
        }
    }
}

internal fun isWorkspaceModuleSaveable(module: Module): Boolean = module in setOf(
    Module.FILES,
    Module.PHOTOS,
    Module.CHAT,
)

@Composable
internal fun ModuleContent(state: WorkspaceState, model: AppViewModel) {
    if (!state.availability.allows(state.selectedModule)) {
        WorkspaceAccessNotice(state, state.selectedModule, { model.refreshWorkspaceAccess() },
            { model.requestSignIn() }, Modifier.fillMaxSize())
        return
    }
    when (state.selectedModule) {
        Module.FILES -> FileBrowserScreen(state, model)
        Module.PHOTOS -> PhotosScreen(state, model)
        Module.CHAT -> ChatScreen(state, model)
        Module.DOWNLOADS -> DownloadsScreen(state, model)
        Module.CONTAINERS -> ContainersScreen(state, model)
        Module.VIRTUAL_MACHINES -> if (
            state.virtualMachineMutationState.guestDetailsTargetId != null
        ) {
            VirtualMachineGuestDetailsScreen(
                guest = state.virtualMachineMutationState.guestDetails,
                onRetry = model::retryVirtualMachineGuestDetails,
                onNavigateUp = model::closeVirtualMachineGuestDetails,
            )
        } else {
            VirtualMachinesScreen(state, model)
        }
        Module.NAS_SETTINGS -> NasSettingsScreen(state, model)
        Module.TRANSFERS -> TransfersScreen(state, model)
        Module.SETTINGS -> SettingsScreen(state, model)
    }
}
