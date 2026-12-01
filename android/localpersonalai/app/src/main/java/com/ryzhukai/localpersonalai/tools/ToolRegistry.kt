package com.ryzhukai.localpersonalai.tools

class ToolRegistry {
    private val tools = linkedMapOf<String, Tool>()
    fun register(tool: Tool) { require(tool.id.isNotBlank()); tools[tool.id] = tool }
    fun get(id: String): Tool? = tools[id]
    fun all(): List<Tool> = tools.values.toList()
}
