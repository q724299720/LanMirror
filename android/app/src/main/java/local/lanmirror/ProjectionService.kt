package local.lanmirror

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.ContentValues
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.ServiceInfo
import android.media.MediaCodecInfo
import android.media.AudioManager
import android.media.MediaScannerConnection
import android.media.projection.MediaProjection
import android.media.projection.MediaProjectionManager
import android.net.wifi.WifiManager
import android.os.BatteryManager
import android.os.Build
import android.os.Environment
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import android.os.PowerManager
import android.provider.MediaStore
import android.util.DisplayMetrics
import android.util.Log
import android.view.WindowManager
import android.widget.Toast
import com.pedro.common.ConnectChecker
import com.pedro.common.AudioCodec
import com.pedro.common.socket.base.SocketType
import com.pedro.encoder.input.sources.audio.NoAudioSource
import com.pedro.encoder.input.sources.video.ScreenSource
import com.pedro.library.rtsp.RtspStream
import com.pedro.rtsp.rtsp.Protocol
import java.io.File
import java.io.FileOutputStream
import java.net.HttpURLConnection
import kotlin.math.min
import local.lanmirror.douyin.NativeDouyin

class ProjectionService : Service(), ConnectChecker {
    companion object {
        @Volatile var status = "等待扫码连接电脑"
        @Volatile var active = false
        @Volatile var currentSession: Session? = null
    }
    private val main = Handler(Looper.getMainLooper())
    private var stream: RtspStream? = null
    private var projection: MediaProjection? = null
    private var session: Session? = null
    private var wifiLock: WifiManager.WifiLock? = null
    private var wakeLock: PowerManager.WakeLock? = null
    private var controlThread: Thread? = null
    @Volatile private var activeControlConnection: HttpURLConnection? = null
    @Volatile private var closing = false
    @Volatile private var reconnectAttempts = 0
    private var previousMediaVolume: Int? = null
    private val audioManager by lazy { getSystemService(AUDIO_SERVICE) as AudioManager }

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == "stop") { stopSelf(); return START_NOT_STICKY }
        if (active) return START_NOT_STICKY
        try {
            val encodedSession = intent?.getStringExtra("session") ?: throw IllegalArgumentException("连接已失效，请重新扫码")
            session = Session.fromJson(encodedSession)
            val transmitAudio = intent.getBooleanExtra("audio", false) && Build.VERSION.SDK_INT >= 29
            val manager = getSystemService(NOTIFICATION_SERVICE) as NotificationManager
            manager.createNotificationChannel(NotificationChannel("projection", "屏幕投屏", NotificationManager.IMPORTANCE_LOW))
            val stop = PendingIntent.getService(this, 1, Intent(this, ProjectionService::class.java).setAction("stop"), PendingIntent.FLAG_IMMUTABLE)
            val open = PendingIntent.getActivity(this, 2, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE)
            val notification = Notification.Builder(this, "projection").setContentTitle("正在向电脑投屏")
                .setContentText(if (transmitAudio) "正在共享画面与应用声音，点击停止结束共享" else "点击停止可结束屏幕共享").setSmallIcon(android.R.drawable.ic_menu_slideshow)
                .setContentIntent(open).setOngoing(true).addAction(Notification.Action.Builder(null, "停止投屏", stop).build()).build()
            if (Build.VERSION.SDK_INT >= 29) startForeground(1, notification, ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION)
            else startForeground(1, notification)
            @Suppress("DEPRECATION") val data = intent.getParcelableExtra<Intent>("data") ?: throw IllegalArgumentException("屏幕共享授权已失效")
            val p = (getSystemService(MEDIA_PROJECTION_SERVICE) as MediaProjectionManager).getMediaProjection(intent.getIntExtra("code", 0), data)
                ?: throw IllegalStateException("屏幕共享授权无效，请重新扫码")
            projection = p
            val source = ScreenSource(this, p, object : MediaProjection.Callback() {
                override fun onStop() { main.post { finish("系统已停止屏幕共享，请重新扫码") } }
            })
            val metrics = DisplayMetrics()
            @Suppress("DEPRECATION") (getSystemService(WINDOW_SERVICE) as WindowManager).defaultDisplay.getRealMetrics(metrics)
            val quality = intent.getStringExtra("quality") ?: "balanced"
            val maxEdge = if (quality == "smooth") 720 else 1280
            val preferredFps = if (quality == "smooth") 30 else 60
            val targetBitrate = when (quality) {
                "smooth" -> 2_000_000
                "hd" -> 6_500_000
                else -> 4_000_000
            }
            // Keep a full long edge in both orientations without restarting the capture session.
            val width = maxOf(16, min(maxEdge, maxOf(metrics.widthPixels, metrics.heightPixels)) / 16 * 16)
            val height = width
            val audioSource = if (transmitAudio && Build.VERSION.SDK_INT >= 29)
                PlaybackAudioSource(p) { main.post { finish("应用声音采集中断，请重新扫码") } } else NoAudioSource()
            val s = RtspStream(this, this, source, audioSource)
            stream = s
            if (transmitAudio) s.setAudioCodec(AudioCodec.OPUS)
            s.getStreamClient().apply {
                setProtocol(Protocol.TCP); setSocketType(SocketType.JAVA)
                setOnlyVideo(!transmitAudio); setAuthorization(session!!.user, session!!.password); setLogs(false)
                // Cap sender backlog to ~0.5s of video+audio frames so Wi-Fi hiccups recover instead of queuing multi-second lag.
                runCatching { resizeCache(60) }
            }
            fun prepareVideo(fps: Int) = s.prepareVideo(maxOf(width, height), min(width, height),
                if (fps == 60) targetBitrate else min(targetBitrate, 2_500_000), fps = fps, iFrameInterval = 1,
                rotation = if (height > width) 90 else 0,
                profile = MediaCodecInfo.CodecProfileLevel.AVCProfileBaseline,
                level = if (fps == 60) MediaCodecInfo.CodecProfileLevel.AVCLevel42 else MediaCodecInfo.CodecProfileLevel.AVCLevel4)
            val fps = if (preferredFps == 60 && prepareVideo(60)) 60 else {
                check(prepareVideo(30)) { "当前设备无法初始化 H.264 编码器" }
                30
            }
            // Real screen updates render at full 60fps; keep static-screen idle keepalive at 30fps so frame-gap jumps do not inflate WebRTC's jitter estimator.
            s.getGlInterface().setForceRender(true, min(30, fps))
            // StreamBase also needs a prepared encoder for NoAudioSource; it emits no PCM.
            check(if (transmitAudio) s.prepareAudio(48000, true, 96000) else s.prepareAudio(32000, false, 64000)) {
                "无法初始化声音编码器，请关闭声音开关后重试"
            }
            acquirePowerLocks()
            reconnectAttempts = 0
            active = true; currentSession = session; status = "正在连接电脑…"
            s.startStream(session!!.streamUrl)
            val current = session!!
            controlThread = Thread({
                while (!closing && active) {
                    try {
                        val screen = DisplayMetrics()
                        @Suppress("DEPRECATION") (getSystemService(WINDOW_SERVICE) as WindowManager).defaultDisplay.getRealMetrics(screen)
                        val (batLevel, batCharging, batTemp) = readBatteryTelemetry()
                        val commands = Pairing.controls(current, ControlAccessibilityService.instance != null, transmitAudio, screen.widthPixels, screen.heightPixels,
                            ControlAccessibilityService.instance?.browser?.info ?: BrowseInfo(),
                            batLevel, batCharging, batTemp) { activeControlConnection = it }
                        if (commands == null) { main.post { finish("电脑已断开连接，请重新扫码") }; break }
                        for (i in 0 until commands.length()) {
                            val command = commands.getJSONObject(i)
                            main.post {
                                val controller = ControlAccessibilityService.instance
                                val action = command.optString("action")
                                if (!closing && action == "audio" && transmitAudio) {
                                    applyAudioRoute(command.optString("route"))
                                } else if (!closing && action == "vol-up") {
                                    audioManager.adjustStreamVolume(AudioManager.STREAM_MUSIC, AudioManager.ADJUST_RAISE, AudioManager.FLAG_SHOW_UI)
                                } else if (!closing && action == "vol-down") {
                                    audioManager.adjustStreamVolume(AudioManager.STREAM_MUSIC, AudioManager.ADJUST_LOWER, AudioManager.FLAG_SHOW_UI)
                                } else if (!closing && action == "bitrate") {
                                    val bps = command.optInt("bitrate", 0)
                                    if (bps in 500_000..12_000_000) runCatching { stream?.setVideoBitrateOnFly(bps) }
                                } else if (!closing && action == "pull-file") {
                                    val fileId = command.optString("requestId")
                                    val fileName = command.optString("text", "LanMirror-file")
                                    if (fileId.isNotEmpty()) Thread { receiveFileFromPc(current, fileId, fileName) }.start()
                                } else if (!closing && action in setOf("inspect", "resolve")) {
                                    controller?.browser?.pause(true)
                                    val complete: (org.json.JSONObject) -> Unit = { result ->
                                        Thread {
                                            val share = result.optString("shareText")
                                            if (!closing && share.isNotEmpty() && result.optString("kind") != "live") {
                                                try { result.put("media", NativeDouyin.resolve(share, assets)) }
                                                catch (error: Exception) { result.put("parseError", error.localizedMessage ?: "手机解析失败") }
                                            }
                                            if (!closing) Pairing.submitContent(current, result)
                                        }.start()
                                    }
                                    if (command.optString("action") == "resolve") complete(org.json.JSONObject()
                                        .put("requestId", command.optString("requestId")).put("kind", "unknown").put("shareText", command.optString("shareText")))
                                    else if (controller != null) controller.inspector.inspect(command.optString("requestId"), complete)
                                } else if (!closing && controller != null) controller.execute(command, width, height)
                            }
                        }
                    } catch (_: Exception) {
                        main.post { if (!closing) ControlAccessibilityService.instance?.setDimmed(false); ControlAccessibilityService.instance?.cancelTouch() }
                        if (!closing) try { Thread.sleep(500) } catch (_: InterruptedException) { break }
                    }
                }
            }, "LanMirror-control").also { it.start() }
        } catch (e: Exception) { Log.e("LanMirror", "Screen setup failed", e); finish("无法投屏：${e.localizedMessage}") }
        return START_NOT_STICKY
    }

    private fun acquirePowerLocks() {
        runCatching {
            val wifiManager = applicationContext.getSystemService(WIFI_SERVICE) as WifiManager
            @Suppress("DEPRECATION")
            val mode = if (Build.VERSION.SDK_INT >= 29) WifiManager.WIFI_MODE_FULL_LOW_LATENCY else WifiManager.WIFI_MODE_FULL_HIGH_PERF
            wifiLock = wifiManager.createWifiLock(mode, "LanMirror:LowLatencyWifi").apply {
                setReferenceCounted(false)
                acquire()
            }
        }
        runCatching {
            val powerManager = getSystemService(POWER_SERVICE) as PowerManager
            wakeLock = powerManager.newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "LanMirror:ProjectionCpu").apply {
                setReferenceCounted(false)
                acquire(12 * 60 * 60 * 1000L)
            }
        }
    }

    private fun releasePowerLocks() {
        runCatching { wifiLock?.takeIf { it.isHeld }?.release() }; wifiLock = null
        runCatching { wakeLock?.takeIf { it.isHeld }?.release() }; wakeLock = null
    }

    private fun applyAudioRoute(route: String) {
        if (route == "computer") {
            if (previousMediaVolume == null) previousMediaVolume = audioManager.getStreamVolume(AudioManager.STREAM_MUSIC)
            audioManager.setStreamVolume(AudioManager.STREAM_MUSIC, 0, 0)
        } else if (route == "phone") restorePhoneVolume()
    }

    private fun restorePhoneVolume() {
        previousMediaVolume?.let { original ->
            if (audioManager.getStreamVolume(AudioManager.STREAM_MUSIC) == 0)
                audioManager.setStreamVolume(AudioManager.STREAM_MUSIC, original, 0)
        }
        previousMediaVolume = null
    }

    private fun finish(message: String) {
        if (closing) return
        status = message
        stopSelf()
    }

    private fun readBatteryTelemetry(): Triple<Int, Boolean, Int> {
        val intent = runCatching { registerReceiver(null, IntentFilter(Intent.ACTION_BATTERY_CHANGED)) }.getOrNull() ?: return Triple(-1, false, -999)
        val level = intent.getIntExtra(BatteryManager.EXTRA_LEVEL, -1)
        val scale = intent.getIntExtra(BatteryManager.EXTRA_SCALE, 100).coerceAtLeast(1)
        val pct = if (level >= 0) (level * 100 / scale).coerceIn(0, 100) else -1
        val plugged = intent.getIntExtra(BatteryManager.EXTRA_PLUGGED, 0) != 0
        val temp = intent.getIntExtra(BatteryManager.EXTRA_TEMPERATURE, -999)
        return Triple(pct, plugged, temp)
    }

    private fun receiveFileFromPc(current: Session, fileId: String, rawName: String) {
        val safeName = rawName.replace(Regex("[\\\\/:*?\"<>|]"), "_").trim().ifEmpty { "LanMirror-${System.currentTimeMillis()}" }
        try {
            if (Build.VERSION.SDK_INT >= 29) {
                val values = ContentValues().apply {
                    put(MediaStore.Downloads.DISPLAY_NAME, safeName)
                    put(MediaStore.Downloads.RELATIVE_PATH, "${Environment.DIRECTORY_DOWNLOADS}/LanMirror")
                    put(MediaStore.Downloads.IS_PENDING, 1)
                }
                val uri = contentResolver.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, values) ?: throw IllegalStateException("无法创建下载文件")
                try {
                    contentResolver.openOutputStream(uri)?.use { out -> Pairing.downloadFile(current, fileId, out) }
                        ?: throw IllegalStateException("无法写入文件")
                    values.clear(); values.put(MediaStore.Downloads.IS_PENDING, 0)
                    contentResolver.update(uri, values, null, null)
                } catch (e: Exception) {
                    runCatching { contentResolver.delete(uri, null, null) }
                    throw e
                }
            } else {
                @Suppress("DEPRECATION")
                val dir = File(Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_DOWNLOADS), "LanMirror").apply { mkdirs() }
                val dest = File(dir, safeName)
                FileOutputStream(dest).use { out -> Pairing.downloadFile(current, fileId, out) }
                MediaScannerConnection.scanFile(this, arrayOf(dest.absolutePath), null, null)
            }
            main.post { Toast.makeText(this, "已收到电脑文件：$safeName（在 Download/LanMirror）", Toast.LENGTH_LONG).show() }
        } catch (e: Exception) {
            Log.w("LanMirror", "Receive file failed", e)
            main.post { Toast.makeText(this, "接收电脑文件失败：${e.localizedMessage}", Toast.LENGTH_SHORT).show() }
        }
    }

    private fun scheduleReconnect(reason: String) {
        val current = session
        if (closing || !active || projection == null || current == null || reconnectAttempts >= 3) {
            main.post { finish("投屏连接中断：${reason.take(160)}\n请刷新电脑二维码后重连") }
            return
        }
        reconnectAttempts++
        val attempt = reconnectAttempts
        status = "网络波动，正在自动重连（$attempt/3）…"
        main.postDelayed({
            if (!closing && active && session === current) {
                runCatching {
                    stream?.stopStream()
                    stream?.startStream(current.streamUrl)
                }.onFailure { err ->
                    scheduleReconnect(err.localizedMessage ?: reason)
                }
            }
        }, 2000L * attempt)
    }

    override fun onDestroy() {
        closing = true; active = false; currentSession = null
        main.removeCallbacksAndMessages(null)
        runCatching { activeControlConnection?.disconnect() }; activeControlConnection = null
        controlThread?.interrupt(); controlThread = null
        releasePowerLocks()
        ControlAccessibilityService.instance?.setDimmed(false)
        ControlAccessibilityService.instance?.cancelTouch()
        ControlAccessibilityService.instance?.browser?.setEnabled(false)
        restorePhoneVolume()
        runCatching { stream?.release() }; stream = null
        runCatching { projection?.stop() }; projection = null
        session?.let { s -> Thread { Pairing.release(s) }.start() }; session = null
        if (status == "正在投屏" || status == "正在连接电脑…" || status.startsWith("网络波动")) status = "投屏已停止，可重新扫码连接"
        stopForeground(STOP_FOREGROUND_REMOVE)
        super.onDestroy()
    }
    override fun onConnectionStarted(url: String) { status = "正在连接电脑…" }
    override fun onConnectionSuccess() {
        reconnectAttempts = 0
        status = "正在投屏"
        tuneRtspTcpSocket(stream)
    }

    private fun tuneRtspTcpSocket(rtsp: RtspStream?) {
        if (rtsp == null) return
        runCatching {
            fun getFieldValue(target: Any, name: String): Any? {
                var cls: Class<*>? = target.javaClass
                while (cls != null) {
                    val field = runCatching { cls.getDeclaredField(name) }.getOrNull()
                    if (field != null) {
                        field.isAccessible = true
                        return field.get(target)
                    }
                    cls = cls.superclass
                }
                return null
            }
            val rtspClient = getFieldValue(rtsp, "rtspClient") ?: return
            val streamSocket = getFieldValue(rtspClient, "socket") ?: return
            val javaSocket = getFieldValue(streamSocket, "socket") as? java.net.Socket ?: return
            javaSocket.tcpNoDelay = true
            runCatching { javaSocket.trafficClass = 0x88 } // DSCP AF41 -> Wi-Fi WMM AC_VI low-latency priority
            Log.i("LanMirror", "RTSP TCP socket tuned: tcpNoDelay=${javaSocket.tcpNoDelay}, trafficClass=${javaSocket.trafficClass}")
        }.onFailure { err ->
            Log.w("LanMirror", "Unable to tune RTSP TCP socket: ${err.message}")
        }
    }
    override fun onConnectionFailed(reason: String) {
        Log.e("LanMirror", "Streaming connection failed: $reason")
        scheduleReconnect(reason)
    }
    override fun onDisconnect() { if (!closing) scheduleReconnect("连接已断开") }
    override fun onAuthError() { main.post { finish("连接授权已失效，请重新扫码") } }
    override fun onAuthSuccess() = Unit
    override fun onNewBitrate(bitrate: Long) = Unit
}
