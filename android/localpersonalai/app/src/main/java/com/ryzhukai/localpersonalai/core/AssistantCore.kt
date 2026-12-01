package com.ryzhukai.localpersonalai.core

class AssistantCore(private val memoryStore: MemoryStore) {
    fun remember(entry: MemoryEntry) = memoryStore.remember(entry)
    fun recall(query: String, limit: Int = 10): List<MemoryEntry> = memoryStore.search(query, limit)
    fun forget(id: String): Boolean = memoryStore.forget(id)
}
