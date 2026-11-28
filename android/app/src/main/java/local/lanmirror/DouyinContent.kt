package local.lanmirror

internal fun isDouyinShareLabel(desc: String, text: String): Boolean = desc == "分享" || text == "分享" ||
    desc.matches(Regex("分享[0-9.]+[万亿]?，按钮")) || desc == "分享，按钮" || desc == "分享按钮"

internal fun isDouyinCopyLabel(desc: String, text: String): Boolean =
    desc.trim() in setOf("复制链接", "分享链接") || text.trim() in setOf("复制链接", "分享链接")

internal fun douyinLiveAction(labels: List<String>): String = when {
    labels.any { it.trim() in setOf("退出清屏", "退出清屏 按钮", "退出清屏按钮") } -> "ready"
    labels.any { it.trim() in setOf("清屏", "清屏 按钮", "清屏按钮") } -> "clear"
    labels.any { it.startsWith("点击进入直播间") || it.trim() in setOf("进入直播间", "进入直播间按钮") } -> "enter"
    labels.any { it.trim() in setOf("更多面板", "更多面板 按钮", "更多面板按钮") } -> "more"
    else -> ""
}

internal fun douyinKind(activity: String, labels: List<String>): String {
    val text = labels.joinToString("\n")
    if (douyinLiveAction(labels) == "ready") return "live"
    if (text.contains("点击进入直播间")) return "unknown"
    val liveControls = listOf("说点什么", "发弹幕", "送礼物", "礼物面板", "粉丝团", "在线观众").count { text.contains(it) }
    if ((activity.contains("LivePlayActivity", true) || activity.contains("LiveRoom", true)) && liveControls > 0 ||
        liveControls >= 2 && (text.contains("直播") || text.contains("人在线"))) return "live"
    return if (text.contains("图文") || labels.any { it.matches(Regex("\\d{1,2}/\\d{1,2}")) }) "images" else "video"
}
