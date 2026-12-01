package com.ryzhukai.localpersonalai.ui

import android.content.Context
import com.ryzhukai.localpersonalai.ai.ProviderFactory
import com.ryzhukai.localpersonalai.ai.RuleBasedAiProvider
import com.ryzhukai.localpersonalai.config.ProviderConfig
import com.ryzhukai.localpersonalai.config.SecureConfigStore
import com.ryzhukai.localpersonalai.core.AssistantRuntime
import com.ryzhukai.localpersonalai.memory.SqliteMemoryStore
import com.ryzhukai.localpersonalai.security.PermissionDecision
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

class AssistantController {
    private lateinit var runtime: AssistantRuntime
    private lateinit var orchestrator: com.ryzhukai.localpersonalai.core.AssistantOrchestrator
    private lateinit var secureConfig: SecureConfigStore
    private val messages = mutableListOf<String>()

    fun initialize(context: Context) {
        val appContext = context.applicationContext
        secureConfig = SecureConfigStore(appContext)
        runtime = AssistantRuntime(SqliteMemoryStore(appContext), RuleBasedAiProvider())
        runtime.initializeAndroidTools(appContext)
        registerConfiguredProviders()
        orchestrator = runtime.orchestrator()
    }

    private fun registerConfiguredProviders() {
        val localEndpoint = secureConfig.getProviderEndpoint("local")
        val localModel = secureConfig.getProviderModel("local")
        if (localEndpoint.isNotBlank() && localModel.isNotBlank()) {
            runtime.registerProvider(
                "local",
                ProviderFactory.openAiCompatible(
                    ProviderConfig("local", localEndpoint, localModel, true, 10),
                    secureConfig.getProviderApiKey("local")
                )
            )
        }
        if (secureConfig.isProviderEnabled("local") && localEndpoint.isNotBlank()) {
            runtime.selectProvider("local")
        }
    }

    suspend fun send(text: String): String {
        if (text.isBlank()) return ""
        return withContext(Dispatchers.IO) {
            runtime.memoryManager.remember("USER_MESSAGE", text)
            messages += "Tu: $text"
            val response = orchestrator.respond(text).response
            runtime.memoryManager.remember("ASSISTANT_RESPONSE", response)
            messages += "AI: $response"
            response
        }
    }

    fun configureLocalProvider(endpoint: String, model: String, apiKey: String, enabled: Boolean) {
        secureConfig.setProviderEndpoint("local", endpoint.trim())
        secureConfig.setProviderModel("local", model.trim())
        secureConfig.setProviderApiKey("local", apiKey)
        secureConfig.setProviderEnabled("local", enabled)
        if (enabled && endpoint.isNotBlank() && model.isNotBlank()) {
            runtime.registerProvider(
                "local",
                ProviderFactory.openAiCompatible(
                    ProviderConfig("local", endpoint.trim(), model.trim(), true, 10),
                    apiKey
                )
            )
            runtime.selectProvider("local")
        }
    }

    fun activeProviderId(): String? = runtime.providerManager.activeId()

    fun recall(query: String) = runtime.memoryManager.recall(query)

    fun setPermission(toolId: String, decision: PermissionDecision) =
        runtime.permissions.set(toolId, decision)

    fun permission(toolId: String): PermissionDecision =
        runtime.permissions.get(toolId)

    fun messages(): List<String> = messages.toList()

    fun tools(): List<String> = runtime.tools().map { it.id }
}
