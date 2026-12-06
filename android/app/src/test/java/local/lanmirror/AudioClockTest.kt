package local.lanmirror

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class AudioClockTest {
    @Test fun marksTheFirstSampleRatherThanTheEndOfTheRead() {
        assertEquals(980_000L, audioFrameTimestampUs(1_000_000_000L, 48000, 47040, 48000))
    }
    @Test fun delayedDeliveryDoesNotChangeCaptureTime() {
        assertEquals(
            audioFrameTimestampUs(1_000_000_000L, 48000, 47040, 48000),
            audioFrameTimestampUs(1_100_000_000L, 52800, 47040, 48000))
    }
    @Test fun longSessionsKeepSamplePositionsAsLongIntegers() {
        assertEquals(99_980_000L, audioFrameTimestampUs(100_000_000_000L, 4_800_000_000L, 4_799_999_040L, 48000))
    }
    @Test fun trackerAnchorsInitialHardwarePipelineOffsetToRealtimeClock() {
        val tracker = AudioTimestampTracker(48000)
        // Simulate AudioPlaybackCapture reporting captureNs 80ms earlier than nowUs on the first chunk.
        val t1 = tracker.nextTimestampUs(960, 1_000_000L, true, 920_000_000L, 4_800L)
        assertEquals(1_020_000L, t1)
        // Subsequent normal chunk advances smoothly by exact 20ms hardware sample cadence.
        val t2 = tracker.nextTimestampUs(960, 1_020_000L, true, 940_000_000L, 5_760L)
        assertEquals(1_040_000L, t2)
    }
    @Test fun trackerReanchorsImmediatelyAfterLargeOverrun() {
        val tracker = AudioTimestampTracker(48000)
        val t1 = tracker.nextTimestampUs(960, 1_000_000L, true, 1_000_000_000L, 960L)
        assertEquals(1_020_000L, t1)
        // Simulate a 300ms AudioRecord overrun: hardware framePosition jumped by 14,400 frames (+960 for current chunk).
        val t2 = tracker.nextTimestampUs(960, 1_320_000L, true, 1_320_000_000L, 16_320L)
        assertEquals(1_340_000L, t2)
        // Subsequent normal chunk stays locked to real time without drifting back.
        val t3 = tracker.nextTimestampUs(960, 1_340_000L, true, 1_340_000_000L, 17_280L)
        assertEquals(1_360_000L, t3)
    }
    @Test fun trackerPreservesTransientJitterButResyncsSustainedOverrun() {
        val tracker = AudioTimestampTracker(48000)
        assertEquals(1_020_000L, tracker.nextTimestampUs(960, 1_000_000L, true, 1_000_000_000L, 960L))
        // Transient 40ms delay (between sustained 30ms and immediate 60ms) should NOT trigger immediate resync.
        val delayed = tracker.nextTimestampUs(960, 1_060_000L, true, 1_060_000_000L, 3_840L)
        assertEquals(1_040_000L, delayed)
        // If 40ms lag persists for 4 consecutive chunks (actual overrun), it must re-anchor.
        var last = delayed
        for (i in 2..4) {
            val nowUs = 1_060_000L + (i - 1) * 20_000L
            last = tracker.nextTimestampUs(960, nowUs, true, nowUs * 1000L, 3_840L + (i - 1) * 960L)
        }
        assertEquals(1_140_000L, last)
    }
    @Test fun trackerReanchorsWhenHalCounterResetsAndStaysMonotonic() {
        val tracker = AudioTimestampTracker(48000)
        val t1 = tracker.nextTimestampUs(960, 10_000_000L, true, 10_000_000_000L, 480_000L)
        assertEquals(10_020_000L, t1)
        // Hardware counter resets to 960 mid-stream -> candidate would jump far ahead -> re-anchor cleanly.
        val t2 = tracker.nextTimestampUs(960, 10_020_000L, true, 10_020_000_000L, 960L)
        assertEquals(10_040_000L, t2)
        assertTrue(t2 > t1)
    }
}
