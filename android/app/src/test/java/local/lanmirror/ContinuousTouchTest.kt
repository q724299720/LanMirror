package local.lanmirror

import org.junit.Assert.*
import org.junit.Test

class ContinuousTouchTest {
    private class Driver {
        val segments = mutableListOf<TouchSegment>()
        lateinit var complete: (Boolean) -> Unit
        val touch = ContinuousTouch { segment, done -> segments.add(segment); complete = done }
        fun send(action: String, id: Long = 1, x: Float = 10f) = touch.offer(TouchInput(action, id, x, 20f))
    }

    @Test fun downIsImmediateAndMovesFollowBeforeRelease() {
        val d = Driver(); d.send("down")
        assertTrue(d.segments.single().starts)
        assertTrue(d.segments.single().continues)
        d.send("move", x = 30f); d.complete(true)
        assertEquals(2, d.segments.size)
        assertFalse(d.segments.last().starts)
        assertEquals(10f to 20f, d.segments.last().from)
        assertEquals(30f to 20f, d.segments.last().to)
    }

    @Test fun latestMoveWinsAndUpDiscardsQueuedMoves() {
        val d = Driver(); d.send("down")
        repeat(100) { d.send("move", x = it.toFloat()) }
        d.complete(true)
        assertEquals(99f to 20f, d.segments.last().to)
        repeat(100) { d.send("move", x = it.toFloat()) }
        d.send("up", x = 120f); d.complete(true)
        assertEquals(3, d.segments.size)
        assertFalse(d.segments.last().continues)
        assertEquals(120f to 20f, d.segments.last().to)
        d.complete(true)
        assertEquals(3, d.segments.size)
    }

    @Test fun cancellationReleasesTheSamePointerAfterCurrentSegment() {
        val d = Driver(); d.send("down"); d.send("move"); d.touch.cancel()
        d.complete(true)
        assertEquals(2, d.segments.size)
        assertEquals(d.segments.last().from, d.segments.last().to)
        assertFalse(d.segments.last().continues)
        d.complete(true); d.send("move")
        assertEquals(2, d.segments.size)
    }

    @Test fun aNewDownClosesAnAbandonedPointerAndStaleIdsAreIgnored() {
        val d = Driver(); d.send("down"); d.complete(true)
        d.send("down", id = 2)
        assertFalse(d.segments.last().continues)
        d.complete(true)
        assertTrue(d.segments.last().starts)
        d.complete(true); d.send("up", id = 1)
        assertEquals(3, d.segments.size)
        d.send("up", id = 2)
        assertEquals(4, d.segments.size)
    }

    @Test fun rejectionDropsStaleCommandsAndAllowsNextTouch() {
        val d = Driver(); d.send("down"); d.send("move"); d.send("up")
        d.complete(false)
        assertEquals(1, d.segments.size)
        d.send("move")
        assertEquals(1, d.segments.size)
        d.send("down", id = 2)
        assertEquals(2, d.segments.size)
    }

    @Test fun overflowReleasesThePointerInsteadOfLeavingItHeld() {
        val d = Driver(); d.send("down")
        repeat(17) { d.send("down", id = it + 2L) }
        d.complete(true)
        assertFalse(d.segments.last().continues)
        d.complete(true)
        assertEquals(2, d.segments.size)
    }
}
