package com.mosaddaq.srmaster.util

import android.content.Context
import android.os.Build
import java.io.File
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

/**
 * Lightweight rotating diagnostic logger for Android SR Master.
 */
object AppLogger {
    private const val MAX_BYTES = 256L * 1024L
    private val lock = Any()
    private val fmt = SimpleDateFormat("yyyy-MM-dd HH:mm:ss.SSS", Locale.US)

    private fun logFile(context: Context): File {
        val dir = context.getExternalFilesDir(null) ?: context.filesDir
        return File(dir, "sr_master.log")
    }

    fun info(context: Context, msg: String) = write(context, "INFO", msg)
    fun warn(context: Context, msg: String) = write(context, "WARN", msg)
    fun error(context: Context, msg: String, err: Throwable? = null) {
        val detail = if (err != null) "$msg | ${err.javaClass.simpleName}: ${err.message}" else msg
        write(context, "ERR ", detail)
    }

    private fun write(context: Context, level: String, msg: String) {
        synchronized(lock) {
            try {
                val f = logFile(context)
                if (f.exists() && f.length() > MAX_BYTES) {
                    val old = File(f.parentFile, "sr_master.log.old")
                    if (old.exists()) old.delete()
                    f.renameTo(old)
                }
                val ts = fmt.format(Date())
                f.appendText("[$ts] [$level] $msg\n")
            } catch (_: Exception) {}
        }
    }

    fun exportReport(context: Context): File {
        val dir = context.getExternalFilesDir(null) ?: context.filesDir
        val out = File(dir, "SRMaster_Diagnostic_${System.currentTimeMillis()}.txt")
        val header = buildString {
            appendLine("SR Master Android Diagnostic Report")
            appendLine("Device: ${Build.MANUFACTURER} ${Build.MODEL}")
            appendLine("Android: ${Build.VERSION.RELEASE} (API ${Build.VERSION.SDK_INT})")
            appendLine("Generated: ${fmt.format(Date())}")
            appendLine("----------------------------------------")
        }
        val body = try {
            val f = logFile(context)
            if (f.exists()) f.readText() else "(No log entries recorded yet.)"
        } catch (_: Exception) {
            "(Unable to read log file.)"
        }
        out.writeText(header + body)
        return out
    }
}
