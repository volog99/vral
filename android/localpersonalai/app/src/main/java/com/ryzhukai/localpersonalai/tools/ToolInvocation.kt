package com.ryzhukai.localpersonalai.tools

data class ToolInvocation(val toolId: String, val arguments: Map<String, String> = emptyMap())
