package local.lanmirror.douyin;

import org.json.JSONArray;
import org.json.JSONObject;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Iterator;
import java.util.List;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

final class MediaResolver {
    static final String UA = "Mozilla/5.0 (iPhone; CPU iPhone OS 17_2 like Mac OS X) AppleWebKit/605.1.15 Version/17.0 Mobile/15E148 Safari/604.1";
    static final class Work {
        final String id, title, referer;
        final boolean video;
        final List<String> urls;
        Work(String id, String title, String referer, boolean video, List<String> urls) {
            this.id = id; this.title = title; this.referer = referer; this.video = video; this.urls = urls;
        }
    }
    static final class Page {
        final String url, html;
        Page(String url, String html) { this.url = url; this.html = html; }
    }

    static String shareUrl(String text, String platform) throws IOException {
        Matcher matcher = Pattern.compile("https://[^\\s<>]+", Pattern.CASE_INSENSITIVE).matcher(text);
        while (matcher.find()) {
            String value = matcher.group();
            String host = new URL(value).getHost().toLowerCase(java.util.Locale.ROOT);
            boolean xhs = platform.equals("com.xingin.xhs");
            String[] domains = xhs ? new String[]{"xhslink.cn", "xhslink.com", "xiaohongshu.com"}
                : new String[]{"douyin.com", "iesdouyin.com"};
            for (String domain : domains) if (host.equals(domain) || host.endsWith("." + domain)) return value;
        }
        throw new IOException("没有取得当前作品的新链接，请关闭分享面板后重试");
    }

    static HttpURLConnection connect(String value, String referer) throws IOException {
        URL url = new URL(value.replaceFirst("^http://", "https://"));
        for (int redirects = 0; redirects <= 8; redirects++) {
            if (!url.getProtocol().equals("https")) throw new IOException("下载地址不是 HTTPS");
            HttpURLConnection connection = (HttpURLConnection) url.openConnection();
            connection.setConnectTimeout(15000); connection.setReadTimeout(25000);
            connection.setInstanceFollowRedirects(false);
            connection.setRequestProperty("User-Agent", UA);
            if (referer != null) connection.setRequestProperty("Referer", referer);
            int status = connection.getResponseCode();
            if (status >= 300 && status < 400) {
                String location = connection.getHeaderField("Location"); connection.disconnect();
                if (location == null) throw new IOException("分享链接跳转失败");
                url = new URL(url, location.replaceFirst("^http://", "https://"));
            } else if (status == 200) return connection;
            else { connection.disconnect(); throw new IOException("平台返回 HTTP " + status); }
        }
        throw new IOException("分享链接跳转次数过多");
    }

    static Page page(String url) throws IOException {
        HttpURLConnection connection = connect(url, null);
        try (InputStream input = connection.getInputStream(); ByteArrayOutputStream output = new ByteArrayOutputStream()) {
            byte[] buffer = new byte[16384]; int read;
            while ((read = input.read(buffer)) != -1) {
                output.write(buffer, 0, read);
                if (output.size() > 8 * 1024 * 1024) throw new IOException("作品页面数据过大");
            }
            return new Page(connection.getURL().toString(), new String(output.toByteArray(), StandardCharsets.UTF_8));
        } finally { connection.disconnect(); }
    }

    static String workId(String url, boolean xhs) throws IOException {
        Matcher matcher = Pattern.compile(xhs ? "/(?:explore|discovery/item)/([a-fA-F0-9]+)"
            : "/(?:video|note|slides)/(\\d+)|[?&](?:modal_id|vid)=(\\d+)").matcher(url);
        if (!matcher.find()) throw new IOException("当前链接不是可下载的作品链接");
        return matcher.group(1) != null ? matcher.group(1) : matcher.group(2);
    }

    static Work parsePage(Page page, boolean xhs, String id) throws Exception {
        String marker = xhs ? "window.__INITIAL_STATE__" : "window._ROUTER_DATA";
        int offset = page.html.indexOf(marker);
        if (offset < 0) throw new IOException("分享页没有作品数据，可能需要登录或验证");
        int start = page.html.indexOf('{', offset + marker.length());
        if (start < 0) throw new IOException("分享页没有作品数据");
        // Read a single object; braces and the word undefined inside captions remain untouched.
        int depth = 0; boolean quoted = false, escape = false;
        StringBuilder json = new StringBuilder();
        for (int i = start; i < page.html.length(); i++) {
            char c = page.html.charAt(i);
            if (!quoted && page.html.startsWith("undefined", i)) { json.append("null"); i += 8; continue; }
            if (quoted) {
                if (escape) escape = false;
                else if (c == '\\') escape = true;
                else if (c == '"') quoted = false;
            } else if (c == '"') quoted = true;
            else if (c == '{') depth++;
            else if (c == '}') depth--;
            json.append(c);
            if (depth == 0) break;
        }
        return parseData(new JSONObject(json.toString()), xhs, id, page.url);
    }

    static Work parseData(JSONObject data, boolean xhs, String id, String referer) throws Exception {
        JSONObject item = findItem(data, xhs ? "noteId" : "aweme_id", id);
        if (item == null) throw new IOException("分享页没有当前作品的媒体数据，可能需要登录或验证");
        List<String> urls = new ArrayList<>();
        boolean video = xhs ? item.optString("type").equals("video") : item.optJSONArray("images") == null || item.optJSONArray("images").length() == 0;
        if (video) {
            JSONObject info = item.getJSONObject("video");
            if (xhs) {
                JSONArray streams = info.getJSONObject("media").getJSONObject("stream").getJSONArray("h264");
                JSONObject best = streams.getJSONObject(0);
                for (int i = 1; i < streams.length(); i++) if (streams.getJSONObject(i).optInt("width") > best.optInt("width")) best = streams.getJSONObject(i);
                urls.add(best.getString("masterUrl"));
            } else urls.add(info.getJSONObject("play_addr").getJSONArray("url_list").getString(0));
        } else {
            JSONArray images = item.getJSONArray(xhs ? "imageList" : "images");
            for (int i = 0; i < images.length(); i++) {
                JSONObject image = images.getJSONObject(i);
                String url = xhs ? image.optString("urlDefault", image.optString("url")) : image.getJSONArray("url_list").getString(0);
                if (url.isEmpty()) throw new IOException("图集中第 " + (i + 1) + " 张图片没有下载地址");
                urls.add(url);
            }
        }
        if (urls.isEmpty()) throw new IOException("作品没有可下载的媒体");
        return new Work(id, item.optString(xhs ? "title" : "desc", id), referer, video, urls);
    }

    private static JSONObject findItem(Object value, String key, String id) throws Exception {
        if (value instanceof JSONObject) {
            JSONObject object = (JSONObject) value;
            if (object.optString(key).equals(id) && (object.has("video") || object.has("imageList") || object.has("images"))) return object;
            Iterator<String> keys = object.keys();
            while (keys.hasNext()) { JSONObject result = findItem(object.get(keys.next()), key, id); if (result != null) return result; }
        } else if (value instanceof JSONArray) {
            JSONArray array = (JSONArray) value;
            for (int i = 0; i < array.length(); i++) { JSONObject result = findItem(array.get(i), key, id); if (result != null) return result; }
        }
        return null;
    }
}

