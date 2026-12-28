package com.mosaddaq.srmaster.capture

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.ClipData
import android.content.ClipboardManager
import android.content.ContentValues
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.graphics.Bitmap
import android.graphics.PixelFormat
import android.graphics.Rect
import android.hardware.display.DisplayManager
import android.hardware.display.VirtualDisplay
import android.media.ImageReader
import android.media.MediaCodecInfo
import android.media.MediaCodecList
import android.media.MediaRecorder
import android.media.projection.MediaProjection
import android.media.projection.MediaProjectionManager
import android.os.Build
import android.os.Environment
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import android.os.ParcelFileDescriptor
import android.provider.MediaStore
import android.widget.Toast
import androidx.core.app.NotificationCompat
import androidx.core.app.ServiceCompat
import com.mosaddaq.srmaster.MainActivity
import com.mosaddaq.srmaster.overlay.FloatingOverlayService
import android.os.StatFs
import com.mosaddaq.srmaster.util.AppLogger
import java.io.File

object RecordingState {
    @Volatile var isRecording: Boolean = false
    @Volatile var isPaused: Boolean = false
    @Volatile var elapsedSeconds: Long = 0L
    @Volatile var statusMessage: String = "Ready"
    @Volatile var lastSavedName: String? = null
    @Volatile var lastShotUri: String? = null
    @Volatile var pendingCropPath: String? = null
    @Volatile var restoreBubbleAfterCrop: Boolean = false
}

class ScreenRecordService : Service() {

    private var mediaProjection: MediaProjection? = null
    private var virtualDisplay: VirtualDisplay? = null
    private var mediaRecorder: MediaRecorder? = null
    private var manualRecorder: ManualRegionRecorder? = null
    private var outputPfd: ParcelFileDescriptor? = null
    private var imageReader: ImageReader? = null
    private var isRecording = false
    private var isPaused = false
    private var currentFileName: String? = null
    private val mainHandler = Handler(Looper.getMainLooper())
    private var elapsedSeconds = 0L
    private var maxDurationSeconds = 0L

    private val timerRunnable = object : Runnable {
        override fun run() {
            if (isRecording && !isPaused) {
                elapsedSeconds++
                RecordingState.elapsedSeconds = elapsedSeconds
                broadcastState()
                if (maxDurationSeconds > 0L && elapsedSeconds >= maxDurationSeconds) {
                    AppLogger.info(this@ScreenRecordService, "Auto-stop reached (${maxDurationSeconds}s)")
                    stopCaptureAndSelf()
                    return
                }
            }
            if (isRecording) {
                mainHandler.postDelayed(this, 1000L)
            }
        }
    }

    companion object {
        const val CHANNEL_ID = "sr_master_recording_channel"
        const val NOTIFICATION_ID = 1001
        const val ACTION_START = "com.mosaddaq.srmaster.ACTION_START"
        const val ACTION_PAUSE = "com.mosaddaq.srmaster.ACTION_PAUSE"
        const val ACTION_RESUME = "com.mosaddaq.srmaster.ACTION_RESUME"
        const val ACTION_STOP = "com.mosaddaq.srmaster.ACTION_STOP"
        const val ACTION_SCREENSHOT = "com.mosaddaq.srmaster.ACTION_SCREENSHOT"
        const val ACTION_QUICK_SCREENSHOT = "com.mosaddaq.srmaster.ACTION_QUICK_SCREENSHOT"
        const val ACTION_SCREENSHOT_READY = "com.mosaddaq.srmaster.ACTION_SCREENSHOT_READY"
        const val ACTION_STATE_CHANGED = "com.mosaddaq.srmaster.ACTION_STATE_CHANGED"
        const val EXTRA_RESULT_CODE = "result_code"
        const val EXTRA_RESULT_DATA = "result_data"
        const val EXTRA_WIDTH = "width"
        const val EXTRA_HEIGHT = "height"
        const val EXTRA_FPS = "fps"
        const val EXTRA_BITRATE = "bitrate"
        const val EXTRA_MIC = "mic_enabled"
        const val EXTRA_REGION_MODE = "region_mode"
        const val EXTRA_MANUAL_LEFT = "manual_left"
        const val EXTRA_MANUAL_TOP = "manual_top"
        const val EXTRA_MANUAL_RIGHT = "manual_right"
        const val EXTRA_MANUAL_BOTTOM = "manual_bottom"
        const val EXTRA_SELECT_REGION = "select_region"
        const val EXTRA_RESTORE_BUBBLE = "restore_bubble"
        const val EXTRA_INTERNAL_AUDIO = "internal_audio"
        const val EXTRA_MIC_VOL = "mic_volume"
        const val EXTRA_INTERNAL_VOL = "internal_volume"
        const val EXTRA_AUTO_STOP_MIN = "auto_stop_min"
        const val EXTRA_FILE_PREFIX = "file_prefix"
    }

    override fun onCreate() {
        super.onCreate()
        createNotificationChannel()
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        when (intent?.action) {
            ACTION_START -> startCapture(intent)
            ACTION_SCREENSHOT -> captureScreenshot(intent)
            ACTION_QUICK_SCREENSHOT -> captureQuickScreenshotWhileRecording(
                selectRegion = intent.getBooleanExtra(EXTRA_SELECT_REGION, false)
            )
            ACTION_PAUSE -> pauseCapture()
            ACTION_RESUME -> resumeCapture()
            ACTION_STOP -> stopCaptureAndSelf()
        }
        return START_NOT_STICKY
    }

    private fun extractResultData(intent: Intent): Intent? {
        return if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            intent.getParcelableExtra(EXTRA_RESULT_DATA, Intent::class.java)
        } else {
            @Suppress("DEPRECATION")
            intent.getParcelableExtra(EXTRA_RESULT_DATA)
        }
    }

    private fun startCapture(intent: Intent) {
        if (isRecording) return
        val recordMic = intent.getBooleanExtra(EXTRA_MIC, true)
        val serviceType = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R && recordMic) {
                ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION or ServiceInfo.FOREGROUND_SERVICE_TYPE_MICROPHONE
            } else {
                ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION
            }
        } else {
            0
        }

        ServiceCompat.startForeground(
            this,
            NOTIFICATION_ID,
            buildNotification("Preparing capture..."),
            serviceType
        )

        val resultCode = intent.getIntExtra(EXTRA_RESULT_CODE, -1)
        val resultData = extractResultData(intent)
        if (resultData == null) {
            RecordingState.statusMessage = "Missing capture consent"
            broadcastState()
            stopSelf()
            return
        }

        val recordInternal = intent.getBooleanExtra(EXTRA_INTERNAL_AUDIO, false) && Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q
        val micVol = intent.getFloatExtra(EXTRA_MIC_VOL, 1.0f).coerceIn(0f, 1.5f)
        val internalVol = intent.getFloatExtra(EXTRA_INTERNAL_VOL, 1.0f).coerceIn(0f, 1.5f)
        maxDurationSeconds = intent.getIntExtra(EXTRA_AUTO_STOP_MIN, 0).coerceAtLeast(0).toLong() * 60L
        val rawPrefix = intent.getStringExtra(EXTRA_FILE_PREFIX)?.trim().orEmpty()
        val safePrefix = rawPrefix.replace(Regex("[^a-zA-Z0-9_-]"), "_").ifEmpty { "SR_Master" }

        val width = ensureEven(intent.getIntExtra(EXTRA_WIDTH, 1080))
        val height = ensureEven(intent.getIntExtra(EXTRA_HEIGHT, 1920))
        val fps = intent.getIntExtra(EXTRA_FPS, 30)
        val bitrate = intent.getIntExtra(EXTRA_BITRATE, 2_800_000)
        val regionMode = intent.getStringExtra(EXTRA_REGION_MODE) ?: "fullscreen"

        if (!hasEnoughStorage()) {
            RecordingState.statusMessage = "Low storage — free at least 120 MB"
            AppLogger.warn(this, "Recording blocked: low storage")
            mainHandler.post { Toast.makeText(applicationContext, "Low storage — free at least 120 MB", Toast.LENGTH_LONG).show() }
            broadcastState()
            stopSelf()
            return
        }

        try {
            AppLogger.info(this, "Start capture: ${width}x${height} ${fps}fps mode=$regionMode mic=$recordMic internal=$recordInternal max=${maxDurationSeconds}s")
            val projectionMgr = getSystemService(Context.MEDIA_PROJECTION_SERVICE) as MediaProjectionManager
            mediaProjection = projectionMgr.getMediaProjection(resultCode, resultData)?.apply {
                registerCallback(object : MediaProjection.Callback() {
                    override fun onStop() = stopCaptureAndSelf()
                }, mainHandler)
            }

            val fileName = "${safePrefix}_${System.currentTimeMillis()}.mp4"
            currentFileName = fileName
            val values = ContentValues().apply {
                put(MediaStore.Video.Media.DISPLAY_NAME, fileName)
                put(MediaStore.Video.Media.MIME_TYPE, "video/mp4")
                if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                    put(MediaStore.Video.Media.RELATIVE_PATH, "${Environment.DIRECTORY_MOVIES}/SRMaster")
                }
            }
            val uri = contentResolver.insert(MediaStore.Video.Media.EXTERNAL_CONTENT_URI, values)
                ?: return stopCaptureAndSelf()
            outputPfd = contentResolver.openFileDescriptor(uri, "w") ?: return stopCaptureAndSelf()

            val useHevc = isHevcSupported()
            val audioBitrate = when {
                bitrate >= 4_500_000 -> 128_000
                bitrate >= 2_200_000 -> 96_000
                else -> 64_000
            }

            var startedManual = false
            val useCodecPipeline = regionMode == "manual" || recordInternal
            if (useCodecPipeline) {
                val dm = resources.displayMetrics
                val srcW = ensureEven(dm.widthPixels.coerceAtLeast(16))
                val srcH = ensureEven(dm.heightPixels.coerceAtLeast(16))
                val cropRect = if (regionMode == "manual") {
                    val ml = intent.getFloatExtra(EXTRA_MANUAL_LEFT, 0f).coerceIn(0f, 0.9f)
                    val mt = intent.getFloatExtra(EXTRA_MANUAL_TOP, 0f).coerceIn(0f, 0.9f)
                    val mr = intent.getFloatExtra(EXTRA_MANUAL_RIGHT, 1f).coerceIn((ml + 0.08f).coerceAtMost(1f), 1f)
                    val mb = intent.getFloatExtra(EXTRA_MANUAL_BOTTOM, 1f).coerceIn((mt + 0.08f).coerceAtMost(1f), 1f)
                    val cropLeft = (ml * srcW).toInt().coerceIn(0, srcW - 16)
                    val cropTop = (mt * srcH).toInt().coerceIn(0, srcH - 16)
                    val cropRight = (mr * srcW).toInt().coerceIn(cropLeft + 16, srcW)
                    val cropBottom = (mb * srcH).toInt().coerceIn(cropTop + 16, srcH)
                    Rect(cropLeft, cropTop, cropRight, cropBottom)
                } else {
                    Rect(0, 0, srcW, srcH)
                }
                val outW = ensureEven(if (regionMode == "manual") cropRect.width().coerceAtLeast(64) else width.coerceAtMost(srcW))
                val outH = ensureEven(if (regionMode == "manual") cropRect.height().coerceAtLeast(64) else height.coerceAtMost(srcH))
                val cropAreaRatio = (outW.toFloat() * outH.toFloat()) / (srcW.toFloat() * srcH.toFloat()).coerceAtLeast(1f)
                val cropBitrate = (bitrate * cropAreaRatio.coerceIn(0.25f, 1.0f)).toInt().coerceAtLeast(800_000)

                val rec = ManualRegionRecorder(
                    context = this,
                    projection = mediaProjection!!,
                    fd = outputPfd!!.fileDescriptor,
                    srcWidth = srcW,
                    srcHeight = srcH,
                    densityDpi = dm.densityDpi,
                    cropRect = cropRect,
                    outWidth = outW,
                    outHeight = outH,
                    fps = fps,
                    videoBitrate = cropBitrate,
                    audioBitrate = audioBitrate,
                    recordMic = recordMic,
                    recordInternal = recordInternal,
                    micVolume = micVol,
                    internalVolume = internalVol
                )
                if (rec.start()) {
                    manualRecorder = rec
                    startedManual = true
                } else {
                    AppLogger.warn(this, "Codec pipeline failed to start; falling back to MediaRecorder")
                }
            }

            if (!startedManual) {
                val recorder = createConfiguredRecorder(
                    useHevc = useHevc,
                    recordMic = recordMic,
                    width = width,
                    height = height,
                    fps = fps,
                    baseBitrate = bitrate,
                    audioBitrate = audioBitrate
                )
                mediaRecorder = try {
                    recorder.also { it.prepare() }
                } catch (_: Exception) {
                    recorder.reset()
                    recorder.release()
                    if (useHevc) {
                        // Fallback gracefully to universally supported H.264 if HEVC prepare fails
                        createConfiguredRecorder(
                            useHevc = false,
                            recordMic = recordMic,
                            width = width,
                            height = height,
                            fps = fps,
                            baseBitrate = bitrate,
                            audioBitrate = audioBitrate
                        ).also { it.prepare() }
                    } else {
                        throw IllegalStateException("MediaRecorder prepare failed")
                    }
                }

                virtualDisplay = mediaProjection?.createVirtualDisplay(
                    "SRMasterDisplay",
                    width,
                    height,
                    resources.displayMetrics.densityDpi,
                    DisplayManager.VIRTUAL_DISPLAY_FLAG_AUTO_MIRROR,
                    mediaRecorder!!.surface,
                    null,
                    mainHandler
                )

                mediaRecorder?.start()
            }

            isRecording = true
            isPaused = false
            elapsedSeconds = 0L
            RecordingState.isRecording = true
            RecordingState.isPaused = false
            RecordingState.elapsedSeconds = 0L
            RecordingState.statusMessage = if (startedManual) "Recording region" else "Recording"
            mainHandler.removeCallbacks(timerRunnable)
            mainHandler.postDelayed(timerRunnable, 1000L)
            FloatingOverlayService.startForRecording(this, if (startedManual) "manual" else regionMode)
            updateNotification(if (startedManual) "Recording selected region" else "Recording screen")
            broadcastState()
        } catch (ex: Exception) {
            AppLogger.error(this, "Capture error", ex)
            RecordingState.statusMessage = "Capture error: ${ex.message ?: "failed"}"
            stopCaptureAndSelf()
        }
    }

    private fun captureQuickScreenshotWhileRecording(selectRegion: Boolean = false) {
        val projection = mediaProjection
        if (!isRecording || projection == null) {
            RecordingState.restoreBubbleAfterCrop = false
            FloatingOverlayService.restoreBubbleAfterDelay(this, 1000L)
            return
        }

        val dm = resources.displayMetrics
        val width = dm.widthPixels.coerceAtLeast(1)
        val height = dm.heightPixels.coerceAtLeast(1)
        val dpi = dm.densityDpi

        var tempReader: ImageReader? = null
        var tempDisplay: VirtualDisplay? = null

        fun finishTempCapture(restoreNow: Boolean) {
            try { tempDisplay?.release() } catch (_: Exception) {}
            try { tempReader?.close() } catch (_: Exception) {}
            tempDisplay = null
            tempReader = null
            broadcastState()
            if (restoreNow) {
                FloatingOverlayService.restoreBubbleAfterDelay(this, 1000L)
            }
        }

        try {
            val reader = ImageReader.newInstance(width, height, PixelFormat.RGBA_8888, 2)
            tempReader = reader
            tempDisplay = projection.createVirtualDisplay(
                "SRMasterQuickShot",
                width,
                height,
                dpi,
                DisplayManager.VIRTUAL_DISPLAY_FLAG_AUTO_MIRROR,
                reader.surface,
                null,
                mainHandler
            )
            acquireFrameWithRetry(
                reader = reader,
                width = width,
                height = height,
                attemptsLeft = 8,
                initialDelayMs = 180L,
                retryDelayMs = 90L,
                onFrame = { bmp ->
                    var openedCrop = false
                    try {
                        if (selectRegion) {
                            openedCrop = openManualRegionCrop(bmp)
                        } else {
                            saveAndCopyFullBitmap(bmp)
                        }
                    } catch (_: Exception) {
                        RecordingState.statusMessage = "Save screenshot failed"
                        RecordingState.restoreBubbleAfterCrop = false
                    } finally {
                        if (!bmp.isRecycled) bmp.recycle()
                        finishTempCapture(restoreNow = !openedCrop)
                    }
                },
                onTimeout = {
                    RecordingState.statusMessage = "Screenshot timed out"
                    RecordingState.restoreBubbleAfterCrop = false
                    mainHandler.post {
                        Toast.makeText(applicationContext, "Screenshot failed — try again", Toast.LENGTH_SHORT).show()
                    }
                    finishTempCapture(restoreNow = true)
                }
            )
        } catch (_: Exception) {
            RecordingState.statusMessage = "Screenshot unavailable during recording"
            RecordingState.restoreBubbleAfterCrop = false
            mainHandler.post {
                Toast.makeText(
                    applicationContext,
                    "Stop recording to capture on this Android version",
                    Toast.LENGTH_SHORT
                ).show()
            }
            finishTempCapture(restoreNow = true)
        }
    }

    private fun captureScreenshot(intent: Intent) {
        val serviceType = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION
        } else {
            0
        }
        ServiceCompat.startForeground(
            this,
            NOTIFICATION_ID,
            buildNotification("Capturing screenshot..."),
            serviceType
        )
        val restoreBubble = intent.getBooleanExtra(EXTRA_RESTORE_BUBBLE, false)
        // Temporarily hide floating button so screenshot stays clean (keep overlay service alive if restoring bubble)
        if (!restoreBubble) {
            FloatingOverlayService.stopOverlay(this)
        }

        val selectRegion = intent.getBooleanExtra(EXTRA_SELECT_REGION, false)
        val resultCode = intent.getIntExtra(EXTRA_RESULT_CODE, -1)
        val resultData = extractResultData(intent)
        if (resultData == null) {
            if (restoreBubble) FloatingOverlayService.restoreBubbleAfterDelay(this, 1000L)
            stopForeground(STOP_FOREGROUND_REMOVE)
            stopSelf()
            return
        }

        val dm = resources.displayMetrics
        val width = dm.widthPixels.coerceAtLeast(1)
        val height = dm.heightPixels.coerceAtLeast(1)
        val dpi = dm.densityDpi

        try {
            val projectionMgr = getSystemService(Context.MEDIA_PROJECTION_SERVICE) as MediaProjectionManager
            val projection = projectionMgr.getMediaProjection(resultCode, resultData)
                ?: throw IllegalStateException("MediaProjection unavailable")
            mediaProjection = projection
            projection.registerCallback(object : MediaProjection.Callback() {
                override fun onStop() {
                    if (mediaProjection != null) {
                        cleanupScreenshotAndStop(restoreBubble)
                    }
                }
            }, mainHandler)

            val reader = ImageReader.newInstance(width, height, PixelFormat.RGBA_8888, 2)
            imageReader = reader
            virtualDisplay = projection.createVirtualDisplay(
                "SRMasterShot",
                width,
                height,
                dpi,
                DisplayManager.VIRTUAL_DISPLAY_FLAG_AUTO_MIRROR,
                reader.surface,
                null,
                mainHandler
            )

            acquireFrameWithRetry(
                reader = reader,
                width = width,
                height = height,
                attemptsLeft = 8,
                initialDelayMs = 350L,
                retryDelayMs = 90L,
                onFrame = { bmp ->
                    handleCapturedScreenshotBitmap(bmp, selectRegion, restoreBubble)
                },
                onTimeout = {
                    RecordingState.statusMessage = "Screenshot timed out"
                    broadcastState()
                    cleanupScreenshotAndStop(restoreBubble)
                }
            )
        } catch (ex: Exception) {
            RecordingState.statusMessage = "Screenshot failed"
            broadcastState()
            cleanupScreenshotAndStop(restoreBubble)
        }
    }

    private fun acquireFrameWithRetry(
        reader: ImageReader,
        width: Int,
        height: Int,
        attemptsLeft: Int,
        initialDelayMs: Long,
        retryDelayMs: Long,
        onFrame: (Bitmap) -> Unit,
        onTimeout: () -> Unit
    ) {
        fun tryRead(remaining: Int) {
            val image = try { reader.acquireLatestImage() } catch (_: Exception) { null }
            if (image != null) {
                try {
                    val plane = image.planes[0]
                    val buffer = plane.buffer
                    val pixelStride = plane.pixelStride
                    val rowStride = plane.rowStride
                    val rowPadding = rowStride - pixelStride * width
                    val rawBmp = Bitmap.createBitmap(
                        width + rowPadding / pixelStride,
                        height,
                        Bitmap.Config.ARGB_8888
                    )
                    rawBmp.copyPixelsFromBuffer(buffer)
                    val cropped = Bitmap.createBitmap(rawBmp, 0, 0, width, height)
                    if (cropped !== rawBmp) rawBmp.recycle()
                    onFrame(cropped)
                } catch (_: Exception) {
                    onTimeout()
                } finally {
                    try { image.close() } catch (_: Exception) {}
                }
            } else if (remaining > 0) {
                mainHandler.postDelayed({ tryRead(remaining - 1) }, retryDelayMs)
            } else {
                onTimeout()
            }
        }
        mainHandler.postDelayed({ tryRead(attemptsLeft) }, initialDelayMs)
    }

    private fun openManualRegionCrop(bitmap: Bitmap): Boolean {
        return try {
            val tempFile = File(cacheDir, "pending_region_shot.png")
            tempFile.outputStream().use { out ->
                bitmap.compress(Bitmap.CompressFormat.PNG, 100, out)
            }
            RecordingState.pendingCropPath = tempFile.absolutePath
            RecordingState.statusMessage = "Select region..."
            sendBroadcast(Intent(ACTION_SCREENSHOT_READY).setPackage(packageName))
            val openIntent = Intent(this, MainActivity::class.java).apply {
                addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_SINGLE_TOP)
            }
            startActivity(openIntent)
            true
        } catch (_: Exception) {
            RecordingState.restoreBubbleAfterCrop = false
            false
        }
    }

    private fun handleCapturedScreenshotBitmap(cropped: Bitmap, selectRegion: Boolean, restoreBubble: Boolean) {
        var openedCrop = false
        try {
            if (selectRegion) {
                openedCrop = openManualRegionCrop(cropped)
                if (openedCrop) {
                    cropped.recycle()
                    return
                }
            } else {
                saveAndCopyFullBitmap(cropped)
            }
            cropped.recycle()
        } catch (ex: Exception) {
            RecordingState.statusMessage = "Save screenshot failed"
            RecordingState.restoreBubbleAfterCrop = false
        } finally {
            broadcastState()
            cleanupScreenshotAndStop(restoreBubble = restoreBubble && !openedCrop)
        }
    }

    private fun saveAndCopyFullBitmap(bitmap: Bitmap) {
        val fileName = "SR_Shot_${System.currentTimeMillis()}.png"
        val values = ContentValues().apply {
            put(MediaStore.Images.Media.DISPLAY_NAME, fileName)
            put(MediaStore.Images.Media.MIME_TYPE, "image/png")
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                put(MediaStore.Images.Media.RELATIVE_PATH, "${Environment.DIRECTORY_PICTURES}/SRMaster")
            }
        }
        val uri = contentResolver.insert(MediaStore.Images.Media.EXTERNAL_CONTENT_URI, values)
        if (uri != null) {
            contentResolver.openOutputStream(uri)?.use { out ->
                bitmap.compress(Bitmap.CompressFormat.PNG, 100, out)
            }
            val copied = try {
                val clipboard = getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
                val clip = ClipData.newUri(contentResolver, "SR Master Screenshot", uri)
                clipboard.setPrimaryClip(clip)
                true
            } catch (_: Exception) {
                false
            }
            RecordingState.lastSavedName = fileName
            RecordingState.lastShotUri = uri.toString()
            RecordingState.statusMessage = if (copied) "Copied & saved $fileName" else "Saved $fileName"
            AppLogger.info(this, "Screenshot saved: $fileName")
            mainHandler.post {
                val msg = if (copied) "Screenshot copied to clipboard" else "Screenshot saved"
                Toast.makeText(applicationContext, msg, Toast.LENGTH_SHORT).show()
            }
        }
    }

    private fun cleanupScreenshotAndStop(restoreBubble: Boolean = false) {
        imageReader?.close()
        imageReader = null
        virtualDisplay?.release()
        virtualDisplay = null
        val projectionToStop = mediaProjection
        mediaProjection = null
        try { projectionToStop?.stop() } catch (_: Exception) {}
        if (restoreBubble) {
            FloatingOverlayService.restoreBubbleAfterDelay(this, 1000L)
        }
        stopForeground(STOP_FOREGROUND_REMOVE)
        stopSelf()
    }

    private fun pauseCapture() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.N && isRecording && !isPaused) {
            manualRecorder?.pause() ?: mediaRecorder?.pause()
            isPaused = true
            RecordingState.isPaused = true
            RecordingState.statusMessage = "Paused"
            updateNotification("Recording paused")
            broadcastState()
        }
    }

    private fun resumeCapture() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.N && isRecording && isPaused) {
            manualRecorder?.resume() ?: mediaRecorder?.resume()
            isPaused = false
            RecordingState.isPaused = false
            RecordingState.statusMessage = "Recording"
            updateNotification("Recording screen")
            broadcastState()
        }
    }

    private fun stopCaptureAndSelf() {
        mainHandler.removeCallbacks(timerRunnable)
        val wasRecording = isRecording
        try {
            if (isRecording) {
                manualRecorder?.stop() ?: mediaRecorder?.stop()
            }
        } catch (_: RuntimeException) {
            // Avoid crash if stopped immediately after start
        } finally {
            isRecording = false
            isPaused = false
            RecordingState.isRecording = false
            RecordingState.isPaused = false
            RecordingState.elapsedSeconds = 0L
            if (wasRecording && currentFileName != null) {
                RecordingState.lastSavedName = currentFileName
                RecordingState.statusMessage = "Saved to Movies/SRMaster"
            }
            manualRecorder = null
            mediaRecorder?.reset()
            mediaRecorder?.release()
            mediaRecorder = null
            imageReader?.close()
            imageReader = null
            virtualDisplay?.release()
            virtualDisplay = null
            mediaProjection?.stop()
            mediaProjection = null
            outputPfd?.close()
            outputPfd = null
            FloatingOverlayService.stopOverlay(this)
            broadcastState()
            stopForeground(STOP_FOREGROUND_REMOVE)
            stopSelf()
        }
    }

    private fun broadcastState() {
        val update = Intent(ACTION_STATE_CHANGED).apply {
            setPackage(packageName)
        }
        sendBroadcast(update)
    }

    private fun createConfiguredRecorder(
        useHevc: Boolean,
        recordMic: Boolean,
        width: Int,
        height: Int,
        fps: Int,
        baseBitrate: Int,
        audioBitrate: Int
    ): MediaRecorder {
        // HEVC (H.265) delivers identical HD clarity at ~50% the bitrate of H.264
        val targetBitrate = if (useHevc) {
            (baseBitrate * 0.50f).toInt().coerceAtLeast(700_000)
        } else {
            baseBitrate.coerceAtLeast(1_000_000)
        }
        return (if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            MediaRecorder(this)
        } else {
            @Suppress("DEPRECATION")
            MediaRecorder()
        }).apply {
            if (recordMic) setAudioSource(MediaRecorder.AudioSource.MIC)
            setVideoSource(MediaRecorder.VideoSource.SURFACE)
            setOutputFormat(MediaRecorder.OutputFormat.MPEG_4)
            setVideoEncoder(if (useHevc) MediaRecorder.VideoEncoder.HEVC else MediaRecorder.VideoEncoder.H264)
            if (!useHevc && Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
                // H.264 High Profile (CABAC) trims ~15-25% off file size at identical HD quality
                try {
                    setVideoEncodingProfileLevel(
                        MediaCodecInfo.CodecProfileLevel.AVCProfileHigh,
                        MediaCodecInfo.CodecProfileLevel.AVCLevel41
                    )
                } catch (_: Exception) {}
            }
            if (recordMic) {
                setAudioEncoder(MediaRecorder.AudioEncoder.AAC)
                setAudioChannels(1)
                setAudioEncodingBitRate(audioBitrate)
                setAudioSamplingRate(48_000)
            }
            setVideoSize(width, height)
            setVideoFrameRate(fps)
            setVideoEncodingBitRate(targetBitrate)
            setOutputFile(outputPfd!!.fileDescriptor)
        }
    }

    private fun isHevcSupported(): Boolean {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.N) return false
        return try {
            val list = MediaCodecList(MediaCodecList.REGULAR_CODECS)
            val encoders = list.codecInfos.filter { info ->
                info.isEncoder && info.supportedTypes.any { it.equals("video/hevc", ignoreCase = true) }
            }
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                // Prefer hardware-accelerated HEVC encoder for cool, fast, ultra-compact HD capture
                encoders.any { it.isHardwareAccelerated } || encoders.isNotEmpty()
            } else {
                encoders.isNotEmpty()
            }
        } catch (_: Exception) {
            false
        }
    }

    private fun ensureEven(v: Int): Int = if (v % 2 == 0) v.coerceAtLeast(2) else (v - 1).coerceAtLeast(2)

    private fun hasEnoughStorage(minBytes: Long = 120L * 1024L * 1024L): Boolean {
        return try {
            val dir = Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_MOVIES)
            val stat = StatFs((dir.parentFile ?: filesDir).absolutePath)
            stat.availableBytes >= minBytes
        } catch (_: Exception) {
            true
        }
    }

    private fun buildNotification(statusText: String): Notification {
        val stopPending = PendingIntent.getService(
            this, 1,
            Intent(this, ScreenRecordService::class.java).apply { action = ACTION_STOP },
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT
        )
        val toggleAction = if (isPaused) ACTION_RESUME else ACTION_PAUSE
        val toggleLabel = if (isPaused) "Resume" else "Pause"
        val togglePending = PendingIntent.getService(
            this, 2,
            Intent(this, ScreenRecordService::class.java).apply { action = toggleAction },
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT
        )

        val showControlsPending = PendingIntent.getService(
            this, 3,
            Intent(this, FloatingOverlayService::class.java).apply {
                action = FloatingOverlayService.ACTION_SHOW_BUBBLE
            },
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT
        )

        return NotificationCompat.Builder(this, CHANNEL_ID)
            .setContentTitle("SR Master")
            .setContentText(statusText)
            .setSmallIcon(android.R.drawable.presence_video_online)
            .setOngoing(true)
            .addAction(0, toggleLabel, togglePending)
            .addAction(0, "Controls", showControlsPending)
            .addAction(0, "Stop", stopPending)
            .build()
    }

    private fun updateNotification(statusText: String) {
        val mgr = getSystemService(NOTIFICATION_SERVICE) as NotificationManager
        mgr.notify(NOTIFICATION_ID, buildNotification(statusText))
    }

    private fun createNotificationChannel() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            val channel = NotificationChannel(
                CHANNEL_ID,
                "SR Master Recording",
                NotificationManager.IMPORTANCE_LOW
            )
            val mgr = getSystemService(NOTIFICATION_SERVICE) as NotificationManager
            mgr.createNotificationChannel(channel)
        }
    }

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onDestroy() {
        mainHandler.removeCallbacks(timerRunnable)
        if (isRecording) stopCaptureAndSelf()
        super.onDestroy()
    }
}
