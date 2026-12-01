package com.ryzhukai.localpersonalai.core

interface MemoryStore {
    fun remember(entry: MemoryEntry)
    fun search(query: String, limit: Int = 10): List<MemoryEntry>
    fun forget(id: String): Boolean
}
