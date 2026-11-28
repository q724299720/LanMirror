package local.lanmirror

import android.annotation.SuppressLint
import android.media.AudioAttributes
import android.media.AudioFormat
import android.media.AudioPlaybackCaptureConfiguration
import android.media.AudioRecord
import android.media.AudioTimestamp
import android.media.projection.MediaProjection
import android.os.Process
import androidx.annotation.RequiresApi
import com.pedro.common.TimeUtils
import com.pedro.encoder.Frame
import com.pedro.encoder.input.audio.GetMicrophoneData
import com.pedro.encoder.input.sources.audio.AudioSource

// Small PCM reads and the capture clock keep audio scheduling jitter out of A/V sync.
@RequiresApi(29)
class PlaybackAudioSource(private val projection: MediaProjection, private val onFailure: () -> Unit) : AudioSource() {
    private var recorder: AudioRecord? = null
    private var worker: Thread? = null
    @Volatile private var running = false

    @SuppressLint("MissingPermission")
    override fun create(sampleRate: Int, isStereo: Boolean, echoCanceler: Boolean, noiseSuppressor: Boolean): Boolean {
        val channels = if (isStereo) AudioFormat.CHANNEL_IN_STEREO else AudioFormat.CHANNEL_IN_MONO
        val packetBytes = sampleRate / 50 * (if (isStereo) 2 else 1) * 2
        val config = AudioPlaybackCaptureConfiguration.Builder(projection)
            .addMatchingUsage(AudioAttributes.USAGE_MEDIA)
            .addMatchingUsage(AudioAttributes.USAGE_GAME)
            .addMatchingUsage(AudioAttributes.USAGE_UNKNOWN).build()
        recorder = AudioRecord.Builder().setAudioPlaybackCaptureConfig(config)
            .setAudioFormat(AudioFormat.Builder().setEncoding(AudioFormat.ENCODING_PCM_16BIT)
                .setSampleRate(sampleRate).setChannelMask(channels).build())
            // Keep 20ms reads for low latency, but give AudioRecord a 160ms ring buffer to absorb GC/CPU spikes without overrun.
            .setBufferSizeInBytes(maxOf(packetBytes * 8, AudioRecord.getMinBufferSize(sampleRate, channels, AudioFormat.ENCODING_PCM_16BIT)))
            .build()
        check(recorder!!.state == AudioRecord.STATE_INITIALIZED) { "无法初始化应用声音采集" }
        return true
    }

    override fun start(getMicrophoneData: GetMicrophoneData) {
        if (running) return
        val record = checkNotNull(recorder)
        record.startRecording()
        running = true
        worker = Thread({
            Process.setThreadPriority(Process.THREAD_PRIORITY_AUDIO)
            val bytesPerFrame = (if (isStereo) 2 else 1) * 2
            val buffer = ByteArray(sampleRate / 50 * bytesPerFrame)
            val capture = AudioTimestamp()
            val tracker = AudioTimestampTracker(sampleRate)
            try {
                while (running) {
                    val size = record.read(buffer, 0, buffer.size, AudioRecord.READ_BLOCKING)
                    if (!running) break
                    check(size > 0) { "应用声音采集已中断" }
                    val nowUs = TimeUtils.getCurrentTimeMicro()
                    val hasCapture = record.getTimestamp(capture, AudioTimestamp.TIMEBASE_BOOTTIME) == AudioRecord.SUCCESS
                    val timestamp = tracker.nextTimestampUs(
                        chunkFrames = size / bytesPerFrame,
                        nowUs = nowUs,
                        hasCaptureTimestamp = hasCapture,
                        captureNs = capture.nanoTime,
                        captureFrame = capture.framePosition
                    )
                    getMicrophoneData.inputPCMData(Frame(buffer.copyOf(size), 0, size, timestamp))
                }
            } catch (_: IllegalStateException) {
                if (running) onFailure()
            } finally { running = false }
        }, "LanMirror-audio").also { it.start() }
    }

    override fun stop() {
        running = false
        recorder?.let { if (it.recordingState == AudioRecord.RECORDSTATE_RECORDING) it.stop() }
        worker?.join(500); worker = null
        recorder?.release(); recorder = null
    }
    override fun isRunning() = running
    override fun release() = stop()
}
