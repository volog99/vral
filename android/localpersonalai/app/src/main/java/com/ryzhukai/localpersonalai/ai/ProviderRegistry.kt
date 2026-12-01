package com.ryzhukai.localpersonalai.ai

class ProviderRegistry {
    private val providers = linkedMapOf<String, AiProvider>()

    fun register(id: String, provider: AiProvider) {
        require(id.isNotBlank())
        providers[id] = provider
    }

    fun get(id: String): AiProvider? = providers[id]

    fun require(id: String): AiProvider =
        get(id) ?: error("Provider non registrato: $id")

    fun ids(): List<String> = providers.keys.toList()
}
