package com.ryzhukai.localpersonalai.core

import android.content.Context
import com.ryzhukai.localpersonalai.ai.AiProvider
import com.ryzhukai.localpersonalai.ai.ProviderManager
import com.ryzhukai.localpersonalai.ai.ProviderRegistry
import com.ryzhukai.localpersonalai.ai.RuleBasedAiProvider
import com.ryzhukai.localpersonalai.audit.AuditLog
import com.ryzhukai.localpersonalai.memory.MemoryManager
import com.ryzhukai.localpersonalai.security.PermissionManager
import com.ryzhukai.localpersonalai.tools.ToolExecutor
import com.ryzhukai.localpersonalai.tools.ToolRegistry
import com.ryzhukai.localpersonalai.tools.android.AndroidToolSet

class AssistantRuntime(
    val memory: MemoryStore,
    val aiProvider: AiProvider = RuleBasedAiProvider(),
    val registry: ToolRegistry = ToolRegistry(),
    val permissions: PermissionManager = PermissionManager(),
    val audit: AuditLog = AuditLog()
) {
    val memoryManager = MemoryManager(memory)
    val providerRegistry = ProviderRegistry()
    val providerManager = ProviderManager(providerRegistry, aiProvider)

    lateinit var executor: ToolExecutor
        private set

    fun registerProvider(id: String, provider: AiProvider) {
        providerRegistry.register(id, provider)
    }

    fun selectProvider(id: String) {
        providerManager.setActive(id)
    }

    fun currentProvider(): AiProvider = providerManager.activeProvider()

    fun initializeAndroidTools(context: Context) {
        AndroidToolSet(context).registerAll(registry)
        executor = ToolExecutor(registry, permissions, audit)
    }

    fun tools() = registry.all()

    fun orchestrator(): AssistantOrchestrator =
        AssistantOrchestrator(::currentProvider, this)
}
