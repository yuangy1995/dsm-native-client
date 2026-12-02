package io.github.qwertyuiop1995.dsmnativeclient.feature.settings

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Check
import androidx.compose.material.icons.outlined.DeleteOutline
import androidx.compose.material.icons.outlined.Logout
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashCard
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDestructiveConfirmDialog
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashSectionHeader
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashStatusBanner
import io.github.qwertyuiop1995.dsmnativeclient.core.session.ConnectedWorkspace
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.FogPalette
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.InkPalette
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashAppearanceMode
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme

@Composable
fun SettingsScreen(
    settingsStore: AppSettingsStore,
    workspace: ConnectedWorkspace?,
    onClearCache: () -> Unit,
    onSignOut: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val settings by settingsStore.state.collectAsState()
    var cacheCleared by remember { mutableStateOf(false) }
    var confirmSignOut by remember { mutableStateOf(false) }

    LazyColumn(
        modifier = modifier.fillMaxSize(),
        contentPadding = PaddingValues(horizontal = 20.dp, vertical = 16.dp),
        verticalArrangement = Arrangement.spacedBy(16.dp),
    ) {
        item {
            Text(
                text = stringResource(R.string.nav_settings),
                style = MaterialTheme.typography.titleLarge,
                color = MaterialTheme.colorScheme.onBackground,
            )
        }

        if (cacheCleared) {
            item {
                LanStashStatusBanner(message = stringResource(R.string.settings_cache_cleared))
            }
        }

        item {
            LanStashSectionHeader(title = stringResource(R.string.settings_appearance_title))
            Spacer(modifier = Modifier.height(6.dp))
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                AppearanceOptionCard(
                    title = stringResource(R.string.appearance_system),
                    swatchColor = LanStashTheme.palette.glassTint,
                    selected = settings.appearanceMode == LanStashAppearanceMode.SYSTEM,
                    onClick = { settingsStore.setAppearanceMode(LanStashAppearanceMode.SYSTEM) },
                    modifier = Modifier.weight(1f),
                )
                AppearanceOptionCard(
                    title = stringResource(R.string.appearance_fog),
                    swatchColor = FogPalette.content,
                    selected = settings.appearanceMode == LanStashAppearanceMode.FOG,
                    onClick = { settingsStore.setAppearanceMode(LanStashAppearanceMode.FOG) },
                    modifier = Modifier.weight(1f),
                )
                AppearanceOptionCard(
                    title = stringResource(R.string.appearance_ink),
                    swatchColor = InkPalette.content,
                    selected = settings.appearanceMode == LanStashAppearanceMode.INK,
                    onClick = { settingsStore.setAppearanceMode(LanStashAppearanceMode.INK) },
                    modifier = Modifier.weight(1f),
                )
            }
        }

        item {
            LanStashSectionHeader(title = stringResource(R.string.settings_language_title))
            Spacer(modifier = Modifier.height(6.dp))
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                LanguageOptionRow(
                    label = stringResource(R.string.language_system),
                    selected = settings.language == AppLanguage.SYSTEM,
                    onClick = { settingsStore.setLanguage(AppLanguage.SYSTEM) },
                )
                LanguageOptionRow(
                    label = stringResource(R.string.language_chinese),
                    selected = settings.language == AppLanguage.SIMPLIFIED_CHINESE,
                    onClick = { settingsStore.setLanguage(AppLanguage.SIMPLIFIED_CHINESE) },
                )
                LanguageOptionRow(
                    label = stringResource(R.string.language_english),
                    selected = settings.language == AppLanguage.ENGLISH,
                    onClick = { settingsStore.setLanguage(AppLanguage.ENGLISH) },
                )
            }
        }

        if (workspace != null) {
            item {
                LanStashSectionHeader(title = stringResource(R.string.settings_connection_title))
                Spacer(modifier = Modifier.height(6.dp))
                LanStashCard(modifier = Modifier.fillMaxWidth()) {
                    Text(
                        text = workspace.profile.name,
                        style = MaterialTheme.typography.titleMedium,
                        color = MaterialTheme.colorScheme.onSurface,
                    )
                    Spacer(modifier = Modifier.height(4.dp))
                    Text(
                        text = "${workspace.profile.username} · ${workspace.profile.address}",
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                    Spacer(modifier = Modifier.height(14.dp))
                    Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                        OutlinedButton(
                            onClick = {
                                onClearCache()
                                cacheCleared = true
                            },
                            shape = RoundedCornerShape(10.dp),
                        ) {
                            Icon(Icons.Outlined.DeleteOutline, contentDescription = null, modifier = Modifier.size(18.dp))
                            Spacer(modifier = Modifier.size(6.dp))
                            Text(text = stringResource(R.string.settings_clear_cache))
                        }
                        OutlinedButton(
                            onClick = { confirmSignOut = true },
                            shape = RoundedCornerShape(10.dp),
                            colors = ButtonDefaults.outlinedButtonColors(contentColor = MaterialTheme.colorScheme.error),
                        ) {
                            Icon(Icons.Outlined.Logout, contentDescription = null, modifier = Modifier.size(18.dp))
                            Spacer(modifier = Modifier.size(6.dp))
                            Text(text = stringResource(R.string.action_sign_out))
                        }
                    }
                }
            }
        }
    }

    if (confirmSignOut) {
        LanStashDestructiveConfirmDialog(
            title = stringResource(R.string.action_sign_out),
            message = stringResource(R.string.settings_sign_out_confirm),
            confirmLabel = stringResource(R.string.action_sign_out),
            onConfirm = {
                confirmSignOut = false
                onSignOut()
            },
            onDismiss = { confirmSignOut = false },
        )
    }
}

@Composable
private fun AppearanceOptionCard(
    title: String,
    swatchColor: Color,
    selected: Boolean,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
) {
    LanStashCard(modifier = modifier, selected = selected, onClick = onClick) {
        Column(
            modifier = Modifier.fillMaxWidth(),
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Box(
                modifier = Modifier
                    .size(28.dp)
                    .clip(CircleShape)
                    .background(swatchColor)
                    .border(1.dp, LanStashTheme.palette.separator, CircleShape),
            )
            Text(text = title, style = MaterialTheme.typography.labelLarge)
        }
    }
}

@Composable
private fun LanguageOptionRow(
    label: String,
    selected: Boolean,
    onClick: () -> Unit,
) {
    LanStashCard(modifier = Modifier.fillMaxWidth(), selected = selected, onClick = onClick) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.SpaceBetween,
        ) {
            Text(text = label, style = MaterialTheme.typography.bodyLarge)
            if (selected) {
                Icon(
                    imageVector = Icons.Outlined.Check,
                    contentDescription = null,
                    tint = LanStashTheme.palette.accent,
                )
            }
        }
    }
}
