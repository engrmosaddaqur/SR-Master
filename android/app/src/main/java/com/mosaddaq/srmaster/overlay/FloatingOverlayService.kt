package com.mosaddaq.srmaster.overlay

import android.app.Service
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.res.ColorStateList
import android.graphics.Color
import android.graphics.PixelFormat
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
import android.view.WindowManager
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.SeekBar
import android.widget.TextView
import com.mosaddaq.srmaster.MainActivity
import com.mosaddaq.srmaster.R
import com.mosaddaq.srmaster.capture.RecordingState
import com.mosaddaq.srmaster.capture.ScreenRecordService
import kotlin.math.abs

class FloatingOverlayService : Service() {

    private lateinit var wm: WindowManager
    private var bubbleView: View? = null
    private var bubbleParams: WindowManager.LayoutParams? = null
    private var menuView: View? = null
    private var menuParams: WindowManager.LayoutParams? = null
    private var annotationView: AnnotationOverlayView? = null
    private var annotationParams: WindowManager.LayoutParams? = null
    private var toolsBarView: View? = null
    private var toolsBarParams: WindowManager.LayoutParams? = null
    private var colorPopupView: View? = null
    private var thicknessPopupView: View? = null

    private var menuOpen = false
    private var toolsOpen = false
    private val mainHandler = Handler(Looper.getMainLooper())
    private var autoFadeRunnable: Runnable? = null

    private val paletteColors = listOf(
        "#FF3B4E", "#F97316", "#FACC15", "#22C55E",
        "#00C9A7", "#0EA5E9", "#7C5CFF", "#FFFFFF"
    )
    private var activeColorHex = "#FF3B4E"
    private val thicknessPresets = listOf(4f, 8f, 12f, 18f, 24f)
    private var activeThickness = 8f

    private val stateReceiver = object : BroadcastReceiver() {
        override fun onReceive(context: Context?, intent: Intent?) {
            if (intent?.action == ScreenRecordService.ACTION_STATE_CHANGED) {
                refreshBubbleAppearance()
                if (menuOpen) {
                    closeMenu()
                    openMenu()
                }
            }
        }
    }

    companion object {
        const val ACTION_SHOW_BUBBLE = "com.mosaddaq.srmaster.OVERLAY_SHOW"
        const val ACTION_HIDE_BUBBLE = "com.mosaddaq.srmaster.OVERLAY_HIDE"
        const val ACTION_TOGGLE_TOOLS = "com.mosaddaq.srmaster.OVERLAY_TOGGLE_TOOLS"
        const val ACTION_STOP_OVERLAY = "com.mosaddaq.srmaster.OVERLAY_STOP"

        fun startForRecording(context: Context) {
            if (!Settings.canDrawOverlays(context)) return
            context.startService(Intent(context, FloatingOverlayService::class.java).apply {
                action = ACTION_SHOW_BUBBLE
            })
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
            ACTION_SHOW_BUBBLE -> showBubble()
            ACTION_HIDE_BUBBLE -> {
                closeMenu()
                removeBubble()
            }
            ACTION_TOGGLE_TOOLS -> {
                showBubble()
                if (toolsOpen) closeTools() else openTools()
            }
            ACTION_STOP_OVERLAY -> {
                removeAllViews()
                stopSelf()
            }
            else -> showBubble()
        }
        return START_NOT_STICKY
    }

    // ---- Floating Draggable Red Record Circle ----
    private fun showBubble() {
        if (bubbleView != null) {
            refreshBubbleAppearance()
            scheduleFade()
            return
        }

        val size = dp(48)
        val container = FrameLayout(this).apply { alpha = 0.88f }
        val innerDot = View(this).apply {
            tag = "dot"
            layoutParams = FrameLayout.LayoutParams(dp(18), dp(18), Gravity.CENTER)
        }
        val statusIcon = ImageView(this).apply {
            tag = "icon"
            setImageResource(R.drawable.ic_pause)
            imageTintList = ColorStateList.valueOf(Color.WHITE)
            visibility = View.GONE
            layoutParams = FrameLayout.LayoutParams(dp(18), dp(18), Gravity.CENTER)
        }
        container.addView(innerDot)
        container.addView(statusIcon)

        val dm = resources.displayMetrics
        val params = WindowManager.LayoutParams(
            size,
            size,
            WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
            WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or WindowManager.LayoutParams.FLAG_NOT_TOUCH_MODAL,
            PixelFormat.TRANSLUCENT
        ).apply {
            gravity = Gravity.TOP or Gravity.START
            x = dm.widthPixels - size - dp(8)
            y = dp(90)
        }

        var downRawX = 0f
        var downRawY = 0f
        var startX = 0
        var startY = 0
        var moved = false

        container.setOnTouchListener { _, ev ->
            when (ev.actionMasked) {
                MotionEvent.ACTION_DOWN -> {
                    cancelFade()
                    container.alpha = 1f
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
                    if (abs(dx) > dp(6) || abs(dy) > dp(6)) moved = true
                    if (moved) {
                        params.x = (startX + dx).coerceIn(0, dm.widthPixels - size)
                        params.y = (startY + dy).coerceIn(dp(24), dm.heightPixels - size - dp(24))
                        safeUpdate(container, params)
                        if (menuOpen) closeMenu()
                    }
                    true
                }
                MotionEvent.ACTION_UP -> {
                    if (!moved) {
                        if (menuOpen) closeMenu() else openMenu()
                    } else {
                        val mid = dm.widthPixels / 2
                        params.x = if (params.x + size / 2 >= mid) dm.widthPixels - size - dp(8) else dp(8)
                        safeUpdate(container, params)
                    }
                    scheduleFade()
                    true
                }
                else -> false
            }
        }

        bubbleView = container
        bubbleParams = params
        refreshBubbleAppearance()
        safeAdd(container, params)
        scheduleFade()
    }

    private fun refreshBubbleAppearance() {
        val v = bubbleView as? FrameLayout ?: return
        val dot = v.findViewWithTag<View>("dot")
        val icon = v.findViewWithTag<ImageView>("icon")

        val ringColor = when {
            RecordingState.isRecording && RecordingState.isPaused -> Color.parseColor("#F59E0B")
            RecordingState.isRecording -> Color.parseColor("#E1364A")
            else -> Color.parseColor("#0EA5E9")
        }
        v.background = GradientDrawable().apply {
            shape = GradientDrawable.OVAL
            setColor(Color.parseColor("#D81A1A1D"))
            setStroke(dp(2), ringColor)
        }
        if (RecordingState.isRecording && RecordingState.isPaused) {
            dot?.visibility = View.GONE
            icon?.visibility = View.VISIBLE
            icon?.setImageResource(R.drawable.ic_pause)
        } else {
            dot?.visibility = View.VISIBLE
            icon?.visibility = View.GONE
            dot?.background = GradientDrawable().apply {
                shape = GradientDrawable.OVAL
                setColor(if (RecordingState.isRecording) Color.parseColor("#E1364A") else Color.parseColor("#0EA5E9"))
            }
        }
    }

    private fun scheduleFade() {
        cancelFade()
        if (menuOpen || toolsOpen) return
        autoFadeRunnable = Runnable {
            bubbleView?.animate()?.alpha(0.55f)?.setDuration(300L)?.start()
        }
        mainHandler.postDelayed(autoFadeRunnable!!, 3000L)
    }

    private fun cancelFade() {
        autoFadeRunnable?.let { mainHandler.removeCallbacks(it) }
        autoFadeRunnable = null
    }

    // ---- Simple Popup Menu ----
    private fun openMenu() {
        val bp = bubbleParams ?: return
        if (menuView != null) return
        closePopups()
        cancelFade()
        bubbleView?.alpha = 1f

        val panel = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            background = GradientDrawable().apply {
                shape = GradientDrawable.RECTANGLE
                cornerRadius = dp(14).toFloat()
                setColor(Color.parseColor("#F21A1A1D"))
                setStroke(dp(1), Color.parseColor("#38FFFFFF"))
            }
            setPadding(dp(8), dp(8), dp(8), dp(8))
        }

        if (RecordingState.isRecording) {
            val isPaused = RecordingState.isPaused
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
                tint = Color.parseColor("#E1364A"),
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
        val menuW = dp(152)
        val bubbleOnRight = bp.x + dp(24) >= dm.widthPixels / 2
        val targetX = if (bubbleOnRight) (bp.x - menuW - dp(8)).coerceAtLeast(dp(8)) else (bp.x + dp(56)).coerceAtMost(dm.widthPixels - menuW - dp(8))
        val targetY = bp.y.coerceIn(dp(28), dm.heightPixels - dp(210))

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

    private fun closeMenu() {
        menuView?.let { safeRemove(it) }
        menuView = null
        menuParams = null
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
                cornerRadius = dp(10).toFloat()
                setColor(Color.parseColor("#18FFFFFF"))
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

    // ---- Vertical Right-Edge Drawing Toolbar (with Color & Line Thickness Popups) ----
    private fun openTools() {
        if (toolsOpen) return
        toolsOpen = true
        cancelFade()

        val canvas = AnnotationOverlayView(this).apply {
            currentColor = Color.parseColor(activeColorHex)
            baseStrokeWidth = activeThickness
        }
        val cParams = WindowManager.LayoutParams(
            WindowManager.LayoutParams.MATCH_PARENT,
            WindowManager.LayoutParams.MATCH_PARENT,
            WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
            WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or
                WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE or
                WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN,
            PixelFormat.TRANSLUCENT
        )
        annotationView = canvas
        annotationParams = cParams
        safeAdd(canvas, cParams)

        reattachBubbleOnTop()

        val bar = buildVerticalToolbar(canvas)
        val bParams = WindowManager.LayoutParams(
            WindowManager.LayoutParams.WRAP_CONTENT,
            WindowManager.LayoutParams.WRAP_CONTENT,
            WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
            WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or WindowManager.LayoutParams.FLAG_NOT_TOUCH_MODAL,
            PixelFormat.TRANSLUCENT
        ).apply {
            gravity = Gravity.END or Gravity.CENTER_VERTICAL
            x = dp(6)
        }
        toolsBarView = bar
        toolsBarParams = bParams
        safeAdd(bar, bParams)
    }

    private fun buildVerticalToolbar(canvas: AnnotationOverlayView): View {
        val scroll = ScrollView(this).apply {
            isVerticalScrollBarEnabled = false
        }

        val col = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            gravity = Gravity.CENTER_HORIZONTAL
            background = GradientDrawable().apply {
                shape = GradientDrawable.RECTANGLE
                cornerRadius = dp(12).toFloat()
                setColor(Color.parseColor("#F21A1A1D"))
                setStroke(dp(1), Color.parseColor("#36363C"))
            }
            setPadding(dp(4), dp(6), dp(4), dp(6))
        }

        // 1. Close (×)
        col.addView(toolbarIconBtn(R.drawable.ic_close, Color.parseColor("#E4E4E7")) {
            closeTools()
        })

        val toolButtons = mutableMapOf<OverlayTool, View>()
        val colorSwatch = View(this).apply {
            layoutParams = FrameLayout.LayoutParams(dp(15), dp(15), Gravity.CENTER)
        }
        val thicknessBars = mutableListOf<View>()

        fun updateSwatch() {
            val colInt = Color.parseColor(activeColorHex)
            canvas.currentColor = colInt
            colorSwatch.background = GradientDrawable().apply {
                shape = GradientDrawable.RECTANGLE
                cornerRadius = dp(3).toFloat()
                setColor(colInt)
                setStroke(dp(1), Color.WHITE)
            }
        }

        fun updateThicknessBars() {
            val tier = when {
                activeThickness <= 6f -> 0
                activeThickness <= 14f -> 1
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

        val toolDefs = listOf(
            OverlayTool.POINTER to "↖",
            OverlayTool.PEN to "✎",
            OverlayTool.HIGHLIGHT to "HL",
            OverlayTool.RECT to "□",
            OverlayTool.CIRCLE to "○",
            OverlayTool.ARROW to "↗",
            OverlayTool.LINE to "╱",
            OverlayTool.STEP to "①"
        )
        toolDefs.forEach { (tool, glyph) ->
            val tv = toolbarTextBtn(glyph) {
                closePopups()
                canvas.currentTool = tool
                refreshHighlights()
            }
            toolButtons[tool] = tv
            col.addView(tv)
        }

        // Blackboard toggle
        boardBtn = toolbarTextBtn("▭") {
            closePopups()
            canvas.whiteboardActive = !canvas.whiteboardActive
            refreshHighlights()
        }
        col.addView(boardBtn)

        col.addView(makeDivider())

        // Color Picker Popup Trigger
        val colorBtn = FrameLayout(this).apply {
            layoutParams = LinearLayout.LayoutParams(dp(34), dp(30)).apply { bottomMargin = dp(2) }
            setOnClickListener {
                if (colorPopupView != null) {
                    closeColorPopup()
                } else {
                    closeThicknessPopup()
                    showColorPopup(canvas) {
                        updateSwatch()
                        if (canvas.currentTool == OverlayTool.POINTER || canvas.currentTool == OverlayTool.ERASER) {
                            canvas.currentTool = OverlayTool.PEN
                            refreshHighlights()
                        }
                    }
                }
            }
        }
        colorBtn.addView(colorSwatch)
        col.addView(colorBtn)

        // Line Thickness Popup Trigger (3 graduated visual bars!)
        val barHeights = listOf(2, 3, 5)
        val barsContainer = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            gravity = Gravity.CENTER
            layoutParams = FrameLayout.LayoutParams(dp(18), dp(18), Gravity.CENTER)
        }
        barHeights.forEach { h ->
            val v = View(this).apply {
                layoutParams = LinearLayout.LayoutParams(dp(16), dp(h)).apply {
                    topMargin = dp(1)
                    bottomMargin = dp(1)
                }
            }
            thicknessBars.add(v)
            barsContainer.addView(v)
        }
        val thicknessBtn = FrameLayout(this).apply {
            layoutParams = LinearLayout.LayoutParams(dp(34), dp(30)).apply { bottomMargin = dp(2) }
            setOnClickListener {
                if (thicknessPopupView != null) {
                    closeThicknessPopup()
                } else {
                    closeColorPopup()
                    showThicknessPopup(canvas) {
                        updateThicknessBars()
                    }
                }
            }
        }
        thicknessBtn.addView(barsContainer)
        col.addView(thicknessBtn)

        col.addView(makeDivider())

        // Eraser
        val eraserBtn = toolbarTextBtn("⌫") {
            closePopups()
            canvas.currentTool = OverlayTool.ERASER
            refreshHighlights()
        }
        toolButtons[OverlayTool.ERASER] = eraserBtn
        col.addView(eraserBtn)

        // Undo & Clear (dim when empty)
        val undoBtn = toolbarTextBtn("↶") {
            closePopups()
            canvas.undo()
        }
        val clearBtn = toolbarIconBtn(R.drawable.ic_delete, Color.parseColor("#E4E4E7")) {
            closePopups()
            canvas.clearAll()
        }

        fun updateActionStates(hasMarkings: Boolean) {
            undoBtn.isEnabled = hasMarkings
            undoBtn.alpha = if (hasMarkings) 1f else 0.35f
            clearBtn.isEnabled = hasMarkings
            clearBtn.alpha = if (hasMarkings) 1f else 0.35f
        }
        canvas.onMarkingsChanged = { has -> updateActionStates(has) }

        col.addView(undoBtn)
        col.addView(clearBtn)

        updateSwatch()
        updateThicknessBars()
        updateActionStates(canvas.hasMarkings())
        refreshHighlights()
        scroll.addView(col)
        return scroll
    }

    private fun showColorPopup(canvas: AnnotationOverlayView, onPicked: () -> Unit) {
        val card = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            background = GradientDrawable().apply {
                shape = GradientDrawable.RECTANGLE
                cornerRadius = dp(12).toFloat()
                setColor(Color.parseColor("#F51A1A1D"))
                setStroke(dp(1), Color.parseColor("#36363C"))
            }
            setPadding(dp(8), dp(7), dp(8), dp(7))
        }

        paletteColors.forEach { hex ->
            val selected = hex.equals(activeColorHex, ignoreCase = true)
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
                    activeColorHex = hex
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

        val params = WindowManager.LayoutParams(
            WindowManager.LayoutParams.WRAP_CONTENT,
            WindowManager.LayoutParams.WRAP_CONTENT,
            WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
            WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or WindowManager.LayoutParams.FLAG_NOT_TOUCH_MODAL,
            PixelFormat.TRANSLUCENT
        ).apply {
            gravity = Gravity.END or Gravity.CENTER_VERTICAL
            x = dp(56)
            y = dp(90)
        }

        colorPopupView = card
        safeAdd(card, params)
    }

    private fun showThicknessPopup(canvas: AnnotationOverlayView, onChanged: () -> Unit) {
        val card = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            background = GradientDrawable().apply {
                shape = GradientDrawable.RECTANGLE
                cornerRadius = dp(12).toFloat()
                setColor(Color.parseColor("#F51A1A1D"))
                setStroke(dp(1), Color.parseColor("#36363C"))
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
            text = "Line Thickness"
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
            val colInt = Color.parseColor(activeColorHex)
            val d = (activeThickness * 0.72f).toInt().coerceIn(dp(4), dp(20))
            previewDot.layoutParams = FrameLayout.LayoutParams(d, d, Gravity.CENTER)
            previewDot.background = GradientDrawable().apply {
                shape = GradientDrawable.OVAL
                setColor(colInt)
            }
            valueLabel.text = "${activeThickness.toInt()} px"
            presetRings.forEach { (sz, ring) ->
                val sel = abs(sz - activeThickness) < 1f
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
                    activeThickness = sz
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
                    setColor(Color.parseColor(activeColorHex))
                }
            })
            presetRings.add(sz to ring)
            presetsRow.addView(ring)
        }
        card.addView(presetsRow)

        val seek = SeekBar(this).apply {
            max = 26 // maps 2..28 px
            progress = (activeThickness.toInt() - 2).coerceIn(0, 26)
            progressTintList = ColorStateList.valueOf(Color.parseColor("#0EA5E9"))
            thumbTintList = ColorStateList.valueOf(Color.WHITE)
            layoutParams = LinearLayout.LayoutParams(dp(190), LinearLayout.LayoutParams.WRAP_CONTENT)
            setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
                override fun onProgressChanged(seekBar: SeekBar?, progress: Int, fromUser: Boolean) {
                    if (!fromUser) return
                    activeThickness = (progress + 2).toFloat()
                    canvas.baseStrokeWidth = activeThickness
                    onChanged()
                    refreshPopup()
                }
                override fun onStartTrackingTouch(seekBar: SeekBar?) {}
                override fun onStopTrackingTouch(seekBar: SeekBar?) {}
            })
        }
        card.addView(seek)

        refreshPopup()

        val params = WindowManager.LayoutParams(
            dp(214),
            WindowManager.LayoutParams.WRAP_CONTENT,
            WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
            WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or WindowManager.LayoutParams.FLAG_NOT_TOUCH_MODAL,
            PixelFormat.TRANSLUCENT
        ).apply {
            gravity = Gravity.END or Gravity.CENTER_VERTICAL
            x = dp(56)
            y = dp(122)
        }

        thicknessPopupView = card
        safeAdd(card, params)
    }

    private fun closeColorPopup() {
        colorPopupView?.let { safeRemove(it) }
        colorPopupView = null
    }

    private fun closeThicknessPopup() {
        thicknessPopupView?.let { safeRemove(it) }
        thicknessPopupView = null
    }

    private fun closePopups() {
        closeColorPopup()
        closeThicknessPopup()
    }

    private fun makeDivider(): View = View(this).apply {
        setBackgroundColor(Color.parseColor("#36363C"))
        layoutParams = LinearLayout.LayoutParams(dp(24), dp(1)).apply {
            topMargin = dp(4)
            bottomMargin = dp(4)
        }
    }

    private fun toolbarTextBtn(glyph: String, onClick: () -> Unit): TextView =
        TextView(this).apply {
            text = glyph
            textSize = if (glyph.length > 1) 10.5f else 14f
            typeface = Typeface.DEFAULT_BOLD
            gravity = Gravity.CENTER
            setTextColor(Color.parseColor("#E4E4E7"))
            layoutParams = LinearLayout.LayoutParams(dp(34), dp(30)).apply { bottomMargin = dp(1) }
            setOnClickListener { onClick() }
        }

    private fun toolbarIconBtn(iconRes: Int, tint: Int, onClick: () -> Unit): FrameLayout =
        FrameLayout(this).apply {
            layoutParams = LinearLayout.LayoutParams(dp(34), dp(30)).apply { bottomMargin = dp(1) }
            setOnClickListener { onClick() }
            addView(ImageView(this@FloatingOverlayService).apply {
                setImageResource(iconRes)
                imageTintList = ColorStateList.valueOf(tint)
                layoutParams = FrameLayout.LayoutParams(dp(16), dp(16), Gravity.CENTER)
            })
        }

    private fun closeTools() {
        closePopups()
        toolsBarView?.let { safeRemove(it) }
        toolsBarView = null
        toolsBarParams = null
        annotationView?.let { safeRemove(it) }
        annotationView = null
        annotationParams = null
        toolsOpen = false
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
        removeAllViews()
        try { unregisterReceiver(stateReceiver) } catch (_: IllegalArgumentException) {}
        super.onDestroy()
    }
}
