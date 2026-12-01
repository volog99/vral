package com.ryzhukai.localpersonalai.tools.android

import android.content.Context
import android.content.Intent
import com.ryzhukai.localpersonalai.tools.Tool
import com.ryzhukai.localpersonalai.tools.ToolResult

class LaunchIntentTool(private val context: Context) {
    val definition = Tool("android.launch_intent", "Avvia un'azione Android tramite Intent", true)
    fun execute(action: String): ToolResult = runCatching {
        val intent = Intent(action).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        if (intent.resolveActivity(context.packageManager) == null) return ToolResult(false, "Nessuna app gestisce questa azione")
        context.startActivity(intent)
        ToolResult(true, "Azione avviata")
    }.getOrElse { ToolResult(false, "Impossibile avviare l'azione") }
}
