package com.mosaddaq.srmaster.util

import android.content.ContentUris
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
 * Zero-dependency Android MP4 clip merger, quick compressor (frame-skip/keyframe copy or bitrate re-mux),
 * and MediaStore old-capture auto-cleanup helper.
 */
object VideoTools {

    /**
     * Merges 2 or more MP4 clips with matching codecs into one continuous gallery video.
     */
    fun mergeToGallery(context: Context, srcUris: List<Uri>): Pair<Boolean, String> {
        if (srcUris.size < 2) return false to "Select at least 2 videos to merge."

        var muxer: MediaMuxer? = null
        var pfd: android.os.ParcelFileDescriptor? = null
        val fileName = "SR_Master_Merged_${System.currentTimeMillis()}.mp4"
        return try {
            val values = ContentValues().apply {
                put(MediaStore.Video.Media.DISPLAY_NAME, fileName)
                put(MediaStore.Video.Media.MIME_TYPE, "video/mp4")
                if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                    put(MediaStore.Video.Media.RELATIVE_PATH, "${Environment.DIRECTORY_MOVIES}/SRMaster")
                }
            }
            val outUri = context.contentResolver.insert(MediaStore.Video.Media.EXTERNAL_CONTENT_URI, values)
                ?: return false to "Could not create merged video file."
            pfd = context.contentResolver.openFileDescriptor(outUri, "w")
                ?: return false to "Could not open output file."
            muxer = MediaMuxer(pfd.fileDescriptor, MediaMuxer.OutputFormat.MUXER_OUTPUT_MPEG_4)

            val trackMap = HashMap<String, Int>()
            val firstEx = MediaExtractor()
            var maxBuf = 1024 * 1024
            try {
                firstEx.setDataSource(context, srcUris[0], null)
                for (i in 0 until firstEx.trackCount) {
                    val fmt = firstEx.getTrackFormat(i)
                    val mime = fmt.getString(MediaFormat.KEY_MIME) ?: continue
                    val kind = if (mime.startsWith("video/")) "video" else if (mime.startsWith("audio/")) "audio" else continue
                    if (!trackMap.containsKey(kind)) {
                        trackMap[kind] = muxer.addTrack(fmt)
                        if (fmt.containsKey(MediaFormat.KEY_MAX_INPUT_SIZE)) {
                            maxBuf = maxOf(maxBuf, fmt.getInteger(MediaFormat.KEY_MAX_INPUT_SIZE))
                        }
                    }
                }
            } finally {
                firstEx.release()
            }
            if (trackMap.isEmpty()) return false to "No playable tracks found."

            muxer.start()
            val buf = ByteBuffer.allocate(maxBuf.coerceIn(65_536, 4 * 1024 * 1024))
            val info = MediaCodec.BufferInfo()
            var timeOffsetUs = 0L

            for (uri in srcUris) {
                val ex = MediaExtractor()
                try {
                    ex.setDataSource(context, uri, null)
                    val localToDst = HashMap<Int, Int>()
                    for (i in 0 until ex.trackCount) {
                        val mime = ex.getTrackFormat(i).getString(MediaFormat.KEY_MIME) ?: continue
                        val kind = if (mime.startsWith("video/")) "video" else if (mime.startsWith("audio/")) "audio" else continue
                        val dst = trackMap[kind] ?: continue
                        ex.selectTrack(i)
                        localToDst[i] = dst
                    }
                    var clipMaxPts = 0L
                    var firstPts = -1L
                    while (true) {
                        info.offset = 0
                        val size = ex.readSampleData(buf, 0)
                        if (size < 0) break
                        val srcTrack = ex.sampleTrackIndex
                        val dstTrack = localToDst[srcTrack]
                        if (dstTrack != null) {
                            val rawPts = ex.sampleTime
                            if (firstPts < 0L) firstPts = rawPts
                            val relPts = (rawPts - firstPts).coerceAtLeast(0L)
                            info.size = size
                            info.presentationTimeUs = timeOffsetUs + relPts
                            info.flags = ex.sampleFlags
                            muxer.writeSampleData(dstTrack, buf, info)
                            if (relPts > clipMaxPts) clipMaxPts = relPts
                        }
                        ex.advance()
                    }
                    timeOffsetUs += clipMaxPts + 33_333L
                } finally {
                    ex.release()
                }
            }

            AppLogger.info(context, "Merged ${srcUris.size} clips -> $fileName")
            true to "Saved merged video: $fileName"
        } catch (ex: Exception) {
            AppLogger.error(context, "Merge failed", ex)
            false to "Merge failed: ${ex.message ?: "incompatible clips"}"
        } finally {
            try { muxer?.stop() } catch (_: Exception) {}
            try { muxer?.release() } catch (_: Exception) {}
            try { pfd?.close() } catch (_: Exception) {}
        }
    }

    /**
     * Deletes SR Master videos & screenshots older than maxAgeDays from MediaStore.
     */
    fun cleanupOldCaptures(context: Context, maxAgeDays: Int): Int {
        if (maxAgeDays <= 0) return 0
        val cutoffSec = (System.currentTimeMillis() / 1000L) - (maxAgeDays.toLong() * 86_400L)
        var deleted = 0

        fun sweep(collection: Uri, prefix: String) {
            val proj = arrayOf(MediaStore.MediaColumns._ID)
            val sel = "${MediaStore.MediaColumns.DISPLAY_NAME} LIKE ? AND ${MediaStore.MediaColumns.DATE_ADDED} < ?"
            val args = arrayOf(prefix, cutoffSec.toString())
            try {
                context.contentResolver.query(collection, proj, sel, args, null)?.use { c ->
                    val idCol = c.getColumnIndexOrThrow(MediaStore.MediaColumns._ID)
                    while (c.moveToNext()) {
                        val uri = ContentUris.withAppendedId(collection, c.getLong(idCol))
                        try {
                            if (context.contentResolver.delete(uri, null, null) > 0) deleted++
                        } catch (_: Exception) {}
                    }
                }
            } catch (_: Exception) {}
        }

        sweep(MediaStore.Video.Media.EXTERNAL_CONTENT_URI, "SR_%")
        sweep(MediaStore.Images.Media.EXTERNAL_CONTENT_URI, "SR_Shot_%")
        if (deleted > 0) AppLogger.info(context, "Auto-cleanup deleted $deleted file(s) older than ${maxAgeDays}d.")
        return deleted
    }
}
