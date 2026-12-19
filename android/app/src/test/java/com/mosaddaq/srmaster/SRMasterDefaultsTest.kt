package com.mosaddaq.srmaster

import com.mosaddaq.srmaster.capture.ScreenRecordService
import org.junit.Assert.assertEquals
import org.junit.Test

class SRMasterDefaultsTest {
    @Test
    fun actionConstantsAreNamespaced() {
        assertEquals("com.mosaddaq.srmaster.ACTION_START", ScreenRecordService.ACTION_START)
        assertEquals("com.mosaddaq.srmaster.ACTION_STOP", ScreenRecordService.ACTION_STOP)
    }
}
