package com.ryzhukai.localpersonalai.audit

class AuditLog {
    private val events = mutableListOf<AuditEvent>()
    fun record(event: AuditEvent) { events += event }
    fun all(): List<AuditEvent> = events.toList()
}
