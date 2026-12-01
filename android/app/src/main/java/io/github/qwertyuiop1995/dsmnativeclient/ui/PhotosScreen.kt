package io.github.qwertyuiop1995.dsmnativeclient.ui

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import io.github.qwertyuiop1995.dsmnativeclient.AppViewModel
import io.github.qwertyuiop1995.dsmnativeclient.WorkspaceState
import io.github.qwertyuiop1995.dsmnativeclient.ui.navigation.ClientEntryAction
import io.github.qwertyuiop1995.dsmnativeclient.ui.navigation.LocalClientEntry

@Composable
internal fun PhotosScreen(state: WorkspaceState, model: AppViewModel) {
    val library = remember(state.profile.id, model) { model.photoLibraryFor(state.profile.id) }
    var showBackup by remember { mutableStateOf(false) }
    val entry = LocalClientEntry.current
    LaunchedEffect(entry?.revision) {
        if (entry?.action == ClientEntryAction.PHOTO_BACKUP) showBackup = true
        entry?.consume()
    }
    if (library != null) {
        io.github.qwertyuiop1995.dsmnativeclient.ui.photos.SynologyPhotosLibrary(library, state.supportsUploads) { showBackup = true }
    } else Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) { CircularProgressIndicator() }
    io.github.qwertyuiop1995.dsmnativeclient.ui.photos.PhotoBackupSheet(state, model, showBackup) { showBackup = false }
}
