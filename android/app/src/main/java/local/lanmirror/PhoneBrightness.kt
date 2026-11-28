package local.lanmirror

import android.content.Context
import android.provider.Settings.System

internal class PhoneBrightness(private val context: Context) {
    private val saved = context.getSharedPreferences("brightness-restore", Context.MODE_PRIVATE)
    val active: Boolean get() = saved.contains("level")

    fun setDimmed(enabled: Boolean) {
        if (enabled == active || !System.canWrite(context)) return
        val resolver = context.contentResolver
        try {
            if (enabled) {
                val mode = System.getInt(resolver, System.SCREEN_BRIGHTNESS_MODE)
                val level = System.getInt(resolver, System.SCREEN_BRIGHTNESS)
                if (!saved.edit().putInt("mode", mode).putInt("level", level).commit()) return
                val modeOk = System.putInt(resolver, System.SCREEN_BRIGHTNESS_MODE, System.SCREEN_BRIGHTNESS_MODE_MANUAL)
                // Prefer hardware minimum 0 (noticeably darker on OLED panels), falling back to 1 if rejected by the ROM.
                val dimOk = runCatching { System.putInt(resolver, System.SCREEN_BRIGHTNESS, 0) }.getOrDefault(false) ||
                    System.putInt(resolver, System.SCREEN_BRIGHTNESS, 1)
                if (modeOk && dimOk) return
            }
            val levelRestored = System.putInt(resolver, System.SCREEN_BRIGHTNESS, saved.getInt("level", 1))
            val modeRestored = System.putInt(resolver, System.SCREEN_BRIGHTNESS_MODE, saved.getInt("mode", 0))
            if (levelRestored && modeRestored) saved.edit().clear().commit()
        } catch (e: SecurityException) {
            android.util.Log.w("LanMirror", "Brightness settings permission unavailable", e)
        } catch (e: android.provider.Settings.SettingNotFoundException) {
            android.util.Log.w("LanMirror", "Brightness setting unavailable", e)
        }
    }
}
