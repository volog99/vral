package com.ryzhukai.localpersonalai.ai

import com.ryzhukai.localpersonalai.config.ProviderConfig

class ProviderManager(
    private val registry: ProviderRegistry,
    private val fallback: AiProvider = RuleBasedAiProvider()
) {
    private var activeId: String? = null

    fun setActive(id: String) {
        registry.require(id)
        activeId = id
    }

    fun activeId(): String? = activeId

    fun activeProvider(): AiProvider =
        activeId?.let { registry.get(it) } ?: fallback
}
