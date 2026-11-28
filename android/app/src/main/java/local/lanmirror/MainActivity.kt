package local.lanmirror

import android.Manifest
import android.app.Activity
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.media.projection.MediaProjectionManager
import android.media.projection.MediaProjectionConfig
import android.provider.Settings
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.view.Gravity
import android.widget.ArrayAdapter
import android.widget.Button
import android.widget.CheckBox
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.Spinner
import android.widget.TextView
import android.widget.Toast
import androidx.appcompat.app.AppCompatActivity
import com.journeyapps.barcodescanner.ScanContract
import com.journeyapps.barcodescanner.ScanOptions
import java.util.UUID

class MainActivity : AppCompatActivity() {
    private lateinit var status: TextView
    private lateinit var scan: Button
    private lateinit var quickConnect: Button
    private lateinit var usbConnect: Button
    private lateinit var sendFileToPc: Button
    private lateinit var stop: Button
    private lateinit var controlStatus: TextView
    private lateinit var audio: CheckBox
    private lateinit var qualitySpinner: Spinner
    private val qualityKeys = arrayOf("smooth", "balanced", "hd")
    private val qualityLabels = arrayOf("画质：流畅省电（720p · 30fps · 2M）", "画质：均衡高清（1280p · 60fps · 4M）", "画质：超清高码（1280p · 60fps · 6.5M）")
    private var pendingAudio = false
    private var pendingQuality = "balanced"
    private var pairing = false
    private var pending: Session? = null
    private var pendingDirectHost: DiscoveredHost? = null
    private var pendingDirectUsb = false
    @Volatile private var discoveredHost: DiscoveredHost? = null
    private val prefs by lazy { getSharedPreferences("lanmirror-prefs", Context.MODE_PRIVATE) }
    private val deviceId: String by lazy {
        prefs.getString("deviceId", null) ?: UUID.randomUUID().toString().also { prefs.edit().putString("deviceId", it).apply() }
    }
    private val deviceName: String get() = "${Build.MANUFACTURER} ${Build.MODEL}".trim().take(48)
    private val discovery = LanDiscovery { host ->
        discoveredHost = host
        handler.post { updateQuickConnectButton() }
    }
    private val handler = Handler(Looper.getMainLooper())
    private val update = object : Runnable {
        override fun run() {
            if (!pairing && pending == null && status.text.toString() != ProjectionService.status) status.text = ProjectionService.status
            scan.isEnabled = !pairing && pending == null && !ProjectionService.active
            usbConnect.isEnabled = !pairing && pending == null && !ProjectionService.active
            sendFileToPc.isEnabled = ProjectionService.active && ProjectionService.currentSession != null
            stop.isEnabled = ProjectionService.active
            audio.isEnabled = Build.VERSION.SDK_INT >= 29 && !ProjectionService.active && !pairing && pending == null
            qualitySpinner.isEnabled = !ProjectionService.active && !pairing && pending == null
            updateQuickConnectButton()
            val controlMessage = if (ControlAccessibilityService.instance != null) "电脑控制已开启：投屏时可使用" else "电脑控制未开启"
            if (controlStatus.text.toString() != controlMessage) controlStatus.text = controlMessage
            handler.postDelayed(this, 700)
        }
    }
    private val scanner = registerForActivityResult(ScanContract()) { result ->
        result.contents?.let { pair(it) }
    }
    private val filePicker = registerForActivityResult(androidx.activity.result.contract.ActivityResultContracts.GetContent()) { uri ->
        val session = ProjectionService.currentSession ?: return@registerForActivityResult
        if (uri == null) return@registerForActivityResult
        Thread {
            try {
                val name = queryDisplayName(uri) ?: "phone-${System.currentTimeMillis()}"
                contentResolver.openInputStream(uri)?.use { stream -> Pairing.uploadFile(session, name, stream) }
                    ?: throw IllegalStateException("无法读取所选文件")
                handler.post { Toast.makeText(this, "已发送到电脑：$name", Toast.LENGTH_LONG).show() }
            } catch (e: Exception) {
                handler.post { Toast.makeText(this, "发送失败：${e.localizedMessage}", Toast.LENGTH_LONG).show() }
            }
        }.start()
    }
    private val audioPermission = registerForActivityResult(androidx.activity.result.contract.ActivityResultContracts.RequestPermission()) { granted ->
        if (!granted) {
            audio.isChecked = false
            Toast.makeText(this, "未允许录音权限，本次仅投画面", Toast.LENGTH_LONG).show()
        }
        val direct = pendingDirectHost
        val usb = pendingDirectUsb
        pendingDirectHost = null
        pendingDirectUsb = false
        if (direct != null) connectDirect(direct, usb) else launchScanner()
    }
    private val capture = registerForActivityResult(androidx.activity.result.contract.ActivityResultContracts.StartActivityForResult()) { result ->
        val session = pending
        val shareAudio = pendingAudio
        val quality = pendingQuality
        pending = null
        pendingAudio = false
        if (session != null && result.resultCode == Activity.RESULT_OK && result.data != null) {
            ProjectionService.status = "正在连接电脑…"
            try {
                startForegroundService(Intent(this, ProjectionService::class.java)
                    .putExtra("session", session.toJson()).putExtra("code", result.resultCode).putExtra("data", result.data)
                    .putExtra("audio", shareAudio).putExtra("quality", quality))
            } catch (e: Exception) {
                ProjectionService.status = "无法开始投屏：${e.localizedMessage}"
                Thread { Pairing.release(session) }.start()
            }
        } else if (session != null) {
            ProjectionService.status = "已取消屏幕共享，请重新扫码"
            Thread { Pairing.release(session) }.start()
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        pending = savedInstanceState?.getString("pending")?.let(Session::fromJson)
        pendingAudio = savedInstanceState?.getBoolean("pendingAudio") ?: false
        pendingQuality = savedInstanceState?.getString("pendingQuality") ?: prefs.getString("quality", "balanced") ?: "balanced"
        fun dp(value: Int) = (value * resources.displayMetrics.density).toInt()
        val root = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL; gravity = Gravity.CENTER_VERTICAL
            setPadding(dp(24), dp(32), dp(24), dp(32))
        }
        fun text(value: String, size: Float, gap: Int = 18): TextView = TextView(this).apply {
            text = value; textSize = size
            setPadding(0, 0, 0, dp(gap)); root.addView(this)
        }
        text("局域网投屏", 30f)
        text("把手机屏幕显示在 Windows 电脑上", 17f, 24)
        text("1  手机和电脑连接同一局域网\n2  电脑打开 LanMirror\n3  扫码或点下方一键直连，允许屏幕共享", 16f, 24)
        status = text(ProjectionService.status, 16f, 18)
        audio = CheckBox(this).apply {
            text = "传输手机应用声音（Android 10+）"
            isChecked = savedInstanceState?.getBoolean("audioSelected") ?: (Build.VERSION.SDK_INT >= 29)
            root.addView(this)
        }
        qualitySpinner = Spinner(this).apply {
            adapter = ArrayAdapter(this@MainActivity, android.R.layout.simple_spinner_dropdown_item, qualityLabels)
            val savedQuality = prefs.getString("quality", "balanced")
            setSelection(qualityKeys.indexOf(savedQuality).takeIf { it >= 0 } ?: 1)
            root.addView(this, LinearLayout.LayoutParams(-1, dp(48)))
        }
        quickConnect = Button(this).apply {
            text = "正在搜索局域网电脑…"
            isEnabled = false
            setOnClickListener {
                val target = currentQuickTarget() ?: return@setOnClickListener
                if (audio.isChecked && checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) {
                    pendingDirectHost = target; pendingDirectUsb = false
                    audioPermission.launch(Manifest.permission.RECORD_AUDIO)
                } else connectDirect(target, false)
            }
        }
        root.addView(quickConnect, LinearLayout.LayoutParams(-1, dp(52)))
        usbConnect = Button(this).apply {
            text = "USB 有线极速直连（需电脑开 USB 模式）"
            setOnClickListener {
                val target = DiscoveredHost("USB 电脑", "127.0.0.1", 8787)
                if (audio.isChecked && checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) {
                    pendingDirectHost = target; pendingDirectUsb = true
                    audioPermission.launch(Manifest.permission.RECORD_AUDIO)
                } else connectDirect(target, true)
            }
        }
        root.addView(usbConnect, LinearLayout.LayoutParams(-1, dp(52)))
        scan = Button(this).apply {
            text = "扫码连接电脑"
            setOnClickListener {
                pendingDirectHost = null; pendingDirectUsb = false
                if (audio.isChecked && checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED)
                    audioPermission.launch(Manifest.permission.RECORD_AUDIO)
                else launchScanner()
            }
        }
        root.addView(scan, LinearLayout.LayoutParams(-1, dp(52)))
        sendFileToPc = Button(this).apply {
            text = "发送文件/照片到电脑"
            isEnabled = false
            setOnClickListener { filePicker.launch("*/*") }
        }
        root.addView(sendFileToPc, LinearLayout.LayoutParams(-1, dp(52)))
        stop = Button(this).apply {
            text = "停止投屏"
            setOnClickListener { this@MainActivity.stopService(Intent(this@MainActivity, ProjectionService::class.java)) }
        }
        root.addView(stop, LinearLayout.LayoutParams(-1, dp(52)))
        root.addView(Button(this).apply {
            text = "开启电脑控制（无障碍）"
            setOnClickListener { startActivity(Intent(Settings.ACTION_ACCESSIBILITY_SETTINGS)) }
        }, LinearLayout.LayoutParams(-1, dp(56)))
        controlStatus = text("电脑控制未开启", 14f, 12)
        root.addView(Button(this).apply {
            text = "允许模拟息屏（修改系统设置）"
            setOnClickListener {
                startActivity(Intent(Settings.ACTION_MANAGE_WRITE_SETTINGS, android.net.Uri.parse("package:$packageName")))
            }
        }, LinearLayout.LayoutParams(-1, dp(56)))
        text("\n应用声音需要录音权限，不采集麦克风。\n部分应用禁止共享声音。仅在可信局域网使用。", 13f)
        setContentView(ScrollView(this).apply { isFillViewport = true; addView(root) })
        if (Build.VERSION.SDK_INT >= 33) requestPermissions(arrayOf(Manifest.permission.POST_NOTIFICATIONS), 10)
    }

    private fun currentQuickTarget(): DiscoveredHost? {
        discoveredHost?.let { return it }
        val lastHost = prefs.getString("lastHost", null) ?: return null
        val lastPort = prefs.getInt("lastPort", 8787)
        val lastName = prefs.getString("lastName", lastHost) ?: lastHost
        return DiscoveredHost(lastName, lastHost, lastPort)
    }

    private fun updateQuickConnectButton() {
        val target = currentQuickTarget()
        quickConnect.isEnabled = target != null && !pairing && pending == null && !ProjectionService.active
        quickConnect.text = when {
            discoveredHost != null -> "一键连接：${discoveredHost!!.name}（${discoveredHost!!.host}）"
            target != null -> "一键重连上次电脑（${target.host}）"
            else -> "正在搜索局域网电脑（或直接扫码）"
        }
    }

    private fun selectedQuality(): String {
        val q = qualityKeys.getOrElse(qualitySpinner.selectedItemPosition) { "balanced" }
        prefs.edit().putString("quality", q).apply()
        return q
    }

    private fun rememberHost(host: String, port: Int, name: String) {
        prefs.edit().putString("lastHost", host).putInt("lastPort", port).putString("lastName", name).apply()
    }

    private fun launchScanner() {
        scanner.launch(ScanOptions().setDesiredBarcodeFormats(ScanOptions.QR_CODE)
            .setPrompt("扫描 Windows 投屏应用中的二维码").setBeepEnabled(false).setOrientationLocked(false))
    }

    private fun queryDisplayName(uri: android.net.Uri): String? {
        return runCatching {
            contentResolver.query(uri, arrayOf(android.provider.OpenableColumns.DISPLAY_NAME), null, null, null)?.use { c ->
                if (c.moveToFirst()) c.getString(0) else null
            }
        }.getOrNull()
    }

    private fun connectDirect(target: DiscoveredHost, usb: Boolean = false) {
        if (pairing || pending != null || ProjectionService.active) return
        pairing = true; status.text = if (usb) "正在通过 USB 通道连接电脑…" else "正在请求连接 ${target.name}（请在电脑确认或等待自动放行）…"
        pendingAudio = audio.isChecked && Build.VERSION.SDK_INT >= 29 && checkSelfPermission(Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED
        pendingQuality = selectedQuality()
        Thread {
            try {
                val session = Pairing.requestDirectConnect(target.host, target.port, deviceId, deviceName, usb)
                if (!usb) rememberHost(target.host, target.port, target.name)
                handler.post { startCapturePrompt(session) }
            } catch (e: Exception) {
                handler.post { pairing = false; ProjectionService.status = (if (usb) "USB 连接失败：" else "一键连接失败：") + "${e.localizedMessage}\n可检查连接或改用扫码。" }
            }
        }.start()
    }

    private fun pair(contents: String) {
        if (pairing || pending != null || ProjectionService.active) return
        val code = try { PairCode.parse(contents) } catch (e: Exception) {
            ProjectionService.status = e.localizedMessage ?: "二维码无效"; return
        }
        pairing = true; status.text = "正在连接 ${code.host}…"
        pendingAudio = audio.isChecked && Build.VERSION.SDK_INT >= 29 && checkSelfPermission(Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED
        pendingQuality = selectedQuality()
        Thread {
            try {
                val session = Pairing.connect(code, deviceId, deviceName)
                rememberHost(code.host, code.port, discoveredHost?.takeIf { it.host == code.host }?.name ?: code.host)
                handler.post { startCapturePrompt(session) }
            } catch (e: Exception) {
                handler.post { pairing = false; ProjectionService.status = "连接失败：${e.localizedMessage}\n请检查同一局域网及 Windows 防火墙。" }
            }
        }.start()
    }

    private fun startCapturePrompt(session: Session) {
        pairing = false
        if (isFinishing || isDestroyed) { Thread { Pairing.release(session) }.start(); return }
        pending = session
        status.text = "已连接电脑，请允许系统屏幕共享"
        val manager = getSystemService(MEDIA_PROJECTION_SERVICE) as MediaProjectionManager
        val request = if (Build.VERSION.SDK_INT >= 34) manager.createScreenCaptureIntent(MediaProjectionConfig.createConfigForDefaultDisplay()) else manager.createScreenCaptureIntent()
        capture.launch(request)
    }

    override fun onSaveInstanceState(outState: Bundle) {
        pending?.let { outState.putString("pending", it.toJson()) }
        outState.putBoolean("pendingAudio", pendingAudio)
        outState.putString("pendingQuality", pendingQuality)
        outState.putBoolean("audioSelected", audio.isChecked)
        super.onSaveInstanceState(outState)
    }
    override fun onResume() {
        super.onResume()
        if (!ProjectionService.active) PhoneBrightness(this).setDimmed(false)
        discovery.start()
        handler.post(update)
    }
    override fun onPause() {
        discovery.stop()
        handler.removeCallbacks(update)
        super.onPause()
    }
}
