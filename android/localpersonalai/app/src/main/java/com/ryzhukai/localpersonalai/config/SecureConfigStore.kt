package com.ryzhukai.localpersonalai.config

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import java.nio.charset.StandardCharsets
import java.security.KeyStore
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

class SecureConfigStore(context: Context) {
    private val prefs = context.getSharedPreferences("localpersonalai_config", Context.MODE_PRIVATE)
    private val alias = "LocalPersonalAIConfigKey"

    init {
        ensureKey()
    }

    fun setProviderEndpoint(providerId: String, endpoint: String) {
        prefs.edit().putString("provider.$providerId.endpoint", endpoint).apply()
    }

    fun getProviderEndpoint(providerId: String): String =
        prefs.getString("provider.$providerId.endpoint", "") ?: ""

    fun setProviderApiKey(providerId: String, apiKey: String) {
        prefs.edit().putString("provider.$providerId.apiKey", encrypt(apiKey)).apply()
    }

    fun getProviderApiKey(providerId: String): String =
        prefs.getString("provider.$providerId.apiKey", null)?.let(::decrypt).orEmpty()

    fun setProviderModel(providerId: String, model: String) {
        prefs.edit().putString("provider.$providerId.model", model).apply()
    }

    fun getProviderModel(providerId: String): String =
        prefs.getString("provider.$providerId.model", "") ?: ""

    fun setProviderEnabled(providerId: String, enabled: Boolean) {
        prefs.edit().putBoolean("provider.$providerId.enabled", enabled).apply()
    }

    fun isProviderEnabled(providerId: String): Boolean =
        prefs.getBoolean("provider.$providerId.enabled", false)

    private fun ensureKey() {
        val keyStore = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        if (!keyStore.containsAlias(alias)) {
            KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore").apply {
                init(
                    KeyGenParameterSpec.Builder(
                        alias,
                        KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT
                    )
                        .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                        .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
                        .setKeySize(256)
                        .build()
                )
                generateKey()
            }
        }
    }

    private fun key(): SecretKey {
        val keyStore = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        return (keyStore.getKey(alias, null) as? SecretKey)
            ?: throw IllegalStateException("Chiave di configurazione non disponibile")
    }

    private fun encrypt(value: String): String {
        val cipher = Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(Cipher.ENCRYPT_MODE, key())
        val encrypted = cipher.doFinal(value.toByteArray(StandardCharsets.UTF_8))
        return Base64.encodeToString(cipher.iv, Base64.NO_WRAP) + ":" +
            Base64.encodeToString(encrypted, Base64.NO_WRAP)
    }

    private fun decrypt(value: String): String {
        val parts = value.split(":", limit = 2)
        if (parts.size != 2) return ""
        val cipher = Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(
            Cipher.DECRYPT_MODE,
            key(),
            GCMParameterSpec(128, Base64.decode(parts[0], Base64.NO_WRAP))
        )
        return String(
            cipher.doFinal(Base64.decode(parts[1], Base64.NO_WRAP)),
            StandardCharsets.UTF_8
        )
    }
}
