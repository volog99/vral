package com.ryzhukai.localpersonalai.ai

data class AiResponse(
    val text: String,
    val toolCalls: List<ToolCall> = emptyList()
)

data class ToolCall(
    val toolId: String,
    val arguments: Map<String, String> = emptyMap()
)
