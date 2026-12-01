package com.ryzhukai.localpersonalai.config

data class ProviderConfig(
    val id: String,
    val endpoint: String = "",
    val model: String = "",
    val enabled: Boolean = false,
    val priority: Int = 100
)
