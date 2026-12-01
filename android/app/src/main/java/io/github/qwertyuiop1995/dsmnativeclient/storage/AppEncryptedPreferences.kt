package io.github.qwertyuiop1995.dsmnativeclient.storage

import android.content.Context
import android.content.SharedPreferences
import androidx.security.crypto.EncryptedSharedPreferences
import androidx.security.crypto.MasterKey
import java.util.concurrent.ConcurrentHashMap

/**
 * 进程级共享的加密 SharedPreferences 缓存池。
 * 复用同一 MasterKey 与同文件名的 SharedPreferences 实例，避免冷启动与多模块并发重复触发 Keystore 初始化。
 */
internal object AppEncryptedPreferences {
    private val lock = Any()
    @Volatile
    private var cachedMasterKey: MasterKey? = null
    private val cache = ConcurrentHashMap<String, SharedPreferences>()

    fun get(context: Context, name: String): SharedPreferences {
        cache[name]?.let { return it }
        val app = context.applicationContext
        return synchronized(lock) {
            cache.getOrPut(name) {
                val masterKey = cachedMasterKey ?: MasterKey.Builder(app)
                    .setKeyScheme(MasterKey.KeyScheme.AES256_GCM)
                    .build()
                    .also { cachedMasterKey = it }
                EncryptedSharedPreferences.create(
                    app,
                    name,
                    masterKey,
                    EncryptedSharedPreferences.PrefKeyEncryptionScheme.AES256_SIV,
                    EncryptedSharedPreferences.PrefValueEncryptionScheme.AES256_GCM,
                )
            }
        }
    }
}
