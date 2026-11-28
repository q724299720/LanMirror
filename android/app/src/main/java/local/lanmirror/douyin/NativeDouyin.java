package local.lanmirror.douyin;

import android.content.res.AssetManager;
import org.json.JSONArray;
import org.json.JSONObject;

// Adapter for the user's previously verified local Douyin parser. No login cookies are imported.
public final class NativeDouyin {
    public static JSONObject resolve(String shareText, AssetManager assets) throws Exception {
        String source = MediaResolver.shareUrl(shareText, "com.ss.android.ugc.aweme");
        return manifest(DouyinResolver.resolve(source, assets));
    }
    static JSONObject manifest(MediaResolver.Work work) throws Exception {
        JSONArray files = new JSONArray();
        for (String url : work.urls) files.put(url.replaceFirst("^http://", "https://"));
        return new JSONObject().put("id", work.id).put("kind", work.video ? "video" : "images")
            .put("title", work.title.length() > 500 ? work.title.substring(0, 500) : work.title).put("files", files);
    }
}
