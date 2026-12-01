package com.ryzhukai.localpersonalai

import android.os.Bundle
import android.view.ViewGroup
import android.widget.Button
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.TextView
import androidx.activity.ComponentActivity
import androidx.lifecycle.lifecycleScope
import com.ryzhukai.localpersonalai.security.PermissionDecision
import com.ryzhukai.localpersonalai.ui.AssistantController
import kotlinx.coroutines.launch

class MainActivity : ComponentActivity() {
    private val controller = AssistantController()

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        controller.initialize(this)

        val root = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(24, 24, 24, 24)
        }
        val chat = TextView(this)
        val input = EditText(this).apply { hint = "Scrivi all'assistente" }
        val send = Button(this).apply { text = "Invia" }
        val provider = Button(this).apply { text = "Configura AI locale" }
        val endpoint = EditText(this).apply { hint = "Endpoint OpenAI-compatible" }
        val model = EditText(this).apply { hint = "Modello" }
        val apiKey = EditText(this).apply { hint = "API key (opzionale)" }
        val permissionTitle = TextView(this).apply { text = "Permessi strumenti" }
        val permissionContainer = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
        }

        fun refreshPermissions() {
            permissionContainer.removeAllViews()
            controller.tools().forEach { toolId ->
                val button = Button(this).apply {
                    text = toolId + ": " + controller.permission(toolId)
                    setOnClickListener {
                        val next = when (controller.permission(toolId)) {
                            PermissionDecision.ALLOWED -> PermissionDecision.DENIED
                            else -> PermissionDecision.ALLOWED
                        }
                        controller.setPermission(toolId, next)
                        refreshPermissions()
                    }
                }
                permissionContainer.addView(
                    button,
                    ViewGroup.LayoutParams(
                        ViewGroup.LayoutParams.MATCH_PARENT,
                        ViewGroup.LayoutParams.WRAP_CONTENT
                    )
                )
            }
        }

        send.setOnClickListener {
            val text = input.text.toString()
            input.text.clear()
            lifecycleScope.launch {
                controller.send(text)
                chat.text = controller.messages().joinToString("\n\n")
            }
        }

        root.addView(chat)
        root.addView(input)
        root.addView(send)
        root.addView(provider)
        root.addView(endpoint)
        root.addView(model)
        root.addView(apiKey)
        root.addView(permissionTitle)
        root.addView(permissionContainer)

        provider.setOnClickListener {
            controller.configureLocalProvider(
                endpoint.text.toString(),
                model.text.toString(),
                apiKey.text.toString(),
                true
            )
            chat.text = "Provider configurato: " + (controller.activeProviderId() ?: "fallback")
        }

        setContentView(root)
        refreshPermissions()
    }
}
