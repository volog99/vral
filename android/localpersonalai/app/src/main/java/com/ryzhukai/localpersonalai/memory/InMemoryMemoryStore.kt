package com.ryzhukai.localpersonalai.memory

import com.ryzhukai.localpersonalai.core.MemoryEntry
import com.ryzhukai.localpersonalai.core.MemoryStore
import java.util.concurrent.ConcurrentHashMap

class InMemoryMemoryStore : MemoryStore {
    private val entries = ConcurrentHashMap<String, MemoryEntry>()
    override fun remember(entry: MemoryEntry) { entries[entry.id] = entry }
    override fun search(query: String, limit: Int): List<MemoryEntry> {
        val safeLimit = limit.coerceAtLeast(0)
        val normalized = query.trim().lowercase()
        if (normalized.isEmpty()) return entries.values.take(safeLimit)
        return entries.values.map { it to score(it, normalized) }
            .filter { it.second > 0 }
            .sortedWith(compareByDescending<Pair<MemoryEntry, Int>> { it.second }.thenByDescending { it.first.createdAtEpochMs })
            .take(safeLimit).map { it.first }
    }
    override fun forget(id: String): Boolean = entries.remove(id) != null
    private fun score(entry: MemoryEntry, query: String): Int {
        val text = "${entry.type} ${entry.content}".lowercase()
        return query.split(Regex("\\s+")).filter { it.length >= 2 }.count { text.contains(it) }
    }
}
