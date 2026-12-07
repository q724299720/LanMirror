package local.lanmirror

import org.json.JSONObject
import org.json.JSONArray
import java.io.InputStream
import java.io.OutputStream
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.HttpURLConnection
import java.net.InetSocketAddress
import java.net.URI
import java.net.URL
import java.net.URLDecoder
import java.net.URLEncoder

data class DiscoveredHost(val name: String, val host: String, val port: Int) {
    val baseUrl get() = "http://$host:$port"
}

class LanDiscovery(private val onFound: (DiscoveredHost) -> Unit) {
    @Volatile private var running = false
    private var socket: DatagramSocket? = null
    private var thread: Thread? = null

    fun start() {
        if (running) return
        running = true
        thread = Thread({
            try {
                val s = DatagramSocket(null).apply {
                    reuseAddress = true
                    soTimeout = 1000
                    bind(InetSocketAddress(8788))
                }
                socket = s
                val buf = ByteArray(1024)
                while (running) {
                    val packet = DatagramPacket(buf, buf.size)
                    try {
                        s.receive(packet)
                        val j = JSONObject(String(packet.data, 0, packet.length, Charsets.UTF_8))
                        if (j.optInt("v") != 1) continue
                        val host = j.optString("host")
                        val port = j.optInt("port", 8787)
                        val name = j.optString("name", host)
                        if (host.isNotEmpty() && port in 1024..65535 && PairCode.isPrivateIpv4(host)) {
                            onFound(DiscoveredHost(name, host, port))
                        }
                    } catch (_: Exception) { }
                }
            } catch (_: Exception) { } finally {
                runCatching { socket?.close() }; socket = null
            }
        }, "LanMirror-discovery").also { it.start() }
    }

    fun stop() {
        running = false
        runCatching { socket?.close() }; socket = null
        thread?.interrupt(); thread = null
    }
}

data class PairCode(val host: String, val port: Int, val token: String) {
    val baseUrl get() = "http://$host:$port"

    companion object {
        fun isPrivateIpv4(host: String): Boolean {
            val octets = host.split(".").map { it.toIntOrNull() ?: -1 }
            return octets.size == 4 && octets.all { it in 0..255 } && octets.joinToString(".") == host &&
                (octets[0] == 10 || octets[0] == 192 && octets[1] == 168 || octets[0] == 172 && octets[1] in 16..31)
        }

        fun parse(text: String): PairCode {
            require(text.length <= 1024) { "二维码内容过长" }
            val uri = URI(text)
            require(uri.scheme == "lanmirror" && uri.host == "pair" && uri.port == -1 && uri.path.isNullOrEmpty() && uri.userInfo == null && uri.fragment == null) { "请扫描电脑投屏应用中的二维码" }
            val parts = uri.rawQuery.orEmpty().split("&").map {
                val pair = it.split("=", limit = 2)
                require(pair.size == 2) { "二维码格式错误" }
                URLDecoder.decode(pair[0], "UTF-8") to URLDecoder.decode(pair[1], "UTF-8")
            }
            require(parts.map { it.first }.toSet().size == parts.size) { "二维码参数重复" }
            val params = parts.toMap()
            require(params.keys == setOf("v", "host", "port", "token") && params["v"] == "1") { "不支持的二维码版本" }
            val host = params.getValue("host")
            require(isPrivateIpv4(host)) { "二维码必须指向局域网 IPv4 地址" }
            val port = params.getValue("port").toIntOrNull() ?: 0
            require(port in 1024..65535) { "连接端口无效" }
            val token = params.getValue("token")
            require(token.matches(Regex("[0-9a-f]{48}"))) { "连接凭据无效" }
            return PairCode(host, port, token)
        }
    }
}

data class Session(
    val baseUrl: String,
    val streamUrl: String,
    val user: String,
    val password: String,
    val controlToken: String,
    val udpStreamUrl: String = "",
    val host: String = "",
    val port: Int = 8787,
    val usb: Boolean = false
) {
    fun toJson() = JSONObject()
        .put("baseUrl", baseUrl)
        .put("streamUrl", streamUrl)
        .put("user", user)
        .put("password", password)
        .put("controlToken", controlToken)
        .put("udpStreamUrl", udpStreamUrl)
        .put("host", host)
        .put("port", port)
        .put("usb", usb)
        .toString()

    companion object {
        fun fromJson(text: String): Session {
            val j = JSONObject(text)
            return Session(
                j.getString("baseUrl"),
                j.getString("streamUrl"),
                j.getString("user"),
                j.getString("password"),
                j.getString("controlToken"),
                j.optString("udpStreamUrl", ""),
                j.optString("host", ""),
                j.optInt("port", 8787),
                j.optBoolean("usb", false)
            )
        }
    }
}

object Pairing {
    fun submitContent(session: Session, result: JSONObject) {
        runCatching { post(session.baseUrl + "/api/content", result.toString(), session.controlToken) }
    }

    fun submitClipboard(session: Session, text: String): Boolean {
        val trimmed = text.take(4000)
        if (trimmed.isEmpty()) return false
        return runCatching {
            post(session.baseUrl + "/api/clipboard", JSONObject().put("text", trimmed).toString(), session.controlToken)
            true
        }.getOrDefault(false)
    }
    fun controls(
        session: Session,
        enabled: Boolean,
        audio: Boolean,
        width: Int,
        height: Int,
        browse: BrowseInfo,
        battery: Int = -1,
        charging: Boolean = false,
        tempTenths: Int = -999,
        onConnection: ((HttpURLConnection?) -> Unit)? = null
    ): JSONArray? {
        val dimmed = ControlAccessibilityService.instance?.takeIf { it.canDim }?.dimmed
        val telemetry = if (battery in 0..100) "&battery=$battery&charging=$charging&temp=$tempTenths" else ""
        val connection = URL(session.baseUrl + "/api/control?enabled=$enabled&audio=$audio&dimmed=$dimmed&width=$width&height=$height&browseV=1&browseState=${browse.state}&browseSeconds=${browse.seconds}&browseKind=${browse.kind}$telemetry").openConnection() as HttpURLConnection
        var keepAlive = false
        onConnection?.invoke(connection)
        try {
            connection.instanceFollowRedirects = false
            connection.connectTimeout = 5000; connection.readTimeout = 5000
            connection.setRequestProperty("Connection", "keep-alive")
            connection.setRequestProperty("X-Session-Key", session.controlToken)
            val status = connection.responseCode
            if (status == 401) {
                runCatching { connection.errorStream?.use { it.readBytes() } }
                return null
            }
            if (status != 200) {
                runCatching { connection.errorStream?.use { it.readBytes() } }
                throw IllegalStateException("控制连接暂不可用")
            }
            // Fully reading and closing inputStream without disconnect() allows HttpURLConnection to pool and reuse the TCP socket.
            val body = connection.inputStream.bufferedReader().use { it.readText() }
            keepAlive = true
            return JSONObject(body).getJSONArray("commands")
        } finally {
            onConnection?.invoke(null)
            if (!keepAlive) connection.disconnect()
        }
    }

    internal fun validateOptionalUdpUrl(raw: String, expectedHost: String): String {
        if (raw.isEmpty()) return ""
        val uri = runCatching { URI(raw) }.getOrNull() ?: return ""
        return if (uri.scheme == "rtsp" && uri.host == expectedHost && uri.port in 1024..65535 && uri.userInfo == null) uri.toString() else ""
    }

    private fun parseOptionalUdpUrl(j: JSONObject, expectedHost: String): String =
        validateOptionalUdpUrl(j.optString("udpStreamUrl", ""), expectedHost)

    fun connect(code: PairCode, deviceId: String = "", deviceName: String = ""): Session {
        val payload = JSONObject().put("token", code.token)
        if (deviceId.isNotEmpty()) payload.put("deviceId", deviceId)
        if (deviceName.isNotEmpty()) payload.put("deviceName", deviceName)
        val response = post(code.baseUrl + "/api/pair", payload.toString())
        val j = JSONObject(response)
        val stream = URI(j.getString("streamUrl"))
        require(stream.scheme == "rtsp" && stream.host == code.host && stream.port == code.port && stream.userInfo == null) { "电脑返回了无效的投屏地址" }
        val udpUrl = parseOptionalUdpUrl(j, code.host)
        return Session(code.baseUrl, stream.toString(), j.getString("user"), j.getString("password"), j.getString("controlToken"), udpUrl, code.host, code.port, false)
    }

    fun requestDirectConnect(host: String, port: Int, deviceId: String, deviceName: String, usb: Boolean = false): Session {
        require((PairCode.isPrivateIpv4(host) || usb && host == "127.0.0.1") && port in 1024..65535) { "电脑地址无效" }
        val baseUrl = "http://$host:$port"
        val payload = JSONObject().put("deviceId", deviceId).put("deviceName", deviceName).put("usb", usb)
        val response = post("$baseUrl/api/pair-request", payload.toString(), readTimeoutMs = 35000)
        val j = JSONObject(response)
        val stream = URI(j.getString("streamUrl"))
        require(stream.scheme == "rtsp" && stream.host == host && stream.port == port && stream.userInfo == null) { "电脑返回了无效的投屏地址" }
        val udpUrl = if (usb) "" else parseOptionalUdpUrl(j, host)
        return Session(baseUrl, stream.toString(), j.getString("user"), j.getString("password"), j.getString("controlToken"), udpUrl, host, port, usb)
    }

    fun downloadFile(session: Session, fileId: String, output: OutputStream) {
        val connection = URL("${session.baseUrl}/api/files/$fileId").openConnection() as HttpURLConnection
        try {
            connection.instanceFollowRedirects = false
            connection.connectTimeout = 5000
            connection.readTimeout = 30000
            connection.setRequestProperty("X-Session-Key", session.controlToken)
            check(connection.responseCode == 200) { "下载电脑文件失败（${connection.responseCode}）" }
            connection.inputStream.use { input -> input.copyTo(output, 32768) }
        } finally { connection.disconnect() }
    }

    fun uploadFile(session: Session, fileName: String, input: InputStream) {
        val connection = URL("${session.baseUrl}/api/upload").openConnection() as HttpURLConnection
        try {
            connection.requestMethod = "POST"
            connection.instanceFollowRedirects = false
            connection.connectTimeout = 5000
            connection.readTimeout = 60000
            connection.doOutput = true
            connection.setChunkedStreamingMode(65536)
            connection.setRequestProperty("Content-Type", "application/octet-stream")
            connection.setRequestProperty("X-Session-Key", session.controlToken)
            connection.setRequestProperty("X-File-Name", URLEncoder.encode(fileName, "UTF-8"))
            connection.outputStream.use { out -> input.copyTo(out, 32768) }
            check(connection.responseCode in 200..299) { "上传文件失败（${connection.responseCode}）" }
            runCatching { connection.inputStream.use { it.readBytes() } }
        } finally { connection.disconnect() }
    }

    fun release(session: Session) {
        runCatching { post(session.baseUrl + "/api/release", "{}", session.controlToken) }
    }

    private fun post(url: String, body: String, key: String? = null, readTimeoutMs: Int = 5000): String {
        val connection = URL(url).openConnection() as HttpURLConnection
        try {
            connection.requestMethod = "POST"
            connection.instanceFollowRedirects = false
            connection.connectTimeout = 5000
            connection.readTimeout = readTimeoutMs
            connection.doOutput = true
            connection.setRequestProperty("Content-Type", "application/json")
            if (key != null) connection.setRequestProperty("X-Session-Key", key)
            connection.outputStream.use { it.write(body.toByteArray(Charsets.UTF_8)) }
            val status = connection.responseCode
            if (status == 403) throw IllegalStateException("电脑端已拒绝连接请求")
            if (status == 409) throw IllegalStateException("二维码已自动更新或已使用，请扫描电脑当前二维码")
            check(status in 200..299) { "电脑连接失败（$status）" }
            return connection.inputStream.bufferedReader().use { it.readText() }
        } finally { connection.disconnect() }
    }
}
