package local.lanmirror

class BrowseDeadline(defaultSeconds: Int = 15) {
    private var page: String? = null
    private var started = 0L
    var durationSeconds: Int = defaultSeconds.coerceIn(3, 120)
        set(value) {
            field = value.coerceIn(3, 120)
            reset()
        }
    fun reset() { page = null }
    fun remaining(key: String?, paused: Boolean, now: Long): Int? {
        if (key.isNullOrEmpty() || paused) { reset(); return null }
        if (key != page) { page = key; started = now }
        val durationMs = durationSeconds * 1000L
        return ((durationMs - (now - started)).coerceAtLeast(0) + 999).div(1000).toInt()
    }
}
