package com.ryzhukai.localpersonalai.ai

class RuleBasedAiProvider : AiProvider {
    override suspend fun generate(messages: List<AiMessage>): String {
        val last = messages.lastOrNull { it.role == AiMessage.Role.USER }?.content.orEmpty()
        return when {
            last.isBlank() -> "Dimmi pure."
            else -> "Richiesta ricevuta: $last"
        }
    }
}
