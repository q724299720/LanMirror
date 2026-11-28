package local.lanmirror

import org.junit.Assert.assertEquals
import org.junit.Test

class DouyinContentTest {
    @Test fun livePreviewEntersBeforeOpeningControls() {
        assertEquals("enter", douyinLiveAction(listOf("点击进入直播间按钮", "直播中")))
        assertEquals("", douyinLiveAction(listOf("今天直播预告", "分享")))
    }
    @Test fun liveRecordingWaitsForClearScreenConfirmation() {
        assertEquals("more", douyinLiveAction(listOf("更多面板 按钮", "说点什么...", "礼物")))
        assertEquals("clear", douyinLiveAction(listOf("清屏", "直播设置", "关闭")))
        assertEquals("ready", douyinLiveAction(listOf("退出清屏 按钮", "关闭 按钮")))
        assertEquals("live", douyinKind("MainActivity", listOf("退出清屏 按钮", "关闭 按钮")))
    }
    @Test fun oldProjectShareAndCopyLabelsRemainSupported() {
        assertEquals(true, isDouyinShareLabel("分享1.2万，按钮", ""))
        assertEquals(true, isDouyinShareLabel("", "分享"))
        assertEquals(false, isDouyinShareLabel("分享给", ""))
        assertEquals(true, isDouyinCopyLabel("分享链接", ""))
        assertEquals(true, isDouyinCopyLabel("", "复制链接"))
        assertEquals(false, isDouyinCopyLabel("私信", ""))
    }
    @Test fun liveRoomUsesActivityAndControls() {
        assertEquals("live", douyinKind("com.example.LivePlayActivity", listOf("说点什么", "礼物")))
        assertEquals("live", douyinKind("android.widget.FrameLayout", listOf("直播", "送礼物", "粉丝团")))
    }
    @Test fun aCaptionMentioningLiveIsNotAStream() {
        assertEquals("video", douyinKind("MainActivity", listOf("今天直播预告", "评论", "分享")))
        assertEquals("unknown", douyinKind("MainActivity", listOf("点击进入直播间", "直播", "粉丝团", "送礼物")))
    }
    @Test fun galleryCounterIsRecognized() {
        assertEquals("images", douyinKind("MainActivity", listOf("3/9", "分享")))
        assertEquals("video", douyinKind("MainActivity", listOf("00:13", "分享")))
    }
}
