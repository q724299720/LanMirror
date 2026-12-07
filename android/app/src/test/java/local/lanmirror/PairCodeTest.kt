package local.lanmirror

import org.junit.Assert.assertEquals
import org.junit.Assert.assertThrows
import org.junit.Test

class PairCodeTest {
    private val token = "a".repeat(48)
    private fun code(host: String = "192.168.1.100") = "lanmirror://pair?v=1&host=$host&port=8787&token=$token"

    @Test fun acceptsPrivateNetworkCode() {
        assertEquals(PairCode("192.168.1.100", 8787, token), PairCode.parse(code()))
        assertEquals("10.0.2.2", PairCode.parse(code("10.0.2.2")).host)
        assertEquals("172.16.0.1", PairCode.parse(code("172.16.0.1")).host)
    }
    @Test fun rejectsPublicLoopbackAndHostnames() {
        for (host in listOf("8.8.8.8", "127.0.0.1", "evil.example", "192.168.999.1", "172.32.0.1", "192.168.021.1")) {
            assertThrows(IllegalArgumentException::class.java) { PairCode.parse(code(host)) }
        }
    }
    @Test fun rejectsAmbiguousOrUnsupportedCodes() {
        for (value in listOf(code() + "&token=$token", code().replace("v=1", "v=2"), code().replace("8787", "0"), code().replace(token, "short"), code().replace("lanmirror:", "https:"), code() + "#fragment")) {
            assertThrows(IllegalArgumentException::class.java) { PairCode.parse(value) }
        }
    }
    @Test fun validatesOptionalUdpStreamUrlStrictly() {
        assertEquals(
            "rtsp://192.168.1.50:8554/phone_abc",
            Pairing.validateOptionalUdpUrl("rtsp://192.168.1.50:8554/phone_abc", "192.168.1.50")
        )
        assertEquals("", Pairing.validateOptionalUdpUrl("rtsp://192.168.1.99:8554/phone_abc", "192.168.1.50"))
        assertEquals("", Pairing.validateOptionalUdpUrl("http://192.168.1.50:8554/phone_abc", "192.168.1.50"))
        assertEquals("", Pairing.validateOptionalUdpUrl("rtsp://user:pass@192.168.1.50:8554/phone_abc", "192.168.1.50"))
        assertEquals("", Pairing.validateOptionalUdpUrl("", "192.168.1.50"))
    }
}
