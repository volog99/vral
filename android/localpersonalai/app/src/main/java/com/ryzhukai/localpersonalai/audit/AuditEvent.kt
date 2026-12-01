package com.ryzhukai.localpersonalai.audit

data class AuditEvent(val timestampEpochMs: Long, val action: String, val success: Boolean, val details: String)
