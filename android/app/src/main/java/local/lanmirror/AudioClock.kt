package local.lanmirror

internal fun audioFrameTimestampUs(captureNs: Long, captureFrame: Long, firstFrame: Long, sampleRate: Int): Long =
    (captureNs + (firstFrame - captureFrame) * 1_000_000_000L / sampleRate) / 1000

/**
 * Tracks AudioRecord capture timestamps against real BOOTTIME to prevent unbounded
 * A/V timestamp drift when AudioRecord overruns, pauses, or resets its frame counter.
 */
internal class AudioTimestampTracker(
    private val sampleRate: Int,
    private val maxImmediateBehindUs: Long = 160_000L,
    private val maxSustainedBehindUs: Long = 80_000L,
    private val maxAheadUs: Long = 50_000L,
    private val sustainedThresholdChunks: Int = 5
) {
    private var framesRead = 0L
    private var frameOffset = 0L
    private var lastTimestampUs = 0L
    private var behindStreak = 0

    fun nextTimestampUs(
        chunkFrames: Int,
        nowUs: Long,
        hasCaptureTimestamp: Boolean,
        captureNs: Long = 0L,
        captureFrame: Long = 0L
    ): Long {
        val chunkDurationUs = chunkFrames * 1_000_000L / sampleRate
        val expectedStartUs = nowUs - chunkDurationUs
        val rawUs = if (hasCaptureTimestamp) {
            val candidateUs = audioFrameTimestampUs(captureNs, captureFrame, framesRead + frameOffset, sampleRate)
            val behindUs = expectedStartUs - candidateUs
            val aheadUs = candidateUs - nowUs
            val resync = when {
                aheadUs > maxAheadUs -> true
                behindUs > maxImmediateBehindUs -> true
                behindUs > maxSustainedBehindUs -> {
                    behindStreak++
                    behindStreak >= sustainedThresholdChunks
                }
                else -> {
                    behindStreak = 0
                    false
                }
            }
            if (resync) {
                behindStreak = 0
                val targetFirstFrame = captureFrame + (expectedStartUs * 1000L - captureNs) * sampleRate / 1_000_000_000L
                frameOffset = targetFirstFrame - framesRead
                expectedStartUs
            } else {
                candidateUs
            }
        } else {
            behindStreak = 0
            expectedStartUs
        }
        framesRead += chunkFrames
        lastTimestampUs = maxOf(lastTimestampUs + 1L, rawUs)
        return lastTimestampUs
    }
}
