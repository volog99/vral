package com.ryzhukai.localpersonalai.ai

class FallbackAiProvider(
    private val providers: List<AiProvider>,
    private val fallback: AiProvider = RuleBasedAiProvider()
) : AiProvider {
    override suspend fun generate(messages: List<AiMessage>): String =
        generateResponse(messages).text

    override suspend fun generateResponse(messages: List<AiMessage>): AiResponse {
        for (provider in providers) {
            val result = runCatching { provider.generateResponse(messages) }
                .getOrNull()
            if (result != null && result.text.isNotBlank()) return result
        }
        return fallback.generateResponse(messages)
    }
}
