package local.lanmirror

import android.accessibilityservice.AccessibilityService
import android.accessibilityservice.GestureDescription
import android.graphics.Path
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.util.DisplayMetrics
import android.view.WindowManager
import android.view.accessibility.AccessibilityNodeInfo

data class BrowseInfo(val state: String = "off", val seconds: Int = 0, val kind: String = "unknown")

class DouyinBrowser(private val service: AccessibilityService) {
    private val main = Handler(Looper.getMainLooper())
    private val deadline = BrowseDeadline()
    private var enabled = false
    private var paused = false
    private var busy = false
    private var blocked = false
    @Volatile var info = BrowseInfo()
        private set
    private data class Page(val key: String, val kind: String, val room: Boolean)

    private val tick = object : Runnable {
        override fun run() {
            if (!enabled || !ProjectionService.active) { setEnabled(false); return }
            if (paused || busy) {
                deadline.reset()
                info = BrowseInfo(if (busy) "next" else if (blocked) "blocked" else "paused")
            } else {
                val page = page()
                val seconds = deadline.remaining(page?.key, false, SystemClock.uptimeMillis())
                info = if (page == null) BrowseInfo("outside") else BrowseInfo("running", seconds ?: deadline.durationSeconds, page.kind)
                if (seconds == 0) next(false)
            }
            main.postDelayed(this, 1000)
        }
    }

    fun setDuration(seconds: Int) {
        deadline.durationSeconds = seconds
    }

    fun togglePause() {
        if (!enabled) return
        pause(!paused)
    }

    fun setEnabled(value: Boolean) {
        main.removeCallbacksAndMessages(null)
        enabled = value; paused = false; busy = false; blocked = false
        deadline.reset(); info = BrowseInfo(if (value) "outside" else "off")
        if (value) main.post(tick)
    }

    fun pause(value: Boolean) {
        if (!enabled) return
        paused = value; blocked = false; deadline.reset()
        info = BrowseInfo(if (value) "paused" else "outside")
    }

    fun pageScrolled() { if (!busy) deadline.reset() }

    fun next(afterSave: Boolean = true) {
        if (busy) return
        if (!enabled) {
            busy = true
            advance(0, false, afterSave, oneShot = true)
            return
        }
        paused = false; blocked = false; busy = true; deadline.reset()
        info = BrowseInfo("next")
        advance(0, false, afterSave, oneShot = false)
    }

    private fun advance(attempt: Int, exitedRoom: Boolean, dismissPanel: Boolean, oneShot: Boolean) {
        if ((!oneShot && (!enabled || paused))) { busy = false; return }
        val page = page()
        if (page?.room == true && !exitedRoom) {
            service.performGlobalAction(AccessibilityService.GLOBAL_ACTION_BACK)
            main.postDelayed({ advance(attempt + 1, true, false, oneShot) }, 550)
            return
        }
        if (page == null && dismissPanel && attempt == 0 && service.rootInActiveWindow?.packageName?.toString() in setOf("com.ss.android.ugc.aweme", "com.ss.android.ugc.aweme.lite")) {
            service.performGlobalAction(AccessibilityService.GLOBAL_ACTION_BACK)
            main.postDelayed({ advance(attempt + 1, exitedRoom, false, oneShot) }, 400)
            return
        }
        if (page != null && !page.room) {
            val metrics = DisplayMetrics()
            @Suppress("DEPRECATION") (service.getSystemService(WindowManager::class.java)).defaultDisplay.getRealMetrics(metrics)
            val x = metrics.widthPixels * .5f
            val path = Path().apply { moveTo(x, metrics.heightPixels * .78f); lineTo(x, metrics.heightPixels * .25f) }
            val accepted = service.dispatchGesture(GestureDescription.Builder().addStroke(GestureDescription.StrokeDescription(path, 0, 260)).build(),
                object : AccessibilityService.GestureResultCallback() {
                    override fun onCompleted(gestureDescription: GestureDescription?) { main.postDelayed({ finishNext(true, oneShot) }, 450) }
                    override fun onCancelled(gestureDescription: GestureDescription?) { finishNext(false, oneShot) }
                }, main)
            if (!accepted) finishNext(false, oneShot)
            return
        }
        if (attempt < 10) main.postDelayed({ advance(attempt + 1, exitedRoom, false, oneShot) }, 300)
        else finishNext(false, oneShot)
    }

    private fun finishNext(success: Boolean, oneShot: Boolean = false) {
        busy = false
        if (oneShot || !enabled) return
        deadline.reset()
        if (!success) { paused = true; blocked = true }
        info = BrowseInfo(if (success) "outside" else "blocked")
    }

    private fun page(): Page? {
        val root = service.rootInActiveWindow ?: return null
        if (root.packageName?.toString() !in setOf("com.ss.android.ugc.aweme", "com.ss.android.ugc.aweme.lite")) return null
        val nodes = mutableListOf<AccessibilityNodeInfo>()
        var visited = 0
        fun visit(node: AccessibilityNodeInfo, depth: Int) {
            if (depth > 30 || visited++ >= 1200) return
            if (node.isVisibleToUser) nodes.add(node)
            for (i in 0 until node.childCount) node.getChild(i)?.let { visit(it, depth + 1) }
        }
        visit(root, 0)
        val labels = nodes.flatMap { listOfNotNull(it.text?.toString(), it.contentDescription?.toString()) }
        if (nodes.any { it.className?.toString()?.endsWith("EditText") == true } ||
            labels.any { it in setOf("分享给", "分享至", "复制链接", "分享链接", "全部评论", "清屏", "直播设置") || it.matches(Regex(".*\\d+条评论.*")) }) return null
        val action = douyinLiveAction(labels)
        val kind = if (action == "enter") "live" else douyinKind(ControlAccessibilityService.instance?.inspector?.activity.orEmpty(), labels)
        val room = kind == "live" && action != "enter"
        if (room) return Page("room:${root.windowId}", "live", true)
        val share = nodes.any { isDouyinShareLabel(it.contentDescription?.toString().orEmpty(), it.text?.toString().orEmpty()) }
        if (!share && action != "enter") return null
        val identity = nodes.filter { node -> node.viewIdResourceName?.let {
            it.endsWith("/title") || it.endsWith("/desc") || it.endsWith("/user_avatar") || it.endsWith("/2v4")
        } == true }.map { (it.text?.toString().orEmpty() + it.contentDescription?.toString().orEmpty()).take(1500) }.filter { it.isNotBlank() }
        if (identity.isEmpty()) return if (action == "enter") Page("preview:${root.windowId}", "live", false) else null
        return Page(kind + ":" + identity.joinToString("|"), kind, false)
    }
}
