package com.ryzhukai.localpersonalai.tools

import com.ryzhukai.localpersonalai.audit.AuditEvent
import com.ryzhukai.localpersonalai.audit.AuditLog
import com.ryzhukai.localpersonalai.security.PermissionDecision
import com.ryzhukai.localpersonalai.security.PermissionManager

class ToolExecutor(
    private val registry: ToolRegistry,
    private val permissions: PermissionManager,
    private val audit: AuditLog = AuditLog()
) {
    fun execute(toolId: String, action: () -> ToolResult): ToolResult {
        val tool = registry.get(toolId) ?: return ToolResult(false, "Strumento non trovato")
        val decision = permissions.get(toolId)
        if (tool.requiresApproval && decision != PermissionDecision.ALLOWED) {
            val result = ToolResult(false, "Permesso richiesto: $decision")
            audit.record(AuditEvent(System.currentTimeMillis(), toolId, false, result.message))
            return result
        }
        val result = runCatching { action() }.getOrElse { ToolResult(false, "Errore durante l'esecuzione") }
        audit.record(AuditEvent(System.currentTimeMillis(), toolId, result.success, result.message))
        return result
    }
}
