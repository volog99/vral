package com.ryzhukai.localpersonalai.tools.android

import android.content.Context
import com.ryzhukai.localpersonalai.tools.ToolRegistry

class AndroidToolSet(context: Context) {
    val openApp = OpenAppTool(context)
    val clipboard = ClipboardTool(context)
    val launchIntent = LaunchIntentTool(context)
    val deviceInfo = DeviceInfoTool()

    fun registerAll(registry: ToolRegistry) {
        registry.register(openApp.definition)
        registry.register(clipboard.definition)
        registry.register(launchIntent.definition)
        registry.register(deviceInfo.definition)
    }
}
