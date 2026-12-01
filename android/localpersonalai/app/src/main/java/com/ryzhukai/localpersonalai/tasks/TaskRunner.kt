package com.ryzhukai.localpersonalai.tasks

class TaskRunner {
    private val tasks = linkedMapOf<String, Task>()
    fun submit(task: Task): Task = task.copy(state = TaskState.RUNNING).also { tasks[task.id] = it }
    fun succeed(id: String): Task? = tasks[id]?.copy(state = TaskState.SUCCEEDED)?.also { tasks[id] = it }
    fun fail(id: String): Task? = tasks[id]?.copy(state = TaskState.FAILED)?.also { tasks[id] = it }
    fun get(id: String): Task? = tasks[id]
    fun all(): List<Task> = tasks.values.toList()
}
