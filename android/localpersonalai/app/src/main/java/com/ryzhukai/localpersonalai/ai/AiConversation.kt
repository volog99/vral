package com.ryzhukai.localpersonalai.ai

class AiConversation {
    private val messages = mutableListOf<AiMessage>()

    fun add(message: AiMessage) { messages += message }
    fun all(): List<AiMessage> = messages.toList()
    fun clear() { messages.clear() }
}
