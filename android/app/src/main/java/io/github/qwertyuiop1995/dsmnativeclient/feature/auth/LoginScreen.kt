package io.github.qwertyuiop1995.dsmnativeclient.feature.auth

import androidx.compose.foundation.Image
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Add
import androidx.compose.material.icons.outlined.ArrowBack
import androidx.compose.material.icons.outlined.DeleteOutline
import androidx.compose.material.icons.outlined.Dns
import androidx.compose.material.icons.outlined.Security
import androidx.compose.material.icons.outlined.Visibility
import androidx.compose.material.icons.outlined.VisibilityOff
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.unit.dp
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashCard
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashSectionHeader
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashStatusBanner
import io.github.qwertyuiop1995.dsmnativeclient.core.session.CertificatePromptState
import io.github.qwertyuiop1995.dsmnativeclient.core.session.SessionManager
import io.github.qwertyuiop1995.dsmnativeclient.core.session.SessionUiState
import io.github.qwertyuiop1995.dsmnativeclient.domain.NasProfile
import io.github.qwertyuiop1995.dsmnativeclient.localization.localize
import io.github.qwertyuiop1995.dsmnativeclient.network.ConnectionStatus
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme
import java.util.UUID
import kotlinx.coroutines.launch

@Composable
fun LoginScreen(
    sessionManager: SessionManager,
    uiState: SessionUiState,
    canDismiss: Boolean,
    onDismiss: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()

    var editingProfileId by remember { mutableStateOf<String?>(null) }
    var displayName by remember { mutableStateOf("") }
    var address by remember { mutableStateOf("") }
    var portText by remember { mutableStateOf("") }
    var username by remember { mutableStateOf("") }
    var password by remember { mutableStateOf("") }
    var passwordVisible by remember { mutableStateOf(false) }
    var rememberPassword by remember { mutableStateOf(true) }
    var autoLogin by remember { mutableStateOf(false) }
    var otpCode by remember { mutableStateOf("") }

    fun populateForm(profile: NasProfile) {
        editingProfileId = profile.id
        displayName = profile.name
        address = profile.address
        portText = profile.port?.toString().orEmpty()
        username = profile.username
        password = sessionManager.savedPassword(profile.id).orEmpty()
        rememberPassword = password.isNotEmpty()
        autoLogin = sessionManager.isAutoLoginEnabled(profile.id)
        otpCode = ""
        sessionManager.clearFailure()
    }

    fun resetForm() {
        editingProfileId = null
        displayName = ""
        address = ""
        portText = ""
        username = ""
        password = ""
        rememberPassword = true
        autoLogin = false
        otpCode = ""
        sessionManager.clearFailure()
    }

    Surface(
        modifier = modifier.fillMaxSize(),
        color = LanStashTheme.palette.content,
    ) {
        Box(
            modifier = Modifier
                .fillMaxSize()
                .statusBarsPadding(),
            contentAlignment = Alignment.TopCenter,
        ) {
            LazyColumn(
                modifier = Modifier
                    .widthIn(max = 560.dp)
                    .fillMaxSize(),
                contentPadding = PaddingValues(horizontal = 20.dp, vertical = 24.dp),
                verticalArrangement = Arrangement.spacedBy(16.dp),
            ) {
                item {
                    Column(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalAlignment = Alignment.CenterHorizontally,
                        verticalArrangement = Arrangement.spacedBy(10.dp),
                    ) {
                        if (canDismiss) {
                            Row(modifier = Modifier.fillMaxWidth()) {
                                IconButton(onClick = onDismiss) {
                                    Icon(
                                        imageVector = Icons.Outlined.ArrowBack,
                                        contentDescription = stringResource(R.string.action_back),
                                    )
                                }
                            }
                        }
                        Image(
                            painter = painterResource(id = R.drawable.brand_logo),
                            contentDescription = stringResource(id = R.string.app_name),
                            modifier = Modifier
                                .size(68.dp)
                                .clip(RoundedCornerShape(18.dp)),
                        )
                        Text(
                            text = stringResource(id = R.string.app_name),
                            style = MaterialTheme.typography.titleLarge,
                        )
                        Text(
                            text = stringResource(id = R.string.app_tagline),
                            style = MaterialTheme.typography.bodyMedium,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                }

                if (uiState.profiles.isNotEmpty()) {
                    item {
                        LanStashSectionHeader(
                            title = stringResource(R.string.auth_saved_devices),
                            action = {
                                TextButton(onClick = { resetForm() }) {
                                    Icon(Icons.Outlined.Add, contentDescription = null, modifier = Modifier.size(18.dp))
                                    Text(text = stringResource(R.string.auth_add_nas))
                                }
                            },
                        )
                    }
                    items(uiState.profiles, key = { it.id }) { profile ->
                        LanStashCard(
                            modifier = Modifier.fillMaxWidth(),
                            selected = editingProfileId == profile.id,
                            onClick = {
                                if (sessionManager.hasSavedSession(profile.id) || sessionManager.isAutoLoginEnabled(profile.id)) {
                                    scope.launch { sessionManager.restoreSavedConnection(profile) }
                                } else {
                                    populateForm(profile)
                                }
                            },
                        ) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.SpaceBetween,
                            ) {
                                Row(
                                    modifier = Modifier.weight(1f),
                                    verticalAlignment = Alignment.CenterVertically,
                                    horizontalArrangement = Arrangement.spacedBy(12.dp),
                                ) {
                                    Icon(
                                        imageVector = Icons.Outlined.Dns,
                                        contentDescription = null,
                                        tint = LanStashTheme.palette.folderIcon,
                                    )
                                    Column {
                                        Text(text = profile.name, style = MaterialTheme.typography.titleSmall)
                                        Text(
                                            text = "${profile.username} · ${profile.address}",
                                            style = MaterialTheme.typography.bodySmall,
                                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                                        )
                                    }
                                }
                                TextButton(onClick = { populateForm(profile) }) {
                                    Text(text = stringResource(R.string.action_edit))
                                }
                                IconButton(onClick = { scope.launch { sessionManager.removeProfile(profile.id) } }) {
                                    Icon(
                                        imageVector = Icons.Outlined.DeleteOutline,
                                        contentDescription = stringResource(R.string.action_delete),
                                        tint = MaterialTheme.colorScheme.onSurfaceVariant,
                                    )
                                }
                            }
                        }
                    }
                }

                uiState.connectionStatus?.let { status ->
                    item {
                        LanStashStatusBanner(message = connectionStatusLabel(status))
                    }
                }

                uiState.failure?.let { failure ->
                    item {
                        val localized = failure.localize(context)
                        LanStashStatusBanner(
                            message = localized.message,
                            recovery = localized.recovery,
                            isError = true,
                        )
                    }
                }

                item {
                    LanStashCard(modifier = Modifier.fillMaxWidth()) {
                        Text(
                            text = if (editingProfileId == null) {
                                stringResource(R.string.auth_new_connection)
                            } else {
                                stringResource(R.string.auth_edit_connection)
                            },
                            style = MaterialTheme.typography.titleMedium,
                        )
                        Spacer(modifier = Modifier.height(12.dp))
                        OutlinedTextField(
                            value = displayName,
                            onValueChange = { displayName = it },
                            label = { Text(stringResource(R.string.auth_field_name)) },
                            singleLine = true,
                            shape = RoundedCornerShape(10.dp),
                            modifier = Modifier.fillMaxWidth(),
                        )
                        Spacer(modifier = Modifier.height(10.dp))
                        OutlinedTextField(
                            value = address,
                            onValueChange = { address = it },
                            label = { Text(stringResource(R.string.auth_field_address)) },
                            placeholder = { Text(stringResource(R.string.auth_field_address_hint)) },
                            singleLine = true,
                            shape = RoundedCornerShape(10.dp),
                            modifier = Modifier.fillMaxWidth(),
                        )
                        Spacer(modifier = Modifier.height(10.dp))
                        OutlinedTextField(
                            value = portText,
                            onValueChange = { value -> portText = value.filter(Char::isDigit).take(5) },
                            label = { Text(stringResource(R.string.auth_field_port)) },
                            singleLine = true,
                            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                            shape = RoundedCornerShape(10.dp),
                            modifier = Modifier.fillMaxWidth(),
                        )
                        Spacer(modifier = Modifier.height(10.dp))
                        OutlinedTextField(
                            value = username,
                            onValueChange = { username = it },
                            label = { Text(stringResource(R.string.auth_field_account)) },
                            singleLine = true,
                            shape = RoundedCornerShape(10.dp),
                            modifier = Modifier.fillMaxWidth(),
                        )
                        Spacer(modifier = Modifier.height(10.dp))
                        OutlinedTextField(
                            value = password,
                            onValueChange = { password = it },
                            label = { Text(stringResource(R.string.auth_field_password)) },
                            singleLine = true,
                            visualTransformation = if (passwordVisible) VisualTransformation.None else PasswordVisualTransformation(),
                            trailingIcon = {
                                IconButton(onClick = { passwordVisible = !passwordVisible }) {
                                    Icon(
                                        imageVector = if (passwordVisible) Icons.Outlined.VisibilityOff else Icons.Outlined.Visibility,
                                        contentDescription = stringResource(R.string.auth_toggle_password),
                                    )
                                }
                            },
                            shape = RoundedCornerShape(10.dp),
                            modifier = Modifier.fillMaxWidth(),
                        )

                        if (uiState.otpRequiredForProfileId != null || otpCode.isNotEmpty()) {
                            Spacer(modifier = Modifier.height(10.dp))
                            OutlinedTextField(
                                value = otpCode,
                                onValueChange = { otpCode = it.filter(Char::isDigit).take(8) },
                                label = { Text(stringResource(R.string.auth_field_otp)) },
                                singleLine = true,
                                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                                shape = RoundedCornerShape(10.dp),
                                modifier = Modifier.fillMaxWidth(),
                            )
                        }

                        Spacer(modifier = Modifier.height(12.dp))
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.SpaceBetween,
                        ) {
                            Text(text = stringResource(R.string.auth_remember_password), style = MaterialTheme.typography.bodyMedium)
                            Switch(
                                checked = rememberPassword,
                                onCheckedChange = { checked ->
                                    rememberPassword = checked
                                    if (!checked) autoLogin = false
                                },
                            )
                        }
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.SpaceBetween,
                        ) {
                            Text(text = stringResource(R.string.auth_auto_login), style = MaterialTheme.typography.bodyMedium)
                            Switch(
                                checked = autoLogin,
                                enabled = rememberPassword,
                                onCheckedChange = { autoLogin = it },
                            )
                        }

                        Spacer(modifier = Modifier.height(14.dp))
                        Button(
                            onClick = {
                                val profile = NasProfile(
                                    id = editingProfileId ?: UUID.randomUUID().toString(),
                                    name = displayName.trim().ifBlank { address.trim() },
                                    address = address.trim(),
                                    username = username.trim(),
                                    port = portText.toIntOrNull(),
                                    rememberSession = rememberPassword,
                                )
                                scope.launch {
                                    sessionManager.connect(
                                        profile = profile,
                                        password = password,
                                        otp = otpCode.takeIf { it.isNotBlank() },
                                        rememberPassword = rememberPassword,
                                        autoLogin = autoLogin,
                                    )
                                }
                            },
                            enabled = !uiState.isConnecting,
                            shape = RoundedCornerShape(10.dp),
                            modifier = Modifier
                                .fillMaxWidth()
                                .heightIn(min = 48.dp),
                        ) {
                            if (uiState.isConnecting) {
                                CircularProgressIndicator(
                                    modifier = Modifier.size(20.dp),
                                    strokeWidth = 2.dp,
                                    color = MaterialTheme.colorScheme.onPrimary,
                                )
                            } else {
                                Text(text = stringResource(R.string.auth_connect))
                            }
                        }
                    }
                }
            }
        }
    }

    uiState.certificatePrompt?.let { prompt ->
        CertificateReviewDialog(
            prompt = prompt,
            onTrust = { scope.launch { sessionManager.approveCertificateAndRetry() } },
            onDismiss = { sessionManager.dismissCertificatePrompt() },
        )
    }
}

@Composable
private fun CertificateReviewDialog(
    prompt: CertificatePromptState,
    onTrust: () -> Unit,
    onDismiss: () -> Unit,
) {
    var showTechnicalDetails by remember { mutableStateOf(false) }
    AlertDialog(
        onDismissRequest = onDismiss,
        shape = RoundedCornerShape(20.dp),
        containerColor = LanStashTheme.palette.surface,
        icon = { Icon(Icons.Outlined.Security, contentDescription = null, tint = MaterialTheme.colorScheme.error) },
        title = {
            Text(
                text = if (prompt.review.isChanged) {
                    stringResource(R.string.cert_changed_title)
                } else {
                    stringResource(R.string.cert_untrusted_title)
                },
            )
        },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text(
                    text = if (prompt.review.isChanged) {
                        stringResource(R.string.cert_changed_body, prompt.review.host)
                    } else {
                        stringResource(R.string.cert_untrusted_body, prompt.review.host)
                    },
                    style = MaterialTheme.typography.bodyMedium,
                )
                OutlinedButton(
                    onClick = { showTechnicalDetails = !showTechnicalDetails },
                    shape = RoundedCornerShape(10.dp),
                ) {
                    Text(
                        text = if (showTechnicalDetails) {
                            stringResource(R.string.cert_hide_details)
                        } else {
                            stringResource(R.string.cert_show_details)
                        },
                    )
                }
                if (showTechnicalDetails) {
                    LanStashCard(modifier = Modifier.fillMaxWidth()) {
                        Text(text = prompt.review.subjectSummary, style = MaterialTheme.typography.labelMedium)
                        Spacer(modifier = Modifier.height(4.dp))
                        Text(
                            text = prompt.review.formattedFingerprint,
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                }
            }
        },
        confirmButton = {
            Button(onClick = onTrust, shape = RoundedCornerShape(10.dp)) {
                Text(text = stringResource(R.string.cert_trust_and_continue))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss) {
                Text(text = stringResource(R.string.action_cancel))
            }
        },
    )
}

@Composable
private fun connectionStatusLabel(status: ConnectionStatus): String = when (status) {
    ConnectionStatus.PREPARING -> stringResource(R.string.status_preparing_connection)
    ConnectionStatus.CONNECTING_DIRECT -> stringResource(R.string.status_connecting_nas)
    ConnectionStatus.LOOKING_UP_QUICK_CONNECT -> stringResource(R.string.status_looking_up_quickconnect)
    ConnectionStatus.TRYING_LOCAL -> stringResource(R.string.status_trying_local)
    ConnectionStatus.TRYING_EXTERNAL -> stringResource(R.string.status_trying_external)
    ConnectionStatus.ESTABLISHING_RELAY -> stringResource(R.string.status_establishing_relay)
    ConnectionStatus.RESTORING_SESSION -> stringResource(R.string.status_restoring_session)
    ConnectionStatus.AUTHENTICATING -> stringResource(R.string.status_authenticating)
}
