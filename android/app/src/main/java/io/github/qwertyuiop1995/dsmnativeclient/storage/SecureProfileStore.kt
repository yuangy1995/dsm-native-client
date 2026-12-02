package io.github.qwertyuiop1995.dsmnativeclient.storage

import android.content.Context
import android.content.SharedPreferences
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmErrorKind
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmFailure
import io.github.qwertyuiop1995.dsmnativeclient.domain.DsmSession
import io.github.qwertyuiop1995.dsmnativeclient.domain.NasProfile
import java.nio.charset.StandardCharsets
import java.util.Base64
import kotlinx.serialization.builtins.ListSerializer
import kotlinx.serialization.decodeFromString
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

/**
 * 保存 NAS 配置，以及受 Android Keystore 保护的会话和用户主动选择保存的密码。
 */
class SecureProfileStore internal constructor(
    private val preferences: SharedPreferences,
    private val json: Json = Json { ignoreUnknownKeys = true },
) {
    constructor(context: Context, json: Json = Json { ignoreUnknownKeys = true }) : this(
        AppEncryptedPreferences.get(context, "lanstash_secure_profiles"),
        json,
    )

    fun profiles(): List<NasProfile> {
        val value = preferences.getString(KEY_PROFILES, null) ?: return emptyList()
        return runCatching {
            json.decodeFromString(ListSerializer(NasProfile.serializer()), value)
        }.getOrDefault(emptyList())
    }

    fun saveProfile(profile: NasProfile) = synchronized(workspaceStoreLock) {
        val profiles = profiles().filterNot { it.id == profile.id } + profile
        val editor = preferences.edit()
            .putString(KEY_PROFILES, json.encodeToString(ListSerializer(NasProfile.serializer()), profiles))
        identityRecord(profile.id)?.takeIf { !it.hasIdentity(profile) }?.let {
            editor.putString(identityKey(profile.id), json.encodeToString(it.invalidated()))
                .remove(sessionKey(profile.id))
                .remove(passwordKey(profile.id))
                .putBoolean(autoLoginKey(profile.id), false)
        }
        editor.apply()
        notifyWorkspaceIdentityChanged()
    }

    internal fun renameProfile(expected: NasProfile, name: String): Boolean = synchronized(workspaceStoreLock) {
        val current = profiles()
        val profile = current.firstOrNull { it.id == expected.id } ?: return@synchronized false
        if (name.isBlank() || profile.workspaceIdentityFingerprint() != expected.workspaceIdentityFingerprint()) {
            return@synchronized false
        }
        val saved = preferences.edit().putString(
            KEY_PROFILES,
            json.encodeToString(
                ListSerializer(NasProfile.serializer()),
                current.map { if (it.id == profile.id) it.copy(name = name.trim()) else it },
            ),
        ).commit()
        if (saved) notifyWorkspaceIdentityChanged()
        saved
    }

    @Synchronized
    fun removeProfile(profileId: String) = synchronized(workspaceStoreLock) {
        val profiles = profiles().filterNot { it.id == profileId }
        val editor = preferences.edit()
            .putString(KEY_PROFILES, json.encodeToString(ListSerializer(NasProfile.serializer()), profiles))
            .remove(sessionKey(profileId))
            .remove(passwordKey(profileId))
            .remove(autoLoginKey(profileId))
        identityRecord(profileId)?.let {
            editor.putString(
                identityKey(profileId),
                json.encodeToString(it.invalidated().copy(identityFingerprint = "")),
            )
        }
        editor.apply()
        if (lastProfileId() == profileId) {
            preferences.edit().remove(KEY_LAST_PROFILE_ID).apply()
        }
        notifyWorkspaceIdentityChanged()
    }

    fun session(profileId: String): DsmSession? =
        preferences.getString(sessionKey(profileId), null)?.let {
            runCatching { json.decodeFromString<DsmSession>(it) }.getOrNull()
        }

    fun saveSession(session: DsmSession) = synchronized(workspaceStoreLock) {
        val editor = preferences.edit()
            .putString(sessionKey(session.profileId), json.encodeToString(session))
        identityRecord(session.profileId)?.let {
            editor.putString(identityKey(session.profileId), json.encodeToString(it.invalidated()))
        }
        editor.apply()
        notifyWorkspaceIdentityChanged()
    }

    fun clearSession(profileId: String) = synchronized(workspaceStoreLock) {
        val editor = preferences.edit().remove(sessionKey(profileId))
        identityRecord(profileId)?.let {
            editor.putString(identityKey(profileId), json.encodeToString(it.invalidated()))
        }
        editor.apply()
        notifyWorkspaceIdentityChanged()
    }

    internal fun connectionAttempt(profileId: String): WorkspaceConnectionAttempt = synchronized(workspaceStoreLock) {
        WorkspaceConnectionAttempt(
            profileId,
            profiles().firstOrNull { it.id == profileId }?.workspaceIdentityFingerprint(),
            identityRecord(profileId),
        )
    }

    /** 认证与权限读取成功后一次保存；失败/取消的旧登录不能覆盖新账号或退出状态。 */
    internal fun commitConnection(
        attempt: WorkspaceConnectionAttempt,
        profile: NasProfile,
        session: DsmSession,
        password: String?,
        autoLogin: Boolean,
        persistSession: Boolean = password != null,
        makeLastProfile: Boolean = true,
    ): WorkspaceOwner = synchronized(workspaceStoreLock) {
        val currentProfiles = profiles()
        val previousProfile = currentProfiles.firstOrNull { it.id == attempt.profileId }
        val previous = identityRecord(attempt.profileId)
        if (profile.id != attempt.profileId || !attempt.stillMatches(previousProfile, previous)) {
            throw workspaceChangedFailure()
        }
        val next = nextWorkspaceIdentity(previous, profile, session)
        val editor = preferences.edit()
            .putString(
                KEY_PROFILES,
                json.encodeToString(
                    ListSerializer(NasProfile.serializer()),
                    currentProfiles.filterNot { it.id == profile.id } + profile,
                ),
            )
            .putString(identityKey(profile.id), json.encodeToString(next))
            .putBoolean(autoLoginKey(profile.id), password != null && autoLogin)
        if (makeLastProfile) editor.putString(KEY_LAST_PROFILE_ID, profile.id)
        if (password != null) {
            editor.putString(passwordKey(profile.id), password)
        } else {
            editor.remove(passwordKey(profile.id))
        }
        if (persistSession) editor.putString(sessionKey(profile.id), json.encodeToString(session))
        else editor.remove(sessionKey(profile.id))
        if (!editor.commit()) throw workspaceStorageFailure()
        notifyWorkspaceIdentityChanged()
        next.owner
    }

    internal fun clearSessionIfCurrent(profileId: String, expected: DsmSession): Boolean = synchronized(workspaceStoreLock) {
        if (session(profileId) != expected) return@synchronized false
        clearSession(profileId)
        true
    }

    internal fun signOut(owner: WorkspaceOwner): Boolean = synchronized(workspaceStoreLock) {
        if (identityRecord(owner.profileId)?.owner != owner) return@synchronized false
        clearSession(owner.profileId)
        preferences.edit().putBoolean(autoLoginKey(owner.profileId), false).apply()
        true
    }

    internal fun requireCurrentOwner(owner: WorkspaceOwner) = synchronized(workspaceStoreLock) {
        val profile = profiles().firstOrNull { it.id == owner.profileId } ?: throw workspaceChangedFailure()
        val current = identityRecord(owner.profileId)
        if (current?.owner != owner || !current.matches(profile)) throw workspaceChangedFailure()
    }

    internal fun currentOwner(profileId: String): WorkspaceOwner? = synchronized(workspaceStoreLock) {
        val profile = profiles().firstOrNull { it.id == profileId } ?: return@synchronized null
        identityRecord(profileId)?.takeIf { it.matches(profile) }?.owner
    }

    /** 本机历史在退出后仍可见；账号或目标已修改则不能展示旧身份的业务资料。 */
    internal fun profileForOwner(owner: WorkspaceOwner): NasProfile? = synchronized(workspaceStoreLock) {
        val profile = profiles().firstOrNull { it.id == owner.profileId } ?: return@synchronized null
        identityRecord(profile.id)?.takeIf { it.hasIdentity(profile) && it.owner.hasSameIdentity(owner) }?.let { profile }
    }

    internal fun lease(owner: WorkspaceOwner): WorkspaceOwnerLease =
        WorkspaceOwnerLease({ requireCurrentOwner(owner) }).also { it.requireCurrent() }

    /** 只供原任务恢复使用；允许同一身份重新登录，不允许换账号后认领原任务。 */
    internal fun savedConnectionForRecord(kind: WorkspaceRecordKind, id: String): SavedWorkspaceConnection =
        synchronized(workspaceStoreLock) {
            val expected = recordOwner(kind, id) ?: throw workspaceChangedFailure()
            val profile = profiles().firstOrNull { it.id == expected.profileId } ?: throw workspaceChangedFailure()
            val session = session(profile.id) ?: throw DsmFailure(
                null,
                "No saved session is available",
                "Sign in to the original connection again.",
                true,
                DsmErrorKind.NO_SAVED_SESSION,
            )
            val current = identityRecord(profile.id)
            if (current == null || !current.matches(profile, session) ||
                !current.owner.hasSameIdentity(expected)
            ) {
                throw workspaceChangedFailure()
            }
            SavedWorkspaceConnection(profile, session, current.owner)
        }

    /** 必须在任务事实保存及提交前写入；既有归属不可被新的账号覆写。 */
    internal fun bindRecord(kind: WorkspaceRecordKind, id: String, owner: WorkspaceOwner) = synchronized(workspaceStoreLock) {
        requireCurrentOwner(owner)
        recordOwner(kind, id)?.let { existing ->
            if (!existing.hasSameIdentity(owner)) throw workspaceChangedFailure()
            return@synchronized
        }
        if (!preferences.edit().putString(
                recordOwnerKey(kind, id),
                json.encodeToString(WorkspaceRecordOwner(owner = owner)),
            ).commit()
        ) {
            throw workspaceStorageFailure()
        }
    }

    internal fun requireRecordOwner(kind: WorkspaceRecordKind, id: String, owner: WorkspaceOwner) =
        synchronized(workspaceStoreLock) {
            requireCurrentOwner(owner)
            if (recordOwner(kind, id)?.hasSameIdentity(owner) != true) throw workspaceChangedFailure()
        }

    internal fun recordOwner(kind: WorkspaceRecordKind, id: String): WorkspaceOwner? = synchronized(workspaceStoreLock) {
        preferences.getString(recordOwnerKey(kind, id), null)?.let { value ->
            runCatching { json.decodeFromString<WorkspaceRecordOwner>(value) }.getOrNull()
                ?.takeIf { it.schemaVersion == 1 }?.owner ?: throw workspaceStorageFailure()
        }
    }

    fun password(profileId: String): String? =
        preferences.getString(passwordKey(profileId), null)

    fun savePassword(profileId: String, password: String) {
        preferences.edit().putString(passwordKey(profileId), password).apply()
    }

    fun clearPassword(profileId: String) {
        preferences.edit()
            .remove(passwordKey(profileId))
            .putBoolean(autoLoginKey(profileId), false)
            .apply()
    }

    fun isAutoLoginEnabled(profileId: String): Boolean =
        preferences.getBoolean(autoLoginKey(profileId), false)

    fun setAutoLoginEnabled(profileId: String, enabled: Boolean) {
        preferences.edit().putBoolean(autoLoginKey(profileId), enabled).apply()
    }

    fun lastProfileId(): String? = preferences.getString(KEY_LAST_PROFILE_ID, null)

    fun setLastProfileId(profileId: String?) {
        preferences.edit().apply {
            if (profileId == null) remove(KEY_LAST_PROFILE_ID)
            else putString(KEY_LAST_PROFILE_ID, profileId)
        }.apply()
    }

    @Synchronized
    fun clearAll() = synchronized(workspaceStoreLock) {
        preferences.edit().clear().apply()
        notifyWorkspaceIdentityChanged()
    }

    private fun identityRecord(profileId: String): WorkspaceIdentityRecord? =
        preferences.getString(identityKey(profileId), null)?.let { value ->
            runCatching { json.decodeFromString<WorkspaceIdentityRecord>(value) }.getOrNull()
                ?.takeIf { it.schemaVersion == 1 && it.owner.profileId == profileId }
                ?: throw workspaceStorageFailure()
        }

    private fun identityKey(profileId: String) = "workspace_identity_v1_${encodeProfileId(profileId)}"
    private fun recordOwnerKey(kind: WorkspaceRecordKind, id: String) =
        "workspace_record_v1_${kind.name}_${encodeProfileId(id)}"
    private fun sessionKey(profileId: String) = "session_$profileId"
    private fun passwordKey(profileId: String) = "password_$profileId"
    private fun autoLoginKey(profileId: String) = "auto_login_$profileId"

    private fun encodeProfileId(profileId: String): String = Base64.getUrlEncoder()
        .withoutPadding()
        .encodeToString(profileId.toByteArray(StandardCharsets.UTF_8))

    private companion object {
        const val KEY_PROFILES = "profiles"
        const val KEY_LAST_PROFILE_ID = "last_profile_id"
    }
}
