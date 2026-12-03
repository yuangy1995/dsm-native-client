package io.github.qwertyuiop1995.dsmnativeclient.feature.nas.ui

import androidx.activity.compose.BackHandler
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
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Badge
import androidx.compose.material.icons.outlined.Block
import androidx.compose.material.icons.outlined.CheckCircleOutline
import androidx.compose.material.icons.outlined.DeleteOutline
import androidx.compose.material.icons.outlined.Edit
import androidx.compose.material.icons.outlined.Email
import androidx.compose.material.icons.outlined.Key
import androidx.compose.material.icons.outlined.Lock
import androidx.compose.material.icons.outlined.MoreVert
import androidx.compose.material.icons.outlined.Person
import androidx.compose.material.icons.outlined.PersonAdd
import androidx.compose.material.icons.outlined.Search
import androidx.compose.material.icons.outlined.Visibility
import androidx.compose.material.icons.outlined.VisibilityOff
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashCard
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashDestructiveConfirmDialog
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashPillBadge
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashSearchBar
import io.github.qwertyuiop1995.dsmnativeclient.core.model.MutationResult
import io.github.qwertyuiop1995.dsmnativeclient.core.ui.LocalTabActive
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data.NasAdminRepository
import io.github.qwertyuiop1995.dsmnativeclient.feature.nas.data.NasUserItem
import io.github.qwertyuiop1995.dsmnativeclient.localization.localize
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme
import kotlinx.coroutines.launch

private val UserEnabledBg = Color(0xFF1E8E4E).copy(alpha = 0.16f)
private val UserEnabledText = Color(0xFF1F7A44)
private val UserAvatarPalette = listOf(
    Color(0xFF0A84FF),
    Color(0xFF30B0C7),
    Color(0xFF5856D6),
    Color(0xFF34C759),
    Color(0xFFFF9500),
    Color(0xFFAF52DE),
)

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun NasUsersTab(
    currentUsername: String,
    users: List<NasUserItem>,
    repository: NasAdminRepository,
    onRefresh: () -> Unit,
    onBanner: (message: String, isError: Boolean) -> Unit,
    modifier: Modifier = Modifier,
) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val completedLabel = stringResource(R.string.action_completed)
    val notCompletedLabel = stringResource(R.string.operation_not_completed)

    var busyUserName by remember { mutableStateOf<String?>(null) }
    var showSearchBar by remember { mutableStateOf(false) }
    var searchQuery by remember { mutableStateOf("") }
    var showCreateSheet by remember { mutableStateOf(false) }
    var editingUser by remember { mutableStateOf<NasUserItem?>(null) }
    var resetPasswordUser by remember { mutableStateOf<NasUserItem?>(null) }
    var deleteCandidate by remember { mutableStateOf<NasUserItem?>(null) }

    val isTabActive = LocalTabActive.current
    BackHandler(enabled = isTabActive && (showSearchBar || searchQuery.isNotBlank())) {
        showSearchBar = false
        searchQuery = ""
    }

    fun handleResult(res: MutationResult<Unit>) {
        when (res) {
            is MutationResult.ConfirmedSuccess -> onBanner(completedLabel, false)
            is MutationResult.ConfirmedFailure -> onBanner(res.failure.localize(context).message, true)
            is MutationResult.PermissionDenied -> onBanner(res.failure.localize(context).message, true)
            is MutationResult.Unsupported -> onBanner(res.failure.localize(context).message, true)
            else -> onBanner(notCompletedLabel, true)
        }
        onRefresh()
    }

    val filteredUsers = remember(users, searchQuery) {
        val q = searchQuery.trim()
        if (q.isEmpty()) {
            users
        } else {
            users.filter {
                it.name.contains(q, ignoreCase = true) ||
                    it.description.contains(q, ignoreCase = true) ||
                    it.email.contains(q, ignoreCase = true)
            }
        }
    }

    Column(modifier = modifier.fillMaxSize()) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 16.dp, vertical = 6.dp),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Text(
                text = stringResource(R.string.nas_users_count, users.size),
                style = MaterialTheme.typography.labelLarge,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                IconButton(
                    onClick = {
                        showSearchBar = !showSearchBar
                        if (!showSearchBar) searchQuery = ""
                    },
                    modifier = Modifier.size(36.dp),
                ) {
                    Icon(
                        imageVector = Icons.Outlined.Search,
                        contentDescription = stringResource(R.string.nas_users_search_hint),
                        tint = if (showSearchBar || searchQuery.isNotBlank()) {
                            LanStashTheme.palette.accent
                        } else {
                            MaterialTheme.colorScheme.onSurface
                        },
                        modifier = Modifier.size(20.dp),
                    )
                }
                Button(
                    onClick = { showCreateSheet = true },
                    shape = RoundedCornerShape(10.dp),
                    contentPadding = PaddingValues(horizontal = 12.dp, vertical = 6.dp),
                    modifier = Modifier.height(36.dp),
                ) {
                    Icon(Icons.Outlined.PersonAdd, contentDescription = null, modifier = Modifier.size(16.dp))
                    Spacer(modifier = Modifier.size(5.dp))
                    Text(text = stringResource(R.string.nas_user_add), style = MaterialTheme.typography.labelLarge)
                }
            }
        }

        if (showSearchBar || searchQuery.isNotBlank()) {
            LanStashSearchBar(
                query = searchQuery,
                onQueryChange = { searchQuery = it },
                placeholder = stringResource(R.string.nas_users_search_hint),
                onSubmit = {},
                modifier = Modifier.padding(horizontal = 16.dp, vertical = 4.dp),
            )
        }

        LazyColumn(
            contentPadding = PaddingValues(horizontal = 16.dp, vertical = 6.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
            modifier = Modifier.weight(1f),
        ) {
            items(filteredUsers, key = { it.name }) { user ->
                val isCurrent = user.name.equals(currentUsername, ignoreCase = true)
                val isSystem = user.name.equals("admin", ignoreCase = true) || user.name.equals("guest", ignoreCase = true)
                val canDelete = !isCurrent && !isSystem
                val isBusy = busyUserName == user.name
                var menuExpanded by remember(user.name) { mutableStateOf(false) }

                val avatarTint = UserAvatarPalette[kotlin.math.abs(user.name.hashCode()) % UserAvatarPalette.size]
                val initial = user.name.firstOrNull()?.uppercaseChar()?.toString() ?: "U"

                LanStashCard(
                    modifier = Modifier.fillMaxWidth(),
                    contentPadding = PaddingValues(horizontal = 14.dp, vertical = 12.dp),
                    onClick = { editingUser = user },
                ) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(12.dp),
                    ) {
                        Box(
                            modifier = Modifier
                                .size(40.dp)
                                .clip(CircleShape)
                                .background(avatarTint.copy(alpha = 0.16f)),
                            contentAlignment = Alignment.Center,
                        ) {
                            Text(
                                text = initial,
                                style = MaterialTheme.typography.titleSmall,
                                color = avatarTint,
                            )
                        }
                        Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(3.dp)) {
                            Row(
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(6.dp),
                            ) {
                                Text(
                                    text = user.name,
                                    style = MaterialTheme.typography.titleSmall,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis,
                                    modifier = Modifier.weight(1f, fill = false),
                                )
                                LanStashPillBadge(
                                    label = stringResource(if (user.isDisabled) R.string.status_disabled else R.string.status_enabled),
                                    color = if (user.isDisabled) LanStashTheme.palette.glassTint else UserEnabledBg,
                                    textColor = if (user.isDisabled) MaterialTheme.colorScheme.onSurfaceVariant else UserEnabledText,
                                )
                                if (isCurrent) {
                                    LanStashPillBadge(label = stringResource(R.string.nas_badge_current))
                                } else if (isSystem) {
                                    LanStashPillBadge(label = stringResource(R.string.nas_badge_system))
                                }
                            }
                            val detail = listOf(user.description, user.email)
                                .map(String::trim)
                                .filter(String::isNotBlank)
                                .joinToString(" · ")
                            if (detail.isNotBlank()) {
                                Text(
                                    text = detail,
                                    style = MaterialTheme.typography.bodySmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis,
                                )
                            }
                        }
                        if (isBusy) {
                            CircularProgressIndicator(
                                modifier = Modifier.padding(horizontal = 10.dp).size(20.dp),
                                strokeWidth = 2.dp,
                                color = LanStashTheme.palette.accent,
                            )
                        } else {
                            Box {
                                IconButton(
                                    enabled = busyUserName == null,
                                    onClick = { menuExpanded = true },
                                ) {
                                    Icon(Icons.Outlined.MoreVert, contentDescription = stringResource(R.string.action_more))
                                }
                                DropdownMenu(expanded = menuExpanded, onDismissRequest = { menuExpanded = false }) {
                                    DropdownMenuItem(
                                        text = { Text(stringResource(R.string.nas_user_edit)) },
                                        leadingIcon = { Icon(Icons.Outlined.Edit, contentDescription = null) },
                                        onClick = {
                                            menuExpanded = false
                                            editingUser = user
                                        },
                                    )
                                    DropdownMenuItem(
                                        text = { Text(stringResource(R.string.nas_user_reset_password)) },
                                        leadingIcon = { Icon(Icons.Outlined.Key, contentDescription = null) },
                                        onClick = {
                                            menuExpanded = false
                                            resetPasswordUser = user
                                        },
                                    )
                                    if (!isCurrent) {
                                        DropdownMenuItem(
                                            text = {
                                                Text(
                                                    stringResource(
                                                        if (user.isDisabled) R.string.nas_user_enable else R.string.nas_user_disable,
                                                    ),
                                                )
                                            },
                                            leadingIcon = {
                                                Icon(
                                                    imageVector = if (user.isDisabled) Icons.Outlined.CheckCircleOutline else Icons.Outlined.Block,
                                                    contentDescription = null,
                                                )
                                            },
                                            onClick = {
                                                menuExpanded = false
                                                scope.launch {
                                                    busyUserName = user.name
                                                    val res = repository.updateUser(
                                                        name = user.name,
                                                        description = user.description,
                                                        email = user.email,
                                                        disabled = !user.isDisabled,
                                                    )
                                                    busyUserName = null
                                                    handleResult(res)
                                                }
                                            },
                                        )
                                    }
                                    if (canDelete) {
                                        DropdownMenuItem(
                                            text = {
                                                Text(
                                                    stringResource(R.string.action_delete),
                                                    color = MaterialTheme.colorScheme.error,
                                                )
                                            },
                                            leadingIcon = {
                                                Icon(
                                                    Icons.Outlined.DeleteOutline,
                                                    contentDescription = null,
                                                    tint = MaterialTheme.colorScheme.error,
                                                )
                                            },
                                            onClick = {
                                                menuExpanded = false
                                                deleteCandidate = user
                                            },
                                        )
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    // 宽敞分组底部抽屉：新建用户
    if (showCreateSheet) {
        var name by remember { mutableStateOf("") }
        var description by remember { mutableStateOf("") }
        var email by remember { mutableStateOf("") }
        var password by remember { mutableStateOf("") }
        var confirmPassword by remember { mutableStateOf("") }
        var passwordVisible by remember { mutableStateOf(false) }
        val mismatch = confirmPassword.isNotEmpty() && password != confirmPassword
        val canSubmit = name.isNotBlank() && password.isNotEmpty() && password == confirmPassword
        val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)

        ModalBottomSheet(
            sheetState = sheetState,
            onDismissRequest = { showCreateSheet = false },
            containerColor = LanStashTheme.palette.surface,
            shape = RoundedCornerShape(topStart = 24.dp, topEnd = 24.dp),
        ) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .verticalScroll(rememberScrollState())
                    .navigationBarsPadding()
                    .imePadding()
                    .padding(horizontal = 20.dp, vertical = 8.dp),
                verticalArrangement = Arrangement.spacedBy(14.dp),
            ) {
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(12.dp),
                ) {
                    Box(
                        modifier = Modifier
                            .size(44.dp)
                            .clip(CircleShape)
                            .background(LanStashTheme.palette.accent.copy(alpha = 0.14f)),
                        contentAlignment = Alignment.Center,
                    ) {
                        Icon(
                            imageVector = Icons.Outlined.PersonAdd,
                            contentDescription = null,
                            tint = LanStashTheme.palette.accent,
                            modifier = Modifier.size(22.dp),
                        )
                    }
                    Column {
                        Text(text = stringResource(R.string.nas_user_add), style = MaterialTheme.typography.titleMedium)
                        Text(
                            text = stringResource(R.string.nas_user_add_subtitle),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                }

                LanStashCard(
                    modifier = Modifier.fillMaxWidth(),
                    contentPadding = PaddingValues(14.dp),
                ) {
                    Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                        Text(
                            text = stringResource(R.string.nas_user_section_profile),
                            style = MaterialTheme.typography.labelLarge,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                        OutlinedTextField(
                            value = name,
                            onValueChange = { name = it },
                            label = { Text(stringResource(R.string.auth_field_account)) },
                            leadingIcon = { Icon(Icons.Outlined.Person, contentDescription = null, modifier = Modifier.size(18.dp)) },
                            singleLine = true,
                            shape = RoundedCornerShape(12.dp),
                            modifier = Modifier.fillMaxWidth(),
                        )
                        OutlinedTextField(
                            value = description,
                            onValueChange = { description = it },
                            label = { Text(stringResource(R.string.nas_user_field_desc)) },
                            leadingIcon = { Icon(Icons.Outlined.Badge, contentDescription = null, modifier = Modifier.size(18.dp)) },
                            singleLine = true,
                            shape = RoundedCornerShape(12.dp),
                            modifier = Modifier.fillMaxWidth(),
                        )
                        OutlinedTextField(
                            value = email,
                            onValueChange = { email = it },
                            label = { Text(stringResource(R.string.nas_user_field_email)) },
                            leadingIcon = { Icon(Icons.Outlined.Email, contentDescription = null, modifier = Modifier.size(18.dp)) },
                            singleLine = true,
                            shape = RoundedCornerShape(12.dp),
                            modifier = Modifier.fillMaxWidth(),
                        )
                    }
                }

                LanStashCard(
                    modifier = Modifier.fillMaxWidth(),
                    contentPadding = PaddingValues(14.dp),
                ) {
                    Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                        Text(
                            text = stringResource(R.string.nas_user_section_security),
                            style = MaterialTheme.typography.labelLarge,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                        OutlinedTextField(
                            value = password,
                            onValueChange = { password = it },
                            label = { Text(stringResource(R.string.auth_field_password)) },
                            leadingIcon = { Icon(Icons.Outlined.Lock, contentDescription = null, modifier = Modifier.size(18.dp)) },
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
                            shape = RoundedCornerShape(12.dp),
                            modifier = Modifier.fillMaxWidth(),
                        )
                        OutlinedTextField(
                            value = confirmPassword,
                            onValueChange = { confirmPassword = it },
                            label = { Text(stringResource(R.string.nas_user_field_confirm_password)) },
                            leadingIcon = { Icon(Icons.Outlined.Lock, contentDescription = null, modifier = Modifier.size(18.dp)) },
                            singleLine = true,
                            isError = mismatch,
                            supportingText = if (mismatch) {
                                { Text(stringResource(R.string.nas_user_password_mismatch)) }
                            } else {
                                null
                            },
                            visualTransformation = if (passwordVisible) VisualTransformation.None else PasswordVisualTransformation(),
                            shape = RoundedCornerShape(12.dp),
                            modifier = Modifier.fillMaxWidth(),
                        )
                    }
                }

                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(top = 4.dp, bottom = 12.dp),
                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    OutlinedButton(
                        onClick = { showCreateSheet = false },
                        shape = RoundedCornerShape(12.dp),
                        modifier = Modifier.weight(1f).height(46.dp),
                    ) { Text(stringResource(R.string.action_cancel)) }
                    Button(
                        enabled = canSubmit,
                        onClick = {
                            showCreateSheet = false
                            scope.launch {
                                busyUserName = name.trim()
                                val res = repository.createUser(name, description, email, password)
                                busyUserName = null
                                handleResult(res)
                            }
                        },
                        shape = RoundedCornerShape(12.dp),
                        modifier = Modifier.weight(1.5f).height(46.dp),
                    ) { Text(stringResource(R.string.action_confirm)) }
                }
            }
        }
    }

    // 宽敞分组底部抽屉：编辑用户资料与启停状态
    editingUser?.let { target ->
        val isCurrent = target.name.equals(currentUsername, ignoreCase = true)
        val avatarTint = UserAvatarPalette[kotlin.math.abs(target.name.hashCode()) % UserAvatarPalette.size]
        val initial = target.name.firstOrNull()?.uppercaseChar()?.toString() ?: "U"
        var description by remember(target.name) { mutableStateOf(target.description) }
        var email by remember(target.name) { mutableStateOf(target.email) }
        var disabled by remember(target.name) { mutableStateOf(target.isDisabled) }
        val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)

        ModalBottomSheet(
            sheetState = sheetState,
            onDismissRequest = { editingUser = null },
            containerColor = LanStashTheme.palette.surface,
            shape = RoundedCornerShape(topStart = 24.dp, topEnd = 24.dp),
        ) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .verticalScroll(rememberScrollState())
                    .navigationBarsPadding()
                    .imePadding()
                    .padding(horizontal = 20.dp, vertical = 8.dp),
                verticalArrangement = Arrangement.spacedBy(14.dp),
            ) {
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(12.dp),
                ) {
                    Box(
                        modifier = Modifier
                            .size(44.dp)
                            .clip(CircleShape)
                            .background(avatarTint.copy(alpha = 0.16f)),
                        contentAlignment = Alignment.Center,
                    ) {
                        Text(text = initial, style = MaterialTheme.typography.titleMedium, color = avatarTint)
                    }
                    Column(modifier = Modifier.weight(1f)) {
                        Text(text = target.name, style = MaterialTheme.typography.titleMedium)
                        Text(
                            text = stringResource(R.string.nas_user_edit_subtitle),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                }

                LanStashCard(
                    modifier = Modifier.fillMaxWidth(),
                    contentPadding = PaddingValues(14.dp),
                ) {
                    Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                        Text(
                            text = stringResource(R.string.nas_user_section_profile),
                            style = MaterialTheme.typography.labelLarge,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                        OutlinedTextField(
                            value = description,
                            onValueChange = { description = it },
                            label = { Text(stringResource(R.string.nas_user_field_desc)) },
                            leadingIcon = { Icon(Icons.Outlined.Badge, contentDescription = null, modifier = Modifier.size(18.dp)) },
                            singleLine = true,
                            shape = RoundedCornerShape(12.dp),
                            modifier = Modifier.fillMaxWidth(),
                        )
                        OutlinedTextField(
                            value = email,
                            onValueChange = { email = it },
                            label = { Text(stringResource(R.string.nas_user_field_email)) },
                            leadingIcon = { Icon(Icons.Outlined.Email, contentDescription = null, modifier = Modifier.size(18.dp)) },
                            singleLine = true,
                            shape = RoundedCornerShape(12.dp),
                            modifier = Modifier.fillMaxWidth(),
                        )
                    }
                }

                LanStashCard(
                    modifier = Modifier.fillMaxWidth(),
                    contentPadding = PaddingValues(horizontal = 14.dp, vertical = 10.dp),
                ) {
                    Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                        if (!isCurrent) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.SpaceBetween,
                            ) {
                                Column(modifier = Modifier.weight(1f)) {
                                    Text(text = stringResource(R.string.nas_user_account_enabled), style = MaterialTheme.typography.titleSmall)
                                    Text(
                                        text = stringResource(if (disabled) R.string.status_disabled else R.string.status_enabled),
                                        style = MaterialTheme.typography.bodySmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    )
                                }
                                Switch(checked = !disabled, onCheckedChange = { enabled -> disabled = !enabled })
                            }
                            HorizontalDivider(color = LanStashTheme.palette.separator)
                        }
                        OutlinedButton(
                            onClick = {
                                editingUser = null
                                resetPasswordUser = target
                            },
                            shape = RoundedCornerShape(10.dp),
                            modifier = Modifier.fillMaxWidth(),
                        ) {
                            Icon(Icons.Outlined.Key, contentDescription = null, modifier = Modifier.size(17.dp))
                            Spacer(modifier = Modifier.size(6.dp))
                            Text(stringResource(R.string.nas_user_reset_password))
                        }
                    }
                }

                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(top = 4.dp, bottom = 12.dp),
                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    OutlinedButton(
                        onClick = { editingUser = null },
                        shape = RoundedCornerShape(12.dp),
                        modifier = Modifier.weight(1f).height(46.dp),
                    ) { Text(stringResource(R.string.action_cancel)) }
                    Button(
                        onClick = {
                            editingUser = null
                            scope.launch {
                                busyUserName = target.name
                                val res = repository.updateUser(target.name, description, email, disabled)
                                busyUserName = null
                                handleResult(res)
                            }
                        },
                        shape = RoundedCornerShape(12.dp),
                        modifier = Modifier.weight(1.5f).height(46.dp),
                    ) { Text(stringResource(R.string.action_save)) }
                }
            }
        }
    }

    // 宽敞底部抽屉：重置密码
    resetPasswordUser?.let { target ->
        var newPassword by remember(target.name) { mutableStateOf("") }
        var confirmPassword by remember(target.name) { mutableStateOf("") }
        var visible by remember(target.name) { mutableStateOf(false) }
        val mismatch = confirmPassword.isNotEmpty() && newPassword != confirmPassword
        val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)

        ModalBottomSheet(
            sheetState = sheetState,
            onDismissRequest = { resetPasswordUser = null },
            containerColor = LanStashTheme.palette.surface,
            shape = RoundedCornerShape(topStart = 24.dp, topEnd = 24.dp),
        ) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .navigationBarsPadding()
                    .imePadding()
                    .padding(horizontal = 20.dp, vertical = 8.dp),
                verticalArrangement = Arrangement.spacedBy(14.dp),
            ) {
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(12.dp),
                ) {
                    Box(
                        modifier = Modifier
                            .size(44.dp)
                            .clip(CircleShape)
                            .background(LanStashTheme.palette.accent.copy(alpha = 0.14f)),
                        contentAlignment = Alignment.Center,
                    ) {
                        Icon(Icons.Outlined.Key, contentDescription = null, tint = LanStashTheme.palette.accent, modifier = Modifier.size(22.dp))
                    }
                    Text(
                        text = stringResource(R.string.nas_user_reset_password_title, target.name),
                        style = MaterialTheme.typography.titleMedium,
                    )
                }

                LanStashCard(
                    modifier = Modifier.fillMaxWidth(),
                    contentPadding = PaddingValues(14.dp),
                ) {
                    Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                        OutlinedTextField(
                            value = newPassword,
                            onValueChange = { newPassword = it },
                            label = { Text(stringResource(R.string.nas_user_field_new_password)) },
                            leadingIcon = { Icon(Icons.Outlined.Lock, contentDescription = null, modifier = Modifier.size(18.dp)) },
                            singleLine = true,
                            visualTransformation = if (visible) VisualTransformation.None else PasswordVisualTransformation(),
                            trailingIcon = {
                                IconButton(onClick = { visible = !visible }) {
                                    Icon(
                                        imageVector = if (visible) Icons.Outlined.VisibilityOff else Icons.Outlined.Visibility,
                                        contentDescription = stringResource(R.string.auth_toggle_password),
                                    )
                                }
                            },
                            shape = RoundedCornerShape(12.dp),
                            modifier = Modifier.fillMaxWidth(),
                        )
                        OutlinedTextField(
                            value = confirmPassword,
                            onValueChange = { confirmPassword = it },
                            label = { Text(stringResource(R.string.nas_user_field_confirm_password)) },
                            leadingIcon = { Icon(Icons.Outlined.Lock, contentDescription = null, modifier = Modifier.size(18.dp)) },
                            singleLine = true,
                            isError = mismatch,
                            supportingText = if (mismatch) {
                                { Text(stringResource(R.string.nas_user_password_mismatch)) }
                            } else {
                                null
                            },
                            visualTransformation = if (visible) VisualTransformation.None else PasswordVisualTransformation(),
                            shape = RoundedCornerShape(12.dp),
                            modifier = Modifier.fillMaxWidth(),
                        )
                    }
                }

                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(top = 4.dp, bottom = 12.dp),
                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    OutlinedButton(
                        onClick = { resetPasswordUser = null },
                        shape = RoundedCornerShape(12.dp),
                        modifier = Modifier.weight(1f).height(46.dp),
                    ) { Text(stringResource(R.string.action_cancel)) }
                    Button(
                        enabled = newPassword.isNotEmpty() && newPassword == confirmPassword,
                        onClick = {
                            resetPasswordUser = null
                            scope.launch {
                                busyUserName = target.name
                                val res = repository.updateUser(
                                    name = target.name,
                                    description = target.description,
                                    email = target.email,
                                    disabled = target.isDisabled,
                                    newPassword = newPassword,
                                )
                                busyUserName = null
                                handleResult(res)
                            }
                        },
                        shape = RoundedCornerShape(12.dp),
                        modifier = Modifier.weight(1.5f).height(46.dp),
                    ) { Text(stringResource(R.string.action_confirm)) }
                }
            }
        }
    }

    deleteCandidate?.let { target ->
        LanStashDestructiveConfirmDialog(
            title = stringResource(R.string.action_delete),
            message = stringResource(R.string.nas_user_delete_confirm, target.name),
            confirmLabel = stringResource(R.string.action_delete),
            onConfirm = {
                deleteCandidate = null
                scope.launch {
                    busyUserName = target.name
                    val res = repository.deleteUser(target.name)
                    busyUserName = null
                    handleResult(res)
                }
            },
            onDismiss = { deleteCandidate = null },
        )
    }
}
