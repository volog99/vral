package com.ryzhukai.localpersonalai.ai

class UnavailableAiProvider : AiProvider {
    override suspend fun generate(messages: List<AiMessage>): String =
        "Nessun provider AI configurato."
}
