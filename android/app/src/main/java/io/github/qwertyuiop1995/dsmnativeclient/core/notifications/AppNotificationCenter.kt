package io.github.qwertyuiop1995.dsmnativeclient.core.notifications

import android.Manifest
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import androidx.core.content.ContextCompat
import io.github.qwertyuiop1995.dsmnativeclient.MainActivity
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTask
import io.github.qwertyuiop1995.dsmnativeclient.core.tasks.WorkspaceTaskStatus

/**
 * 应用统一系统状态栏通知管理中心：
 * - 管理传输实时进度、传输结果提醒、聊天新消息通知三个独立系统通道；
 * - 每次发通知前严格检查系统通知开关与 Android 13+ 运行时通知权限，未授权时安全静默跳过；
 * - 点击通知携带直达目标参数（打开任务中心或切换到对应 NAS 的消息页）。
 */
object AppNotificationCenter {
    const val CHANNEL_TRANSFER_PROGRESS = "lanstash_transfers"
    const val CHANNEL_TRANSFER_RESULT = "lanstash_transfer_results"
    const val CHANNEL_CHAT_MESSAGES = "lanstash_chat_messages"

    const val EXTRA_OPEN_DESTINATION = "lanstash.extra.open_destination"
    const val EXTRA_PROFILE_ID = "lanstash.extra.profile_id"
    const val DEST_TASKS = "tasks"
    const val DEST_CHAT = "chat"

    private const val TRANSFER_RESULT_NOTIFICATION_BASE = 4200
    private const val CHAT_NOTIFICATION_BASE = 4300

    fun areNotificationsPermitted(context: Context): Boolean {
        val appContext = context.applicationContext
        if (!NotificationManagerCompat.from(appContext).areNotificationsEnabled()) {
            return false
        }
        return if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            ContextCompat.checkSelfPermission(
                appContext,
                Manifest.permission.POST_NOTIFICATIONS,
            ) == PackageManager.PERMISSION_GRANTED
        } else {
            true
        }
    }

    fun ensureChannels(context: Context) {
        val appContext = context.applicationContext
        val manager = appContext.getSystemService(NotificationManager::class.java) ?: return
        manager.createNotificationChannel(
            NotificationChannel(
                CHANNEL_TRANSFER_PROGRESS,
                appContext.getString(R.string.notification_channel_transfer_progress),
                NotificationManager.IMPORTANCE_LOW,
            ).apply {
                description = appContext.getString(R.string.notification_channel_transfer_progress_desc)
                setShowBadge(false)
            },
        )
        manager.createNotificationChannel(
            NotificationChannel(
                CHANNEL_TRANSFER_RESULT,
                appContext.getString(R.string.notification_channel_transfer_result),
                NotificationManager.IMPORTANCE_DEFAULT,
            ).apply {
                description = appContext.getString(R.string.notification_channel_transfer_result_desc)
            },
        )
        manager.createNotificationChannel(
            NotificationChannel(
                CHANNEL_CHAT_MESSAGES,
                appContext.getString(R.string.notification_channel_chat),
                NotificationManager.IMPORTANCE_HIGH,
            ).apply {
                description = appContext.getString(R.string.notification_channel_chat_desc)
                setShowBadge(true)
            },
        )
    }

    fun buildTransferProgressNotification(
        context: Context,
        title: String,
        body: String,
        progress: Int,
    ): Notification {
        ensureChannels(context)
        return NotificationCompat.Builder(context, CHANNEL_TRANSFER_PROGRESS)
            .setSmallIcon(R.drawable.ic_stat_lanstash)
            .setContentTitle(title)
            .setContentText(body)
            .setOngoing(true)
            .setOnlyAlertOnce(true)
            .setSilent(true)
            .setCategory(NotificationCompat.CATEGORY_PROGRESS)
            .setContentIntent(createLaunchIntent(context, requestCode = 101, destination = DEST_TASKS))
            .apply {
                if (progress in 0..100) {
                    setProgress(100, progress, false)
                } else {
                    setProgress(0, 0, true)
                }
            }
            .build()
    }

    fun notifyTransferFinished(context: Context, task: WorkspaceTask) {
        val appContext = context.applicationContext
        if (!areNotificationsPermitted(appContext)) return
        ensureChannels(appContext)
        val title = when (task.status) {
            WorkspaceTaskStatus.COMPLETED -> appContext.getString(R.string.notification_transfer_completed_title)
            WorkspaceTaskStatus.FAILED, WorkspaceTaskStatus.UNVERIFIED ->
                appContext.getString(R.string.notification_transfer_failed_title)
            else -> return
        }
        val body = if (task.status == WorkspaceTaskStatus.COMPLETED) {
            appContext.getString(R.string.notification_transfer_completed_body, task.title)
        } else {
            val detail = task.errorMessage?.takeIf { it.isNotBlank() }
                ?: appContext.getString(R.string.tasks_error_transfer_interrupted)
            "${task.title} · $detail"
        }
        val notificationId = TRANSFER_RESULT_NOTIFICATION_BASE + (task.id.hashCode() and 0xFF)
        val notification = NotificationCompat.Builder(appContext, CHANNEL_TRANSFER_RESULT)
            .setSmallIcon(R.drawable.ic_stat_lanstash)
            .setContentTitle(title)
            .setContentText(body)
            .setStyle(NotificationCompat.BigTextStyle().bigText(body))
            .setAutoCancel(true)
            .setContentIntent(createLaunchIntent(appContext, requestCode = notificationId, destination = DEST_TASKS, profileId = task.profileId))
            .build()
        runCatching {
            appContext.getSystemService(NotificationManager::class.java)?.notify(notificationId, notification)
        }
    }

    fun notifyNewChatMessage(
        context: Context,
        profileId: String,
        profileName: String,
        channelId: String,
        channelName: String,
        unreadDelta: Int,
        summary: String,
    ) {
        val appContext = context.applicationContext
        if (!areNotificationsPermitted(appContext)) return
        ensureChannels(appContext)
        val title = channelName.ifBlank { profileName }
        val body = summary.trim().takeIf { it.isNotBlank() }
            ?: appContext.getString(R.string.notification_chat_new_messages_body, unreadDelta.coerceAtLeast(1))
        val keyHash = "$profileId:$channelId".hashCode() and 0x3FF
        val notificationId = CHAT_NOTIFICATION_BASE + keyHash
        val notification = NotificationCompat.Builder(appContext, CHANNEL_CHAT_MESSAGES)
            .setSmallIcon(R.drawable.ic_stat_lanstash)
            .setContentTitle(title)
            .setContentText(body)
            .setSubText(profileName)
            .setStyle(NotificationCompat.BigTextStyle().bigText(body))
            .setCategory(NotificationCompat.CATEGORY_MESSAGE)
            .setPriority(NotificationCompat.PRIORITY_HIGH)
            .setAutoCancel(true)
            .setContentIntent(
                createLaunchIntent(
                    context = appContext,
                    requestCode = notificationId,
                    destination = DEST_CHAT,
                    profileId = profileId,
                ),
            )
            .build()
        runCatching {
            appContext.getSystemService(NotificationManager::class.java)?.notify(notificationId, notification)
        }
    }

    private fun createLaunchIntent(
        context: Context,
        requestCode: Int,
        destination: String,
        profileId: String? = null,
    ): PendingIntent {
        val intent = Intent(context, MainActivity::class.java).apply {
            flags = Intent.FLAG_ACTIVITY_SINGLE_TOP or Intent.FLAG_ACTIVITY_CLEAR_TOP
            putExtra(EXTRA_OPEN_DESTINATION, destination)
            if (!profileId.isNullOrBlank()) {
                putExtra(EXTRA_PROFILE_ID, profileId)
            }
        }
        return PendingIntent.getActivity(
            context,
            requestCode,
            intent,
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )
    }
}
