package com.ryzhukai.localpersonalai.core

import com.ryzhukai.localpersonalai.tools.ToolResult

data class AssistantTurnResult(
    val response: String,
    val toolResults: List<ToolResult> = emptyList()
)
