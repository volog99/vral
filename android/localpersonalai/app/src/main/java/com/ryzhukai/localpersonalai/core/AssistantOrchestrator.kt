package com.ryzhukai.localpersonalai.core

import com.ryzhukai.localpersonalai.ai.AiConversation
import com.ryzhukai.localpersonalai.ai.AiMessage
import com.ryzhukai.localpersonalai.ai.AiProvider
import com.ryzhukai.localpersonalai.tools.ToolInvocation

class AssistantOrchestrator(
    private val providerSupplier: () -> AiProvider,
    private val runtime: AssistantRuntime
) {
    private val conversation = AiConversation()

    suspend fun respond(userText: String): AssistantTurnResult {
        conversation.add(AiMessage(AiMessage.Role.USER, userText))
        val response = runCatching {
            providerSupplier().generateResponse(conversation.all())
        }.getOrElse {
            com.ryzhukai.localpersonalai.ai.AiResponse(
                text = "Il provider AI non è disponibile: " + (it.message ?: "errore sconosciuto")
            )
        }

        conversation.add(AiMessage(AiMessage.Role.ASSISTANT, response.text))
        return AssistantTurnResult(response = response.text)
    }

    fun availableTools() = runtime.tools()

    fun invoke(
        invocation: ToolInvocation,
        action: () -> com.ryzhukai.localpersonalai.tools.ToolResult
    ) = runtime.executor.execute(invocation.toolId, action)
}
