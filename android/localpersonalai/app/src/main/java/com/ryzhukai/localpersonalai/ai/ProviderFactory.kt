package com.ryzhukai.localpersonalai.ai

import com.ryzhukai.localpersonalai.config.ProviderConfig

object ProviderFactory {
    fun openAiCompatible(config: ProviderConfig, apiKey: String = ""): AiProvider =
        OpenAiCompatibleProvider(
            endpoint = config.endpoint,
            model = config.model,
            apiKey = apiKey
        )
}
