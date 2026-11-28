package local.lanmirror

import org.junit.Assert.*
import org.junit.Test

class BrowseDeadlineTest {
    @Test fun onePageGetsFifteenSeconds() {
        val timer = BrowseDeadline()
        assertEquals(15, timer.remaining("video-a", false, 1000))
        assertEquals(1, timer.remaining("video-a", false, 15999))
        assertEquals(0, timer.remaining("video-a", false, 16000))
    }
    @Test fun manualPageChangeRestartsCountdown() {
        val timer = BrowseDeadline()
        timer.remaining("a", false, 0)
        assertEquals(15, timer.remaining("b", false, 14000))
        assertEquals(1, timer.remaining("b", false, 28999))
    }
    @Test fun savingRecordingAndNonFeedPagesCannotExpire() {
        val timer = BrowseDeadline()
        timer.remaining("a", false, 0)
        assertNull(timer.remaining("a", true, 30000))
        assertEquals(15, timer.remaining("a", false, 60000))
        assertNull(timer.remaining(null, false, 90000))
        assertEquals(15, timer.remaining("a", false, 120000))
    }
    @Test fun swipeCompletionStartsAFreshCountdownEvenWhenLabelsAreTheSame() {
        val timer = BrowseDeadline()
        timer.remaining("a", false, 0)
        assertEquals(0, timer.remaining("a", false, 15000))
        timer.reset()
        assertEquals(15, timer.remaining("a", false, 16000))
    }
    @Test fun customDurationClampsAndApplies() {
        val timer = BrowseDeadline()
        timer.durationSeconds = 5
        assertEquals(5, timer.remaining("v1", false, 0))
        assertEquals(1, timer.remaining("v1", false, 4999))
        assertEquals(0, timer.remaining("v1", false, 5000))
        timer.durationSeconds = 1
        assertEquals(3, timer.durationSeconds)
        timer.durationSeconds = 999
        assertEquals(120, timer.durationSeconds)
    }
}
