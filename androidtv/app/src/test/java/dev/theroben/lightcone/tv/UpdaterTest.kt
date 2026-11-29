package dev.theroben.lightcone.tv

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class UpdaterTest {
    @Test
    fun orders_test_builds_before_their_release() {
        assertTrue(Updater.newer("0.1.0-test.4", "0.1.0-test.3"))
        assertTrue(Updater.newer("0.1.0", "0.1.0-test.9"))
        assertTrue(Updater.newer("0.1.1-test.1", "0.1.0"))
        assertTrue(Updater.newer("0.2.0", "0.1.10"))
        assertFalse(Updater.newer("0.1.0-test.3", "0.1.0-test.3"))
        assertFalse(Updater.newer("0.1.0-test.12", "0.1.0"))
    }

    @Test
    fun candidates_cover_bare_addresses_and_urls() {
        assertEquals(listOf("http://192.168.0.111:8650", "https://192.168.0.111", "http://192.168.0.111"), Discovery.candidates("192.168.0.111"))
        assertEquals(listOf("http://lumen:9000", "https://lumen:9000"), Discovery.candidates("lumen:9000"))
        assertEquals(listOf("https://lumen.tail.ts.net"), Discovery.candidates("https://lumen.tail.ts.net/"))
    }
}
