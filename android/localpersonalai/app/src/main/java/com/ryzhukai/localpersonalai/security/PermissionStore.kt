package com.ryzhukai.localpersonalai.security

class PermissionStore {
    private val values = mutableMapOf<String, PermissionDecision>()
    fun save(toolId: String, decision: PermissionDecision) { values[toolId] = decision }
    fun load(toolId: String): PermissionDecision = values[toolId] ?: PermissionDecision.ASK_EACH_TIME
}
