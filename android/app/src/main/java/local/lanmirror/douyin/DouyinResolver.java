package local.lanmirror.douyin;

import android.content.res.AssetManager;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.util.List;
import java.util.Map;
import org.json.JSONArray;
import org.json.JSONObject;

// Uses the pinned F2 client configuration and Java signature implementation, entirely on Android.
final class DouyinResolver {
    static MediaResolver.Work resolve(String source, AssetManager assets) throws Exception {
        try (InputStream input=assets.open("douyin-client.json")) {
            return resolve(source, new JSONObject(read(input)));
        }
    }

    static MediaResolver.Work resolve(String source, JSONObject config) throws Exception {
        String ua=config.getJSONObject("headers").getString("User-Agent");
        String id=resolveId(source,ua);
        String visitor=postCookie(config.getJSONObject("ttwid"),ua,false);
        String token=postCookie(config.getJSONObject("msToken"),ua,true);
        JSONArray params=config.getJSONArray("params"); StringBuilder query=new StringBuilder();
        for(int i=0;i<params.length();i++) {
            JSONArray pair=params.getJSONArray(i); String key=pair.getString(0);
            String value=key.equals("aweme_id")?id:key.equals("msToken")?token:pair.getString(1);
            if(i>0) query.append('&'); query.append(key).append('=').append(value);
        }
        String signed=query+"&a_bogus="+DouyinSigner.sign(query.toString(),ua);
        HttpURLConnection connection=connection(new URL("https://www.douyin.com/aweme/v1/web/aweme/detail/?"+signed),ua);
        connection.setRequestProperty("Referer","https://www.douyin.com/");
        connection.setRequestProperty("Cookie","ttwid="+visitor);
        connection.setRequestProperty("x-tt-argus","1");
        try {
            checkStatus(connection,"抖音作品接口");
            try(InputStream input=connection.getInputStream()) { return parseResponse(read(input),id); }
        } finally { connection.disconnect(); }
    }

    static MediaResolver.Work parseResponse(String json, String expectedId) throws Exception {
        if(json.trim().isEmpty()) throw new IOException("抖音未返回作品数据，可能需要网页验证，请稍后重试");
        JSONObject data=new JSONObject(json);
        JSONObject detail=data.optJSONObject("aweme_detail");
        if(data.optInt("status_code",-1)!=0 || detail==null || !expectedId.equals(detail.optString("aweme_id")))
            throw new IOException("抖音没有返回当前作品，可能已失效或需要验证");
        return MediaResolver.parseData(data,false,expectedId,"https://www.douyin.com/");
    }

    static void validateShare(URL url) throws IOException {
        String host=url.getHost().toLowerCase(java.util.Locale.ROOT);
        if(!url.getProtocol().equals("https") || url.getUserInfo()!=null || (url.getPort()!=-1 && url.getPort()!=443)
            || !(host.equals("douyin.com") || host.endsWith(".douyin.com") || host.equals("iesdouyin.com") || host.endsWith(".iesdouyin.com")))
            throw new IOException("只接受抖音 HTTPS 作品链接");
    }

    private static String resolveId(String source,String ua) throws Exception {
        URL url=new URL(source);
        for(int redirects=0;redirects<6;redirects++) {
            validateShare(url);
            try { return MediaResolver.workId(url.toString(),false); } catch(IOException noId) { }
            HttpURLConnection connection=connection(url,ua);
            try {
                int status=connection.getResponseCode(); String location=connection.getHeaderField("Location");
                if(status>=300 && status<400 && location!=null) url=new URL(url,location);
                else { checkStatus(connection,"抖音分享链接"); throw new IOException("分享链接未跳转到作品，请重新取得链接"); }
            } finally { connection.disconnect(); }
        }
        throw new IOException("抖音分享链接跳转次数过多");
    }

    private static String postCookie(JSONObject spec,String ua,boolean token) throws Exception {
        String name=token?"msToken":"ttwid";
        String payload;
        if(token) {
            JSONObject data=new JSONObject();
            for(String key:new String[]{"magic","version","dataType","strData","ulr"}) data.put(key,spec.get(key));
            data.put("tspFromClient",System.currentTimeMillis()); payload=data.toString();
        } else payload=spec.getString("data");
        HttpURLConnection connection=connection(new URL(spec.getString("url")),ua);
        connection.setRequestMethod("POST"); connection.setDoOutput(true);
        connection.setRequestProperty("Content-Type","application/json; charset=utf-8");
        try {
            try(OutputStream output=connection.getOutputStream()) { output.write(payload.getBytes(StandardCharsets.UTF_8)); }
            checkStatus(connection,"抖音访客 "+name);
            String value=null;
            for(Map.Entry<String,List<String>> header:connection.getHeaderFields().entrySet()) {
                if(header.getKey()==null || !header.getKey().equalsIgnoreCase("Set-Cookie")) continue;
                for(String cookie:header.getValue()) {
                    String first=cookie.split(";",2)[0];
                    if(first.startsWith(name+"=")) value=first.substring(name.length()+1);
                }
            }
            try(InputStream input=connection.getInputStream()) { read(input); }
            if(value==null || value.isEmpty() || (token && value.length()!=164 && value.length()!=184))
                throw new IOException("无法取得抖音访客 "+name+"，请检查网络或稍后重试");
            return value;
        } finally { connection.disconnect(); }
    }

    private static HttpURLConnection connection(URL url,String ua) throws IOException {
        HttpURLConnection connection=(HttpURLConnection)url.openConnection();
        connection.setConnectTimeout(15000); connection.setReadTimeout(25000);
        connection.setInstanceFollowRedirects(false); connection.setRequestProperty("User-Agent",ua);
        return connection;
    }
    private static void checkStatus(HttpURLConnection connection,String label) throws IOException {
        int status=connection.getResponseCode();
        if(status!=200) throw new IOException(label+"返回 HTTP "+status+"，请检查网络或网页验证");
    }
    private static String read(InputStream input) throws IOException {
        try(ByteArrayOutputStream output=new ByteArrayOutputStream()) {
            byte[] buffer=new byte[16384]; int read;
            while((read=input.read(buffer))!=-1) {
                output.write(buffer,0,read);
                if(output.size()>8*1024*1024) throw new IOException("抖音解析数据过大");
            }
            return new String(output.toByteArray(),StandardCharsets.UTF_8);
        }
    }
}

