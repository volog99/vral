package com.ryzhukai.localpersonalai.config

class ProviderConfigStore {
    private val configs = linkedMapOf<String, ProviderConfig>()

    fun save(config: ProviderConfig) {
        require(config.id.isNotBlank())
        configs[config.id] = config
    }

    fun get(id: String): ProviderConfig? = configs[id]

    fun enabled(): List<ProviderConfig> =
        configs.values.filter { it.enabled }.sortedBy { it.priority }

    fun all(): List<ProviderConfig> = configs.values.toList()
}
