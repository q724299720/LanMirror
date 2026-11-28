package local.lanmirror

import android.accessibilityservice.AccessibilityService
import android.accessibilityservice.GestureDescription
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Intent
import android.content.res.Configuration
import android.graphics.Path
import android.graphics.Rect
import android.os.Bundle
import android.util.DisplayMetrics
import android.view.WindowManager
import android.view.accessibility.AccessibilityEvent
import android.view.accessibility.AccessibilityNodeInfo
import org.json.JSONObject

class ControlAccessibilityService : AccessibilityService() {
    companion object {
        @Volatile var instance: ControlAccessibilityService? = null
            private set
    }
    private var stroke: GestureDescription.StrokeDescription? = null
    private var screenSize = 0 to 0
    private val brightness by lazy { PhoneBrightness(this) }
    val dimmed get() = brightness.active
    val canDim get() = android.provider.Settings.System.canWrite(this)
    fun setDimmed(enabled: Boolean) = brightness.setDimmed(enabled)
    private val touch = ContinuousTouch { segment, done -> submit(segment, done) }
    val inspector by lazy { DouyinInspector(this) }
    val browser by lazy { DouyinBrowser(this) }
    override fun onServiceConnected() { setDimmed(false); instance = this }
    override fun onAccessibilityEvent(event: AccessibilityEvent?) {
        if (event?.packageName?.toString() in setOf("com.ss.android.ugc.aweme", "com.ss.android.ugc.aweme.lite") &&
            event?.className?.toString()?.endsWith("Activity") == true) inspector.activity = event.className.toString()
        if (event?.eventType == AccessibilityEvent.TYPE_VIEW_SCROLLED && event.packageName?.toString() in setOf("com.ss.android.ugc.aweme", "com.ss.android.ugc.aweme.lite")) {
            val bounds = Rect().also { event.source?.getBoundsInScreen(it) }
            val metrics = resources.displayMetrics
            if (bounds.width() > metrics.widthPixels * .75 && bounds.height() > metrics.heightPixels * .6 && bounds.top < metrics.heightPixels * .25) browser.pageScrolled()
        }
    }
    override fun onInterrupt() { setDimmed(false); cancelTouch(); browser.setEnabled(false) }
    override fun onConfigurationChanged(newConfig: Configuration) { cancelTouch(); super.onConfigurationChanged(newConfig) }
    override fun onUnbind(intent: Intent?): Boolean { setDimmed(false); cancelTouch(); browser.setEnabled(false); if (instance === this) instance = null; return super.onUnbind(intent) }
    override fun onDestroy() { setDimmed(false); cancelTouch(); browser.setEnabled(false); if (instance === this) instance = null; super.onDestroy() }

    fun cancelTouch() { touch.cancel(); inspector.cancel() }

    fun execute(command: JSONObject, videoWidth: Int, videoHeight: Int) {
        if (!ProjectionService.active) return
        val action = command.optString("action")
        when (action) {
            "dim" -> setDimmed(command.optBoolean("enabled"))
            "browse" -> browser.setEnabled(command.optBoolean("enabled"))
            "browse-pause" -> browser.pause(command.optBoolean("enabled"))
            "browse-toggle-pause" -> browser.togglePause()
            "browse-config" -> browser.setDuration(command.optInt("seconds", 15))
            "next" -> { cancelTouch(); browser.next() }
            "back" -> { cancelTouch(); performGlobalAction(GLOBAL_ACTION_BACK) }
            "home" -> { cancelTouch(); performGlobalAction(GLOBAL_ACTION_HOME) }
            "recents" -> { cancelTouch(); performGlobalAction(GLOBAL_ACTION_RECENTS) }
            "notifications" -> { cancelTouch(); performGlobalAction(GLOBAL_ACTION_NOTIFICATIONS) }
            "text" -> inputText(command.optString("text"))
            "pinch" -> {
                cancelTouch()
                val metrics = DisplayMetrics()
                @Suppress("DEPRECATION") (getSystemService(WINDOW_SERVICE) as WindowManager).defaultDisplay.getRealMetrics(metrics)
                val sw = metrics.widthPixels.toFloat()
                val sh = metrics.heightPixels.toFloat()
                if (sw <= 0f || sh <= 0f) return
                val mapped = mapVideoPoint(command.optDouble("x", 0.5), command.optDouble("y", 0.5), videoWidth, videoHeight, metrics.widthPixels, metrics.heightPixels)
                val cx = (mapped?.first ?: (sw * 0.5f)).coerceIn(sw * 0.25f, sw * 0.75f)
                val cy = (mapped?.second ?: (sh * 0.5f)).coerceIn(sh * 0.25f, sh * 0.75f)
                val spanNear = minOf(sw, sh) * 0.08f
                val spanFar = minOf(sw, sh) * 0.28f
                val zoomIn = command.optDouble("dy", 1.0) >= 0
                val d0 = if (zoomIn) spanNear else spanFar
                val d1 = if (zoomIn) spanFar else spanNear
                val p1 = Path().apply { moveTo(cx, cy - d0); lineTo(cx, cy - d1) }
                val p2 = Path().apply { moveTo(cx, cy + d0); lineTo(cx, cy + d1) }
                val gesture = GestureDescription.Builder()
                    .addStroke(GestureDescription.StrokeDescription(p1, 0, 240))
                    .addStroke(GestureDescription.StrokeDescription(p2, 0, 240))
                    .build()
                dispatchGesture(gesture, null, null)
            }
            "scroll" -> {
                cancelTouch()
                val metrics = DisplayMetrics()
                @Suppress("DEPRECATION") (getSystemService(WINDOW_SERVICE) as WindowManager).defaultDisplay.getRealMetrics(metrics)
                val sw = metrics.widthPixels.toFloat()
                val sh = metrics.heightPixels.toFloat()
                if (sw <= 0f || sh <= 0f) return
                val mapped = mapVideoPoint(command.optDouble("x", 0.5), command.optDouble("y", 0.5), videoWidth, videoHeight, metrics.widthPixels, metrics.heightPixels)
                val cx = (mapped?.first ?: (sw * 0.5f)).coerceIn(sw * 0.1f, sw * 0.9f)
                val dy = command.optDouble("dy", 1.0)
                val startY = if (dy >= 0) sh * 0.72f else sh * 0.28f
                val endY = if (dy >= 0) sh * 0.26f else sh * 0.74f
                val path = Path().apply { moveTo(cx, startY); lineTo(cx, endY) }
                val gesture = GestureDescription.Builder().addStroke(GestureDescription.StrokeDescription(path, 0, 220)).build()
                dispatchGesture(gesture, null, null)
            }
            "cancel" -> touch.offer(TouchInput(action, command.optLong("touchId")))
            "down", "move", "up" -> {
                val metrics = DisplayMetrics()
                @Suppress("DEPRECATION") (getSystemService(WINDOW_SERVICE) as WindowManager).defaultDisplay.getRealMetrics(metrics)
                val size = metrics.widthPixels to metrics.heightPixels
                if (size != screenSize) { cancelTouch(); screenSize = size; if (action != "down") return }
                val point = mapVideoPoint(command.optDouble("x"), command.optDouble("y"), videoWidth, videoHeight, size.first, size.second)
                if (point == null) { cancelTouch(); return }
                touch.offer(TouchInput(action, command.optLong("touchId"), point.first, point.second))
            }
        }
    }

    private fun submit(segment: TouchSegment, done: (Boolean) -> Unit) {
        val path = Path().apply { moveTo(segment.from.first, segment.from.second); lineTo(segment.to.first, segment.to.second) }
        val next = try {
            if (segment.starts) GestureDescription.StrokeDescription(path, 0, segment.duration, segment.continues)
            else stroke?.continueStroke(path, 0, segment.duration, segment.continues)
        } catch (_: IllegalStateException) { null }
        if (next == null) { stroke = null; done(false); return }
        val gesture = GestureDescription.Builder().addStroke(next).build()
        val accepted = dispatchGesture(gesture, object : GestureResultCallback() {
            override fun onCompleted(gestureDescription: GestureDescription?) {
                stroke = if (segment.continues) next else null
                done(true)
            }
            override fun onCancelled(gestureDescription: GestureDescription?) { stroke = null; done(false) }
        }, null)
        if (!accepted) { stroke = null; done(false) }
    }

    private fun inputText(text: String) {
        if (text.isEmpty()) return
        runCatching {
            getSystemService(ClipboardManager::class.java)?.setPrimaryClip(ClipData.newPlainText("LanMirror", text))
        }
        val target = findEditableNode() ?: return
        val existing = target.text?.toString().orEmpty()
        val combined = if (existing.isEmpty() || target.isShowingHintText) text else existing + text
        val args = Bundle().apply { putCharSequence(AccessibilityNodeInfo.ACTION_ARGUMENT_SET_TEXT_CHARSEQUENCE, combined) }
        if (!target.performAction(AccessibilityNodeInfo.ACTION_SET_TEXT, args)) {
            target.performAction(AccessibilityNodeInfo.ACTION_PASTE)
        }
    }

    private fun findEditableNode(): AccessibilityNodeInfo? {
        findFocus(AccessibilityNodeInfo.FOCUS_INPUT)?.takeIf { it.isEditable }?.let { return it }
        val root = rootInActiveWindow ?: return null
        var fallback: AccessibilityNodeInfo? = null
        var visited = 0
        fun search(node: AccessibilityNodeInfo, depth: Int): AccessibilityNodeInfo? {
            if (depth > 25 || visited++ >= 600) return null
            if (node.isVisibleToUser && node.isEditable) {
                if (node.isFocused) return node
                if (fallback == null) fallback = node
            }
            for (i in 0 until node.childCount) {
                node.getChild(i)?.let { child -> search(child, depth + 1)?.let { return it } }
            }
            return null
        }
        return search(root, 0) ?: fallback
    }
}
