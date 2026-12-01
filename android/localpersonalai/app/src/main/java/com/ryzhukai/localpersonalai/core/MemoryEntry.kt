package com.ryzhukai.localpersonalai.core

data class MemoryEntry(
    val id: String,
    val type: String,
    val content: String,
    val createdAtEpochMs: Long,
    val confidence: Double = 1.0
)
