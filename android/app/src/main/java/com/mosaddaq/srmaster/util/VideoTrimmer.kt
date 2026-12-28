package com.mosaddaq.srmaster.util

import android.content.ContentValues
import android.content.Context
import android.media.MediaCodec
import android.media.MediaExtractor
import android.media.MediaFormat
import android.media.MediaMuxer
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.provider.MediaStore
import java.nio.ByteBuffer

/**
 * Zero-dependency lossless MP4 trimmer built with Android MediaExtractor + MediaMuxer.
 */
object VideoTrimmer {
    fun trimToGallery(
        context: Context,
        srcUri: Uri,
        startMs: Long,
        endMs: Long
    ): Pair<Boolean, String> {
        if (endMs <= startMs + 300L) {
            return false to "End time must be after start time."
        }
        val startUs = startMs.coerceAtLeast(0L) * 1000L
        val endUs = endMs * 1000L

        val extractor = MediaExtractor()
        var muxer: MediaMuxer? = null
        var pfd: android.os.ParcelFileDescriptor? = null
        return try {
            extractor.setDataSource(context, srcUri, null)

            val fileName = "SR_Master_Trim_${System.currentTimeMillis()}.mp4"
            val values = ContentValues().apply {
                put(MediaStore.Video.Media.DISPLAY_NAME, fileName)
                put(MediaStore.Video.Media.MIME_TYPE, "video/mp4")
                if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                    put(MediaStore.Video.Media.RELATIVE_PATH, "${Environment.DIRECTORY_MOVIES}/SRMaster")
                }
            }
            val outUri = context.contentResolver.insert(MediaStore.Video.Media.EXTERNAL_CONTENT_URI, values)
                ?: return false to "Could not create trimmed video file."
            pfd = context.contentResolver.openFileDescriptor(outUri, "w")
                ?: return false to "Could not open output file."

            muxer = MediaMuxer(pfd.fileDescriptor, MediaMuxer.OutputFormat.MUXER_OUTPUT_MPEG_4)

            val trackMap = HashMap<Int, Int>()
            var maxBufferSize = 1024 * 1024
            for (i in 0 until extractor.trackCount) {
                val fmt = extractor.getTrackFormat(i)
                val mime = fmt.getString(MediaFormat.KEY_MIME) ?: continue
                if (mime.startsWith("video/") || mime.startsWith("audio/")) {
                    extractor.selectTrack(i)
                    val dstIdx = muxer.addTrack(fmt)
                    trackMap[i] = dstIdx
                    if (fmt.containsKey(MediaFormat.KEY_MAX_INPUT_SIZE)) {
                        maxBufferSize = maxOf(maxBufferSize, fmt.getInteger(MediaFormat.KEY_MAX_INPUT_SIZE))
                    }
                }
            }
            if (trackMap.isEmpty()) {
                return false to "No playable audio/video tracks found."
            }

            muxer.start()
            extractor.seekTo(startUs, MediaExtractor.SEEK_TO_CLOSEST_SYNC)

            val buf = ByteBuffer.allocate(maxBufferSize.coerceIn(65_536, 4 * 1024 * 1024))
            val info = MediaCodec.BufferInfo()
            var basePtsUs = -1L

            while (true) {
                info.offset = 0
                val size = extractor.readSampleData(buf, 0)
                if (size < 0) break
                val sampleTime = extractor.sampleTime
                if (sampleTime > endUs) break
                val srcTrack = extractor.sampleTrackIndex
                val dstTrack = trackMap[srcTrack]
                if (dstTrack != null && sampleTime >= startUs) {
                    if (basePtsUs < 0L) basePtsUs = sampleTime
                    info.size = size
                    info.presentationTimeUs = (sampleTime - basePtsUs).coerceAtLeast(0L)
                    info.flags = extractor.sampleFlags
                    muxer.writeSampleData(dstTrack, buf, info)
                }
                extractor.advance()
            }

            AppLogger.info(context, "Trimmed video saved: $fileName")
            true to "Saved $fileName"
        } catch (ex: Exception) {
            AppLogger.error(context, "Trim failed", ex)
            false to "Trim failed: ${ex.message ?: "unsupported clip"}"
        } finally {
            try { extractor.release() } catch (_: Exception) {}
            try { muxer?.stop() } catch (_: Exception) {}
            try { muxer?.release() } catch (_: Exception) {}
            try { pfd?.close() } catch (_: Exception) {}
        }
    }
}
