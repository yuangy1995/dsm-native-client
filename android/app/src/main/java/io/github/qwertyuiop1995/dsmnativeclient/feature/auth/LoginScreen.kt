package io.github.qwertyuiop1995.dsmnativeclient.feature.auth

import androidx.activity.compose.BackHandler
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.core.FastOutSlowInEasing
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.StartOffset
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.scaleIn
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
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
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.outlined.ArrowBack
import androidx.compose.material.icons.outlined.Add
import androidx.compose.material.icons.outlined.Badge
import androidx.compose.material.icons.outlined.DeleteOutline
import androidx.compose.material.icons.outlined.Dns
import androidx.compose.material.icons.outlined.Edit
import androidx.compose.material.icons.outlined.Key
import androidx.compose.material.icons.outlined.Language
import androidx.compose.material.icons.outlined.Lock
import androidx.compose.material.icons.outlined.Person
import androidx.compose.material.icons.outlined.PowerSettingsNew
import androidx.compose.material.icons.outlined.Router
import androidx.compose.material.icons.outlined.Security
import androidx.compose.material.icons.outlined.Tune
import androidx.compose.material.icons.outlined.Visibility
import androidx.compose.material.icons.outlined.VisibilityOff
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashCard
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDestructiveConfirmDialog
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashFormDivider
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashFormField
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashFormGroup
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashFormSwitchRow
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashPillBadge
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashSectionHeader
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashStatusBanner
import io.github.qwertyuiop1995.dsmnativeclient.core.session.CertificatePromptState
import io.github.qwertyuiop1995.dsmnativeclient.core.session.SessionManager
import io.github.qwertyuiop1995.dsmnativeclient.core.session.SessionUiState
import io.github.qwertyuiop1995.dsmnativeclient.domain.NasProfile
import io.github.qwertyuiop1995.dsmnativeclient.feature.settings.AppLanguage
import io.github.qwertyuiop1995.dsmnativeclient.feature.settings.AppSettingsStore
import io.github.qwertyuiop1995.dsmnativeclient.localization.localize
import io.github.qwertyuiop1995.dsmnativeclient.network.ConnectionStatus
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashAppearanceMode
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme
import java.util.UUID
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch

@Composable
fun LoginScreen(
    sessionManager: SessionManager,
    settingsStore: AppSettingsStore,
    uiState: SessionUiState,
    canDismiss: Boolean,
    onDismiss: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val settings by settingsStore.state.collectAsState()

    // 已有保存设备且不是从工作区点“添加 NAS”进来时，只显示设备列表；点击“添加 NAS”或“编辑”再进入独立表单页。
    var showFormPage by remember(canDismiss, uiState.profiles.isEmpty()) {
        mutableStateOf(canDismiss || uiState.profiles.isEmpty())
    }
    var connectingProfileId by remember { mutableStateOf<String?>(null) }
    var activeConnectJob by remember { mutableStateOf<Job?>(null) }
    var deleteCandidate by remember { mutableStateOf<NasProfile?>(null) }
    var showPreferencesDialog by remember { mutableStateOf(false) }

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

    // 若重连某台已保存设备时服务端要求输入 OTP，自动带入该设备切入表单输入验证码。
    LaunchedEffect(uiState.otpRequiredForProfileId) {
        val otpProfileId = uiState.otpRequiredForProfileId ?: return@LaunchedEffect
        val profile = uiState.profiles.firstOrNull { it.id == otpProfileId } ?: return@LaunchedEffect
        editingProfileId = profile.id
        displayName = profile.name
        address = profile.address
        portText = profile.port?.toString().orEmpty()
        username = profile.username
        password = sessionManager.savedPassword(profile.id).orEmpty()
        rememberPassword = password.isNotEmpty()
        autoLogin = sessionManager.isAutoLoginEnabled(profile.id)
        showFormPage = true
    }

    LaunchedEffect(uiState.isConnecting) {
        if (!uiState.isConnecting) connectingProfileId = null
    }

    fun openEditForm(profile: NasProfile) {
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
        showFormPage = true
    }

    fun openAddForm() {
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
        showFormPage = true
    }

    fun connectSavedProfile(profile: NasProfile) {
        if (uiState.isConnecting) return
        val canDirectRestore = sessionManager.hasSavedSession(profile.id) ||
            !sessionManager.savedPassword(profile.id).isNullOrEmpty()
        if (canDirectRestore) {
            connectingProfileId = profile.id
            activeConnectJob = scope.launch {
                sessionManager.restoreSavedConnection(profile, allowSavedPasswordFallback = true)
            }
        } else {
            openEditForm(profile)
        }
    }

    val showingListOnly = !showFormPage && uiState.profiles.isNotEmpty()
    BackHandler(enabled = uiState.isConnecting) {
        activeConnectJob?.cancel()
        activeConnectJob = null
        sessionManager.cancelConnectingState()
    }
    BackHandler(enabled = !uiState.isConnecting && !showingListOnly && uiState.profiles.isNotEmpty() && !canDismiss) {
        sessionManager.clearFailure()
        showFormPage = false
    }

    Surface(
        modifier = modifier.fillMaxSize(),
        color = LanStashTheme.palette.content,
    ) {
        Box(
            modifier = Modifier
                .fillMaxSize()
                .statusBarsPadding()
                .navigationBarsPadding(),
            contentAlignment = Alignment.TopCenter,
        ) {
            LazyColumn(
                modifier = Modifier
                    .widthIn(max = 560.dp)
                    .fillMaxSize(),
                contentPadding = PaddingValues(horizontal = 20.dp, vertical = 16.dp),
                verticalArrangement = Arrangement.spacedBy(16.dp),
            ) {
                item {
                    Column(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalAlignment = Alignment.CenterHorizontally,
                        verticalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            when {
                                !showingListOnly && uiState.profiles.isNotEmpty() && !canDismiss -> {
                                    TextButton(onClick = {
                                        sessionManager.clearFailure()
                                        showFormPage = false
                                    }) {
                                        Icon(
                                            imageVector = Icons.AutoMirrored.Outlined.ArrowBack,
                                            contentDescription = null,
                                            modifier = Modifier.size(18.dp),
                                        )
                                        Spacer(modifier = Modifier.size(4.dp))
                                        Text(text = stringResource(R.string.auth_saved_devices))
                                    }
                                }
                                canDismiss -> {
                                    IconButton(onClick = onDismiss) {
                                        Icon(
                                            imageVector = Icons.AutoMirrored.Outlined.ArrowBack,
                                            contentDescription = stringResource(R.string.action_back),
                                        )
                                    }
                                }
                                else -> Spacer(modifier = Modifier.size(48.dp))
                            }
                            IconButton(onClick = { showPreferencesDialog = true }) {
                                Icon(
                                    imageVector = Icons.Outlined.Tune,
                                    contentDescription = stringResource(R.string.auth_appearance_language),
                                )
                            }
                        }

                        if (showingListOnly || uiState.profiles.isEmpty()) {
                            Image(
                                painter = painterResource(id = R.drawable.brand_logo),
                                contentDescription = stringResource(id = R.string.app_name),
                                modifier = Modifier
                                    .size(64.dp)
                                    .clip(RoundedCornerShape(16.dp)),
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

                if (showingListOnly) {
                    item {
                        LanStashSectionHeader(
                            title = stringResource(R.string.auth_saved_devices),
                        )
                    }
                    val activeConnectingId = uiState.connectingProfileId ?: connectingProfileId
                    items(uiState.profiles, key = { it.id }) { profile ->
                        val isBusy = uiState.isConnecting && activeConnectingId == profile.id
                        val isAlreadyConnected = uiState.workspaces.containsKey(profile.id)
                        val hasCredentials = sessionManager.hasSavedSession(profile.id) ||
                            !sessionManager.savedPassword(profile.id).isNullOrEmpty()
                        val subtitle = listOfNotNull(
                            profile.username.takeUnless { it.equals(profile.name, ignoreCase = true) },
                            profile.address.takeUnless { it.equals(profile.name, ignoreCase = true) || it.equals(profile.username, ignoreCase = true) },
                        ).joinToString(" · ").ifBlank { profile.address }

                        LanStashCard(
                            modifier = Modifier.fillMaxWidth(),
                            selected = isBusy || isAlreadyConnected,
                            contentPadding = PaddingValues(16.dp),
                        ) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(12.dp),
                            ) {
                                Surface(
                                    shape = RoundedCornerShape(12.dp),
                                    color = if (isBusy) {
                                        LanStashTheme.palette.accent.copy(alpha = 0.14f)
                                    } else {
                                        LanStashTheme.palette.glassTint
                                    },
                                    modifier = Modifier.size(44.dp),
                                ) {
                                    Box(contentAlignment = Alignment.Center) {
                                        if (isBusy) {
                                            CircularProgressIndicator(
                                                modifier = Modifier.size(22.dp),
                                                strokeWidth = 2.5.dp,
                                                color = LanStashTheme.palette.accent,
                                            )
                                        } else {
                                            Icon(
                                                imageVector = Icons.Outlined.Dns,
                                                contentDescription = null,
                                                tint = LanStashTheme.palette.accent,
                                            )
                                        }
                                    }
                                }
                                Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                                    Text(
                                        text = profile.name,
                                        style = MaterialTheme.typography.titleMedium,
                                        maxLines = 1,
                                        overflow = TextOverflow.Ellipsis,
                                    )
                                    Text(
                                        text = if (isBusy) {
                                            uiState.connectionStatus?.let { connectionStatusLabel(it) }
                                                ?: stringResource(R.string.auth_connecting_short)
                                        } else {
                                            subtitle
                                        },
                                        style = MaterialTheme.typography.bodySmall,
                                        color = if (isBusy) {
                                            LanStashTheme.palette.accent
                                        } else {
                                            MaterialTheme.colorScheme.onSurfaceVariant
                                        },
                                        maxLines = 1,
                                        overflow = TextOverflow.Ellipsis,
                                    )
                                }
                                when {
                                    isBusy -> LanStashPillBadge(
                                        label = stringResource(R.string.auth_connecting_badge),
                                        color = LanStashTheme.palette.accent.copy(alpha = 0.16f),
                                        textColor = LanStashTheme.palette.accent,
                                    )
                                    isAlreadyConnected -> LanStashPillBadge(
                                        label = stringResource(R.string.shell_connected),
                                    )
                                    hasCredentials -> LanStashPillBadge(label = stringResource(R.string.auth_saved_badge))
                                }
                            }
                            Spacer(modifier = Modifier.height(12.dp))
                            HorizontalDivider(color = LanStashTheme.palette.separator.copy(alpha = 0.6f))
                            Spacer(modifier = Modifier.height(10.dp))
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(8.dp),
                            ) {
                                Button(
                                    onClick = { connectSavedProfile(profile) },
                                    enabled = !uiState.isConnecting,
                                    shape = RoundedCornerShape(10.dp),
                                    modifier = Modifier.weight(1f),
                                ) {
                                    Icon(Icons.Outlined.PowerSettingsNew, contentDescription = null, modifier = Modifier.size(17.dp))
                                    Spacer(modifier = Modifier.size(6.dp))
                                    Text(text = stringResource(R.string.auth_connect))
                                }
                                OutlinedButton(
                                    onClick = { openEditForm(profile) },
                                    enabled = !uiState.isConnecting,
                                    shape = RoundedCornerShape(10.dp),
                                ) {
                                    Icon(Icons.Outlined.Edit, contentDescription = null, modifier = Modifier.size(16.dp))
                                    Spacer(modifier = Modifier.size(4.dp))
                                    Text(text = stringResource(R.string.action_edit))
                                }
                                IconButton(
                                    onClick = { deleteCandidate = profile },
                                    enabled = !uiState.isConnecting,
                                ) {
                                    Icon(
                                        imageVector = Icons.Outlined.DeleteOutline,
                                        contentDescription = stringResource(R.string.action_delete),
                                        tint = MaterialTheme.colorScheme.error,
                                    )
                                }
                            }
                        }
                    }
                    item {
                        OutlinedButton(
                            onClick = { openAddForm() },
                            enabled = !uiState.isConnecting,
                            shape = RoundedCornerShape(12.dp),
                            modifier = Modifier
                                .fillMaxWidth()
                                .heightIn(min = 48.dp),
                        ) {
                            Icon(Icons.Outlined.Add, contentDescription = null, modifier = Modifier.size(18.dp))
                            Spacer(modifier = Modifier.size(6.dp))
                            Text(text = stringResource(R.string.auth_add_nas))
                        }
                    }
                } else {
                    item {
                        Column(
                            modifier = Modifier.fillMaxWidth(),
                            verticalArrangement = Arrangement.spacedBy(16.dp),
                        ) {
                            Text(
                                text = if (editingProfileId == null) {
                                    stringResource(R.string.auth_new_connection)
                                } else {
                                    stringResource(R.string.auth_edit_connection)
                                },
                                style = MaterialTheme.typography.titleLarge,
                                modifier = Modifier.padding(horizontal = 4.dp),
                            )

                            LanStashFormGroup(title = stringResource(R.string.auth_section_server)) {
                                LanStashFormField(
                                    value = displayName,
                                    onValueChange = { displayName = it },
                                    label = stringResource(R.string.auth_field_name),
                                    leadingIcon = Icons.Outlined.Badge,
                                )
                                LanStashFormDivider()
                                LanStashFormField(
                                    value = address,
                                    onValueChange = { address = it },
                                    label = stringResource(R.string.auth_field_address),
                                    placeholder = stringResource(R.string.auth_field_address_hint),
                                    leadingIcon = Icons.Outlined.Language,
                                )
                                LanStashFormDivider()
                                LanStashFormField(
                                    value = portText,
                                    onValueChange = { value -> portText = value.filter(Char::isDigit).take(5) },
                                    label = stringResource(R.string.auth_field_port),
                                    leadingIcon = Icons.Outlined.Router,
                                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                                )
                            }

                            LanStashFormGroup(title = stringResource(R.string.auth_section_account)) {
                                LanStashFormField(
                                    value = username,
                                    onValueChange = { username = it },
                                    label = stringResource(R.string.auth_field_account),
                                    leadingIcon = Icons.Outlined.Person,
                                )
                                LanStashFormDivider()
                                LanStashFormField(
                                    value = password,
                                    onValueChange = { password = it },
                                    label = stringResource(R.string.auth_field_password),
                                    leadingIcon = Icons.Outlined.Lock,
                                    visualTransformation = if (passwordVisible) VisualTransformation.None else PasswordVisualTransformation(),
                                    trailingContent = {
                                        IconButton(
                                            onClick = { passwordVisible = !passwordVisible },
                                            modifier = Modifier.size(32.dp),
                                        ) {
                                            Icon(
                                                imageVector = if (passwordVisible) Icons.Outlined.VisibilityOff else Icons.Outlined.Visibility,
                                                contentDescription = stringResource(R.string.auth_toggle_password),
                                                tint = MaterialTheme.colorScheme.onSurfaceVariant,
                                                modifier = Modifier.size(19.dp),
                                            )
                                        }
                                    },
                                )
                                if (uiState.otpRequiredForProfileId != null || otpCode.isNotEmpty()) {
                                    LanStashFormDivider()
                                    LanStashFormField(
                                        value = otpCode,
                                        onValueChange = { otpCode = it.filter(Char::isDigit).take(8) },
                                        label = stringResource(R.string.auth_field_otp),
                                        leadingIcon = Icons.Outlined.Key,
                                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                                    )
                                }
                            }

                            LanStashFormGroup {
                                LanStashFormSwitchRow(
                                    title = stringResource(R.string.auth_remember_password),
                                    checked = rememberPassword,
                                    onCheckedChange = { checked ->
                                        rememberPassword = checked
                                        if (!checked) autoLogin = false
                                    },
                                )
                                LanStashFormDivider(indented = false)
                                LanStashFormSwitchRow(
                                    title = stringResource(R.string.auth_auto_login),
                                    checked = autoLogin,
                                    enabled = rememberPassword,
                                    onCheckedChange = { autoLogin = it },
                                )
                            }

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
                                    activeConnectJob = scope.launch {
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
                                shape = RoundedCornerShape(14.dp),
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .height(50.dp),
                            ) {
                                Text(
                                    text = stringResource(R.string.auth_connect),
                                    style = MaterialTheme.typography.titleSmall,
                                )
                            }
                        }
                    }
                }
            }

            // 全屏阻塞式连接加载动效：双层错峰雷达脉动光环 + 品牌图标 + 旋转进度环，统一覆盖设备列表与登录表单。
            AnimatedVisibility(
                visible = uiState.isConnecting,
                enter = fadeIn(tween(220)) + scaleIn(initialScale = 0.94f, animationSpec = tween(220)),
                exit = fadeOut(tween(180)),
                modifier = Modifier.fillMaxSize(),
            ) {
                val targetName = uiState.connectingProfileName
                    ?: uiState.profiles.firstOrNull { it.id == (uiState.connectingProfileId ?: connectingProfileId) }?.name
                    ?: displayName.trim().ifBlank { address.trim() }
                val statusText = uiState.connectionStatus?.let { connectionStatusLabel(it) }
                    ?: stringResource(R.string.auth_connecting_short)
                val pulseTransition = rememberInfiniteTransition(label = "connectPulse")
                val ring1Progress by pulseTransition.animateFloat(
                    initialValue = 0f,
                    targetValue = 1f,
                    animationSpec = infiniteRepeatable(
                        animation = tween(durationMillis = 1800, easing = FastOutSlowInEasing),
                        repeatMode = RepeatMode.Restart,
                    ),
                    label = "ring1",
                )
                val ring2Progress by pulseTransition.animateFloat(
                    initialValue = 0f,
                    targetValue = 1f,
                    animationSpec = infiniteRepeatable(
                        animation = tween(durationMillis = 1800, easing = FastOutSlowInEasing),
                        repeatMode = RepeatMode.Restart,
                        initialStartOffset = StartOffset(900),
                    ),
                    label = "ring2",
                )
                val accentColor = LanStashTheme.palette.accent

                Box(
                    modifier = Modifier
                        .fillMaxSize()
                        .background(Color(0xFF0B1018).copy(alpha = 0.48f))
                        .pointerInput(Unit) {
                            awaitPointerEventScope {
                                while (true) {
                                    awaitPointerEvent().changes.forEach { it.consume() }
                                }
                            }
                        },
                    contentAlignment = Alignment.Center,
                ) {
                    Surface(
                        shape = RoundedCornerShape(26.dp),
                        color = LanStashTheme.palette.surface,
                        border = BorderStroke(1.dp, LanStashTheme.palette.separator),
                        shadowElevation = 16.dp,
                        modifier = Modifier
                            .padding(horizontal = 32.dp)
                            .widthIn(min = 264.dp, max = 330.dp),
                    ) {
                        Column(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(horizontal = 26.dp, vertical = 28.dp),
                            horizontalAlignment = Alignment.CenterHorizontally,
                            verticalArrangement = Arrangement.spacedBy(14.dp),
                        ) {
                            Box(
                                modifier = Modifier.size(116.dp),
                                contentAlignment = Alignment.Center,
                            ) {
                                Canvas(modifier = Modifier.fillMaxSize()) {
                                    val baseRadius = size.minDimension * 0.28f
                                    val maxExtra = size.minDimension * 0.22f
                                    listOf(ring1Progress, ring2Progress).forEach { p ->
                                        val radius = baseRadius + maxExtra * p
                                        val alpha = (1f - p) * 0.50f
                                        drawCircle(
                                            color = accentColor.copy(alpha = alpha * 0.22f),
                                            radius = radius,
                                        )
                                        drawCircle(
                                            color = accentColor.copy(alpha = alpha),
                                            radius = radius,
                                            style = Stroke(width = 2.dp.toPx()),
                                        )
                                    }
                                }
                                CircularProgressIndicator(
                                    modifier = Modifier.size(72.dp),
                                    strokeWidth = 3.dp,
                                    color = accentColor,
                                    trackColor = accentColor.copy(alpha = 0.14f),
                                )
                                Image(
                                    painter = painterResource(id = R.drawable.brand_logo),
                                    contentDescription = null,
                                    modifier = Modifier
                                        .size(50.dp)
                                        .clip(RoundedCornerShape(14.dp)),
                                )
                            }
                            Text(
                                text = if (targetName.isNotBlank()) {
                                    stringResource(R.string.auth_connecting_device_title, targetName)
                                } else {
                                    stringResource(R.string.auth_connecting_short)
                                },
                                style = MaterialTheme.typography.titleMedium,
                                textAlign = TextAlign.Center,
                                maxLines = 2,
                                overflow = TextOverflow.Ellipsis,
                            )
                            Text(
                                text = statusText,
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                textAlign = TextAlign.Center,
                            )
                            OutlinedButton(
                                onClick = {
                                    activeConnectJob?.cancel()
                                    activeConnectJob = null
                                    sessionManager.cancelConnectingState()
                                },
                                shape = RoundedCornerShape(12.dp),
                            ) {
                                Text(text = stringResource(R.string.action_cancel))
                            }
                        }
                    }
                }
            }
        }
    }

    deleteCandidate?.let { target ->
        LanStashDestructiveConfirmDialog(
            title = stringResource(R.string.action_delete),
            message = stringResource(R.string.auth_delete_device_confirm, target.name),
            confirmLabel = stringResource(R.string.action_delete),
            onConfirm = {
                deleteCandidate = null
                scope.launch { sessionManager.removeProfile(target.id) }
            },
            onDismiss = { deleteCandidate = null },
        )
    }

    uiState.certificatePrompt?.let { prompt ->
        CertificateReviewDialog(
            prompt = prompt,
            onTrust = { scope.launch { sessionManager.approveCertificateAndRetry() } },
            onDismiss = { sessionManager.dismissCertificatePrompt() },
        )
    }

    if (showPreferencesDialog) {
        AlertDialog(
            onDismissRequest = { showPreferencesDialog = false },
            containerColor = LanStashTheme.palette.surface,
            title = { Text(stringResource(R.string.auth_appearance_language)) },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
                    Text(
                        text = stringResource(R.string.settings_appearance_title),
                        style = MaterialTheme.typography.labelLarge,
                    )
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        FilterChip(
                            selected = settings.appearanceMode == LanStashAppearanceMode.SYSTEM,
                            onClick = { settingsStore.setAppearanceMode(LanStashAppearanceMode.SYSTEM) },
                            label = { Text(stringResource(R.string.appearance_system)) },
                        )
                        FilterChip(
                            selected = settings.appearanceMode == LanStashAppearanceMode.FOG,
                            onClick = { settingsStore.setAppearanceMode(LanStashAppearanceMode.FOG) },
                            label = { Text(stringResource(R.string.appearance_fog)) },
                        )
                        FilterChip(
                            selected = settings.appearanceMode == LanStashAppearanceMode.INK,
                            onClick = { settingsStore.setAppearanceMode(LanStashAppearanceMode.INK) },
                            label = { Text(stringResource(R.string.appearance_ink)) },
                        )
                    }
                    Text(
                        text = stringResource(R.string.settings_language_title),
                        style = MaterialTheme.typography.labelLarge,
                    )
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        FilterChip(
                            selected = settings.language == AppLanguage.SYSTEM,
                            onClick = { settingsStore.setLanguage(AppLanguage.SYSTEM) },
                            label = { Text(stringResource(R.string.language_system)) },
                        )
                        FilterChip(
                            selected = settings.language == AppLanguage.SIMPLIFIED_CHINESE,
                            onClick = { settingsStore.setLanguage(AppLanguage.SIMPLIFIED_CHINESE) },
                            label = { Text(stringResource(R.string.language_chinese)) },
                        )
                        FilterChip(
                            selected = settings.language == AppLanguage.ENGLISH,
                            onClick = { settingsStore.setLanguage(AppLanguage.ENGLISH) },
                            label = { Text(stringResource(R.string.language_english)) },
                        )
                    }
                }
            },
            confirmButton = {
                TextButton(onClick = { showPreferencesDialog = false }) {
                    Text(stringResource(R.string.action_close))
                }
            },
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
