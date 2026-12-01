package com.ryzhukai.localpersonalai.memory

import android.content.ContentValues
import android.content.Context
import android.database.sqlite.SQLiteDatabase
import android.database.sqlite.SQLiteOpenHelper
import com.ryzhukai.localpersonalai.core.MemoryEntry
import com.ryzhukai.localpersonalai.core.MemoryStore

class SqliteMemoryStore(context: Context, private val databaseName: String = "local_personal_ai_memory.db") :
    SQLiteOpenHelper(context.applicationContext, databaseName, null, 1), MemoryStore {

    override fun onCreate(db: SQLiteDatabase) {
        db.execSQL("""
            CREATE TABLE memories (
                id TEXT PRIMARY KEY NOT NULL,
                type TEXT NOT NULL,
                content TEXT NOT NULL,
                created_at INTEGER NOT NULL,
                confidence REAL NOT NULL,
                normalized_content TEXT NOT NULL UNIQUE
            )
        """.trimIndent())
        db.execSQL("CREATE INDEX idx_memories_type ON memories(type)")
        db.execSQL("CREATE INDEX idx_memories_created ON memories(created_at)")
    }

    override fun onUpgrade(db: SQLiteDatabase, oldVersion: Int, newVersion: Int) = Unit

    override fun remember(entry: MemoryEntry) {
        val values = ContentValues().apply {
            put("id", entry.id)
            put("type", entry.type)
            put("content", entry.content)
            put("created_at", entry.createdAtEpochMs)
            put("confidence", entry.confidence.coerceIn(0.0, 1.0))
            put("normalized_content", normalize(entry.content))
        }
        writableDatabase.insertWithOnConflict("memories", null, values, SQLiteDatabase.CONFLICT_REPLACE)
    }

    override fun search(query: String, limit: Int): List<MemoryEntry> {
        val safeLimit = limit.coerceIn(0, 50)
        if (safeLimit == 0) return emptyList()
        val cursor = readableDatabase.query(
            "memories",
            arrayOf("id", "type", "content", "created_at", "confidence"),
            if (query.isBlank()) null else "content LIKE ? ESCAPE '\\'",
            if (query.isBlank()) null else arrayOf("%${escapeLike(query.trim())}%"),
            null, null, "confidence DESC, created_at DESC", safeLimit.toString()
        )
        return cursor.use {
            buildList {
                while (it.moveToNext()) add(MemoryEntry(it.getString(0), it.getString(1), it.getString(2), it.getLong(3), it.getDouble(4)))
            }
        }
    }

    override fun forget(id: String): Boolean = writableDatabase.delete("memories", "id = ?", arrayOf(id)) > 0
    fun count(): Int = readableDatabase.rawQuery("SELECT COUNT(*) FROM memories", null).use { if (it.moveToFirst()) it.getInt(0) else 0 }
    private fun normalize(value: String) = value.trim().lowercase().replace(Regex("\\s+"), " ")
    private fun escapeLike(value: String) = value.replace("%", "\\%").replace("_", "\\_")
}
