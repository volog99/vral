package com.ryzhukai.localpersonalai.memory

import com.ryzhukai.localpersonalai.core.MemoryEntry
import com.ryzhukai.localpersonalai.core.MemoryStore

class MemoryManager(private val store: MemoryStore) {
    fun remember(type: String, content: String, confidence: Double = 1.0): MemoryEntry {
        val entry = MemoryEntry(
            id = java.util.UUID.randomUUID().toString(),
            type = type,
            content = content,
            createdAtEpochMs = System.currentTimeMillis(),
            confidence = confidence.coerceIn(0.0, 1.0)
        )
        store.remember(entry)
        return entry
    }

    fun recall(query: String, limit: Int = 10): List<MemoryEntry> =
        store.search(query, limit.coerceIn(1, 100))

    fun forget(id: String): Boolean = store.forget(id)
}
