package com.ryzhukai.localpersonalai.ai

interface AiProvider {
    suspend fun generate(messages: List<AiMessage>): String

    /**
     * Structured response entry point. Providers that support tool calls can
     * override this without changing the legacy text API.
     */
    suspend fun generateResponse(messages: List<AiMessage>): AiResponse =
        AiResponse(text = generate(messages))
}
