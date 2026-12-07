package local.lanmirror

import android.accessibilityservice.AccessibilityService
import android.accessibilityservice.GestureDescription
import android.content.ClipboardManager
import android.graphics.Color
import android.graphics.PixelFormat
import android.graphics.Rect
import android.graphics.Path
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.util.Log
import android.view.Gravity
import android.view.WindowManager
import android.view.accessibility.AccessibilityNodeInfo
import androidx.appcompat.widget.AppCompatTextView
import org.json.JSONObject

class DouyinInspector(private val service: AccessibilityService) {
    private val main = Handler(Looper.getMainLooper())
    private var callback: ((JSONObject) -> Unit)? = null
    private var request = ""
    private var kind = "unknown"
    private var swipes = 0
    private var nextAction = 0L
    private var allowSwipeAt = 0L
    private var lastCopyBounds: Rect? = null
    private var clipboardWindow: AppCompatTextView? = null
    var activity = ""
    var copiedAfter = 0L
        private set

    fun inspect(id: String, done: (JSONObject) -> Unit) {
        cancel()
        request = id; callback = done; kind = "unknown"; swipes = 0; nextAction = 0; allowSwipeAt = 0; lastCopyBounds = null
        main.postDelayed({ if (request == id && callback != null) finish(error =
            if (kind == "live") "未能自动进入直播间并完成清屏，请手动清屏后重试"
            else "未获取到分享链接，请手动粘贴链接") }, 20000)
        val root = service.rootInActiveWindow
        if (root == null) { finish(error = "无法读取页面，请重新开启无障碍服务后重试"); return }
        if (!isDouyin(root)) { finish(error = "当前不是抖音页面，请先打开需要保存的内容"); return }
        val nodes = nodes(root)
        val labels = nodes.flatMap { listOfNotNull(it.text?.toString(), it.contentDescription?.toString()) }
        kind = douyinKind(activity, labels)
        if (kind == "live" || douyinLiveAction(labels) == "enter") {
            kind = "live"; prepareLive(id, 0); return
        }
        if (copyLink(nodes, requireStable = false)) return
        if (nodes.any { it.text?.toString() in setOf("分享给", "分享至") }) {
            allowSwipeAt = SystemClock.uptimeMillis() + 300
            waitForCopy(id, 0)
            return
        }
        val share = nodes.firstOrNull { node ->
            node.isVisibleToUser && isDouyinShareLabel(node.contentDescription?.toString().orEmpty(), node.text?.toString().orEmpty())
        }
        if (share == null || !click(share)) { finish(error = "未找到分享入口，请粘贴抖音分享链接"); return }
        val now = SystemClock.uptimeMillis()
        // Wait for the share sheet slide-up animation before polling so we never tap mid-animation coordinates.
        nextAction = now + 550
        allowSwipeAt = now + 1100
        waitForCopy(id, 0)
    }

    private fun prepareLive(id: String, attempt: Int) {
        if (request != id || callback == null) return
        val root = service.rootInActiveWindow
        if (root != null && isDouyin(root)) {
            val current = nodes(root).filter { it.isVisibleToUser }
            val action = douyinLiveAction(current.flatMap { listOfNotNull(it.text?.toString(), it.contentDescription?.toString()) })
            if (action == "ready") {
                main.postDelayed({ if (request == id && callback != null) finish() }, 250)
                return
            }
            if (action != "" && SystemClock.uptimeMillis() >= nextAction) {
                val target = current.firstOrNull { douyinLiveAction(listOf(it.text?.toString().orEmpty(), it.contentDescription?.toString().orEmpty())) == action }
                if (target != null && click(target)) nextAction = SystemClock.uptimeMillis() + 650
            }
        }
        if (attempt < 90) main.postDelayed({ prepareLive(id, attempt + 1) }, 180)
        else finish(error = "未找到直播清屏入口，请手动清屏后重试")
    }

    private fun waitForCopy(id: String, attempt: Int) {
        main.postDelayed({
            if (request != id || callback == null) return@postDelayed
            val root = service.rootInActiveWindow
            val now = SystemClock.uptimeMillis()
            if (root != null && isDouyin(root) && now >= nextAction) {
                val current = nodes(root)
                if (copyLink(current, requireStable = true)) return@postDelayed
                if (lastCopyBounds != null) {
                    // Copy button is visible and still settling; check again on the next 150ms tick before swiping.
                } else if (swipes < 6 && now >= allowSwipeAt) {
                    val metrics = service.resources.displayMetrics
                    val row = current.filter { node ->
                        val bounds = Rect().also(node::getBoundsInScreen)
                        node.isVisibleToUser && node.isScrollable && bounds.top > metrics.heightPixels * .75 && bounds.width() > metrics.widthPixels * .6
                    }.maxByOrNull { node -> Rect().also(node::getBoundsInScreen).top }
                    if (row != null) {
                        val bounds = Rect().also(row::getBoundsInScreen)
                        val path = Path().apply { moveTo(bounds.right - bounds.width() * .1f, bounds.exactCenterY()); lineTo(bounds.exactCenterX(), bounds.exactCenterY()) }
                        service.dispatchGesture(GestureDescription.Builder().addStroke(GestureDescription.StrokeDescription(path, 0, 280)).build(), null, null)
                        swipes++
                        nextAction = now + 650
                        allowSwipeAt = now + 850
                    }
                }
            }
            if (attempt < 95) waitForCopy(id, attempt + 1)
            else finish(error = "未找到复制链接按钮，请手动粘贴分享链接")
        }, 150)
    }

    private fun copyLink(nodes: List<AccessibilityNodeInfo>, requireStable: Boolean = true): Boolean {
        val node = nodes.firstOrNull { it.isVisibleToUser && isDouyinCopyLabel(it.contentDescription?.toString().orEmpty(), it.text?.toString().orEmpty()) }
        if (node == null) {
            lastCopyBounds = null
            return false
        }
        val bounds = Rect().also(node::getBoundsInScreen)
        if (bounds.isEmpty) return false
        if (requireStable && lastCopyBounds != bounds) {
            lastCopyBounds = bounds
            return false
        }
        lastCopyBounds = null
        copiedAfter = System.currentTimeMillis()
        Log.i("LanMirror", "DouyinInspector tapping copyLink at $bounds")
        return click(node, true)
    }

    fun captured(text: String?, fresh: Boolean) {
        if (callback == null) return
        if (!fresh || text == null || !text.contains(Regex("https://(?:[A-Za-z0-9-]+\\.)?(?:douyin|iesdouyin)\\.com/")))
            finish(error = "未读取到刚复制的抖音链接，请手动粘贴分享链接")
        else finish(text.take(2000))
    }

    private fun finish(text: String = "", error: String = "") {
        val done = callback ?: return
        callback = null
        closeClipboardWindow()
        done(JSONObject().put("requestId", request).put("kind", kind).put("shareText", text).put("error", error))
    }
    fun cancel() { callback = null; main.removeCallbacksAndMessages(null); closeClipboardWindow() }
    private fun closeClipboardWindow() {
        clipboardWindow?.let { service.getSystemService(WindowManager::class.java).removeView(it) }
        clipboardWindow = null
    }
    private fun captureClipboard(id: String, retry: Int = 0) {
        if (request != id || callback == null || !ProjectionService.active) return
        val window = object : AppCompatTextView(service) {
            private var handled = false
            override fun onWindowFocusChanged(hasWindowFocus: Boolean) {
                super.onWindowFocusChanged(hasWindowFocus)
                if (hasWindowFocus && !handled) {
                    handled = true
                    main.postDelayed({
                        if (request != id || callback == null || clipboardWindow !== this) return@postDelayed
                        val clip = service.getSystemService(ClipboardManager::class.java).primaryClip
                        val text = clip?.takeIf { it.itemCount > 0 }?.getItemAt(0)?.coerceToText(service)?.toString()
                        val ts = clip?.description?.timestamp ?: -1L
                        val fresh = clip != null && ts >= copiedAfter - 1000
                        val valid = fresh && text != null && text.contains(Regex("https://(?:[A-Za-z0-9-]+\\.)?(?:douyin|iesdouyin)\\.com/"))
                        Log.i("LanMirror", "DouyinInspector clip retry=$retry hasClip=${clip != null} ts=$ts copiedAfter=$copiedAfter fresh=$fresh valid=$valid")
                        if (valid || retry >= 2) {
                            captured(text, fresh)
                        } else {
                            // Release focus back to Douyin so its async short-link copy can complete, then probe again.
                            closeClipboardWindow()
                            main.postDelayed({ captureClipboard(id, retry + 1) }, 700)
                        }
                    }, 150)
                }
            }
        }
        window.text = "读取链接…"
        window.textSize = 12f
        window.setTextColor(Color.WHITE)
        window.setBackgroundColor(Color.rgb(30, 41, 59))
        window.gravity = Gravity.CENTER
        val density = service.resources.displayMetrics.density
        val params = WindowManager.LayoutParams(
            (136 * density).toInt(), (34 * density).toInt(),
            WindowManager.LayoutParams.TYPE_ACCESSIBILITY_OVERLAY,
            WindowManager.LayoutParams.FLAG_NOT_TOUCH_MODAL,
            PixelFormat.TRANSLUCENT
        )
        params.gravity = Gravity.TOP or Gravity.CENTER_HORIZONTAL
        params.y = (56 * density).toInt()
        clipboardWindow = window
        service.getSystemService(WindowManager::class.java).addView(window, params)
        main.postDelayed({
            if (request == id && callback != null && clipboardWindow === window) {
                if (retry < 2) {
                    closeClipboardWindow()
                    main.postDelayed({ captureClipboard(id, retry + 1) }, 500)
                } else {
                    finish(error = "未能获得读取分享链接的窗口焦点，请手动粘贴链接")
                }
            }
        }, 1200)
    }
    private fun isDouyin(node: AccessibilityNodeInfo) = node.packageName?.toString() in setOf("com.ss.android.ugc.aweme", "com.ss.android.ugc.aweme.lite")
    private fun nodes(root: AccessibilityNodeInfo): List<AccessibilityNodeInfo> {
        val result = mutableListOf<AccessibilityNodeInfo>()
        var visited = 0
        fun visit(node: AccessibilityNodeInfo, depth: Int) {
            if (depth > 30 || visited++ >= 1200) return
            if (node.isVisibleToUser) result.add(node)
            for (i in 0 until node.childCount) node.getChild(i)?.let { visit(it, depth + 1) }
        }
        visit(root, 0)
        return result
    }
    private fun click(node: AccessibilityNodeInfo, copying: Boolean = false): Boolean {
        val bounds = Rect().also(node::getBoundsInScreen)
        if (!node.isVisibleToUser || bounds.isEmpty) return false
        val id = request
        val path = Path().apply { moveTo(bounds.exactCenterX(), bounds.exactCenterY()) }
        return service.dispatchGesture(GestureDescription.Builder().addStroke(GestureDescription.StrokeDescription(path, 0, 70)).build(),
            object : AccessibilityService.GestureResultCallback() {
                override fun onCompleted(gestureDescription: GestureDescription?) {
                    if (copying) main.postDelayed({
                        captureClipboard(id, 0)
                    }, 950)
                }
                override fun onCancelled(gestureDescription: GestureDescription?) {
                    if (request == id) finish(error = "页面操作被打断，请关闭菜单后重试")
                }
            }, main)
    }
}
