package com.mosaddaq.srmaster.capture

import android.content.Context
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.PixelFormat
import android.graphics.Rect
import android.hardware.display.DisplayManager
import android.hardware.display.VirtualDisplay
import android.media.AudioAttributes
import android.media.AudioFormat
import android.media.AudioPlaybackCaptureConfiguration
import android.media.AudioRecord
import android.media.ImageReader
import android.media.MediaCodec
import android.media.MediaCodecInfo
import android.media.MediaFormat
import android.media.MediaMuxer
import android.media.MediaRecorder
import android.media.projection.MediaProjection
import android.os.Build
import android.os.Handler
import android.os.HandlerThread
import android.os.SystemClock
import android.view.Surface
import java.io.FileDescriptor

/**
 * Records a user-selected rectangular sub-region of the screen by reading frames
 * from a VirtualDisplay ImageReader, drawing the cropped rectangle onto a
 * hardware-backed H.264 MediaCodec input surface, and muxing to MP4.
 * Supports pause/resume and optional microphone AAC audio.
 */
class ManualRegionRecorder(
    private val context: Context,
    private val projection: MediaProjection,
    private val fd: FileDescriptor,
    private val srcWidth: Int,
    private val srcHeight: Int,
    private val densityDpi: Int,
    private val cropRect: Rect,
    private val outWidth: Int,
    private val outHeight: Int,
    private val fps: Int,
    private val videoBitrate: Int,
    private val audioBitrate: Int,
    private val recordMic: Boolean,
    private val recordInternal: Boolean = false,
    private val micVolume: Float = 1.0f,
    private val internalVolume: Float = 1.0f
) {
    private val muxerLock = Any()
    private val framePaint = Paint(Paint.FILTER_BITMAP_FLAG)

    private var muxer: MediaMuxer? = null
    private var videoCodec: MediaCodec? = null
    private var videoInputSurface: Surface? = null
    private var imageReader: ImageReader? = null
    private var virtualDisplay: VirtualDisplay? = null

    private var audioCodec: MediaCodec? = null
    private var audioRecord: AudioRecord? = null
    private var internalAudioRecord: AudioRecord? = null
    private var audioThread: Thread? = null

    private var videoThread: HandlerThread? = null
    private var videoHandler: Handler? = null

    private var videoTrackIndex = -1
    private var audioTrackIndex = -1
    private var muxerStarted = false
    private var audioEnabled = false

    @Volatile private var running = false
    @Volatile private var paused = false
    private var startTimeNs = 0L
    private var pauseStartedNs = 0L
    private var totalPausedNs = 0L
    private var lastVideoPtsUs = -1L
    private var lastAudioPtsUs = -1L
    private var reusableRawBmp: Bitmap? = null

    private val dstRect = Rect(0, 0, outWidth, outHeight)
    private val safeCropRect = Rect(
        cropRect.left.coerceIn(0, (srcWidth - 2).coerceAtLeast(0)),
        cropRect.top.coerceIn(0, (srcHeight - 2).coerceAtLeast(0)),
        cropRect.right.coerceIn(2, srcWidth.coerceAtLeast(2)),
        cropRect.bottom.coerceIn(2, srcHeight.coerceAtLeast(2))
    )

    fun start(): Boolean {
        return try {
            muxer = MediaMuxer(fd, MediaMuxer.OutputFormat.MUXER_OUTPUT_MPEG_4)

            val vFormat = MediaFormat.createVideoFormat(MediaFormat.MIMETYPE_VIDEO_AVC, outWidth, outHeight).apply {
                setInteger(MediaFormat.KEY_COLOR_FORMAT, MediaCodecInfo.CodecCapabilities.COLOR_FormatSurface)
                setInteger(MediaFormat.KEY_BIT_RATE, videoBitrate.coerceAtLeast(800_000))
                setInteger(MediaFormat.KEY_FRAME_RATE, fps.coerceIn(15, 60))
                setInteger(MediaFormat.KEY_I_FRAME_INTERVAL, 1)
            }
            val vCodec = MediaCodec.createEncoderByType(MediaFormat.MIMETYPE_VIDEO_AVC)
            vCodec.configure(vFormat, null, null, MediaCodec.CONFIGURE_FLAG_ENCODE)
            val surface = vCodec.createInputSurface()
            vCodec.start()
            videoCodec = vCodec
            videoInputSurface = surface

            if (recordMic || (recordInternal && Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q)) {
                audioEnabled = setupAudioEncoder()
            }

            val reader = ImageReader.newInstance(srcWidth, srcHeight, PixelFormat.RGBA_8888, 2)
            imageReader = reader

            val ht = HandlerThread("SRMasterCropVideo").apply { start() }
            val vh = Handler(ht.looper)
            videoThread = ht
            videoHandler = vh

            virtualDisplay = projection.createVirtualDisplay(
                "SRMasterCropDisplay",
                srcWidth,
                srcHeight,
                densityDpi,
                DisplayManager.VIRTUAL_DISPLAY_FLAG_AUTO_MIRROR,
                reader.surface,
                null,
                vh
            )

            running = true
            paused = false
            startTimeNs = SystemClock.elapsedRealtimeNanos()
            totalPausedNs = 0L

            if (audioEnabled) {
                startAudioLoop()
            }

            val frameIntervalMs = (1000L / fps.coerceIn(15, 60)).coerceAtLeast(16L)
            vh.post(object : Runnable {
                override fun run() {
                    if (!running) return
                    if (!paused) {
                        encodeLatestFrame()
                    }
                    drainVideoEncoder(endOfStream = false)
                    if (running) {
                        vh.postDelayed(this, frameIntervalMs)
                    }
                }
            })
            true
        } catch (_: Exception) {
            releaseAll()
            false
        }
    }

    private fun setupAudioEncoder(): Boolean {
        return try {
            val sampleRate = 48_000
            val channelConfig = AudioFormat.CHANNEL_IN_MONO
            val pcmFormat = AudioFormat.ENCODING_PCM_16BIT
            val minBuf = AudioRecord.getMinBufferSize(sampleRate, channelConfig, pcmFormat)
            if (minBuf <= 0) return false
            val bufBytes = (minBuf * 2).coerceAtLeast(4096)

            var micRec: AudioRecord? = null
            if (recordMic) {
                try {
                    val r = AudioRecord(
                        MediaRecorder.AudioSource.MIC,
                        sampleRate,
                        channelConfig,
                        pcmFormat,
                        bufBytes
                    )
                    if (r.state == AudioRecord.STATE_INITIALIZED) {
                        r.startRecording()
                        micRec = r
                    } else {
                        r.release()
                    }
                } catch (_: SecurityException) {
                    micRec = null
                } catch (_: Exception) {
                    micRec = null
                }
            }

            var intRec: AudioRecord? = null
            if (recordInternal && Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                try {
                    val cfg = AudioPlaybackCaptureConfiguration.Builder(projection)
                        .addMatchingUsage(AudioAttributes.USAGE_MEDIA)
                        .addMatchingUsage(AudioAttributes.USAGE_GAME)
                        .addMatchingUsage(AudioAttributes.USAGE_UNKNOWN)
                        .build()
                    val fmt = AudioFormat.Builder()
                        .setEncoding(pcmFormat)
                        .setSampleRate(sampleRate)
                        .setChannelMask(channelConfig)
                        .build()
                    val r = AudioRecord.Builder()
                        .setAudioFormat(fmt)
                        .setBufferSizeInBytes(bufBytes)
                        .setAudioPlaybackCaptureConfig(cfg)
                        .build()
                    if (r.state == AudioRecord.STATE_INITIALIZED) {
                        r.startRecording()
                        intRec = r
                    } else {
                        r.release()
                    }
                } catch (_: Exception) {
                    intRec = null
                }
            }

            if (micRec == null && intRec == null) return false

            val aFormat = MediaFormat.createAudioFormat(MediaFormat.MIMETYPE_AUDIO_AAC, sampleRate, 1).apply {
                setInteger(MediaFormat.KEY_AAC_PROFILE, MediaCodecInfo.CodecProfileLevel.AACObjectLC)
                setInteger(MediaFormat.KEY_BIT_RATE, audioBitrate.coerceAtLeast(64_000))
                setInteger(MediaFormat.KEY_MAX_INPUT_SIZE, 16_384)
            }
            val aCodec = MediaCodec.createEncoderByType(MediaFormat.MIMETYPE_AUDIO_AAC)
            aCodec.configure(aFormat, null, null, MediaCodec.CONFIGURE_FLAG_ENCODE)
            aCodec.start()

            audioRecord = micRec
            internalAudioRecord = intRec
            audioCodec = aCodec
            true
        } catch (_: Exception) {
            try { audioRecord?.release() } catch (_: Exception) {}
            try { internalAudioRecord?.release() } catch (_: Exception) {}
            try { audioCodec?.release() } catch (_: Exception) {}
            audioRecord = null
            internalAudioRecord = null
            audioCodec = null
            false
        }
    }

    private fun currentPtsUs(): Long {
        val elapsedNs = (SystemClock.elapsedRealtimeNanos() - startTimeNs - totalPausedNs).coerceAtLeast(0L)
        return elapsedNs / 1_000L
    }

    private fun encodeLatestFrame() {
        val reader = imageReader ?: return
        val surface = videoInputSurface ?: return
        val image = try { reader.acquireLatestImage() } catch (_: Exception) { null } ?: return
        try {
            val plane = image.planes[0]
            val buffer = plane.buffer
            val pixelStride = plane.pixelStride.coerceAtLeast(1)
            val rowStride = plane.rowStride
            val rowPadding = (rowStride - pixelStride * srcWidth).coerceAtLeast(0)
            val bmpWidth = srcWidth + (rowPadding / pixelStride)

            val raw = reusableRawBmp?.takeIf { !it.isRecycled && it.width == bmpWidth && it.height == srcHeight }
                ?: Bitmap.createBitmap(bmpWidth, srcHeight, Bitmap.Config.ARGB_8888).also {
                    reusableRawBmp?.recycle()
                    reusableRawBmp = it
                }
            buffer.rewind()
            raw.copyPixelsFromBuffer(buffer)

            val canvas: Canvas = try {
                surface.lockHardwareCanvas()
            } catch (_: Exception) {
                surface.lockCanvas(null)
            }
            try {
                canvas.drawColor(Color.BLACK)
                canvas.drawBitmap(raw, safeCropRect, dstRect, framePaint)
            } finally {
                surface.unlockCanvasAndPost(canvas)
            }
        } catch (_: Exception) {
            // Skip frame gracefully if surface or image momentarily unavailable
        } finally {
            try { image.close() } catch (_: Exception) {}
        }
    }

    private fun startAudioLoop() {
        audioThread = Thread {
            val micBuf = ByteArray(4096)
            val intBuf = ByteArray(4096)
            val mixBuf = ByteArray(4096)
            val aCodec = audioCodec ?: return@Thread
            val micRec = audioRecord
            val intRec = internalAudioRecord
            val mVol = micVolume.coerceIn(0f, 1.5f)
            val iVol = internalVolume.coerceIn(0f, 1.5f)
            while (running) {
                if (paused) {
                    try { Thread.sleep(20L) } catch (_: InterruptedException) { break }
                    continue
                }
                val readMic = if (micRec != null) try { micRec.read(micBuf, 0, micBuf.size) } catch (_: Exception) { -1 } else 0
                val readInt = if (intRec != null) try { intRec.read(intBuf, 0, intBuf.size) } catch (_: Exception) { -1 } else 0
                val bytes = maxOf(readMic.coerceAtLeast(0), readInt.coerceAtLeast(0))
                if (bytes > 1) {
                    val sampleCount = bytes / 2
                    for (s in 0 until sampleCount) {
                        val idx = s * 2
                        val micSample = if (idx + 1 < readMic) {
                            ((micBuf[idx].toInt() and 0xFF) or (micBuf[idx + 1].toInt() shl 8)).toShort()
                        } else 0
                        val intSample = if (idx + 1 < readInt) {
                            ((intBuf[idx].toInt() and 0xFF) or (intBuf[idx + 1].toInt() shl 8)).toShort()
                        } else 0
                        val mixed = ((micSample * mVol) + (intSample * iVol)).toInt().coerceIn(-32768, 32767)
                        mixBuf[idx] = (mixed and 0xFF).toByte()
                        mixBuf[idx + 1] = ((mixed shr 8) and 0xFF).toByte()
                    }
                    val outLen = sampleCount * 2
                    val inIdx = try { aCodec.dequeueInputBuffer(10_000L) } catch (_: Exception) { -1 }
                    if (inIdx >= 0) {
                        val inBuf = aCodec.getInputBuffer(inIdx)
                        if (inBuf != null) {
                            inBuf.clear()
                            val toCopy = outLen.coerceAtMost(inBuf.remaining())
                            inBuf.put(mixBuf, 0, toCopy)
                            var pts = currentPtsUs()
                            if (pts <= lastAudioPtsUs) pts = lastAudioPtsUs + 1L
                            lastAudioPtsUs = pts
                            try {
                                aCodec.queueInputBuffer(inIdx, 0, toCopy, pts, 0)
                            } catch (_: Exception) {}
                        }
                    }
                }
                drainAudioEncoder(endOfStream = false)
            }
            try {
                val eosIdx = aCodec.dequeueInputBuffer(10_000L)
                if (eosIdx >= 0) {
                    aCodec.queueInputBuffer(eosIdx, 0, 0, currentPtsUs(), MediaCodec.BUFFER_FLAG_END_OF_STREAM)
                }
            } catch (_: Exception) {}
            drainAudioEncoder(endOfStream = true)
        }.apply {
            name = "SRMasterCropAudio"
            start()
        }
    }

    private fun tryStartMuxerLocked() {
        val m = muxer ?: return
        if (muxerStarted) return
        val videoReady = videoTrackIndex >= 0
        val audioReady = !audioEnabled || audioTrackIndex >= 0
        if (videoReady && audioReady) {
            m.start()
            muxerStarted = true
        }
    }

    private fun drainVideoEncoder(endOfStream: Boolean) {
        val vCodec = videoCodec ?: return
        val info = MediaCodec.BufferInfo()
        var eosAttempts = 0
        while (true) {
            val outIdx = try {
                vCodec.dequeueOutputBuffer(info, if (endOfStream) 10_000L else 0L)
            } catch (_: Exception) {
                break
            }
            if (outIdx == MediaCodec.INFO_TRY_AGAIN_LATER) {
                if (!endOfStream || ++eosAttempts >= 15) break
                continue
            } else if (outIdx == MediaCodec.INFO_OUTPUT_FORMAT_CHANGED) {
                synchronized(muxerLock) {
                    if (videoTrackIndex < 0) {
                        videoTrackIndex = muxer?.addTrack(vCodec.outputFormat) ?: -1
                        tryStartMuxerLocked()
                    }
                }
            } else if (outIdx >= 0) {
                val outBuf = vCodec.getOutputBuffer(outIdx)
                if ((info.flags and MediaCodec.BUFFER_FLAG_CODEC_CONFIG) != 0) {
                    info.size = 0
                }
                if (info.size > 0 && outBuf != null) {
                    synchronized(muxerLock) {
                        if (muxerStarted && videoTrackIndex >= 0) {
                            var pts = info.presentationTimeUs
                            if (pts <= lastVideoPtsUs) pts = lastVideoPtsUs + 1L
                            lastVideoPtsUs = pts
                            info.presentationTimeUs = pts
                            outBuf.position(info.offset)
                            outBuf.limit(info.offset + info.size)
                            try {
                                muxer?.writeSampleData(videoTrackIndex, outBuf, info)
                            } catch (_: Exception) {}
                        }
                    }
                }
                try { vCodec.releaseOutputBuffer(outIdx, false) } catch (_: Exception) {}
                if ((info.flags and MediaCodec.BUFFER_FLAG_END_OF_STREAM) != 0) break
            } else {
                break
            }
        }
    }

    private fun drainAudioEncoder(endOfStream: Boolean) {
        val aCodec = audioCodec ?: return
        val info = MediaCodec.BufferInfo()
        var eosAttempts = 0
        while (true) {
            val outIdx = try {
                aCodec.dequeueOutputBuffer(info, if (endOfStream) 10_000L else 0L)
            } catch (_: Exception) {
                break
            }
            if (outIdx == MediaCodec.INFO_TRY_AGAIN_LATER) {
                if (!endOfStream || ++eosAttempts >= 10) break
                continue
            } else if (outIdx == MediaCodec.INFO_OUTPUT_FORMAT_CHANGED) {
                synchronized(muxerLock) {
                    if (audioTrackIndex < 0) {
                        audioTrackIndex = muxer?.addTrack(aCodec.outputFormat) ?: -1
                        tryStartMuxerLocked()
                    }
                }
            } else if (outIdx >= 0) {
                val outBuf = aCodec.getOutputBuffer(outIdx)
                if ((info.flags and MediaCodec.BUFFER_FLAG_CODEC_CONFIG) != 0) {
                    info.size = 0
                }
                if (info.size > 0 && outBuf != null) {
                    synchronized(muxerLock) {
                        if (muxerStarted && audioTrackIndex >= 0) {
                            outBuf.position(info.offset)
                            outBuf.limit(info.offset + info.size)
                            try {
                                muxer?.writeSampleData(audioTrackIndex, outBuf, info)
                            } catch (_: Exception) {}
                        }
                    }
                }
                try { aCodec.releaseOutputBuffer(outIdx, false) } catch (_: Exception) {}
                if ((info.flags and MediaCodec.BUFFER_FLAG_END_OF_STREAM) != 0) break
            } else {
                break
            }
        }
    }

    fun pause() {
        if (running && !paused) {
            paused = true
            pauseStartedNs = SystemClock.elapsedRealtimeNanos()
        }
    }

    fun resume() {
        if (running && paused) {
            totalPausedNs += (SystemClock.elapsedRealtimeNanos() - pauseStartedNs).coerceAtLeast(0L)
            paused = false
        }
    }

    fun stop() {
        if (!running) {
            releaseAll()
            return
        }
        running = false
        try { audioThread?.join(1500L) } catch (_: Exception) {}
        audioThread = null

        val vh = videoHandler
        if (vh != null) {
            val done = Object()
            vh.post {
                try { videoCodec?.signalEndOfInputStream() } catch (_: Exception) {}
                drainVideoEncoder(endOfStream = true)
                synchronized(done) { done.notifyAll() }
            }
            synchronized(done) {
                try { done.wait(1500L) } catch (_: InterruptedException) {}
            }
        }
        releaseAll()
    }

    private fun releaseAll() {
        running = false
        try { virtualDisplay?.release() } catch (_: Exception) {}
        virtualDisplay = null
        try { imageReader?.close() } catch (_: Exception) {}
        imageReader = null

        try { audioRecord?.stop() } catch (_: Exception) {}
        try { audioRecord?.release() } catch (_: Exception) {}
        audioRecord = null
        try { internalAudioRecord?.stop() } catch (_: Exception) {}
        try { internalAudioRecord?.release() } catch (_: Exception) {}
        internalAudioRecord = null
        try { audioCodec?.stop() } catch (_: Exception) {}
        try { audioCodec?.release() } catch (_: Exception) {}
        audioCodec = null

        try { videoCodec?.stop() } catch (_: Exception) {}
        try { videoCodec?.release() } catch (_: Exception) {}
        videoCodec = null
        try { videoInputSurface?.release() } catch (_: Exception) {}
        videoInputSurface = null

        try {
            videoThread?.quitSafely()
            videoThread?.join(500L)
        } catch (_: Exception) {}
        videoThread = null
        videoHandler = null

        synchronized(muxerLock) {
            if (muxerStarted) {
                try { muxer?.stop() } catch (_: Exception) {}
                muxerStarted = false
            }
            try { muxer?.release() } catch (_: Exception) {}
            muxer = null
        }

        reusableRawBmp?.let { if (!it.isRecycled) it.recycle() }
        reusableRawBmp = null
    }
}
