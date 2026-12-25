package com.mosaddaq.srmaster.overlay

import android.animation.ValueAnimator
import android.app.Service
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.res.ColorStateList
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.PixelFormat
import android.graphics.RectF
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.os.Build
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import android.provider.Settings
import android.util.TypedValue
import android.view.Gravity
import android.view.MotionEvent
import android.view.View
import android.view.ViewConfiguration
import android.view.WindowManager
import android.view.animation.LinearInterpolator
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.SeekBar
import android.widget.TextView
import com.mosaddaq.srmaster.MainActivity
import com.mosaddaq.srmaster.R
import com.mosaddaq.srmaster.capture.QuickShotActivity
import com.mosaddaq.srmaster.capture.RecordingState
import com.mosaddaq.srmaster.capture.ScreenRecordService
import kotlin.math.abs
import kotlin.math.cos
import kotlin.math.sin

class FloatingOverlayService : Service() {

    private lateinit var wm: WindowManager
    private var bubbleView: DigitalBubbleView? = null
    private var bubbleParams: WindowManager.LayoutParams? = null
    private var menuView: View? = null
    private var menuParams: WindowManager.LayoutParams? = null
    private var menuStatusLabel: TextView? = null
    private var menuTimerLabel: TextView? = null
    private var annotationView: AnnotationOverlayView? = null
    private var annotationParams: WindowManager.LayoutParams? = null
    private var toolsBarView: View? = null
    private var toolsBarParams: WindowManager.LayoutParams? = null
    private var colorPopupView: View? = null
    private var thicknessPopupView: View? = null

    private data class ToolStyle(var colorHex: String, var thickness: Float)

    private var menuOpen = false
    private var toolsOpen = false
    private var toolsAutoHidden = false
    private var savedToolsX: Int? = null
    private var savedToolsY: Int? = null
    private var savedBubbleX: Int? = null
    private var savedBubbleY: Int? = null
    private var lastToolbarWidthPx: Int = 0
    private var lastMenuIsRecording = false
    private var lastMenuIsPaused = false
    private var quickScreenshotInProgress = false
    private var lastBubbleTapMs = 0L
    private var singleTapRunnable: Runnable? = null
    private var pendingRestoreRunnable: Runnable? = null
    private val mainHandler = Handler(Looper.getMainLooper())
    private var autoFadeRunnable: Runnable? = null
    private val bubbleSizeDp = 28 // Half of the previous 56dp size
    private val bubbleIdleFadeDelayMs = 10_000L
    private val bubbleIdleAlpha = 0.20f // 80% reduced visibility when idle

    private val toolsAutoHideMs = 10_000L
    private var toolsLastActivityMs = 0L
    private var toolsAutoHideTick: Runnable? = null
    private var autoHideProgressFill: View? = null
    private var autoHideTrackWidthPx = 0

    private var lastStyleTool: OverlayTool = OverlayTool.PEN
    private val toolStyles: MutableMap<OverlayTool, ToolStyle> = mutableMapOf(
        OverlayTool.PEN       to ToolStyle("#FF3B4E", 8f),
        OverlayTool.HIGHLIGHT to ToolStyle("#FACC15", 14f),
        OverlayTool.RECT      to ToolStyle("#0EA5E9", 6f),
        OverlayTool.CIRCLE    to ToolStyle("#22C55E", 6f),
        OverlayTool.ARROW     to ToolStyle("#FF3B4E", 8f),
        OverlayTool.LINE      to ToolStyle("#F97316", 6f),
        OverlayTool.STEP      to ToolStyle("#7C5CFF", 10f),
        OverlayTool.ERASER    to ToolStyle("#A1A1AA", 16f)
    )

    private val paletteColors = listOf(
        "#FF3B4E", "#F97316", "#FACC15", "#22C55E",
        "#00C9A7", "#0EA5E9", "#7C5CFF", "#FFFFFF"
    )
    private val thicknessPresets = listOf(4f, 8f, 12f, 18f, 24f)

    private fun styleToolKey(canvas: AnnotationOverlayView? = annotationView): OverlayTool {
        val t = canvas?.currentTool ?: lastStyleTool
        return if (t == OverlayTool.POINTER) lastStyleTool else t
    }

    private fun activeStyle(canvas: AnnotationOverlayView? = annotationView): ToolStyle {
        val key = styleToolKey(canvas)
        return toolStyles.getOrPut(key) { ToolStyle("#FF3B4E", 8f) }
    }

    private fun toolDisplayName(tool: OverlayTool): String = when (tool) {
        OverlayTool.PEN -> "Pen"
        OverlayTool.HIGHLIGHT -> "Highlighter"
        OverlayTool.RECT -> "Rectangle"
        OverlayTool.CIRCLE -> "Circle"
        OverlayTool.ARROW -> "Arrow"
        OverlayTool.LINE -> "Line"
        OverlayTool.STEP -> "Step Badge"
        OverlayTool.ERASER -> "Eraser"
        else -> "Pen"
    }

    private fun applyActiveStyle(canvas: AnnotationOverlayView) {
        val st = activeStyle(canvas)
        canvas.currentColor = Color.parseColor(st.colorHex)
        canvas.baseStrokeWidth = st.thickness
    }

    private fun touchToolsActivity() {
        toolsLastActivityMs = System.currentTimeMillis()
        updateAutoHideBar(1f)
    }

    private fun updateAutoHideBar(ratio: Float) {
        val fill = autoHideProgressFill ?: return
        val fullW = if (autoHideTrackWidthPx > 0) autoHideTrackWidthPx else dp(66)
        val lp = fill.layoutParams
        val targetW = (fullW * ratio.coerceIn(0f, 1f)).toInt()
        if (lp.width != targetW) {
            lp.width = targetW
            fill.layoutParams = lp
        }
    }

    private fun startToolsAutoHideTimer() {
        stopToolsAutoHideTimer()
        touchToolsActivity()
        val r = object : Runnable {
            override fun run() {
                if (!toolsOpen) return
                if (colorPopupView != null || thicknessPopupView != null) {
                    touchToolsActivity()
                } else {
                    val elapsed = System.currentTimeMillis() - toolsLastActivityMs
                    val ratio = (1f - elapsed.toFloat() / toolsAutoHideMs.toFloat()).coerceIn(0f, 1f)
                    updateAutoHideBar(ratio)
                    if (elapsed >= toolsAutoHideMs) {
                        collapseToolsToBubble()
                        return
                    }
                }
                mainHandler.postDelayed(this, 250L)
            }
        }
        toolsAutoHideTick = r
        mainHandler.postDelayed(r, 250L)
    }

    private fun stopToolsAutoHideTimer() {
        toolsAutoHideTick?.let { mainHandler.removeCallbacks(it) }
        toolsAutoHideTick = null
    }

    private val stateReceiver = object : BroadcastReceiver() {
        override fun onReceive(context: Context?, intent: Intent?) {
            if (intent?.action == ScreenRecordService.ACTION_STATE_CHANGED) {
                refreshBubbleAppearance()
                if (menuOpen) {
                    val rec = RecordingState.isRecording
                    val paused = RecordingState.isPaused
                    if (rec != lastMenuIsRecording || paused != lastMenuIsPaused) {
                        closeMenu()
                        openMenu()
                    } else {
                        updateMenuHeader()
                    }
                }
            }
        }
    }

    companion object {
        const val ACTION_SHOW_BUBBLE = "com.mosaddaq.srmaster.OVERLAY_SHOW"
        const val ACTION_HIDE_BUBBLE = "com.mosaddaq.srmaster.OVERLAY_HIDE"
        const val ACTION_TOGGLE_TOOLS = "com.mosaddaq.srmaster.OVERLAY_TOGGLE_TOOLS"
        const val ACTION_STOP_OVERLAY = "com.mosaddaq.srmaster.OVERLAY_STOP"
        const val ACTION_RESTORE_BUBBLE_DELAYED = "com.mosaddaq.srmaster.OVERLAY_RESTORE_DELAYED"
        const val EXTRA_REGION_MODE = "region_mode"
        const val EXTRA_RESTORE_DELAY_MS = "restore_delay_ms"

        fun startForRecording(context: Context, regionMode: String = "fullscreen") {
            if (!Settings.canDrawOverlays(context)) return
            context.startService(Intent(context, FloatingOverlayService::class.java).apply {
                action = ACTION_SHOW_BUBBLE
                putExtra(EXTRA_REGION_MODE, regionMode)
            })
        }

        fun restoreBubbleAfterDelay(context: Context, delayMs: Long = 1000L) {
            if (!Settings.canDrawOverlays(context)) return
            try {
                context.startService(Intent(context, FloatingOverlayService::class.java).apply {
                    action = ACTION_RESTORE_BUBBLE_DELAYED
                    putExtra(EXTRA_RESTORE_DELAY_MS, delayMs)
                })
            } catch (_: Exception) {}
        }

        fun toggleTools(context: Context) {
            if (!Settings.canDrawOverlays(context)) return
            context.startService(Intent(context, FloatingOverlayService::class.java).apply {
                action = ACTION_TOGGLE_TOOLS
            })
        }

        fun stopOverlay(context: Context) {
            context.stopService(Intent(context, FloatingOverlayService::class.java))
        }
    }

    override fun onCreate() {
        super.onCreate()
        wm = getSystemService(WINDOW_SERVICE) as WindowManager
        val filter = IntentFilter(ScreenRecordService.ACTION_STATE_CHANGED)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            registerReceiver(stateReceiver, filter, Context.RECEIVER_NOT_EXPORTED)
        } else {
            registerReceiver(stateReceiver, filter)
        }
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (!Settings.canDrawOverlays(this)) {
            stopSelf()
            return START_NOT_STICKY
        }
        when (intent?.action) {
            ACTION_SHOW_BUBBLE -> {
                cancelPendingRestore()
                quickScreenshotInProgress = false
                showBubble()
            }
            ACTION_HIDE_BUBBLE -> {
                cancelPendingRestore()
                cancelPendingSingleTap()
                quickScreenshotInProgress = false
                closeMenu()
                removeBubble()
            }
            ACTION_RESTORE_BUBBLE_DELAYED -> {
                val delayMs = intent.getLongExtra(EXTRA_RESTORE_DELAY_MS, 1000L).coerceAtLeast(0L)
                scheduleBubbleRestore(delayMs)
            }
            ACTION_TOGGLE_TOOLS -> {
                showBubble()
                if (toolsOpen) closeTools() else openTools()
            }
            ACTION_STOP_OVERLAY -> {
                cancelPendingRestore()
                cancelPendingSingleTap()
                quickScreenshotInProgress = false
                removeAllViews()
                stopSelf()
            }
            else -> showBubble()
        }
        return START_NOT_STICKY
    }

    // ---- Modern Digital HUD Floating Button ----
    private inner class DigitalBubbleView(context: Context) : View(context) {
        private val density = context.resources.displayMetrics.density
        private val bgPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.FILL }
        private val ringPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.STROKE; strokeCap = Paint.Cap.ROUND }
        private val glowPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.STROKE }
        private val tickPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.STROKE; strokeCap = Paint.Cap.ROUND }
        private val dotPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.FILL }
        private val textPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            typeface = Typeface.create(Typeface.MONOSPACE, Typeface.BOLD)
            textAlign = Paint.Align.CENTER
            color = Color.WHITE
        }
        private val arcRect = RectF()
        private var pulsePhase = 0f
        private var animator: ValueAnimator? = null

        var isRecordingState = false
        var isPausedState = false
        var elapsedSec = 0L

        fun updateState(rec: Boolean, paused: Boolean, elapsed: Long) {
            isRecordingState = rec
            isPausedState = paused
            elapsedSec = elapsed
            if (rec && !paused) startPulse() else stopPulse()
            invalidate()
        }

        fun startPulse() {
            if (animator != null) return
            animator = ValueAnimator.ofFloat(0f, 1f).apply {
                duration = 1400L
                repeatCount = ValueAnimator.INFINITE
                repeatMode = ValueAnimator.RESTART
                interpolator = LinearInterpolator()
                addUpdateListener {
                    pulsePhase = it.animatedValue as Float
                    invalidate()
                }
                start()
            }
        }

        fun stopPulse() {
            animator?.cancel()
            animator = null
            pulsePhase = 0f
        }

        override fun onDetachedFromWindow() {
            stopPulse()
            super.onDetachedFromWindow()
        }

        override fun onDraw(canvas: Canvas) {
            super.onDraw(canvas)
            val cx = width / 2f
            val cy = height / 2f
            val minDim = minOf(width, height).toFloat()
            val scale = (minDim / (56f * density)).coerceIn(0.45f, 1.5f)
            val s = density * scale

            val outerR = minDim / 2f - 1.5f * density
            val bodyR = outerR - 1.4f * density

            val accent = when {
                isRecordingState && isPausedState -> Color.parseColor("#F59E0B")
                isRecordingState -> Color.parseColor("#FF2D55")
                else -> Color.parseColor("#0EA5E9")
            }

            // 1. Subtle translucent outer pulse halo
            val pulseWave = 0.5f + 0.5f * sin(pulsePhase * Math.PI * 2.0).toFloat()
            glowPaint.color = accent
            glowPaint.alpha = if (isRecordingState && !isPausedState) (55 + 75 * pulseWave).toInt() else 72
            glowPaint.strokeWidth = (if (isRecordingState && !isPausedState) 1.6f + 0.7f * pulseWave else 1.2f) * density
            canvas.drawCircle(cx, cy, outerR, glowPaint)

            // 2. Transparent glass body so underlying screen remains clearly visible
            bgPaint.color = Color.parseColor("#360E1117")
            canvas.drawCircle(cx, cy, bodyR, bgPaint)

            // Delicate glass rim highlight
            ringPaint.color = Color.parseColor("#44FFFFFF")
            ringPaint.strokeWidth = 0.8f * density
            canvas.drawCircle(cx, cy, bodyR - 0.6f * density, ringPaint)

            // 3. Minimal cardinal dial ticks (kept crisp at 28dp)
            val tickOuter = bodyR - 1.3f * density
            val tickInner = bodyR - 2.9f * density
            tickPaint.strokeWidth = 0.9f * density
            for (i in 0 until 4) {
                val angle = Math.toRadians((i * 90.0) - 90.0)
                tickPaint.color = accent
                tickPaint.alpha = 185
                val x1 = cx + (tickOuter * cos(angle)).toFloat()
                val y1 = cy + (tickOuter * sin(angle)).toFloat()
                val x2 = cx + (tickInner * cos(angle)).toFloat()
                val y2 = cy + (tickInner * sin(angle)).toFloat()
                canvas.drawLine(x1, y1, x2, y2, tickPaint)
            }

            // 4. Sweeping translucent progress ring bezel
            val arcInset = bodyR - 0.5f * density
            arcRect.set(cx - arcInset, cy - arcInset, cx + arcInset, cy + arcInset)
            ringPaint.color = accent
            ringPaint.alpha = if (isRecordingState) 235 else 190
            ringPaint.strokeWidth = 1.4f * density
            if (isRecordingState) {
                val baseSweep = ((elapsedSec % 60L) * 6f).coerceAtLeast(24f)
                canvas.drawArc(arcRect, -90f, baseSweep, false, ringPaint)
                ringPaint.alpha = 55
                ringPaint.strokeWidth = 0.8f * density
                canvas.drawCircle(cx, cy, arcInset, ringPaint)
            } else {
                canvas.drawArc(arcRect, -65f, 110f, false, ringPaint)
                canvas.drawArc(arcRect, 115f, 110f, false, ringPaint)
            }

            // 5. Crisp scaled center readout / glyph
            when {
                isRecordingState && isPausedState -> {
                    val bw = 3.2f * s
                    val bh = 10f * s
                    val gap = 3.2f * s
                    val barTop = cy - 9.5f * s
                    dotPaint.color = accent
                    canvas.drawRoundRect(cx - gap - bw, barTop, cx - gap, barTop + bh, 1.5f * s, 1.5f * s, dotPaint)
                    canvas.drawRoundRect(cx + gap, barTop, cx + gap + bw, barTop + bh, 1.5f * s, 1.5f * s, dotPaint)

                    textPaint.color = Color.parseColor("#FDE68A")
                    textPaint.textSize = (5.4f * density).coerceAtLeast(9.2f * s)
                    canvas.drawText(formatMiniTime(elapsedSec), cx, cy + 12.0f * s, textPaint)
                }
                isRecordingState -> {
                    val dotR = (3.8f + 1.0f * pulseWave) * s
                    dotPaint.color = accent
                    canvas.drawCircle(cx, cy - 7.5f * s, dotR, dotPaint)
                    dotPaint.color = Color.WHITE
                    canvas.drawCircle(cx, cy - 7.5f * s, dotR * 0.42f, dotPaint)

                    textPaint.color = Color.WHITE
                    textPaint.textSize = (5.5f * density).coerceAtLeast(9.8f * s)
                    canvas.drawText(formatMiniTime(elapsedSec), cx, cy + 10.0f * s, textPaint)
                }
                else -> {
                    val coreR = 11.5f * s
                    ringPaint.color = Color.parseColor("#990EA5E9")
                    ringPaint.strokeWidth = 1.0f * density
                    canvas.drawCircle(cx, cy, coreR, ringPaint)

                    dotPaint.color = Color.parseColor("#E6FF2D55")
                    canvas.drawCircle(cx, cy - 3.6f * s, 4.4f * s, dotPaint)

                    textPaint.color = Color.parseColor("#E0F2FE")
                    textPaint.textSize = (5.1f * density).coerceAtLeast(7.4f * s)
                    canvas.drawText("REC", cx, cy + 10.5f * s, textPaint)
                }
            }
        }
    }

    private fun formatMiniTime(sec: Long): String {
        val total = sec.coerceAtLeast(0L)
        val m = total / 60L
        val s = total % 60L
        return if (m >= 100) "${m}m" else String.format("%02d:%02d", m, s)
    }

    private fun showBubble() {
        if (bubbleView != null) {
            bubbleView?.animate()?.cancel()
            bubbleView?.alpha = 1f
            refreshBubbleAppearance()
            scheduleFade()
            return
        }

        val size = dp(bubbleSizeDp)
        val view = DigitalBubbleView(this).apply { alpha = 1f }

        val dm = resources.displayMetrics
        val params = WindowManager.LayoutParams(
            size,
            size,
            WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
            WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or WindowManager.LayoutParams.FLAG_NOT_TOUCH_MODAL,
            PixelFormat.TRANSLUCENT
        ).apply {
            gravity = Gravity.TOP or Gravity.START
            x = (savedBubbleX ?: (dm.widthPixels - size - dp(8))).coerceIn(0, (dm.widthPixels - size).coerceAtLeast(0))
            y = (savedBubbleY ?: dp(90)).coerceIn(dp(24), (dm.heightPixels - size - dp(24)).coerceAtLeast(dp(24)))
        }

        val doubleTapTimeoutMs = ViewConfiguration.getDoubleTapTimeout().toLong().coerceIn(250L, 450L)
        var downRawX = 0f
        var downRawY = 0f
        var startX = 0
        var startY = 0
        var moved = false

        view.setOnTouchListener { _, ev ->
            when (ev.actionMasked) {
                MotionEvent.ACTION_DOWN -> {
                    cancelFade()
                    view.animate().cancel()
                    view.alpha = 1f
                    downRawX = ev.rawX
                    downRawY = ev.rawY
                    startX = params.x
                    startY = params.y
                    moved = false
                    true
                }
                MotionEvent.ACTION_MOVE -> {
                    val dx = (ev.rawX - downRawX).toInt()
                    val dy = (ev.rawY - downRawY).toInt()
                    if (abs(dx) > dp(5) || abs(dy) > dp(5)) {
                        moved = true
                        cancelPendingSingleTap()
                        lastBubbleTapMs = 0L
                    }
                    if (moved) {
                        params.x = (startX + dx).coerceIn(0, (dm.widthPixels - size).coerceAtLeast(0))
                        params.y = (startY + dy).coerceIn(dp(24), (dm.heightPixels - size - dp(24)).coerceAtLeast(dp(24)))
                        savedBubbleX = params.x
                        savedBubbleY = params.y
                        safeUpdate(view, params)
                        if (menuOpen) closeMenu()
                    }
                    true
                }
                MotionEvent.ACTION_UP -> {
                    if (!moved) {
                        val now = System.currentTimeMillis()
                        if (now - lastBubbleTapMs <= doubleTapTimeoutMs) {
                            cancelPendingSingleTap()
                            lastBubbleTapMs = 0L
                            onBubbleDoubleTap()
                            return@setOnTouchListener true
                        } else {
                            lastBubbleTapMs = now
                            cancelPendingSingleTap()
                            val tapAction = Runnable {
                                singleTapRunnable = null
                                lastBubbleTapMs = 0L
                                if (toolsAutoHidden && !RecordingState.isRecording && !toolsOpen) {
                                    closeMenu()
                                    openTools()
                                } else if (menuOpen) {
                                    closeMenu()
                                } else {
                                    openMenu()
                                }
                            }
                            singleTapRunnable = tapAction
                            mainHandler.postDelayed(tapAction, doubleTapTimeoutMs)
                        }
                    } else {
                        val mid = dm.widthPixels / 2
                        params.x = if (params.x + size / 2 >= mid) dm.widthPixels - size - dp(8) else dp(8)
                        savedBubbleX = params.x
                        savedBubbleY = params.y
                        safeUpdate(view, params)
                    }
                    scheduleFade()
                    true
                }
                MotionEvent.ACTION_CANCEL -> {
                    scheduleFade()
                    true
                }
                else -> false
            }
        }

        bubbleView = view
        bubbleParams = params
        refreshBubbleAppearance()
        safeAdd(view, params)
        scheduleFade()
    }

    private fun cancelPendingSingleTap() {
        singleTapRunnable?.let { mainHandler.removeCallbacks(it) }
        singleTapRunnable = null
    }

    private fun cancelPendingRestore() {
        pendingRestoreRunnable?.let { mainHandler.removeCallbacks(it) }
        pendingRestoreRunnable = null
    }

    private fun scheduleBubbleRestore(delayMs: Long) {
        cancelPendingRestore()
        val r = Runnable {
            pendingRestoreRunnable = null
            quickScreenshotInProgress = false
            showBubble()
        }
        pendingRestoreRunnable = r
        mainHandler.postDelayed(r, delayMs)
    }

    private fun onBubbleDoubleTap() {
        if (quickScreenshotInProgress) return
        quickScreenshotInProgress = true
        cancelPendingRestore()
        savedBubbleX = bubbleParams?.x ?: savedBubbleX
        savedBubbleY = bubbleParams?.y ?: savedBubbleY
        closeMenu()
        closePopups()
        // Immediately remove bubble so it is completely absent from the screenshot
        removeBubble()

        // Wait briefly for SurfaceFlinger to render a clean frame without the bubble
        mainHandler.postDelayed({
            try {
                if (RecordingState.isRecording) {
                    startService(Intent(this, ScreenRecordService::class.java).apply {
                        action = ScreenRecordService.ACTION_QUICK_SCREENSHOT
                    })
                } else {
                    startActivity(Intent(this, QuickShotActivity::class.java).apply {
                        addFlags(
                            Intent.FLAG_ACTIVITY_NEW_TASK or
                                Intent.FLAG_ACTIVITY_EXCLUDE_FROM_RECENTS
                        )
                    })
                }
            } catch (_: Exception) {
                scheduleBubbleRestore(1000L)
            }
        }, 140L)
    }

    private fun refreshBubbleAppearance() {
        bubbleView?.updateState(
            rec = RecordingState.isRecording,
            paused = RecordingState.isPaused,
            elapsed = RecordingState.elapsedSeconds
        )
    }

    private fun scheduleFade() {
        cancelFade()
        if (menuOpen || toolsOpen) return
        autoFadeRunnable = Runnable {
            // After 10s of inactivity, reduce bubble visibility by 80% (alpha = 0.20f)
            bubbleView?.animate()?.alpha(bubbleIdleAlpha)?.setDuration(400L)?.start()
        }
        mainHandler.postDelayed(autoFadeRunnable!!, bubbleIdleFadeDelayMs)
    }

    private fun cancelFade() {
        autoFadeRunnable?.let { mainHandler.removeCallbacks(it) }
        autoFadeRunnable = null
    }

    // ---- Modern Digital Popup Menu ----
    private fun openMenu() {
        val bp = bubbleParams ?: return
        if (menuView != null) return
        closePopups()
        cancelFade()
        bubbleView?.animate()?.cancel()
        bubbleView?.alpha = 1f

        val isRec = RecordingState.isRecording
        val isPaused = RecordingState.isPaused
        lastMenuIsRecording = isRec
        lastMenuIsPaused = isPaused

        val accentRim = when {
            isRec && isPaused -> "#55F59E0B"
            isRec -> "#55FF2D55"
            else -> "#550EA5E9"
        }

        val panel = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            background = GradientDrawable().apply {
                shape = GradientDrawable.RECTANGLE
                cornerRadius = dp(14).toFloat()
                setColor(Color.parseColor("#5910131A"))
                setStroke(dp(1), Color.parseColor(accentRim))
            }
            setPadding(dp(9), dp(8), dp(9), dp(8))
        }

        // Digital status + timer readout header
        val header = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            setPadding(dp(6), dp(2), dp(6), dp(7))
        }
        menuStatusLabel = TextView(this).apply {
            textSize = 10.5f
            typeface = Typeface.create(Typeface.MONOSPACE, Typeface.BOLD)
            layoutParams = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f)
        }
        menuTimerLabel = TextView(this).apply {
            textSize = 11.5f
            typeface = Typeface.create(Typeface.MONOSPACE, Typeface.BOLD)
            setTextColor(Color.WHITE)
        }
        header.addView(menuStatusLabel)
        header.addView(menuTimerLabel)
        panel.addView(header)
        updateMenuHeader()

        panel.addView(View(this).apply {
            setBackgroundColor(Color.parseColor("#24FFFFFF"))
            layoutParams = LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                dp(1)
            ).apply { bottomMargin = dp(6) }
        })

        if (isRec) {
            panel.addView(menuActionRow(
                iconRes = if (isPaused) R.drawable.ic_play else R.drawable.ic_pause,
                tint = Color.parseColor("#F59E0B"),
                label = if (isPaused) "Resume" else "Pause"
            ) {
                val act = if (isPaused) ScreenRecordService.ACTION_RESUME else ScreenRecordService.ACTION_PAUSE
                startService(Intent(this, ScreenRecordService::class.java).apply { action = act })
                closeMenu()
            })

            panel.addView(menuActionRow(
                iconRes = R.drawable.ic_stop,
                tint = Color.parseColor("#FF2D55"),
                label = "Stop & Save"
            ) {
                startService(Intent(this, ScreenRecordService::class.java).apply { action = ScreenRecordService.ACTION_STOP })
                closeMenu()
                closeTools()
            })
        } else {
            panel.addView(menuActionRow(
                iconRes = R.drawable.ic_videocam,
                tint = Color.parseColor("#0EA5E9"),
                label = "Open App"
            ) {
                startActivity(Intent(this, MainActivity::class.java).apply {
                    addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_SINGLE_TOP)
                })
                closeMenu()
            })
        }

        panel.addView(menuActionRow(
            iconRes = R.drawable.ic_draw,
            tint = Color.parseColor("#00C9A7"),
            label = if (toolsOpen) "Hide Tools" else "Draw Tools"
        ) {
            closeMenu()
            if (toolsOpen) closeTools() else openTools()
        })

        panel.addView(menuActionRow(
            iconRes = R.drawable.ic_close,
            tint = Color.parseColor("#A1A1AA"),
            label = "Hide Bubble"
        ) {
            closeMenu()
            removeBubble()
        })

        val dm = resources.displayMetrics
        val menuW = dp(164)
        val bubblePx = dp(bubbleSizeDp)
        val bubbleOnRight = bp.x + bubblePx / 2 >= dm.widthPixels / 2
        val targetX = if (bubbleOnRight) (bp.x - menuW - dp(8)).coerceAtLeast(dp(8)) else (bp.x + bubblePx + dp(8)).coerceAtMost(dm.widthPixels - menuW - dp(8))
        val targetY = bp.y.coerceIn(dp(28), dm.heightPixels - dp(235))

        val params = WindowManager.LayoutParams(
            menuW,
            WindowManager.LayoutParams.WRAP_CONTENT,
            WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
            WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or WindowManager.LayoutParams.FLAG_NOT_TOUCH_MODAL,
            PixelFormat.TRANSLUCENT
        ).apply {
            gravity = Gravity.TOP or Gravity.START
            x = targetX
            y = targetY
        }

        menuView = panel
        menuParams = params
        menuOpen = true
        safeAdd(panel, params)
    }

    private fun updateMenuHeader() {
        val rec = RecordingState.isRecording
        val paused = RecordingState.isPaused
        menuStatusLabel?.apply {
            text = when {
                rec && paused -> "❚❚ PAUSED"
                rec -> "● REC"
                else -> "● READY"
            }
            setTextColor(
                when {
                    rec && paused -> Color.parseColor("#F59E0B")
                    rec -> Color.parseColor("#FF2D55")
                    else -> Color.parseColor("#0EA5E9")
                }
            )
        }
        menuTimerLabel?.text = formatMiniTime(RecordingState.elapsedSeconds)
    }

    private fun closeMenu() {
        menuView?.let { safeRemove(it) }
        menuView = null
        menuParams = null
        menuStatusLabel = null
        menuTimerLabel = null
        menuOpen = false
        scheduleFade()
    }

    private fun menuActionRow(iconRes: Int, tint: Int, label: String, onClick: () -> Unit): LinearLayout =
        LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            setPadding(dp(10), dp(8), dp(10), dp(8))
            background = GradientDrawable().apply {
                shape = GradientDrawable.RECTANGLE
                cornerRadius = dp(9).toFloat()
                setColor(Color.parseColor("#24FFFFFF"))
            }
            layoutParams = LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                LinearLayout.LayoutParams.WRAP_CONTENT
            ).apply { bottomMargin = dp(4) }
            setOnClickListener { onClick() }
            addView(ImageView(this@FloatingOverlayService).apply {
                setImageResource(iconRes)
                imageTintList = ColorStateList.valueOf(tint)
                layoutParams = LinearLayout.LayoutParams(dp(16), dp(16)).apply { marginEnd = dp(9) }
            })
            addView(TextView(this@FloatingOverlayService).apply {
                text = label
                textSize = 12f
                typeface = Typeface.DEFAULT_BOLD
                setTextColor(Color.parseColor("#F5F5F7"))
                maxLines = 1
            })
        }

    // ---- Slim Movable Vertical Drawing Toolbar (WRAP_CONTENT, 64dp wide) with 10s Auto-Hide ----
    private fun openTools() {
        if (toolsOpen) {
            touchToolsActivity()
            return
        }
        toolsOpen = true
        toolsAutoHidden = false
        cancelFade()

        // Reuse existing annotation canvas so drawings survive 10s auto-hide collapse
        val canvas = annotationView ?: AnnotationOverlayView(this).also { created ->
            val cParams = WindowManager.LayoutParams(
                WindowManager.LayoutParams.MATCH_PARENT,
                WindowManager.LayoutParams.MATCH_PARENT,
                WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
                WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or
                    WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE or
                    WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN,
                PixelFormat.TRANSLUCENT
            )
            annotationView = created
            annotationParams = cParams
            safeAdd(created, cParams)
        }
        canvas.onUserInteraction = { touchToolsActivity() }
        applyActiveStyle(canvas)

        reattachBubbleOnTop()

        val dm = resources.displayMetrics
        val barWidth = dp(64) // Slimmer compact vertical strip
        lastToolbarWidthPx = barWidth
        val defaultX = (dm.widthPixels - barWidth - dp(6)).coerceAtLeast(0)
        val defaultY = ((dm.heightPixels - dp(380)) / 2).coerceAtLeast(dp(32))
        val bParams = WindowManager.LayoutParams(
            barWidth,
            WindowManager.LayoutParams.WRAP_CONTENT,
            WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
            WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or WindowManager.LayoutParams.FLAG_NOT_TOUCH_MODAL,
            PixelFormat.TRANSLUCENT
        ).apply {
            gravity = Gravity.TOP or Gravity.START
            x = (savedToolsX ?: defaultX).coerceIn(0, (dm.widthPixels - barWidth).coerceAtLeast(0))
            y = (savedToolsY ?: defaultY).coerceIn(dp(8), (dm.heightPixels - dp(120)).coerceAtLeast(dp(8)))
        }
        val bar = buildCompactToolbar(canvas, bParams)
        toolsBarView = bar
        toolsBarParams = bParams
        safeAdd(bar, bParams)
        startToolsAutoHideTimer()
    }

    private fun attachToolbarDrag(handle: View, rootView: View, params: WindowManager.LayoutParams) {
        var downX = 0f
        var downY = 0f
        var startX = 0
        var startY = 0
        var dragging = false
        val touchSlop = dp(4).toFloat()

        handle.setOnTouchListener { _, event ->
            val dm = resources.displayMetrics
            when (event.actionMasked) {
                MotionEvent.ACTION_DOWN -> {
                    downX = event.rawX
                    downY = event.rawY
                    startX = params.x
                    startY = params.y
                    dragging = false
                    touchToolsActivity()
                    true
                }
                MotionEvent.ACTION_MOVE -> {
                    val dx = event.rawX - downX
                    val dy = event.rawY - downY
                    if (!dragging && (abs(dx) > touchSlop || abs(dy) > touchSlop)) {
                        dragging = true
                        closePopups()
                    }
                    if (dragging) {
                        val maxX = (dm.widthPixels - params.width).coerceAtLeast(0)
                        val maxY = (dm.heightPixels - rootView.height.coerceAtLeast(dp(120))).coerceAtLeast(0)
                        params.x = (startX + dx.toInt()).coerceIn(0, maxX)
                        params.y = (startY + dy.toInt()).coerceIn(0, maxY)
                        savedToolsX = params.x
                        savedToolsY = params.y
                        safeUpdate(rootView, params)
                        touchToolsActivity()
                    }
                    true
                }
                MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                    touchToolsActivity()
                    true
                }
                else -> false
            }
        }
    }

    private fun buildCompactToolbar(canvas: AnnotationOverlayView, bParams: WindowManager.LayoutParams): View {
        val scroll = ScrollView(this).apply {
            isVerticalScrollBarEnabled = false
            isFillViewport = false
            background = GradientDrawable().apply {
                shape = GradientDrawable.RECTANGLE
                cornerRadius = dp(11).toFloat()
                setColor(Color.parseColor("#5516171C"))
                setStroke(dp(1), Color.parseColor("#55FFFFFF"))
            }
        }

        val col = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            gravity = Gravity.CENTER_HORIZONTAL
            setPadding(dp(3), dp(4), dp(3), dp(5))
        }

        // 0. Drag handle (move toolbar anywhere on screen)
        val dragHandle = FrameLayout(this).apply {
            layoutParams = LinearLayout.LayoutParams(dp(56), dp(14)).apply { bottomMargin = dp(2) }
            addView(View(this@FloatingOverlayService).apply {
                layoutParams = FrameLayout.LayoutParams(dp(26), dp(4), Gravity.CENTER)
                background = GradientDrawable().apply {
                    shape = GradientDrawable.RECTANGLE
                    cornerRadius = dp(2).toFloat()
                    setColor(Color.parseColor("#6B7280"))
                }
            })
        }
        attachToolbarDrag(dragHandle, scroll, bParams)
        col.addView(dragHandle)

        // 1. Close (×)
        col.addView(toolbarIconBtn(R.drawable.ic_close, Color.parseColor("#E4E4E7"), widthDp = 56, heightDp = 24) {
            closeTools()
        })

        col.addView(makeDivider(46))

        val toolButtons = mutableMapOf<OverlayTool, View>()
        val colorSwatch = View(this).apply {
            layoutParams = LinearLayout.LayoutParams(dp(12), dp(12)).apply { marginEnd = dp(4) }
        }
        val colorNameTag = TextView(this).apply {
            text = "CLR"
            textSize = 9f
            typeface = Typeface.create(Typeface.MONOSPACE, Typeface.BOLD)
            setTextColor(Color.parseColor("#E4E4E7"))
        }
        val thicknessBars = mutableListOf<View>()
        val thicknessReadout = TextView(this).apply {
            textSize = 9.5f
            typeface = Typeface.create(Typeface.MONOSPACE, Typeface.BOLD)
            setTextColor(Color.parseColor("#0EA5E9"))
        }

        fun updateStyleIndicators() {
            val st = activeStyle(canvas)
            val colInt = Color.parseColor(st.colorHex)
            canvas.currentColor = colInt
            canvas.baseStrokeWidth = st.thickness

            colorSwatch.background = GradientDrawable().apply {
                shape = GradientDrawable.RECTANGLE
                cornerRadius = dp(3).toFloat()
                setColor(colInt)
                setStroke(dp(1), Color.WHITE)
            }
            val tier = when {
                st.thickness <= 6f -> 0
                st.thickness <= 14f -> 1
                else -> 2
            }
            thicknessBars.forEachIndexed { idx, bar ->
                val c = when {
                    idx == tier -> Color.parseColor("#0EA5E9")
                    idx < tier -> Color.parseColor("#E4E4E7")
                    else -> Color.parseColor("#71717A")
                }
                bar.background = GradientDrawable().apply {
                    shape = GradientDrawable.RECTANGLE
                    cornerRadius = dp(2).toFloat()
                    setColor(c)
                }
            }
            thicknessReadout.text = "${st.thickness.toInt()}"
        }

        lateinit var boardBtn: TextView
        fun refreshHighlights() {
            val activeBlue = Color.parseColor("#0EA5E9")
            toolButtons.forEach { (tool, v) ->
                val active = tool == canvas.currentTool
                v.background = GradientDrawable().apply {
                    shape = GradientDrawable.RECTANGLE
                    cornerRadius = dp(7).toFloat()
                    setColor(if (active) activeBlue else Color.TRANSPARENT)
                }
                if (v is TextView) {
                    v.setTextColor(if (active) Color.WHITE else Color.parseColor("#E4E4E7"))
                }
            }
            boardBtn.background = GradientDrawable().apply {
                shape = GradientDrawable.RECTANGLE
                cornerRadius = dp(7).toFloat()
                setColor(if (canvas.whiteboardActive) activeBlue else Color.TRANSPARENT)
            }
            val cp = annotationParams ?: return
            val passThrough = canvas.currentTool == OverlayTool.POINTER && !canvas.whiteboardActive
            cp.flags = if (passThrough) {
                WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or
                    WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE or
                    WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN
            } else {
                WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or
                    WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN
            }
            safeUpdate(canvas, cp)
        }

        fun pickTool(tool: OverlayTool) {
            closePopups()
            canvas.currentTool = tool
            if (tool != OverlayTool.POINTER) lastStyleTool = tool
            applyActiveStyle(canvas)
            updateStyleIndicators()
            refreshHighlights()
            touchToolsActivity()
        }

        fun makePairRow(): LinearLayout = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER
            layoutParams = LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                LinearLayout.LayoutParams.WRAP_CONTENT
            ).apply { bottomMargin = dp(2) }
        }

        val toolPairs = listOf(
            (OverlayTool.POINTER to "↖") to (OverlayTool.PEN to "✎"),
            (OverlayTool.HIGHLIGHT to "HL") to (OverlayTool.RECT to "□"),
            (OverlayTool.CIRCLE to "○") to (OverlayTool.ARROW to "↗"),
            (OverlayTool.LINE to "╱") to (OverlayTool.STEP to "①")
        )
        toolPairs.forEach { (left, right) ->
            val row = makePairRow()
            val lb = toolbarTextBtn(left.second, widthDp = 27, heightDp = 29) { pickTool(left.first) }
            val rb = toolbarTextBtn(right.second, widthDp = 27, heightDp = 29) { pickTool(right.first) }
            toolButtons[left.first] = lb
            toolButtons[right.first] = rb
            row.addView(lb)
            row.addView(rb)
            col.addView(row)
        }

        // Blackboard toggle
        boardBtn = toolbarTextBtn("▭", widthDp = 56, heightDp = 26) {
            closePopups()
            canvas.whiteboardActive = !canvas.whiteboardActive
            refreshHighlights()
            touchToolsActivity()
        }
        col.addView(boardBtn)

        col.addView(makeDivider(46))

        // Individual Command Color Control
        val colorBtn = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER
            layoutParams = LinearLayout.LayoutParams(dp(56), dp(28)).apply { bottomMargin = dp(2) }
            background = GradientDrawable().apply {
                shape = GradientDrawable.RECTANGLE
                cornerRadius = dp(6).toFloat()
                setColor(Color.parseColor("#28FFFFFF"))
            }
            setOnClickListener {
                touchToolsActivity()
                if (colorPopupView != null) {
                    closeColorPopup()
                } else {
                    closeThicknessPopup()
                    showColorPopup(canvas) {
                        updateStyleIndicators()
                        if (canvas.currentTool == OverlayTool.POINTER || canvas.currentTool == OverlayTool.ERASER) {
                            val target = if (lastStyleTool == OverlayTool.ERASER) OverlayTool.PEN else lastStyleTool
                            canvas.currentTool = target
                            applyActiveStyle(canvas)
                            refreshHighlights()
                        }
                        touchToolsActivity()
                    }
                }
            }
        }
        colorBtn.addView(colorSwatch)
        colorBtn.addView(colorNameTag)
        col.addView(colorBtn)

        // Individual Command Line Thickness Control (3 graduated bars + live px readout)
        val barsContainer = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            gravity = Gravity.CENTER
            layoutParams = LinearLayout.LayoutParams(dp(13), dp(16)).apply { marginEnd = dp(4) }
        }
        listOf(2, 3, 4).forEach { h ->
            val v = View(this).apply {
                layoutParams = LinearLayout.LayoutParams(dp(12), dp(h)).apply {
                    topMargin = dp(1)
                    bottomMargin = dp(1)
                }
            }
            thicknessBars.add(v)
            barsContainer.addView(v)
        }
        val thicknessBtn = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER
            layoutParams = LinearLayout.LayoutParams(dp(56), dp(28)).apply { bottomMargin = dp(2) }
            background = GradientDrawable().apply {
                shape = GradientDrawable.RECTANGLE
                cornerRadius = dp(6).toFloat()
                setColor(Color.parseColor("#28FFFFFF"))
            }
            setOnClickListener {
                touchToolsActivity()
                if (thicknessPopupView != null) {
                    closeThicknessPopup()
                } else {
                    closeColorPopup()
                    showThicknessPopup(canvas) {
                        updateStyleIndicators()
                        touchToolsActivity()
                    }
                }
            }
        }
        thicknessBtn.addView(barsContainer)
        thicknessBtn.addView(thicknessReadout)
        col.addView(thicknessBtn)

        col.addView(makeDivider(46))

        // Eraser & Undo side-by-side
        val utilRow = makePairRow()
        val eraserBtn = toolbarTextBtn("⌫", widthDp = 27, heightDp = 29) { pickTool(OverlayTool.ERASER) }
        toolButtons[OverlayTool.ERASER] = eraserBtn
        val undoBtn = toolbarTextBtn("↶", widthDp = 27, heightDp = 29) {
            closePopups()
            canvas.undo()
            touchToolsActivity()
        }
        utilRow.addView(eraserBtn)
        utilRow.addView(undoBtn)
        col.addView(utilRow)

        val clearBtn = toolbarIconBtn(R.drawable.ic_delete, Color.parseColor("#E4E4E7"), widthDp = 56, heightDp = 24) {
            closePopups()
            canvas.clearAll()
            touchToolsActivity()
        }
        col.addView(clearBtn)

        // Subtle 10s auto-hide countdown bar
        autoHideTrackWidthPx = dp(52)
        val track = FrameLayout(this).apply {
            layoutParams = LinearLayout.LayoutParams(autoHideTrackWidthPx, dp(3)).apply { topMargin = dp(4) }
            background = GradientDrawable().apply {
                shape = GradientDrawable.RECTANGLE
                cornerRadius = dp(2).toFloat()
                setColor(Color.parseColor("#30FFFFFF"))
            }
        }
        val fill = View(this).apply {
            layoutParams = FrameLayout.LayoutParams(autoHideTrackWidthPx, dp(3))
            background = GradientDrawable().apply {
                shape = GradientDrawable.RECTANGLE
                cornerRadius = dp(2).toFloat()
                setColor(Color.parseColor("#0EA5E9"))
            }
        }
        autoHideProgressFill = fill
        track.addView(fill)
        col.addView(track)

        fun updateActionStates(hasMarkings: Boolean) {
            undoBtn.isEnabled = hasMarkings
            undoBtn.alpha = if (hasMarkings) 1f else 0.35f
            clearBtn.isEnabled = hasMarkings
            clearBtn.alpha = if (hasMarkings) 1f else 0.35f
        }
        canvas.onMarkingsChanged = { has -> updateActionStates(has) }

        updateStyleIndicators()
        updateActionStates(canvas.hasMarkings())
        refreshHighlights()
        scroll.addView(col)
        return scroll
    }

    private fun showColorPopup(canvas: AnnotationOverlayView, onPicked: () -> Unit) {
        val toolKey = styleToolKey(canvas)
        val toolName = toolDisplayName(toolKey)
        val style = activeStyle(canvas)

        val wrapper = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            background = GradientDrawable().apply {
                shape = GradientDrawable.RECTANGLE
                cornerRadius = dp(12).toFloat()
                setColor(Color.parseColor("#6616171C"))
                setStroke(dp(1), Color.parseColor("#55FFFFFF"))
            }
            setPadding(dp(9), dp(8), dp(9), dp(8))
        }
        wrapper.addView(TextView(this).apply {
            text = "$toolName Color"
            textSize = 11f
            typeface = Typeface.DEFAULT_BOLD
            setTextColor(Color.parseColor("#A1A1AA"))
            setPadding(dp(2), 0, 0, dp(6))
        })

        val card = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
        }

        paletteColors.forEach { hex ->
            val selected = hex.equals(style.colorHex, ignoreCase = true)
            val ring = FrameLayout(this).apply {
                layoutParams = LinearLayout.LayoutParams(dp(26), dp(26)).apply {
                    marginStart = dp(2)
                    marginEnd = dp(2)
                }
                background = GradientDrawable().apply {
                    shape = GradientDrawable.OVAL
                    setColor(Color.TRANSPARENT)
                    setStroke(dp(2), if (selected) Color.parseColor("#0EA5E9") else Color.TRANSPARENT)
                }
                setOnClickListener {
                    style.colorHex = hex
                    canvas.currentColor = Color.parseColor(hex)
                    onPicked()
                    closeColorPopup()
                }
            }
            ring.addView(View(this).apply {
                layoutParams = FrameLayout.LayoutParams(dp(19), dp(19), Gravity.CENTER)
                background = GradientDrawable().apply {
                    shape = GradientDrawable.OVAL
                    setColor(Color.parseColor(hex))
                    setStroke(dp(1), Color.parseColor("#AAFFFFFF"))
                }
            })
            card.addView(ring)
        }
        wrapper.addView(card)

        val dm = resources.displayMetrics
        val bp = toolsBarParams
        val barCenterX = (bp?.x ?: (dm.widthPixels - dp(70))) + (lastToolbarWidthPx / 2)
        val openLeft = barCenterX > dm.widthPixels / 2
        val popupY = ((bp?.y ?: dp(140)) + dp(195)).coerceIn(dp(16), (dm.heightPixels - dp(100)).coerceAtLeast(dp(16)))
        val params = WindowManager.LayoutParams(
            WindowManager.LayoutParams.WRAP_CONTENT,
            WindowManager.LayoutParams.WRAP_CONTENT,
            WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
            WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or WindowManager.LayoutParams.FLAG_NOT_TOUCH_MODAL,
            PixelFormat.TRANSLUCENT
        ).apply {
            if (openLeft) {
                gravity = Gravity.TOP or Gravity.END
                x = (dm.widthPixels - (bp?.x ?: (dm.widthPixels - dp(70))) + dp(6)).coerceAtLeast(dp(8))
            } else {
                gravity = Gravity.TOP or Gravity.START
                x = ((bp?.x ?: dp(6)) + lastToolbarWidthPx + dp(6)).coerceAtLeast(dp(8))
            }
            y = popupY
        }

        colorPopupView = wrapper
        safeAdd(wrapper, params)
    }

    private fun showThicknessPopup(canvas: AnnotationOverlayView, onChanged: () -> Unit) {
        val toolKey = styleToolKey(canvas)
        val toolName = toolDisplayName(toolKey)
        val style = activeStyle(canvas)

        val card = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            background = GradientDrawable().apply {
                shape = GradientDrawable.RECTANGLE
                cornerRadius = dp(12).toFloat()
                setColor(Color.parseColor("#6616171C"))
                setStroke(dp(1), Color.parseColor("#55FFFFFF"))
            }
            setPadding(dp(12), dp(10), dp(12), dp(10))
        }

        val header = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            layoutParams = LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                LinearLayout.LayoutParams.WRAP_CONTENT
            ).apply { bottomMargin = dp(8) }
        }
        header.addView(TextView(this).apply {
            text = "$toolName Thickness"
            textSize = 11.5f
            typeface = Typeface.DEFAULT_BOLD
            setTextColor(Color.parseColor("#D4D4D8"))
            layoutParams = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f)
        })
        val previewDot = View(this)
        val previewHolder = FrameLayout(this).apply {
            layoutParams = LinearLayout.LayoutParams(dp(22), dp(22)).apply { marginEnd = dp(6) }
            addView(previewDot)
        }
        val valueLabel = TextView(this).apply {
            textSize = 11.5f
            typeface = Typeface.MONOSPACE
            setTextColor(Color.parseColor("#0EA5E9"))
        }
        header.addView(previewHolder)
        header.addView(valueLabel)
        card.addView(header)

        val presetRings = mutableListOf<Pair<Float, FrameLayout>>()
        fun refreshPopup() {
            val colInt = Color.parseColor(style.colorHex)
            val d = (style.thickness * 0.72f).toInt().coerceIn(dp(4), dp(20))
            previewDot.layoutParams = FrameLayout.LayoutParams(d, d, Gravity.CENTER)
            previewDot.background = GradientDrawable().apply {
                shape = GradientDrawable.OVAL
                setColor(colInt)
            }
            valueLabel.text = "${style.thickness.toInt()} px"
            presetRings.forEach { (sz, ring) ->
                val sel = abs(sz - style.thickness) < 1f
                ring.background = GradientDrawable().apply {
                    shape = GradientDrawable.OVAL
                    setColor(if (sel) Color.parseColor("#330EA5E9") else Color.TRANSPARENT)
                    setStroke(dp(2), if (sel) Color.parseColor("#0EA5E9") else Color.parseColor("#3A3A42"))
                }
            }
        }

        val presetsRow = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER
            layoutParams = LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                LinearLayout.LayoutParams.WRAP_CONTENT
            ).apply { bottomMargin = dp(8) }
        }
        thicknessPresets.forEach { sz ->
            val ring = FrameLayout(this).apply {
                layoutParams = LinearLayout.LayoutParams(dp(30), dp(30)).apply {
                    marginStart = dp(3)
                    marginEnd = dp(3)
                }
                setOnClickListener {
                    style.thickness = sz
                    canvas.baseStrokeWidth = sz
                    onChanged()
                    refreshPopup()
                }
            }
            val dotSize = dp((sz * 0.55f).toInt().coerceIn(4, 16))
            ring.addView(View(this).apply {
                layoutParams = FrameLayout.LayoutParams(dotSize, dotSize, Gravity.CENTER)
                background = GradientDrawable().apply {
                    shape = GradientDrawable.OVAL
                    setColor(Color.parseColor(style.colorHex))
                }
            })
            presetRings.add(sz to ring)
            presetsRow.addView(ring)
        }
        card.addView(presetsRow)

        val seek = SeekBar(this).apply {
            max = 26 // maps 2..28 px
            progress = (style.thickness.toInt() - 2).coerceIn(0, 26)
            progressTintList = ColorStateList.valueOf(Color.parseColor("#0EA5E9"))
            thumbTintList = ColorStateList.valueOf(Color.WHITE)
            layoutParams = LinearLayout.LayoutParams(dp(190), LinearLayout.LayoutParams.WRAP_CONTENT)
            setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
                override fun onProgressChanged(seekBar: SeekBar?, progress: Int, fromUser: Boolean) {
                    if (!fromUser) return
                    style.thickness = (progress + 2).toFloat()
                    canvas.baseStrokeWidth = style.thickness
                    onChanged()
                    refreshPopup()
                }
                override fun onStartTrackingTouch(seekBar: SeekBar?) { touchToolsActivity() }
                override fun onStopTrackingTouch(seekBar: SeekBar?) { touchToolsActivity() }
            })
        }
        card.addView(seek)

        refreshPopup()

        val dm = resources.displayMetrics
        val bp = toolsBarParams
        val barCenterX = (bp?.x ?: (dm.widthPixels - dp(70))) + (lastToolbarWidthPx / 2)
        val openLeft = barCenterX > dm.widthPixels / 2
        val popupY = ((bp?.y ?: dp(140)) + dp(215)).coerceIn(dp(16), (dm.heightPixels - dp(150)).coerceAtLeast(dp(16)))
        val params = WindowManager.LayoutParams(
            dp(218),
            WindowManager.LayoutParams.WRAP_CONTENT,
            WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
            WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or WindowManager.LayoutParams.FLAG_NOT_TOUCH_MODAL,
            PixelFormat.TRANSLUCENT
        ).apply {
            if (openLeft) {
                gravity = Gravity.TOP or Gravity.END
                x = (dm.widthPixels - (bp?.x ?: (dm.widthPixels - dp(70))) + dp(6)).coerceAtLeast(dp(8))
            } else {
                gravity = Gravity.TOP or Gravity.START
                x = ((bp?.x ?: dp(6)) + lastToolbarWidthPx + dp(6)).coerceAtLeast(dp(8))
            }
            y = popupY
        }

        thicknessPopupView = card
        safeAdd(card, params)
    }

    private fun closeColorPopup() {
        colorPopupView?.let { safeRemove(it) }
        colorPopupView = null
        touchToolsActivity()
    }

    private fun closeThicknessPopup() {
        thicknessPopupView?.let { safeRemove(it) }
        thicknessPopupView = null
        touchToolsActivity()
    }

    private fun closePopups() {
        closeColorPopup()
        closeThicknessPopup()
    }

    private fun makeDivider(widthDp: Int = 46): View = View(this).apply {
        setBackgroundColor(Color.parseColor("#32343D"))
        layoutParams = LinearLayout.LayoutParams(dp(widthDp), dp(1)).apply {
            topMargin = dp(3)
            bottomMargin = dp(3)
        }
    }

    private fun toolbarTextBtn(glyph: String, widthDp: Int = 27, heightDp: Int = 29, onClick: () -> Unit): TextView =
        TextView(this).apply {
            text = glyph
            textSize = if (glyph.length > 1) 9.5f else 13f
            typeface = Typeface.DEFAULT_BOLD
            gravity = Gravity.CENTER
            setTextColor(Color.parseColor("#E4E4E7"))
            layoutParams = LinearLayout.LayoutParams(dp(widthDp), dp(heightDp)).apply {
                marginStart = dp(1)
                marginEnd = dp(1)
                bottomMargin = dp(1)
            }
            setOnClickListener { onClick() }
        }

    private fun toolbarIconBtn(iconRes: Int, tint: Int, widthDp: Int = 56, heightDp: Int = 24, onClick: () -> Unit): FrameLayout =
        FrameLayout(this).apply {
            layoutParams = LinearLayout.LayoutParams(dp(widthDp), dp(heightDp)).apply { bottomMargin = dp(1) }
            setOnClickListener { onClick() }
            addView(ImageView(this@FloatingOverlayService).apply {
                setImageResource(iconRes)
                imageTintList = ColorStateList.valueOf(tint)
                layoutParams = FrameLayout.LayoutParams(dp(15), dp(15), Gravity.CENTER)
            })
        }

    // Collapses toolbar after 10s inactivity into the digital floating button, keeping live markings intact
    private fun collapseToolsToBubble() {
        stopToolsAutoHideTimer()
        closePopups()
        toolsBarView?.let { safeRemove(it) }
        toolsBarView = null
        toolsBarParams = null
        autoHideProgressFill = null
        toolsOpen = false
        toolsAutoHidden = true

        annotationView?.let { canvas ->
            canvas.currentTool = OverlayTool.POINTER
            annotationParams?.let { cp ->
                cp.flags = WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or
                    WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE or
                    WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN
                safeUpdate(canvas, cp)
            }
        }
        showBubble()
        scheduleFade()
    }

    private fun closeTools() {
        stopToolsAutoHideTimer()
        closePopups()
        toolsBarView?.let { safeRemove(it) }
        toolsBarView = null
        toolsBarParams = null
        autoHideProgressFill = null
        annotationView?.let { safeRemove(it) }
        annotationView = null
        annotationParams = null
        toolsOpen = false
        toolsAutoHidden = false
        scheduleFade()
    }

    private fun reattachBubbleOnTop() {
        val bv = bubbleView ?: return
        val bp = bubbleParams ?: return
        safeRemove(bv)
        safeAdd(bv, bp)
    }

    private fun removeBubble() {
        cancelFade()
        bubbleView?.stopPulse()
        bubbleView?.let { safeRemove(it) }
        bubbleView = null
        bubbleParams = null
    }

    private fun removeAllViews() {
        closeMenu()
        closeTools()
        removeBubble()
    }

    private fun safeAdd(v: View, p: WindowManager.LayoutParams) {
        try { wm.addView(v, p) } catch (_: Exception) {}
    }

    private fun safeUpdate(v: View, p: WindowManager.LayoutParams) {
        try { wm.updateViewLayout(v, p) } catch (_: Exception) {}
    }

    private fun safeRemove(v: View) {
        try { wm.removeView(v) } catch (_: Exception) {}
    }

    private fun dp(v: Int): Int =
        TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_DIP, v.toFloat(), resources.displayMetrics).toInt()

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onDestroy() {
        cancelPendingSingleTap()
        cancelPendingRestore()
        removeAllViews()
        try { unregisterReceiver(stateReceiver) } catch (_: IllegalArgumentException) {}
        super.onDestroy()
    }
}
