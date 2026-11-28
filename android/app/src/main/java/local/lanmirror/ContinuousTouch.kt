package local.lanmirror

import java.util.ArrayDeque

internal data class TouchInput(val action: String, val id: Long, val x: Float = 0f, val y: Float = 0f)
internal data class TouchSegment(
    val from: Pair<Float, Float>, val to: Pair<Float, Float>,
    val starts: Boolean, val continues: Boolean, val duration: Long
)

// Main-thread scheduler: at most one Android stroke and one latest move are pending.
internal class ContinuousTouch(private val submit: (TouchSegment, (Boolean) -> Unit) -> Unit) {
    private val pending = ArrayDeque<TouchInput>()
    private var point: Pair<Float, Float>? = null
    private var id = 0L
    private var busy = false

    fun offer(input: TouchInput) {
        if (input.action == "cancel" && input.id == 0L) { cancel(); return }
        if (input.action == "up" || input.action == "cancel")
            pending.removeAll { it.action == "move" && it.id == input.id }
        if (input.action == "move" && pending.peekLast()?.let { it.action == "move" && it.id == input.id } == true)
            pending.removeLast()
        if (pending.size >= 16) { cancel(); return }
        pending.addLast(input)
        drain()
    }

    fun cancel() {
        pending.clear()
        if (point != null) pending.addLast(TouchInput("cancel", id))
        drain()
    }

    private fun drain() {
        while (!busy && pending.isNotEmpty()) {
            val input = pending.removeFirst()
            val previous = point
            val segment = when (input.action) {
                "down" -> {
                    if (previous != null) {
                        pending.addFirst(input)
                        TouchSegment(previous, previous, false, false, 8)
                    } else {
                        id = input.id
                        val start = input.x to input.y
                        TouchSegment(start, start, true, true, 8)
                    }
                }
                "move", "up", "cancel" -> {
                    if (previous == null || input.id != id) continue
                    val end = if (input.action == "cancel") previous else input.x to input.y
                    TouchSegment(previous, end, false, input.action == "move", if (input.action == "move") 24 else 8)
                }
                else -> continue
            }
            point = if (segment.continues) segment.to else null
            busy = true
            submit(segment) { success ->
                busy = false
                if (!success) { point = null; pending.clear() }
                drain()
            }
        }
    }
}
