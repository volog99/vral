package com.ryzhukai.localpersonalai.tasks

data class Task(val id: String, val description: String, val state: TaskState = TaskState.PENDING)
