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

    private var menuOpen = false
    private var toolsOpen = false
    private val mainHandler = Handler(Looper.getMainLooper())
    private var autoFadeRunnable: Runnable? = null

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

    // ---- Floating 🔴 / ⭕ Circle Button (Middle-Right, Draggable) ----
    private fun showBubble() {
        if (bubbleView != null) {
            refreshBubbleAppearance()
            scheduleFade()
            return
        }

        val size = dp(52)
        val container = FrameLayout(this).apply {
            alpha = 0.85f
        }
        val innerDot = View(this).apply {
            tag = "dot"
            layoutParams = FrameLayout.LayoutParams(dp(22), dp(22), Gravity.CENTER)
        }
        val statusIcon = ImageView(this).apply {
            tag = "icon"
            setImageResource(R.drawable.ic_pause)
            imageTintList = ColorStateList.valueOf(Color.WHITE)
            visibility = View.GONE
            layoutParams = FrameLayout.LayoutParams(dp(20), dp(20), Gravity.CENTER)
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
            y = (dm.heightPixels / 2) - (size / 2)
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
                        // Snap cleanly to nearest edge (left or right)
                        val mid = dm.widthPixels / 2
                        params.x = if (params.x + size / 2 >= mid) {
                            dm.widthPixels - size - dp(8)
                        } else {
                            dp(8)
                        }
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
            RecordingState.isRecording -> Color.parseColor("#FF4545")
            else -> Color.parseColor("#6C63FF")
        }
        v.background = GradientDrawable().apply {
            shape = GradientDrawable.OVAL
            setColor(Color.parseColor("#CC111318"))
            setStroke(dp(3), ringColor)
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
                setColor(if (RecordingState.isRecording) Color.parseColor("#FF4545") else Color.parseColor("#6C63FF"))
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

    // ---- Expanded Floating Menu (Pause/Resume, Stop, Tools, Shot, Hide) ----
    private fun openMenu() {
        val bp = bubbleParams ?: return
        if (menuView != null) return
        cancelFade()
        bubbleView?.alpha = 1f

        val panel = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            background = GradientDrawable().apply {
                shape = GradientDrawable.RECTANGLE
                cornerRadius = dp(18).toFloat()
                setColor(Color.parseColor("#EE191D24"))
                setStroke(dp(1), Color.parseColor("#33FFFFFF"))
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
                tint = Color.parseColor("#FF4545"),
                label = "Stop & Save"
            ) {
                startService(Intent(this, ScreenRecordService::class.java).apply { action = ScreenRecordService.ACTION_STOP })
                closeMenu()
                closeTools()
            })
        } else {
            panel.addView(menuActionRow(
                iconRes = R.drawable.ic_videocam,
                tint = Color.parseColor("#6C63FF"),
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
            label = if (toolsOpen) "Hide Tools" else "Tools / Mark"
        ) {
            closeMenu()
            if (toolsOpen) closeTools() else openTools()
        })

        panel.addView(menuActionRow(
            iconRes = R.drawable.ic_nav_settings,
            tint = Color.parseColor("#A3AAB5"),
            label = "Hide Bubble"
        ) {
            closeMenu()
            removeBubble()
        })

        val dm = resources.displayMetrics
        val menuW = dp(152)
        val menuH = dp(200)
        val bubbleOnRight = bp.x + dp(26) >= dm.widthPixels / 2
        val targetX = if (bubbleOnRight) (bp.x - menuW - dp(8)).coerceAtLeast(dp(8)) else (bp.x + dp(60)).coerceAtMost(dm.widthPixels - menuW - dp(8))
        val targetY = (bp.y - dp(56)).coerceIn(dp(28), dm.heightPixels - menuH - dp(28))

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
            setPadding(dp(10), dp(9), dp(10), dp(9))
            background = GradientDrawable().apply {
                shape = GradientDrawable.RECTANGLE
                cornerRadius = dp(12).toFloat()
                setColor(Color.parseColor("#18FFFFFF"))
            }
            layoutParams = LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                LinearLayout.LayoutParams.WRAP_CONTENT
            ).apply { bottomMargin = dp(5) }
            setOnClickListener { onClick() }
            addView(ImageView(this@FloatingOverlayService).apply {
                setImageResource(iconRes)
                imageTintList = ColorStateList.valueOf(tint)
                layoutParams = LinearLayout.LayoutParams(dp(18), dp(18)).apply { marginEnd = dp(9) }
            })
            addView(TextView(this@FloatingOverlayService).apply {
                text = label
                textSize = 12.5f
                typeface = Typeface.DEFAULT_BOLD
                setTextColor(Color.parseColor("#F4F5F7"))
                maxLines = 1
            })
        }

    // ---- Live Annotation Marking Overlay + Compact Floating Toolbar ----
    private fun openTools() {
        if (toolsOpen) return
        toolsOpen = true
        cancelFade()

        // 1. Add full-screen transparent Canvas UNDER the toolbar & bubble
        val canvas = AnnotationOverlayView(this)
        val cParams = WindowManager.LayoutParams(
            WindowManager.LayoutParams.MATCH_PARENT,
            WindowManager.LayoutParams.MATCH_PARENT,
            WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
            WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN,
            PixelFormat.TRANSLUCENT
        )
        annotationView = canvas
        annotationParams = cParams
        safeAdd(canvas, cParams)

        // 2. Re-attach bubble above canvas so user can always control recording
        reattachBubbleOnTop()

        // 3. Add compact bottom floating marking toolbar
        val bar = buildToolsToolbar(canvas)
        val bParams = WindowManager.LayoutParams(
            WindowManager.LayoutParams.WRAP_CONTENT,
            WindowManager.LayoutParams.WRAP_CONTENT,
            WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
            WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or WindowManager.LayoutParams.FLAG_NOT_TOUCH_MODAL,
            PixelFormat.TRANSLUCENT
        ).apply {
            gravity = Gravity.BOTTOM or Gravity.CENTER_HORIZONTAL
            y = dp(24)
        }
        toolsBarView = bar
        toolsBarParams = bParams
        safeAdd(bar, bParams)
    }

    private fun buildToolsToolbar(canvas: AnnotationOverlayView): View {
        val root = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            background = GradientDrawable().apply {
                shape = GradientDrawable.RECTANGLE
                cornerRadius = dp(18).toFloat()
                setColor(Color.parseColor("#EE191D24"))
                setStroke(dp(1), Color.parseColor("#33FFFFFF"))
            }
            setPadding(dp(8), dp(8), dp(8), dp(8))
        }

        val toolButtons = mutableMapOf<OverlayTool, TextView>()
        val toolRow = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
        }

        val tools = listOf(
            OverlayTool.POINTER to "Move",
            OverlayTool.PEN to "Pen",
            OverlayTool.HIGHLIGHT to "HL",
            OverlayTool.ARROW to "Arr",
            OverlayTool.RECT to "Box",
            OverlayTool.CIRCLE to "Oval",
            OverlayTool.TRIANGLE to "Tri",
            OverlayTool.ERASER to "Ers"
        )

        fun updateToolSelection() {
            toolButtons.forEach { (tool, tv) ->
                val active = tool == canvas.currentTool
                tv.setTextColor(if (active) Color.WHITE else Color.parseColor("#CBD5E1"))
                tv.background = GradientDrawable().apply {
                    shape = GradientDrawable.RECTANGLE
                    cornerRadius = dp(9).toFloat()
                    setColor(if (active) Color.parseColor("#6C63FF") else Color.parseColor("#22FFFFFF"))
                }
            }
            // Pass-through touches to underlying app when POINTER is active
            val cp = annotationParams ?: return
            cp.flags = if (canvas.currentTool == OverlayTool.POINTER) {
                WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or
                    WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE or
                    WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN
            } else {
                WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or
                    WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN
            }
            safeUpdate(canvas, cp)
        }

        tools.forEach { (tool, label) ->
            val tv = TextView(this).apply {
                text = label
                textSize = 10.5f
                typeface = Typeface.DEFAULT_BOLD
                gravity = Gravity.CENTER
                setPadding(dp(8), dp(6), dp(8), dp(6))
                layoutParams = LinearLayout.LayoutParams(
                    LinearLayout.LayoutParams.WRAP_CONTENT,
                    LinearLayout.LayoutParams.WRAP_CONTENT
                ).apply { marginEnd = dp(3) }
                setOnClickListener {
                    canvas.currentTool = tool
                    updateToolSelection()
                }
            }
            toolButtons[tool] = tv
            toolRow.addView(tv)
        }

        // Row 2: 6 Colors + Undo + Clear + Close
        val actionRow = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            setPadding(0, dp(7), 0, 0)
        }

        val colors = listOf(
            "#FF4545", "#FACC15", "#00C9A7", "#38BDF8", "#6C63FF", "#FFFFFF"
        )
        val colorViews = mutableListOf<Pair<Int, View>>()

        fun updateColorSelection() {
            colorViews.forEach { (col, dot) ->
                val active = col == canvas.currentColor
                dot.background = GradientDrawable().apply {
                    shape = GradientDrawable.OVAL
                    setColor(col)
                    setStroke(dp(if (active) 3 else 1), if (active) Color.WHITE else Color.parseColor("#55FFFFFF"))
                }
            }
        }

        colors.forEach { hex ->
            val parsed = Color.parseColor(hex)
            val dot = View(this).apply {
                layoutParams = LinearLayout.LayoutParams(dp(22), dp(22)).apply { marginEnd = dp(6) }
                setOnClickListener {
                    canvas.currentColor = parsed
                    if (canvas.currentTool == OverlayTool.POINTER || canvas.currentTool == OverlayTool.ERASER) {
                        canvas.currentTool = OverlayTool.PEN
                        updateToolSelection()
                    }
                    updateColorSelection()
                }
            }
            colorViews += parsed to dot
            actionRow.addView(dot)
        }

        actionRow.addView(toolbarActionChip("Undo", "#33FFFFFF") { canvas.undo() })
        actionRow.addView(toolbarActionChip("Clear", "#44FF4545") { canvas.clearAll() })
        actionRow.addView(toolbarActionChip("Done", "#6C63FF") { closeTools() })

        updateToolSelection()
        updateColorSelection()

        root.addView(toolRow)
        root.addView(actionRow)
        return root
    }

    private fun toolbarActionChip(label: String, bgHex: String, onClick: () -> Unit): TextView =
        TextView(this).apply {
            text = label
            textSize = 10.5f
            typeface = Typeface.DEFAULT_BOLD
            setTextColor(Color.WHITE)
            setPadding(dp(9), dp(5), dp(9), dp(5))
            background = GradientDrawable().apply {
                shape = GradientDrawable.RECTANGLE
                cornerRadius = dp(8).toFloat()
                setColor(Color.parseColor(bgHex))
            }
            layoutParams = LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.WRAP_CONTENT,
                LinearLayout.LayoutParams.WRAP_CONTENT
            ).apply { marginStart = dp(4) }
            setOnClickListener { onClick() }
        }

    private fun closeTools() {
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
