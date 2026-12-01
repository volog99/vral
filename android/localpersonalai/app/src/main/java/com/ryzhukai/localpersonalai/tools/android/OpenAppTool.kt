package com.ryzhukai.localpersonalai.tools.android

import android.content.Context
import android.content.Intent
import com.ryzhukai.localpersonalai.tools.Tool
import com.ryzhukai.localpersonalai.tools.ToolResult

class OpenAppTool(private val context: Context) {
    val definition = Tool("android.open_app", "Apre un'applicazione Android", true)

    fun execute(packageName: String): ToolResult = runCatching {
        val intent = context.packageManager.getLaunchIntentForPackage(packageName)
            ?: return ToolResult(false, "Applicazione non trovata")
        intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        context.startActivity(intent)
        ToolResult(true, "Applicazione avviata")
    }.getOrElse { ToolResult(false, "Impossibile avviare l'applicazione") }
}
