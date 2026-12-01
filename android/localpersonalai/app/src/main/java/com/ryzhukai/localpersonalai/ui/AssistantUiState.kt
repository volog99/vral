package com.ryzhukai.localpersonalai.ui

data class AssistantUiState(
    val messages: List<String> = emptyList(),
    val tools: List<String> = emptyList(),
    val status: String = "Pronto"
)
