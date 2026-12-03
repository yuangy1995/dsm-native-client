package io.github.qwertyuiop1995.dsmnativeclient.core.tasks

import android.app.NotificationManager
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.os.Build
import android.os.IBinder
import androidx.core.content.ContextCompat
import io.github.qwertyuiop1995.dsmnativeclient.R
import io.github.qwertyuiop1995.dsmnativeclient.core.notifications.AppNotificationCenter
import io.github.qwertyuiop1995.dsmnativeclient.feature.files.ui.formatByteSize
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicLong

/**
 * 传输前台保活服务：有活跃上传/下载任务时展示实时进度与速度常驻通知，
 * 降低系统后台回收概率；若进程仍被强杀，重连后由 TransferCoordinator 自动恢复断点续传。
 */
class WorkspaceTransferService : Service() {
    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == ACTION_STOP) {
            isRunning.set(false)
            stopForeground(STOP_FOREGROUND_REMOVE)
            stopSelf()
            return START_NOT_STICKY
        }
        AppNotificationCenter.ensureChannels(this)
        val title = intent?.getStringExtra(EXTRA_TITLE) ?: getString(R.string.app_name)
        val body = intent?.getStringExtra(EXTRA_BODY) ?: getString(R.string.tasks_foreground_running)
        val progress = intent?.getIntExtra(EXTRA_PROGRESS, -1) ?: -1
        val notification = AppNotificationCenter.buildTransferProgressNotification(this, title, body, progress)
        runCatching {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                startForeground(NOTIFICATION_ID, notification, ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC)
            } else {
                startForeground(NOTIFICATION_ID, notification)
            }
            isRunning.set(true)
        }.onFailure {
            isRunning.set(false)
            stopSelf()
        }
        return START_NOT_STICKY
    }

    override fun onTimeout(startId: Int, fgsType: Int) {
        onServiceTimeoutCallback?.invoke()
        isRunning.set(false)
        stopForeground(STOP_FOREGROUND_REMOVE)
        stopSelf()
    }

    override fun onDestroy() {
        isRunning.set(false)
        super.onDestroy()
    }

    override fun onBind(intent: Intent?): IBinder? = null

    companion object {
        const val CHANNEL_ID = AppNotificationCenter.CHANNEL_TRANSFER_PROGRESS
        const val NOTIFICATION_ID = 4101
        private const val ACTION_STOP = "lanstash.transfer.STOP"
        private const val EXTRA_TITLE = "extra_title"
        private const val EXTRA_BODY = "extra_body"
        private const val EXTRA_PROGRESS = "extra_progress"

        private val isRunning = AtomicBoolean(false)
        private val lastUpdateMillis = AtomicLong(0L)

        @Volatile
        internal var onServiceTimeoutCallback: (() -> Unit)? = null

        fun sync(context: Context, activeTasks: List<WorkspaceTask>) {
            val appContext = context.applicationContext
            if (activeTasks.isEmpty()) {
                if (isRunning.getAndSet(false)) {
                    runCatching {
                        appContext.startService(
                            Intent(appContext, WorkspaceTransferService::class.java).setAction(ACTION_STOP),
                        )
                    }
                }
                runCatching {
                    appContext.getSystemService(NotificationManager::class.java)?.cancel(NOTIFICATION_ID)
                }
                return
            }
            val now = System.currentTimeMillis()
            val alreadyRunning = isRunning.get()
            if (alreadyRunning && now - lastUpdateMillis.get() < 750L) return
            lastUpdateMillis.set(now)

            val totalSpeed = activeTasks.sumOf { it.speedBytesPerSec }
            val current = activeTasks.firstOrNull { it.isRunning } ?: activeTasks.first()
            val pct = current.progress?.let { (it * 100f).toInt().coerceIn(0, 100) } ?: -1
            val title = appContext.getString(R.string.tasks_notification_title, activeTasks.size)
            val speedText = if (totalSpeed > 0L) " · ${formatByteSize(totalSpeed)}/s" else ""
            val pctText = if (pct >= 0) " · $pct%" else ""
            val body = "${current.title}$pctText$speedText"

            if (alreadyRunning) {
                // 服务已在运行时直接刷新通知进度条，避免高频重入 startService 丢帧。
                if (AppNotificationCenter.areNotificationsPermitted(appContext)) {
                    runCatching {
                        val notification = AppNotificationCenter.buildTransferProgressNotification(
                            appContext,
                            title,
                            body,
                            pct,
                        )
                        appContext.getSystemService(NotificationManager::class.java)
                            ?.notify(NOTIFICATION_ID, notification)
                    }
                }
                return
            }

            val intent = Intent(appContext, WorkspaceTransferService::class.java)
                .putExtra(EXTRA_TITLE, title)
                .putExtra(EXTRA_BODY, body)
                .putExtra(EXTRA_PROGRESS, pct)

            runCatching {
                ContextCompat.startForegroundService(appContext, intent)
            }
        }
    }
}
