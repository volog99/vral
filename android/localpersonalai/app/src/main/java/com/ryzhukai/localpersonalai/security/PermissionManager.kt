package com.ryzhukai.localpersonalai.security

class PermissionManager(private val store: PermissionStore = PermissionStore()) {
    fun set(toolId: String, decision: PermissionDecision) = store.save(toolId, decision)
    fun get(toolId: String): PermissionDecision = store.load(toolId)
    fun canExecute(toolId: String): Boolean = get(toolId) == PermissionDecision.ALLOWED
}
