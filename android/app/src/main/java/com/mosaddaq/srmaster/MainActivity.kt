package com.mosaddaq.srmaster

import android.Manifest
import android.app.Activity
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.media.projection.MediaProjectionManager
import android.os.Build
import android.os.Bundle
import android.view.Gravity
import android.widget.Button
import android.widget.LinearLayout
import android.widget.TextView
import androidx.activity.result.contract.ActivityResultContracts
import androidx.appcompat.app.AppCompatActivity
import androidx.core.content.ContextCompat
import com.mosaddaq.srmaster.capture.ScreenRecordService

class MainActivity : AppCompatActivity() {

    private lateinit var statusText: TextView
    private lateinit var startStopButton: Button
    private var recordingActive = false

    private val projectionLauncher = registerForActivityResult(
        ActivityResultContracts.StartActivityForResult()
    ) { result ->
        if (result.resultCode == Activity.RESULT_OK && result.data != null) {
            val intent = Intent(this, ScreenRecordService::class.java).apply {
                action = ScreenRecordService.ACTION_START
                putExtra(ScreenRecordService.EXTRA_RESULT_CODE, result.resultCode)
                putExtra(ScreenRecordService.EXTRA_RESULT_DATA, result.data)
                putExtra(ScreenRecordService.EXTRA_WIDTH, 1080)
                putExtra(ScreenRecordService.EXTRA_HEIGHT, 1920)
                putExtra(ScreenRecordService.EXTRA_FPS, 30)
                putExtra(ScreenRecordService.EXTRA_BITRATE, 8_000_000)
                putExtra(ScreenRecordService.EXTRA_MIC, hasMicPermission())
            }
            ContextCompat.startForegroundService(this, intent)
            recordingActive = true
            statusText.text = "Recording active — pull down notification to pause or stop."
            startStopButton.text = "Stop Recording"
        } else {
            statusText.text = "Screen capture permission denied."
        }
    }

    private val permissionLauncher = registerForActivityResult(
        ActivityResultContracts.RequestMultiplePermissions()
    ) {
        requestScreenCaptureConsent()
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)

        val root = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            gravity = Gravity.CENTER
            setPadding(48, 48, 48, 48)
            setBackgroundColor(ContextCompat.getColor(this@MainActivity, R.color.sr_background))
        }

        val title = TextView(this).apply {
            text = getString(R.string.app_name)
            textSize = 28f
            setTextColor(0xFFF4F5F7.toInt())
        }

        statusText = TextView(this).apply {
            text = "Ready to record in 1080p · 30 FPS"
            textSize = 14f
            setPadding(0, 24, 0, 48)
            setTextColor(0xFFA3AAB5.toInt())
        }

        startStopButton = Button(this).apply {
            text = "Start Recording"
            setBackgroundColor(ContextCompat.getColor(this@MainActivity, R.color.sr_accent))
            setTextColor(0xFFFFFFFF.toInt())
            setOnClickListener {
                if (recordingActive) {
                    stopRecording()
                } else {
                    ensurePermissionsAndStart()
                }
            }
        }

        root.addView(title)
        root.addView(statusText)
        root.addView(startStopButton)
        setContentView(root)
    }

    private fun ensurePermissionsAndStart() {
        val needed = mutableListOf<String>()
        if (!hasMicPermission()) needed += Manifest.permission.RECORD_AUDIO
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            if (ContextCompat.checkSelfPermission(this, Manifest.permission.POST_NOTIFICATIONS)
                != PackageManager.PERMISSION_GRANTED
            ) {
                needed += Manifest.permission.POST_NOTIFICATIONS
            }
        }
        if (needed.isNotEmpty()) {
            permissionLauncher.launch(needed.toTypedArray())
        } else {
            requestScreenCaptureConsent()
        }
    }

    private fun requestScreenCaptureConsent() {
        val mgr = getSystemService(Context.MEDIA_PROJECTION_SERVICE) as MediaProjectionManager
        projectionLauncher.launch(mgr.createScreenCaptureIntent())
    }

    private fun stopRecording() {
        val intent = Intent(this, ScreenRecordService::class.java).apply {
            action = ScreenRecordService.ACTION_STOP
        }
        startService(intent)
        recordingActive = false
        statusText.text = "Saved to Movies/SRMaster"
        startStopButton.text = "Start Recording"
    }

    private fun hasMicPermission(): Boolean =
        ContextCompat.checkSelfPermission(this, Manifest.permission.RECORD_AUDIO) ==
            PackageManager.PERMISSION_GRANTED
}
