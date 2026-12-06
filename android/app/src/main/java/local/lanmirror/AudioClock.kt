package local.lanmirror

internal fun audioFrameTimestampUs(captureNs: Long, captureFrame: Long, firstFrame: Long, sampleRate: Int): Long =
    (captureNs + (firstFrame - captureFrame) * 1_000_000_000L / sampleRate) / 1000

/**
 * Tracks AudioRecord capture timestamps against real BOOTTIME to prevent A/V
 * timestamp drift and align audio PTS with VideoEncoder's output-time clock.
 */
internal class AudioTimestampTracker(
    private val sampleRate: Int,
    private val maxImmediateBehindUs: Long = 60_000L,
    private val maxSustainedBehindUs: Long = 30_000L,
    private val maxAheadUs: Long = 30_000L,
    private val sustainedThresholdChunks: Int = 4,
    private val pipelineOffsetUs: Long = 20_000L,
    private val anchorOnFirstChunk: Boolean = true
) {
    private var initialized = false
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
        val targetUs = if (anchorOnFirstChunk) nowUs + pipelineOffsetUs else nowUs - chunkDurationUs
        val rawUs = if (hasCaptureTimestamp) {
            if (!initialized && anchorOnFirstChunk) {
                initialized = true
                behindStreak = 0
                val targetFirstFrame = captureFrame + (targetUs * 1000L - captureNs) * sampleRate / 1_000_000_000L
                frameOffset = targetFirstFrame - framesRead
                targetUs
            } else {
                initialized = true
                val candidateUs = audioFrameTimestampUs(captureNs, captureFrame, framesRead + frameOffset, sampleRate)
                val behindUs = targetUs - candidateUs
                val aheadUs = candidateUs - targetUs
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
                    val targetFirstFrame = captureFrame + (targetUs * 1000L - captureNs) * sampleRate / 1_000_000_000L
                    frameOffset = targetFirstFrame - framesRead
                    targetUs
                } else {
                    candidateUs
                }
            }
        } else {
            initialized = true
            behindStreak = 0
            targetUs
        }
        framesRead += chunkFrames
        lastTimestampUs = maxOf(lastTimestampUs + 1L, rawUs)
        return lastTimestampUs
    }
}
