package local.lanmirror

import kotlin.math.min

fun mapVideoPoint(x: Double, y: Double, videoWidth: Int, videoHeight: Int, screenWidth: Int, screenHeight: Int): Pair<Float, Float>? {
    if (!x.isFinite() || !y.isFinite() || x !in 0.0..1.0 || y !in 0.0..1.0 ||
        minOf(videoWidth, videoHeight, screenWidth, screenHeight) <= 0) return null
    val scale = min(videoWidth.toDouble() / screenWidth, videoHeight.toDouble() / screenHeight)
    val screenX = (x * videoWidth - (videoWidth - screenWidth * scale) / 2) / scale
    val screenY = (y * videoHeight - (videoHeight - screenHeight * scale) / 2) / scale
    if (screenX < 0 || screenY < 0 || screenX >= screenWidth || screenY >= screenHeight) return null
    return screenX.toFloat() to screenY.toFloat()
}
