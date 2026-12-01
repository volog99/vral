package com.ryzhukai.localpersonalai.ai

import org.json.JSONArray
import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URL

class OpenAiCompatibleProvider(
    private val endpoint: String,
    private val model: String,
    private val apiKey: String = "",
    private val connectTimeoutMs: Int = 15_000,
    private val readTimeoutMs: Int = 60_000
) : AiProvider {

    override suspend fun generate(messages: List<AiMessage>): String =
        generateResponse(messages).text

    override suspend fun generateResponse(messages: List<AiMessage>): AiResponse {
        require(endpoint.isNotBlank()) { "Endpoint AI non configurato" }
        require(model.isNotBlank()) { "Modello AI non configurato" }

        val connection = (URL(endpoint).openConnection() as HttpURLConnection).apply {
            requestMethod = "POST"
            connectTimeout = connectTimeoutMs
            readTimeout = readTimeoutMs
            doOutput = true
            setRequestProperty("Content-Type", "application/json")
            if (apiKey.isNotBlank()) {
                setRequestProperty("Authorization", "Bearer $apiKey")
            }
        }

        val payload = JSONObject().apply {
            put("model", model)
            put("messages", JSONArray().apply {
                messages.forEach {
                    put(JSONObject().apply {
                        put("role", when (it.role) {
                            AiMessage.Role.SYSTEM -> "system"
                            AiMessage.Role.USER -> "user"
                            AiMessage.Role.ASSISTANT -> "assistant"
                        })
                        put("content", it.content)
                    })
                }
            })
        }

        return try {
            connection.outputStream.use { it.write(payload.toString().toByteArray(Charsets.UTF_8)) }
            val status = connection.responseCode
            val stream = if (status in 200..299) connection.inputStream else connection.errorStream
            val body = stream?.bufferedReader()?.use { it.readText() }.orEmpty()

            if (status !in 200..299) {
                throw IllegalStateException("Provider HTTP $status")
            }

            val root = JSONObject(body)
            val choices = root.optJSONArray("choices")
                ?: throw IllegalStateException("Risposta provider senza choices")
            val first = choices.optJSONObject(0)
                ?: throw IllegalStateException("Risposta provider senza risultato")
            val message = first.optJSONObject("message")
                ?: throw IllegalStateException("Risposta provider senza message")
            val text = message.optString("content").trim()

            AiResponse(text = text)
        } finally {
            connection.disconnect()
        }
    }
}
