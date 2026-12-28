package com.mosaddaq.srmaster

import android.content.Intent
import android.service.quicksettings.Tile
import android.service.quicksettings.TileService
import com.mosaddaq.srmaster.capture.RecordingState
import com.mosaddaq.srmaster.capture.ScreenRecordService

/**
 * Android Quick Settings Tile: lets users start or stop SR Master recording
 * directly from the pull-down notification shade without opening the app.
 */
class SRMasterTileService : TileService() {

    override fun onStartListening() {
        super.onStartListening()
        refreshTile()
    }

    override fun onClick() {
        super.onClick()
        if (RecordingState.isRecording) {
            startService(Intent(this, ScreenRecordService::class.java).apply {
                action = ScreenRecordService.ACTION_STOP
            })
            qsTile?.state = Tile.STATE_INACTIVE
            qsTile?.label = "SR Master"
            qsTile?.updateTile()
        } else {
            val launch = Intent(this, MainActivity::class.java).apply {
                putExtra(MainActivity.EXTRA_AUTO_START_RECORD, true)
                addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_SINGLE_TOP)
            }
            if (android.os.Build.VERSION.SDK_INT >= android.os.Build.VERSION_CODES.UPSIDE_DOWN_CAKE) {
                startActivityAndCollapse(
                    android.app.PendingIntent.getActivity(
                        this,
                        4001,
                        launch,
                        android.app.PendingIntent.FLAG_UPDATE_CURRENT or android.app.PendingIntent.FLAG_IMMUTABLE
                    )
                )
            } else {
                @Suppress("DEPRECATION")
                startActivityAndCollapse(launch)
            }
        }
    }

    private fun refreshTile() {
        val tile = qsTile ?: return
        if (RecordingState.isRecording) {
            tile.state = Tile.STATE_ACTIVE
            tile.label = if (RecordingState.isPaused) "SR Paused" else "Stop REC"
        } else {
            tile.state = Tile.STATE_INACTIVE
            tile.label = "SR Master"
        }
        tile.updateTile()
    }
}
