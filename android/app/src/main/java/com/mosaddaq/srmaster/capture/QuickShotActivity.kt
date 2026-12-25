package com.mosaddaq.srmaster.capture

import android.content.Intent
import android.media.projection.MediaProjectionManager
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.result.contract.ActivityResultContracts
import androidx.core.content.ContextCompat
import com.mosaddaq.srmaster.overlay.FloatingOverlayService

/**
 * Lightweight invisible activity used only when the floating bubble is double-tapped
 * while screen recording is idle. It requests a single-shot MediaProjection token without
 * bringing MainActivity to the front, hands capture to ScreenRecordService, and finishes.
 */
class QuickShotActivity : ComponentActivity() {

    private var dispatchedToService = false
    private var restoreScheduled = false

    private fun scheduleRestoreOnce() {
        if (restoreScheduled) return
        restoreScheduled = true
        FloatingOverlayService.restoreBubbleAfterDelay(this, 1000L)
    }

    private val projectionLauncher =
        registerForActivityResult(ActivityResultContracts.StartActivityForResult()) { result ->
            val selectRegion = intent?.getBooleanExtra(ScreenRecordService.EXTRA_SELECT_REGION, false) == true
            if (result.resultCode == RESULT_OK && result.data != null) {
                try {
                    if (selectRegion) {
                        RecordingState.restoreBubbleAfterCrop = true
                    }
                    val intent = Intent(this, ScreenRecordService::class.java).apply {
                        action = ScreenRecordService.ACTION_SCREENSHOT
                        putExtra(ScreenRecordService.EXTRA_RESULT_CODE, result.resultCode)
                        putExtra(ScreenRecordService.EXTRA_RESULT_DATA, result.data)
                        putExtra(ScreenRecordService.EXTRA_SELECT_REGION, selectRegion)
                        putExtra(ScreenRecordService.EXTRA_RESTORE_BUBBLE, true)
                    }
                    ContextCompat.startForegroundService(this, intent)
                    dispatchedToService = true
                } catch (_: Exception) {
                    RecordingState.restoreBubbleAfterCrop = false
                    scheduleRestoreOnce()
                }
            } else {
                RecordingState.restoreBubbleAfterCrop = false
                scheduleRestoreOnce()
            }
            finishSilently()
        }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (savedInstanceState == null) {
            try {
                val mgr = getSystemService(MEDIA_PROJECTION_SERVICE) as MediaProjectionManager
                projectionLauncher.launch(mgr.createScreenCaptureIntent())
            } catch (_: Exception) {
                scheduleRestoreOnce()
                finishSilently()
            }
        }
    }

    override fun onDestroy() {
        if (isFinishing && !dispatchedToService) {
            scheduleRestoreOnce()
        }
        super.onDestroy()
    }

    private fun finishSilently() {
        finish()
        @Suppress("DEPRECATION")
        overridePendingTransition(0, 0)
    }
}
