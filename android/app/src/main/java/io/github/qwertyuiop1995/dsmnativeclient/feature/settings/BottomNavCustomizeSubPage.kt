package io.github.qwertyuiop1995.dsmnativeclient.feature.settings

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Add
import androidx.compose.material.icons.outlined.ArrowDownward
import androidx.compose.material.icons.outlined.ArrowUpward
import androidx.compose.material.icons.outlined.GridView
import androidx.compose.material.icons.outlined.Lock
import androidx.compose.material.icons.outlined.RemoveCircleOutline
import androidx.compose.material.icons.outlined.Settings
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashCard
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashPillBadge
import io.github.qwertyuiop1995.dsmnativeclient.core.designsystem.LanStashSubPage
import io.github.qwertyuiop1995.dsmnativeclient.core.model.WorkspaceSection
import io.github.qwertyuiop1995.dsmnativeclient.ui.theme.LanStashTheme

/**
 * 自定义底部菜单全屏子页面：
 * - 从设置页或顶栏“全部功能 → 自定义底栏”均可直接进入，无需跳转切换主标签；
 * - 实时保存并同步底部导航栏顺序。
 */
@Composable
fun BottomNavCustomizeSubPage(
    settingsStore: AppSettingsStore,
    allowedModules: List<WorkspaceSection>,
    onBack: () -> Unit,
) {
    val settings by settingsStore.state.collectAsState()
    val primaryTabs = remember(settings.bottomNavTabs, allowedModules) {
        resolvePrimaryBottomTabs(settings.bottomNavTabs, allowedModules)
    }
    val maxSlots = maxCustomBottomNavSlots(allowedModules.size)
    var draftTabs by remember(primaryTabs) { mutableStateOf(primaryTabs) }
    val availableToAdd = allowedModules.filter { it !in draftTabs }
    val hasMoreTab = availableToAdd.isNotEmpty()

    LanStashSubPage(
        title = stringResource(R.string.settings_nav_customize_title),
        onBack = onBack,
        trailingAction = {
            TextButton(
                onClick = {
                    val reset = resolvePrimaryBottomTabs(DEFAULT_BOTTOM_NAV_TABS, allowedModules)
                    draftTabs = reset
                    settingsStore.setBottomNavTabs(reset)
                },
            ) {
                Text(stringResource(R.string.settings_nav_reset))
            }
        },
    ) {
        LazyColumn(
            modifier = Modifier.fillMaxSize(),
            contentPadding = PaddingValues(horizontal = 16.dp, vertical = 14.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            item {
                Text(
                    text = stringResource(R.string.settings_nav_customize_hint_dynamic, maxSlots),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                    modifier = Modifier.padding(horizontal = 4.dp),
                )
            }

            item {
                Text(
                    text = stringResource(R.string.settings_nav_active_header, draftTabs.size, maxSlots),
                    style = MaterialTheme.typography.labelLarge,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                    modifier = Modifier.padding(top = 4.dp, start = 4.dp),
                )
            }

            items(draftTabs.size) { index ->
                val section = draftTabs[index]
                LanStashCard(
                    modifier = Modifier.fillMaxWidth(),
                    contentPadding = PaddingValues(horizontal = 14.dp, vertical = 10.dp),
                ) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(10.dp),
                    ) {
                        Icon(moduleIcon(section), contentDescription = null, tint = LanStashTheme.palette.accent, modifier = Modifier.size(20.dp))
                        Text(
                            text = moduleTitle(section),
                            style = MaterialTheme.typography.titleSmall,
                            modifier = Modifier.weight(1f),
                        )
                        IconButton(
                            enabled = index > 0,
                            onClick = {
                                val mutable = draftTabs.toMutableList()
                                val item = mutable.removeAt(index)
                                mutable.add(index - 1, item)
                                draftTabs = mutable
                                settingsStore.setBottomNavTabs(mutable)
                            },
                            modifier = Modifier.size(34.dp),
                        ) {
                            Icon(Icons.Outlined.ArrowUpward, contentDescription = stringResource(R.string.settings_nav_move_up), modifier = Modifier.size(18.dp))
                        }
                        IconButton(
                            enabled = index < draftTabs.lastIndex,
                            onClick = {
                                val mutable = draftTabs.toMutableList()
                                val item = mutable.removeAt(index)
                                mutable.add(index + 1, item)
                                draftTabs = mutable
                                settingsStore.setBottomNavTabs(mutable)
                            },
                            modifier = Modifier.size(34.dp),
                        ) {
                            Icon(Icons.Outlined.ArrowDownward, contentDescription = stringResource(R.string.settings_nav_move_down), modifier = Modifier.size(18.dp))
                        }
                        if (draftTabs.size > 1) {
                            IconButton(
                                onClick = {
                                    val mutable = draftTabs.toMutableList()
                                    mutable.removeAt(index)
                                    draftTabs = mutable
                                    settingsStore.setBottomNavTabs(mutable)
                                },
                                modifier = Modifier.size(34.dp),
                            ) {
                                Icon(
                                    Icons.Outlined.RemoveCircleOutline,
                                    contentDescription = stringResource(R.string.settings_nav_remove),
                                    tint = MaterialTheme.colorScheme.error,
                                    modifier = Modifier.size(18.dp),
                                )
                            }
                        }
                    }
                }
            }

            if (hasMoreTab) {
                item {
                    LanStashCard(
                        modifier = Modifier.fillMaxWidth(),
                        contentPadding = PaddingValues(horizontal = 14.dp, vertical = 12.dp),
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(10.dp),
                        ) {
                            Icon(Icons.Outlined.GridView, contentDescription = null, tint = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.size(20.dp))
                            Text(
                                text = stringResource(R.string.nav_more_tab),
                                style = MaterialTheme.typography.titleSmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                modifier = Modifier.weight(1f),
                            )
                            LanStashPillBadge(label = stringResource(R.string.settings_nav_auto_more))
                            Icon(Icons.Outlined.Lock, contentDescription = null, tint = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.size(16.dp))
                        }
                    }
                }
            }

            item {
                LanStashCard(
                    modifier = Modifier.fillMaxWidth(),
                    contentPadding = PaddingValues(horizontal = 14.dp, vertical = 12.dp),
                ) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(10.dp),
                    ) {
                        Icon(Icons.Outlined.Settings, contentDescription = null, tint = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.size(20.dp))
                        Text(
                            text = stringResource(R.string.nav_settings),
                            style = MaterialTheme.typography.titleSmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                            modifier = Modifier.weight(1f),
                        )
                        LanStashPillBadge(label = stringResource(R.string.settings_nav_fixed_last))
                        Icon(Icons.Outlined.Lock, contentDescription = null, tint = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.size(16.dp))
                    }
                }
            }

            if (availableToAdd.isNotEmpty()) {
                item {
                    HorizontalDivider(
                        color = LanStashTheme.palette.separator.copy(alpha = 0.6f),
                        modifier = Modifier.padding(vertical = 6.dp),
                    )
                    Text(
                        text = stringResource(R.string.settings_nav_available_header),
                        style = MaterialTheme.typography.labelLarge,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                        modifier = Modifier.padding(start = 4.dp),
                    )
                }
                items(availableToAdd.size) { idx ->
                    val section = availableToAdd[idx]
                    LanStashCard(
                        modifier = Modifier.fillMaxWidth(),
                        contentPadding = PaddingValues(horizontal = 14.dp, vertical = 12.dp),
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(10.dp),
                        ) {
                            Icon(moduleIcon(section), contentDescription = null, tint = LanStashTheme.palette.accent, modifier = Modifier.size(20.dp))
                            Column(modifier = Modifier.weight(1f)) {
                                Text(text = moduleTitle(section), style = MaterialTheme.typography.titleSmall)
                                Text(
                                    text = moduleDescription(section),
                                    style = MaterialTheme.typography.bodySmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                            }
                            TextButton(
                                onClick = {
                                    val updated = if (draftTabs.size < maxSlots) {
                                        draftTabs + section
                                    } else {
                                        draftTabs.dropLast(1) + section
                                    }
                                    draftTabs = updated
                                    settingsStore.setBottomNavTabs(updated)
                                },
                            ) {
                                Icon(Icons.Outlined.Add, contentDescription = null, modifier = Modifier.size(16.dp))
                                Spacer(modifier = Modifier.size(4.dp))
                                Text(
                                    stringResource(
                                        if (draftTabs.size < maxSlots) R.string.settings_nav_add else R.string.settings_nav_replace_last,
                                    ),
                                )
                            }
                        }
                    }
                }
            }
        }
    }
}
