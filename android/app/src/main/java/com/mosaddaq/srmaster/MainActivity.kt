package com.mosaddaq.srmaster

import android.Manifest
import android.app.Dialog
import android.content.BroadcastReceiver
import android.content.ClipData
import android.content.ClipboardManager
import android.content.ContentUris
import android.content.ContentValues
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.PackageManager
import android.content.res.ColorStateList
import android.content.res.Configuration
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.RectF
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.media.projection.MediaProjectionManager
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.Environment
import android.os.Handler
import android.os.Looper
import android.provider.MediaStore
import android.provider.Settings
import android.text.TextUtils
import android.text.format.Formatter
import android.util.TypedValue
import android.view.Gravity
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import android.widget.Toast
import java.io.File
import kotlin.math.abs
import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToInt
import androidx.activity.result.contract.ActivityResultContracts
import androidx.appcompat.app.AlertDialog
import androidx.appcompat.app.AppCompatActivity
import androidx.core.content.ContextCompat
import androidx.core.view.ViewCompat
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import com.mosaddaq.srmaster.capture.RecordingState
import com.mosaddaq.srmaster.capture.ScreenRecordService
import com.mosaddaq.srmaster.overlay.FloatingOverlayService

private data class MediaEntry(
    val uri: Uri,
    val name: String,
    val sizeBytes: Long,
    val durationMs: Long,
    val isVideo: Boolean
)

class MainActivity : AppCompatActivity() {

    companion object {
        const val EXTRA_AUTO_START_RECORD = "auto_start_record"
    }

    private val bgColor = Color.parseColor("#1E1E1F")
    private val barColor = Color.parseColor("#19191B")
    private val cardColor = Color.parseColor("#2A2A2C")
    private val cardActiveColor = Color.parseColor("#1D2E3B")
    private val borderColor = Color.parseColor("#3A3A3D")
    private val dividerColor = Color.parseColor("#2C2C2E")
    private val accentBlue = Color.parseColor("#0EA5E9")
    private val recRed = Color.parseColor("#E1364A")
    private val recHalo = Color.parseColor("#38E1364A")
    private val pauseAmber = Color.parseColor("#F59E0B")
    private val textPrimary = Color.parseColor("#F5F5F7")
    private val textMuted = Color.parseColor("#9A9AA3")

    private lateinit var prefs: android.content.SharedPreferences
    private val handler = Handler(Looper.getMainLooper())
    private var pendingMode: String? = null
    private var pendingRegionScreenshot = false
    private var countdownRemaining = 0
    private var countdownRunnable: Runnable? = null

    private var rootFrame: FrameLayout? = null
    private var timerText: TextView? = null
    private var recOuterHalo: FrameLayout? = null
    private var recInnerCircle: FrameLayout? = null
    private var recLabelText: TextView? = null
    private var pausePillView: LinearLayout? = null
    private var pausePillIcon: ImageView? = null
    private var pausePillText: TextView? = null

    private var screenCardLayout: LinearLayout? = null
    private var screenCardTitle: TextView? = null
    private var screenCardSub: TextView? = null
    private var micCardLayout: LinearLayout? = null
    private var micCardIcon: ImageView? = null
    private var micCardSub: TextView? = null
    private var toolsCardLayout: LinearLayout? = null
    private var toolsCardSub: TextView? = null

    private val stateReceiver = object : BroadcastReceiver() {
        override fun onReceive(context: Context?, intent: Intent?) {
            when (intent?.action) {
                ScreenRecordService.ACTION_STATE_CHANGED -> refreshDynamicState()
                ScreenRecordService.ACTION_SCREENSHOT_READY -> checkPendingRegionCrop()
            }
        }
    }

    private val permissionLauncher =
        registerForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) {
            val mode = pendingMode
            pendingMode = null
            if (mode == "record") {
                if (isMicEnabled() && !hasPermission(Manifest.permission.RECORD_AUDIO)) {
                    Toast.makeText(this, "Mic denied — recording without mic", Toast.LENGTH_SHORT).show()
                }
                startCountdownOrProjection(isScreenshot = false)
            } else if (mode == "screenshot") {
                startCountdownOrProjection(isScreenshot = true)
            }
        }

    private val projectionLauncher =
        registerForActivityResult(ActivityResultContracts.StartActivityForResult()) { result ->
            val mode = pendingMode
            pendingMode = null
            if (result.resultCode != RESULT_OK || result.data == null) {
                Toast.makeText(this, "Screen capture cancelled", Toast.LENGTH_SHORT).show()
                refreshDynamicState()
                return@registerForActivityResult
            }
            if (mode == "screenshot") {
                val intent = Intent(this, ScreenRecordService::class.java).apply {
                    action = ScreenRecordService.ACTION_SCREENSHOT
                    putExtra(ScreenRecordService.EXTRA_RESULT_CODE, result.resultCode)
                    putExtra(ScreenRecordService.EXTRA_RESULT_DATA, result.data)
                    putExtra(ScreenRecordService.EXTRA_SELECT_REGION, pendingRegionScreenshot)
                }
                val isRegion = pendingRegionScreenshot
                pendingRegionScreenshot = false
                ContextCompat.startForegroundService(this, intent)
                Toast.makeText(
                    this,
                    if (isRegion) "Capturing screen to select region..." else "Capturing & copying screenshot...",
                    Toast.LENGTH_SHORT
                ).show()
                if (isRegion) moveTaskToBack(true)
            } else {
                val dims = computeRecordDimensions()
                val intent = Intent(this, ScreenRecordService::class.java).apply {
                    action = ScreenRecordService.ACTION_START
                    putExtra(ScreenRecordService.EXTRA_RESULT_CODE, result.resultCode)
                    putExtra(ScreenRecordService.EXTRA_RESULT_DATA, result.data)
                    putExtra(ScreenRecordService.EXTRA_WIDTH, dims.first)
                    putExtra(ScreenRecordService.EXTRA_HEIGHT, dims.second)
                    putExtra(ScreenRecordService.EXTRA_FPS, getFps())
                    putExtra(ScreenRecordService.EXTRA_BITRATE, computeBitrate())
                    putExtra(ScreenRecordService.EXTRA_MIC, isMicEnabled() && hasPermission(Manifest.permission.RECORD_AUDIO))
                    putExtra(ScreenRecordService.EXTRA_REGION_MODE, getRegionMode())
                    putExtra(ScreenRecordService.EXTRA_MANUAL_LEFT, prefs.getFloat("manual_left", 0.08f))
                    putExtra(ScreenRecordService.EXTRA_MANUAL_TOP, prefs.getFloat("manual_top", 0.15f))
                    putExtra(ScreenRecordService.EXTRA_MANUAL_RIGHT, prefs.getFloat("manual_right", 0.92f))
                    putExtra(ScreenRecordService.EXTRA_MANUAL_BOTTOM, prefs.getFloat("manual_bottom", 0.85f))
                }
                ContextCompat.startForegroundService(this, intent)
                moveTaskToBack(true)
            }
        }

    private val overlaySettingsLauncher =
        registerForActivityResult(ActivityResultContracts.StartActivityForResult()) {
            refreshDynamicState()
            if (Settings.canDrawOverlays(this)) {
                FloatingOverlayService.toggleTools(this)
            }
        }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        prefs = getSharedPreferences("sr_master_prefs", MODE_PRIVATE)

        WindowCompat.setDecorFitsSystemWindows(window, false)
        window.statusBarColor = barColor
        window.navigationBarColor = barColor
        WindowInsetsControllerCompat(window, window.decorView).apply {
            isAppearanceLightStatusBars = false
            isAppearanceLightNavigationBars = false
        }

        val frame = FrameLayout(this).apply { setBackgroundColor(bgColor) }
        rootFrame = frame
        setContentView(frame)
        buildSimpleUi()
        handleAutoStartIntent(intent)
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        handleAutoStartIntent(intent)
    }

    private fun handleAutoStartIntent(launchIntent: Intent?) {
        if (launchIntent?.getBooleanExtra(EXTRA_AUTO_START_RECORD, false) == true) {
            launchIntent.removeExtra(EXTRA_AUTO_START_RECORD)
            if (!RecordingState.isRecording && countdownRemaining <= 0) {
                startRecordFlow()
            }
        }
    }

    override fun onResume() {
        super.onResume()
        val filter = IntentFilter().apply {
            addAction(ScreenRecordService.ACTION_STATE_CHANGED)
            addAction(ScreenRecordService.ACTION_SCREENSHOT_READY)
        }
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            registerReceiver(stateReceiver, filter, Context.RECEIVER_NOT_EXPORTED)
        } else {
            registerReceiver(stateReceiver, filter)
        }
        refreshDynamicState()
        checkPendingRegionCrop()
    }

    override fun onPause() {
        try { unregisterReceiver(stateReceiver) } catch (_: IllegalArgumentException) {}
        super.onPause()
    }

    override fun onDestroy() {
        cancelCountdown()
        super.onDestroy()
    }

    override fun onConfigurationChanged(newConfig: Configuration) {
        super.onConfigurationChanged(newConfig)
        buildSimpleUi()
    }

    // ---- Zero-Scroll Simple Layout (matching Windows MiniTool-style bar) ----
    private fun buildSimpleUi() {
        val frame = rootFrame ?: return
        frame.removeAllViews()

        val isLandscape = resources.configuration.orientation == Configuration.ORIENTATION_LANDSCAPE

        val root = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setBackgroundColor(bgColor)
            layoutParams = FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT,
                ViewGroup.LayoutParams.MATCH_PARENT
            )
        }

        ViewCompat.setOnApplyWindowInsetsListener(root) { v, insets ->
            val sys = insets.getInsets(WindowInsetsCompat.Type.systemBars())
            v.setPadding(sys.left, sys.top, sys.right, sys.bottom)
            insets
        }

        // Top Header Bar
        root.addView(buildHeaderBar())
        root.addView(horizontalDivider(dividerColor))

        // Main Zero-Scroll Body
        val body = LinearLayout(this).apply {
            orientation = if (isLandscape) LinearLayout.HORIZONTAL else LinearLayout.VERTICAL
            gravity = Gravity.CENTER
            setPadding(dp(20), dp(16), dp(20), dp(16))
            layoutParams = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT,
                0,
                1f
            )
        }

        if (isLandscape) {
            val row = LinearLayout(this).apply {
                orientation = LinearLayout.HORIZONTAL
                gravity = Gravity.CENTER
                layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
            }
            val cardMargin = dp(6)
            row.addView(buildScreenCard().apply {
                layoutParams = LinearLayout.LayoutParams(0, dp(122), 1f).apply { marginEnd = cardMargin }
            })
            row.addView(buildMicCard().apply {
                layoutParams = LinearLayout.LayoutParams(0, dp(122), 1f).apply { marginStart = cardMargin; marginEnd = cardMargin }
            })
            row.addView(buildToolsCard().apply {
                layoutParams = LinearLayout.LayoutParams(0, dp(122), 1f).apply { marginStart = cardMargin; marginEnd = cardMargin }
            })
            row.addView(buildShotCard().apply {
                layoutParams = LinearLayout.LayoutParams(0, dp(122), 1f).apply { marginStart = cardMargin }
            })
            body.addView(row)
            body.addView(buildRecordCluster(compact = true).apply {
                layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                    marginStart = dp(20)
                }
            })
        } else {
            // Portrait: 2x2 large rounded toggle cards + big REC circle below
            val grid = LinearLayout(this).apply {
                orientation = LinearLayout.VERTICAL
                layoutParams = LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.MATCH_PARENT,
                    ViewGroup.LayoutParams.WRAP_CONTENT
                )
            }

            val row1 = LinearLayout(this).apply {
                orientation = LinearLayout.HORIZONTAL
                layoutParams = LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.MATCH_PARENT,
                    ViewGroup.LayoutParams.WRAP_CONTENT
                ).apply { bottomMargin = dp(12) }
            }
            row1.addView(buildScreenCard().apply {
                layoutParams = LinearLayout.LayoutParams(0, dp(124), 1f).apply { marginEnd = dp(6) }
            })
            row1.addView(buildMicCard().apply {
                layoutParams = LinearLayout.LayoutParams(0, dp(124), 1f).apply { marginStart = dp(6) }
            })

            val row2 = LinearLayout(this).apply {
                orientation = LinearLayout.HORIZONTAL
                layoutParams = LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.MATCH_PARENT,
                    ViewGroup.LayoutParams.WRAP_CONTENT
                )
            }
            row2.addView(buildToolsCard().apply {
                layoutParams = LinearLayout.LayoutParams(0, dp(124), 1f).apply { marginEnd = dp(6) }
            })
            row2.addView(buildShotCard().apply {
                layoutParams = LinearLayout.LayoutParams(0, dp(124), 1f).apply { marginStart = dp(6) }
            })

            grid.addView(row1)
            grid.addView(row2)
            body.addView(grid)

            body.addView(View(this).apply {
                layoutParams = LinearLayout.LayoutParams(1, dp(32))
            })
            body.addView(buildRecordCluster(compact = false))
        }

        root.addView(body)
        root.addView(horizontalDivider(dividerColor))
        root.addView(buildFooterBar())

        frame.addView(root)
        ViewCompat.requestApplyInsets(root)
        refreshDynamicState()
    }

    private fun buildHeaderBar(): LinearLayout = LinearLayout(this).apply {
        orientation = LinearLayout.HORIZONTAL
        gravity = Gravity.CENTER_VERTICAL
        setBackgroundColor(barColor)
        setPadding(dp(16), 0, dp(12), 0)
        layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(56))

        addView(ImageView(this@MainActivity).apply {
            setImageResource(R.drawable.ic_sr_logo_lens)
            layoutParams = LinearLayout.LayoutParams(dp(30), dp(30)).apply { marginEnd = dp(10) }
        })

        addView(TextView(this@MainActivity).apply {
            text = "SR Master"
            textSize = 17f
            typeface = Typeface.DEFAULT_BOLD
            setTextColor(textPrimary)
            maxLines = 1
            isSingleLine = true
            layoutParams = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT,
                ViewGroup.LayoutParams.WRAP_CONTENT
            )
        })
    }

    private fun buildScreenCard(): LinearLayout {
        val card = makeToggleCard(
            iconRes = R.drawable.ic_nav_record,
            title = if (getRegionMode() == "manual") "Select Manual" else "Full Screen",
            subtitle = "${getResolutionLabel()} · ${getFps()} FPS",
            iconTint = textPrimary,
            onClick = { showRegionAndQualityDialog() }
        )
        screenCardLayout = card
        screenCardTitle = card.findViewWithTag("title")
        screenCardSub = card.findViewWithTag("sub")
        return card
    }

    private fun buildMicCard(): LinearLayout {
        val card = makeToggleCard(
            iconRes = R.drawable.ic_mic,
            title = "Microphone",
            subtitle = if (isMicEnabled()) "ON" else "OFF",
            iconTint = if (isMicEnabled()) textPrimary else textMuted,
            onClick = {
                prefs.edit().putBoolean("mic", !isMicEnabled()).apply()
                refreshDynamicState()
            }
        )
        micCardLayout = card
        micCardIcon = card.findViewWithTag("icon")
        micCardSub = card.findViewWithTag("sub")
        return card
    }

    private fun buildToolsCard(): LinearLayout {
        val card = makeToggleCard(
            iconRes = R.drawable.ic_draw,
            title = "Draw Tools",
            subtitle = if (Settings.canDrawOverlays(this)) "Toolbar" else "Enable",
            iconTint = textPrimary,
            onClick = { openDrawTools() }
        )
        toolsCardLayout = card
        toolsCardSub = card.findViewWithTag("sub")
        return card
    }

    private fun buildShotCard(): LinearLayout = makeToggleCard(
        iconRes = R.drawable.ic_camera,
        title = "Screenshot",
        subtitle = "Full / Region",
        iconTint = textPrimary,
        onClick = { showScreenshotModeDialog() }
    )

    private fun makeToggleCard(
        iconRes: Int,
        title: String,
        subtitle: String,
        iconTint: Int,
        onClick: () -> Unit
    ): LinearLayout = LinearLayout(this).apply {
        orientation = LinearLayout.VERTICAL
        gravity = Gravity.CENTER
        setPadding(dp(12), dp(14), dp(12), dp(14))
        background = roundedCardBg(cardColor, borderColor, 16)
        isClickable = true
        isFocusable = true
        setOnClickListener { onClick() }

        addView(ImageView(this@MainActivity).apply {
            tag = "icon"
            setImageResource(iconRes)
            imageTintList = ColorStateList.valueOf(iconTint)
            layoutParams = LinearLayout.LayoutParams(dp(28), dp(28)).apply { bottomMargin = dp(10) }
        })
        addView(TextView(this@MainActivity).apply {
            tag = "title"
            text = title
            textSize = 14f
            typeface = Typeface.DEFAULT_BOLD
            setTextColor(textPrimary)
            maxLines = 1
            gravity = Gravity.CENTER
        })
        addView(TextView(this@MainActivity).apply {
            tag = "sub"
            text = subtitle
            textSize = 11.5f
            setTextColor(textMuted)
            maxLines = 1
            gravity = Gravity.CENTER
            layoutParams = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT,
                ViewGroup.LayoutParams.WRAP_CONTENT
            ).apply { topMargin = dp(3) }
        })
    }

    private fun buildRecordCluster(compact: Boolean): LinearLayout = LinearLayout(this).apply {
        orientation = LinearLayout.VERTICAL
        gravity = Gravity.CENTER_HORIZONTAL

        val timer = TextView(this@MainActivity).apply {
            text = "00:00:00"
            textSize = if (compact) 15f else 20f
            typeface = Typeface.create(Typeface.MONOSPACE, Typeface.BOLD)
            setTextColor(textPrimary)
            visibility = View.GONE
            layoutParams = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT,
                ViewGroup.LayoutParams.WRAP_CONTENT
            ).apply { bottomMargin = dp(10) }
        }
        timerText = timer
        addView(timer)

        val haloSize = if (compact) dp(108) else dp(122)
        val innerSize = if (compact) dp(84) else dp(96)

        val halo = FrameLayout(this@MainActivity).apply {
            background = GradientDrawable().apply {
                shape = GradientDrawable.OVAL
                setColor(recHalo)
            }
            layoutParams = LinearLayout.LayoutParams(haloSize, haloSize)
        }
        recOuterHalo = halo

        val circle = FrameLayout(this@MainActivity).apply {
            background = GradientDrawable().apply {
                shape = GradientDrawable.OVAL
                setColor(recRed)
            }
            layoutParams = FrameLayout.LayoutParams(innerSize, innerSize, Gravity.CENTER)
            isClickable = true
            isFocusable = true
            setOnClickListener { onRecordCircleTapped() }
        }
        recInnerCircle = circle

        val label = TextView(this@MainActivity).apply {
            text = "REC"
            textSize = if (compact) 21f else 24f
            typeface = Typeface.DEFAULT_BOLD
            setTextColor(Color.WHITE)
            letterSpacing = 0.06f
            layoutParams = FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT,
                ViewGroup.LayoutParams.WRAP_CONTENT,
                Gravity.CENTER
            )
        }
        recLabelText = label
        circle.addView(label)
        halo.addView(circle)
        addView(halo)

        val pausePill = LinearLayout(this@MainActivity).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER
            setPadding(dp(16), dp(8), dp(16), dp(8))
            background = roundedCardBg(cardColor, borderColor, 20)
            visibility = View.GONE
            layoutParams = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT,
                ViewGroup.LayoutParams.WRAP_CONTENT
            ).apply { topMargin = dp(14) }
            setOnClickListener {
                val action = if (RecordingState.isPaused) ScreenRecordService.ACTION_RESUME else ScreenRecordService.ACTION_PAUSE
                startService(Intent(this@MainActivity, ScreenRecordService::class.java).apply { this.action = action })
            }
        }
        val pIcon = ImageView(this@MainActivity).apply {
            setImageResource(R.drawable.ic_pause)
            imageTintList = ColorStateList.valueOf(pauseAmber)
            layoutParams = LinearLayout.LayoutParams(dp(16), dp(16)).apply { marginEnd = dp(8) }
        }
        val pText = TextView(this@MainActivity).apply {
            text = "Pause"
            textSize = 13f
            typeface = Typeface.DEFAULT_BOLD
            setTextColor(textPrimary)
        }
        pausePillIcon = pIcon
        pausePillText = pText
        pausePill.addView(pIcon)
        pausePill.addView(pText)
        pausePillView = pausePill
        addView(pausePill)
    }

    private fun buildFooterBar(): LinearLayout = LinearLayout(this).apply {
        orientation = LinearLayout.HORIZONTAL
        gravity = Gravity.CENTER_VERTICAL
        setBackgroundColor(barColor)
        setPadding(dp(8), 0, dp(8), 0)
        layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(58))

        addView(footerItem(R.drawable.ic_list, "Videos") { showLibraryDialog() })
        addView(footerItem(R.drawable.ic_nav_settings, "Settings") { showSettingsDialog() })
    }

    private fun footerItem(iconRes: Int, label: String, onClick: () -> Unit): LinearLayout =
        LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER
            background = rippleRounded(Color.TRANSPARENT, 10)
            layoutParams = LinearLayout.LayoutParams(0, dp(42), 1f)
            setOnClickListener { onClick() }

            addView(ImageView(this@MainActivity).apply {
                setImageResource(iconRes)
                imageTintList = ColorStateList.valueOf(textPrimary)
                layoutParams = LinearLayout.LayoutParams(dp(18), dp(18)).apply { marginEnd = dp(7) }
            })
            addView(TextView(this@MainActivity).apply {
                text = label
                textSize = 13f
                typeface = Typeface.DEFAULT_BOLD
                setTextColor(textPrimary)
                maxLines = 1
            })
        }

    // ---- Dynamic State Refresh ----
    private fun refreshDynamicState() {
        val recording = RecordingState.isRecording
        val paused = RecordingState.isPaused
        val micOn = isMicEnabled()
        val overlayGranted = Settings.canDrawOverlays(this)

        val isManual = getRegionMode() == "manual"
        screenCardTitle?.text = if (isManual) "Select Manual" else "Full Screen"
        screenCardSub?.text = "${getResolutionLabel()} · ${getFps()} FPS"
        screenCardLayout?.background = roundedCardBg(
            cardActiveColor,
            Color.parseColor("#2563EB"),
            16
        )

        micCardSub?.text = if (micOn) "ON" else "OFF"
        micCardSub?.setTextColor(if (micOn) accentBlue else textMuted)
        micCardIcon?.imageTintList = ColorStateList.valueOf(if (micOn) textPrimary else textMuted)
        micCardLayout?.background = roundedCardBg(
            if (micOn) cardActiveColor else cardColor,
            if (micOn) accentBlue else borderColor,
            16
        )

        toolsCardSub?.text = if (overlayGranted) "Toolbar" else "Enable"
        toolsCardSub?.setTextColor(if (overlayGranted) textMuted else pauseAmber)
        toolsCardLayout?.background = roundedCardBg(cardColor, borderColor, 16)

        if (countdownRemaining > 0) {
            recLabelText?.text = countdownRemaining.toString()
            recInnerCircle?.background = GradientDrawable().apply {
                shape = GradientDrawable.OVAL
                setColor(accentBlue)
            }
            recOuterHalo?.background = GradientDrawable().apply {
                shape = GradientDrawable.OVAL
                setColor(Color.parseColor("#380EA5E9"))
            }
            timerText?.visibility = View.GONE
            pausePillView?.visibility = View.GONE
            return
        }

        if (recording) {
            val formatted = formatDuration(RecordingState.elapsedSeconds)
            timerText?.visibility = View.VISIBLE
            timerText?.text = formatted
            pausePillView?.visibility = View.VISIBLE
            pausePillIcon?.setImageResource(if (paused) R.drawable.ic_play else R.drawable.ic_pause)
            pausePillText?.text = if (paused) "Resume" else "Pause"

            recLabelText?.text = "STOP"
            recInnerCircle?.background = GradientDrawable().apply {
                shape = GradientDrawable.OVAL
                setColor(if (paused) pauseAmber else recRed)
            }
            recOuterHalo?.background = GradientDrawable().apply {
                shape = GradientDrawable.OVAL
                setColor(if (paused) Color.parseColor("#38F59E0B") else recHalo)
            }
        } else {
            timerText?.visibility = View.GONE
            pausePillView?.visibility = View.GONE
            recLabelText?.text = "REC"
            recInnerCircle?.background = GradientDrawable().apply {
                shape = GradientDrawable.OVAL
                setColor(recRed)
            }
            recOuterHalo?.background = GradientDrawable().apply {
                shape = GradientDrawable.OVAL
                setColor(recHalo)
            }
        }
    }

    // ---- Capture Actions ----
    private fun onRecordCircleTapped() {
        if (countdownRemaining > 0) {
            cancelCountdown()
            refreshDynamicState()
            return
        }
        if (RecordingState.isRecording) {
            startService(Intent(this, ScreenRecordService::class.java).apply {
                action = ScreenRecordService.ACTION_STOP
            })
            return
        }
        startRecordFlow()
    }

    private fun startRecordFlow() {
        val needed = mutableListOf<String>()
        if (isMicEnabled() && !hasPermission(Manifest.permission.RECORD_AUDIO)) {
            needed.add(Manifest.permission.RECORD_AUDIO)
        }
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU &&
            !hasPermission(Manifest.permission.POST_NOTIFICATIONS)
        ) {
            needed.add(Manifest.permission.POST_NOTIFICATIONS)
        }
        if (needed.isNotEmpty()) {
            pendingMode = "record"
            permissionLauncher.launch(needed.toTypedArray())
            return
        }
        startCountdownOrProjection(isScreenshot = false)
    }

    private fun showScreenshotModeDialog() {
        val options = arrayOf(
            "Full Screen",
            "Select Region"
        )
        AlertDialog.Builder(this)
            .setTitle("Screenshot Mode")
            .setItems(options) { _, which ->
                startScreenshotFlow(selectRegion = which == 1)
            }
            .setNegativeButton("Cancel", null)
            .show()
    }

    private fun startScreenshotFlow(selectRegion: Boolean = false) {
        pendingRegionScreenshot = selectRegion
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU &&
            !hasPermission(Manifest.permission.POST_NOTIFICATIONS)
        ) {
            pendingMode = "screenshot"
            permissionLauncher.launch(arrayOf(Manifest.permission.POST_NOTIFICATIONS))
            return
        }
        startCountdownOrProjection(isScreenshot = true)
    }

    private fun checkPendingRegionCrop() {
        val path = RecordingState.pendingCropPath ?: return
        RecordingState.pendingCropPath = null
        val file = File(path)
        if (!file.exists()) return
        val fullBmp = try {
            BitmapFactory.decodeFile(path)
        } catch (_: Exception) {
            null
        }
        if (fullBmp == null) {
            file.delete()
            Toast.makeText(this, "Could not load captured screenshot", Toast.LENGTH_SHORT).show()
            return
        }
        showRegionCropDialog(fullBmp, file)
    }

    private fun showRegionCropDialog(fullBmp: Bitmap, tempFile: File) {
        val dialog = Dialog(this, android.R.style.Theme_Black_NoTitleBar_Fullscreen)
        val cropView = RegionCropView(this, fullBmp)
        val container = FrameLayout(this).apply {
            setBackgroundColor(Color.parseColor("#0A0D14"))
            addView(
                cropView,
                FrameLayout.LayoutParams(
                    ViewGroup.LayoutParams.MATCH_PARENT,
                    ViewGroup.LayoutParams.MATCH_PARENT
                )
            )
        }

        val topBar = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            setBackgroundColor(Color.parseColor("#CC14171F"))
            setPadding(dp(12), dp(14), dp(12), dp(10))
        }
        topBar.addView(TextView(this).apply {
            text = "Drag to select region"
            setTextColor(Color.WHITE)
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 13f)
            typeface = Typeface.DEFAULT_BOLD
            layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
        })

        fun makeActionBtn(label: String, bgHex: String, onClick: () -> Unit): TextView = TextView(this).apply {
            text = label
            setTextColor(Color.WHITE)
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 12f)
            typeface = Typeface.DEFAULT_BOLD
            setPadding(dp(12), dp(7), dp(12), dp(7))
            background = GradientDrawable().apply {
                shape = GradientDrawable.RECTANGLE
                cornerRadius = dp(8).toFloat()
                setColor(Color.parseColor(bgHex))
            }
            layoutParams = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT,
                ViewGroup.LayoutParams.WRAP_CONTENT
            ).apply { leftMargin = dp(8) }
            setOnClickListener { onClick() }
        }

        fun finishAndCleanup() {
            tempFile.delete()
            if (!fullBmp.isRecycled) fullBmp.recycle()
            dialog.dismiss()
            if (RecordingState.restoreBubbleAfterCrop) {
                RecordingState.restoreBubbleAfterCrop = false
                FloatingOverlayService.restoreBubbleAfterDelay(this, 1000L)
            }
        }

        fun saveAndCopy(bitmapToSave: Bitmap) {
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
                    bitmapToSave.compress(Bitmap.CompressFormat.PNG, 100, out)
                }
                val copied = try {
                    val clipboard = getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
                    clipboard.setPrimaryClip(ClipData.newUri(contentResolver, "SR Master Screenshot", uri))
                    true
                } catch (_: Exception) {
                    false
                }
                RecordingState.lastSavedName = fileName
                RecordingState.statusMessage = if (copied) "Copied & saved $fileName" else "Saved $fileName"
                Toast.makeText(
                    this,
                    if (copied) "Region screenshot copied to clipboard" else "Region screenshot saved",
                    Toast.LENGTH_SHORT
                ).show()
            }
        }

        topBar.addView(makeActionBtn("Full", "#2C3340") {
            saveAndCopy(fullBmp)
            finishAndCleanup()
        })
        topBar.addView(makeActionBtn("Copy", "#2563EB") {
            val rect = cropView.getSelectedBitmapRect()
            if (rect == null) {
                Toast.makeText(this, "Drag across the image to select a region", Toast.LENGTH_SHORT).show()
                return@makeActionBtn
            }
            val cropped = Bitmap.createBitmap(fullBmp, rect.left, rect.top, rect.width(), rect.height())
            saveAndCopy(cropped)
            if (cropped !== fullBmp && !cropped.isRecycled) cropped.recycle()
            finishAndCleanup()
        })
        topBar.addView(makeActionBtn("Cancel", "#3B2428") {
            finishAndCleanup()
        })

        container.addView(
            topBar,
            FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT,
                ViewGroup.LayoutParams.WRAP_CONTENT,
                Gravity.TOP
            )
        )

        dialog.setContentView(container)
        dialog.setOnCancelListener {
            tempFile.delete()
            if (!fullBmp.isRecycled) fullBmp.recycle()
            if (RecordingState.restoreBubbleAfterCrop) {
                RecordingState.restoreBubbleAfterCrop = false
                FloatingOverlayService.restoreBubbleAfterDelay(this, 1000L)
            }
        }
        dialog.show()
    }

    private class RegionCropView(context: Context, private val bitmap: Bitmap) : View(context) {
        private val dimPaint = Paint().apply { color = Color.parseColor("#99080A10") }
        private val borderPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            color = Color.parseColor("#2563EB")
            style = Paint.Style.STROKE
            strokeWidth = 5f
        }
        private val badgeBgPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.parseColor("#E61C1C1E") }
        private val badgeTextPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            color = Color.parseColor("#38BDF8")
            textSize = 32f
            typeface = Typeface.MONOSPACE
        }

        private val imageRect = RectF()
        private var startX = 0f
        private var startY = 0f
        private var curX = 0f
        private var curY = 0f
        private var hasSelection = false

        override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
            super.onSizeChanged(w, h, oldw, oldh)
            val availW = w.toFloat().coerceAtLeast(1f)
            val availH = h.toFloat().coerceAtLeast(1f)
            val scale = min(availW / bitmap.width.toFloat(), availH / bitmap.height.toFloat())
            val drawW = bitmap.width * scale
            val drawH = bitmap.height * scale
            val left = (availW - drawW) / 2f
            val top = (availH - drawH) / 2f
            imageRect.set(left, top, left + drawW, top + drawH)
        }

        override fun onDraw(canvas: Canvas) {
            super.onDraw(canvas)
            canvas.drawBitmap(bitmap, null, imageRect, null)
            if (!hasSelection) {
                canvas.drawRect(imageRect, dimPaint)
                return
            }
            val sel = currentSelRect()
            // Dim outside selection using 4 surrounding strips
            canvas.drawRect(imageRect.left, imageRect.top, imageRect.right, sel.top, dimPaint)
            canvas.drawRect(imageRect.left, sel.bottom, imageRect.right, imageRect.bottom, dimPaint)
            canvas.drawRect(imageRect.left, sel.top, sel.left, sel.bottom, dimPaint)
            canvas.drawRect(sel.right, sel.top, imageRect.right, sel.bottom, dimPaint)
            canvas.drawRect(sel, borderPaint)

            getSelectedBitmapRect()?.let { px ->
                val label = "${px.width()} × ${px.height()}"
                val tw = badgeTextPaint.measureText(label)
                val bx = sel.left
                val by = max(imageRect.top + 8f, sel.top - 52f)
                canvas.drawRoundRect(bx, by, bx + tw + 24f, by + 42f, 8f, 8f, badgeBgPaint)
                canvas.drawText(label, bx + 12f, by + 31f, badgeTextPaint)
            }
        }

        private fun currentSelRect(): RectF {
            val l = min(startX, curX).coerceIn(imageRect.left, imageRect.right)
            val r = max(startX, curX).coerceIn(imageRect.left, imageRect.right)
            val t = min(startY, curY).coerceIn(imageRect.top, imageRect.bottom)
            val b = max(startY, curY).coerceIn(imageRect.top, imageRect.bottom)
            return RectF(l, t, r, b)
        }

        fun getSelectedBitmapRect(): android.graphics.Rect? {
            if (!hasSelection || imageRect.width() <= 1f || imageRect.height() <= 1f) return null
            val sel = currentSelRect()
            if (sel.width() < 12f || sel.height() < 12f) return null
            val sx = bitmap.width.toFloat() / imageRect.width()
            val sy = bitmap.height.toFloat() / imageRect.height()
            val left = ((sel.left - imageRect.left) * sx).roundToInt().coerceIn(0, bitmap.width - 2)
            val top = ((sel.top - imageRect.top) * sy).roundToInt().coerceIn(0, bitmap.height - 2)
            val right = ((sel.right - imageRect.left) * sx).roundToInt().coerceIn(left + 2, bitmap.width)
            val bottom = ((sel.bottom - imageRect.top) * sy).roundToInt().coerceIn(top + 2, bitmap.height)
            return android.graphics.Rect(left, top, right, bottom)
        }

        override fun onTouchEvent(event: MotionEvent): Boolean {
            when (event.actionMasked) {
                MotionEvent.ACTION_DOWN -> {
                    startX = event.x.coerceIn(imageRect.left, imageRect.right)
                    startY = event.y.coerceIn(imageRect.top, imageRect.bottom)
                    curX = startX
                    curY = startY
                    hasSelection = true
                    invalidate()
                    return true
                }
                MotionEvent.ACTION_MOVE -> {
                    curX = event.x.coerceIn(imageRect.left, imageRect.right)
                    curY = event.y.coerceIn(imageRect.top, imageRect.bottom)
                    invalidate()
                    return true
                }
                MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                    if (abs(curX - startX) < 12f || abs(curY - startY) < 12f) {
                        hasSelection = false
                    }
                    invalidate()
                    return true
                }
            }
            return super.onTouchEvent(event)
        }
    }

    private fun startCountdownOrProjection(isScreenshot: Boolean) {
        val delaySec = if (isScreenshot) 0 else getCountdown()
        if (delaySec <= 0) {
            requestScreenCapture(isScreenshot)
            return
        }
        cancelCountdown()
        countdownRemaining = delaySec
        refreshDynamicState()
        val runnable = object : Runnable {
            override fun run() {
                countdownRemaining--
                if (countdownRemaining <= 0) {
                    countdownRemaining = 0
                    refreshDynamicState()
                    requestScreenCapture(isScreenshot)
                } else {
                    refreshDynamicState()
                    handler.postDelayed(this, 1000L)
                }
            }
        }
        countdownRunnable = runnable
        handler.postDelayed(runnable, 1000L)
    }

    private fun cancelCountdown() {
        countdownRunnable?.let { handler.removeCallbacks(it) }
        countdownRunnable = null
        countdownRemaining = 0
    }

    private fun requestScreenCapture(isScreenshot: Boolean) {
        pendingMode = if (isScreenshot) "screenshot" else "record"
        val mgr = getSystemService(MEDIA_PROJECTION_SERVICE) as MediaProjectionManager
        projectionLauncher.launch(mgr.createScreenCaptureIntent())
    }

    private fun openDrawTools() {
        if (Settings.canDrawOverlays(this)) {
            FloatingOverlayService.toggleTools(this)
        } else {
            val intent = Intent(
                Settings.ACTION_MANAGE_OVERLAY_PERMISSION,
                Uri.parse("package:$packageName")
            )
            Toast.makeText(this, "Allow 'Display over other apps' for Draw Tools", Toast.LENGTH_LONG).show()
            overlaySettingsLauncher.launch(intent)
        }
    }

    // ---- Compact Dark Dialogs ----
    private fun showRegionAndQualityDialog() {
        val options = arrayOf(
            "Full Screen",
            "Select Manual",
            "Quality"
        )
        showDarkChoiceDialog("Recording Region", options) { idx ->
            when (idx) {
                0 -> {
                    prefs.edit().putString("region_mode", "fullscreen").apply()
                    refreshDynamicState()
                }
                1 -> showManualRegionPickerDialog()
                else -> showQuickQualityDialog()
            }
        }
    }

    private fun showManualRegionPickerDialog() {
        val dialog = Dialog(this, android.R.style.Theme_Translucent_NoTitleBar_Fullscreen)
        val initLeft = prefs.getFloat("manual_left", 0.08f).coerceIn(0f, 0.9f)
        val initTop = prefs.getFloat("manual_top", 0.15f).coerceIn(0f, 0.9f)
        val initRight = prefs.getFloat("manual_right", 0.92f).coerceIn((initLeft + 0.1f).coerceAtMost(1f), 1f)
        val initBottom = prefs.getFloat("manual_bottom", 0.85f).coerceIn((initTop + 0.1f).coerceAtMost(1f), 1f)

        val pickerView = ManualRegionPickerView(this, initLeft, initTop, initRight, initBottom)
        val container = FrameLayout(this).apply {
            setBackgroundColor(Color.TRANSPARENT)
            addView(
                pickerView,
                FrameLayout.LayoutParams(
                    ViewGroup.LayoutParams.MATCH_PARENT,
                    ViewGroup.LayoutParams.MATCH_PARENT
                )
            )
        }

        val topBar = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            setBackgroundColor(Color.parseColor("#DD14171F"))
            setPadding(dp(12), dp(36), dp(12), dp(12))
        }
        topBar.addView(TextView(this).apply {
            text = "Drag recording area"
            setTextColor(Color.WHITE)
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 13f)
            typeface = Typeface.DEFAULT_BOLD
            layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
        })

        fun actionBtn(label: String, bgHex: String, onClick: () -> Unit): TextView = TextView(this).apply {
            text = label
            setTextColor(Color.WHITE)
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 12f)
            typeface = Typeface.DEFAULT_BOLD
            setPadding(dp(12), dp(7), dp(12), dp(7))
            background = GradientDrawable().apply {
                shape = GradientDrawable.RECTANGLE
                cornerRadius = dp(8).toFloat()
                setColor(Color.parseColor(bgHex))
            }
            layoutParams = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT,
                ViewGroup.LayoutParams.WRAP_CONTENT
            ).apply { leftMargin = dp(8) }
            setOnClickListener { onClick() }
        }

        topBar.addView(actionBtn("Save", "#2563EB") {
            val norm = pickerView.getNormalizedRect()
            prefs.edit()
                .putString("region_mode", "manual")
                .putFloat("manual_left", norm.left)
                .putFloat("manual_top", norm.top)
                .putFloat("manual_right", norm.right)
                .putFloat("manual_bottom", norm.bottom)
                .apply()
            refreshDynamicState()
            dialog.dismiss()
            val dm = resources.displayMetrics
            val pw = ((norm.right - norm.left) * dm.widthPixels).roundToInt()
            val ph = ((norm.bottom - norm.top) * dm.heightPixels).roundToInt()
            Toast.makeText(this, "Manual region set: ${pw} × ${ph}", Toast.LENGTH_SHORT).show()
        })
        topBar.addView(actionBtn("Cancel", "#3B2428") {
            dialog.dismiss()
        })

        container.addView(
            topBar,
            FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT,
                ViewGroup.LayoutParams.WRAP_CONTENT,
                Gravity.TOP
            )
        )

        dialog.setContentView(container)
        dialog.show()
    }

    private class ManualRegionPickerView(
        context: Context,
        initLeft: Float,
        initTop: Float,
        initRight: Float,
        initBottom: Float
    ) : View(context) {
        private val dimPaint = Paint().apply { color = Color.parseColor("#8806080E") }
        private val clearFillPaint = Paint().apply { color = Color.parseColor("#180EA5E9") }
        private val borderPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            color = Color.parseColor("#0EA5E9")
            style = Paint.Style.STROKE
            strokeWidth = 6f
        }
        private val handlePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            color = Color.parseColor("#38BDF8")
            style = Paint.Style.FILL
        }
        private val badgeBgPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.parseColor("#E61C1C1E") }
        private val badgeTextPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            color = Color.parseColor("#38BDF8")
            textSize = 32f
            typeface = Typeface.MONOSPACE
        }

        private var normLeft = initLeft
        private var normTop = initTop
        private var normRight = initRight
        private var normBottom = initBottom
        private var dragStartX = 0f
        private var dragStartY = 0f

        fun getNormalizedRect(): RectF = RectF(
            normLeft.coerceIn(0f, 0.9f),
            normTop.coerceIn(0f, 0.9f),
            normRight.coerceIn((normLeft + 0.1f).coerceAtMost(1f), 1f),
            normBottom.coerceIn((normTop + 0.1f).coerceAtMost(1f), 1f)
        )

        override fun onDraw(canvas: Canvas) {
            super.onDraw(canvas)
            val w = width.toFloat().coerceAtLeast(1f)
            val h = height.toFloat().coerceAtLeast(1f)
            val l = normLeft * w
            val t = normTop * h
            val r = normRight * w
            val b = normBottom * h

            canvas.drawRect(0f, 0f, w, t, dimPaint)
            canvas.drawRect(0f, b, w, h, dimPaint)
            canvas.drawRect(0f, t, l, b, dimPaint)
            canvas.drawRect(r, t, w, b, dimPaint)

            canvas.drawRect(l, t, r, b, clearFillPaint)
            canvas.drawRect(l, t, r, b, borderPaint)

            val hr = 11f
            canvas.drawCircle(l, t, hr, handlePaint)
            canvas.drawCircle(r, t, hr, handlePaint)
            canvas.drawCircle(l, b, hr, handlePaint)
            canvas.drawCircle(r, b, hr, handlePaint)

            val dm = resources.displayMetrics
            val pw = ((normRight - normLeft) * dm.widthPixels).roundToInt()
            val ph = ((normBottom - normTop) * dm.heightPixels).roundToInt()
            val label = "${pw} × ${ph}"
            val tw = badgeTextPaint.measureText(label)
            val bx = l.coerceIn(12f, (w - tw - 36f).coerceAtLeast(12f))
            val by = if (t > 140f) t - 56f else (b + 14f).coerceAtMost(h - 56f)
            canvas.drawRoundRect(bx, by, bx + tw + 24f, by + 42f, 8f, 8f, badgeBgPaint)
            canvas.drawText(label, bx + 12f, by + 31f, badgeTextPaint)
        }

        override fun onTouchEvent(event: MotionEvent): Boolean {
            val w = width.toFloat().coerceAtLeast(1f)
            val h = height.toFloat().coerceAtLeast(1f)
            when (event.actionMasked) {
                MotionEvent.ACTION_DOWN -> {
                    dragStartX = event.x.coerceIn(0f, w)
                    dragStartY = event.y.coerceIn(0f, h)
                    return true
                }
                MotionEvent.ACTION_MOVE -> {
                    val cx = event.x.coerceIn(0f, w)
                    val cy = event.y.coerceIn(0f, h)
                    if (abs(cx - dragStartX) > 24f && abs(cy - dragStartY) > 24f) {
                        val nl = min(dragStartX, cx) / w
                        val nr = max(dragStartX, cx) / w
                        val nt = min(dragStartY, cy) / h
                        val nb = max(dragStartY, cy) / h
                        if (nr - nl >= 0.1f && nb - nt >= 0.1f) {
                            normLeft = nl.coerceIn(0f, 0.9f)
                            normTop = nt.coerceIn(0f, 0.9f)
                            normRight = nr.coerceIn((normLeft + 0.1f).coerceAtMost(1f), 1f)
                            normBottom = nb.coerceIn((normTop + 0.1f).coerceAtMost(1f), 1f)
                            invalidate()
                        }
                    }
                    return true
                }
                MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                    invalidate()
                    return true
                }
            }
            return super.onTouchEvent(event)
        }
    }

    private fun showQuickQualityDialog() {
        val options = arrayOf(
            "720p HD · 30 FPS (Smallest)",
            "1080p Full HD · 30 FPS (Recommended)",
            "1440p QHD · 30 FPS",
            "1080p Full HD · 60 FPS"
        )
        val presets = listOf(
            "720p" to 30,
            "1080p" to 30,
            "1440p" to 30,
            "1080p" to 60
        )
        showDarkChoiceDialog("Quality", options) { idx ->
            val (res, fps) = presets[idx]
            prefs.edit().putString("resolution", res).putInt("fps", fps).apply()
            refreshDynamicState()
        }
    }

    private fun showSettingsDialog() {
        var dlg: AlertDialog? = null
        val container = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(20), dp(16), dp(20), dp(16))
            background = roundedCardBg(barColor, borderColor, 16)
        }

        container.addView(dialogTitle("Settings"))

        val regionOptions = listOf("Full Screen", "Select Manual")
        val activeRegionLabel = if (getRegionMode() == "manual") "Select Manual" else "Full Screen"
        container.addView(settingLabel("Recording Region"))
        container.addView(buildChipRow(regionOptions, activeRegionLabel) { picked ->
            if (picked == "Select Manual") {
                dlg?.dismiss()
                showManualRegionPickerDialog()
            } else {
                prefs.edit().putString("region_mode", "fullscreen").apply()
                refreshDynamicState()
            }
        })

        val resOptions = listOf("720p", "1080p", "1440p", "4K")
        container.addView(settingLabel("Resolution"))
        container.addView(buildChipRow(resOptions, getResolutionLabel()) { picked ->
            prefs.edit().putString("resolution", picked).apply()
            refreshDynamicState()
        })

        val fpsOptions = listOf("24", "30", "60")
        container.addView(settingLabel("Frame Rate (FPS)"))
        container.addView(buildChipRow(fpsOptions, getFps().toString()) { picked ->
            prefs.edit().putInt("fps", picked.toInt()).apply()
            refreshDynamicState()
        })

        val qualityOptions = listOf("Small", "HD Eco", "Ultra")
        container.addView(settingLabel("HD Video Quality / Size"))
        container.addView(buildChipRow(qualityOptions, getQualityLabel()) { picked ->
            prefs.edit().putString("quality", picked).apply()
        })

        val cdOptions = listOf("0s", "3s", "5s", "10s")
        container.addView(settingLabel("Countdown"))
        container.addView(buildChipRow(cdOptions, "${getCountdown()}s") { picked ->
            prefs.edit().putInt("countdown", picked.removeSuffix("s").toInt()).apply()
        })

        val overlayRow = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            setPadding(dp(12), dp(10), dp(12), dp(10))
            background = roundedCardBg(cardColor, borderColor, 12)
            layoutParams = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT,
                ViewGroup.LayoutParams.WRAP_CONTENT
            ).apply { topMargin = dp(14) }
            setOnClickListener {
                dlg?.dismiss()
                openDrawTools()
            }
        }
        val granted = Settings.canDrawOverlays(this)
        overlayRow.addView(TextView(this).apply {
            text = "Floating Draw Tools"
            textSize = 13f
            typeface = Typeface.DEFAULT_BOLD
            setTextColor(textPrimary)
            layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
        })
        overlayRow.addView(TextView(this).apply {
            text = if (granted) "Allowed" else "Grant"
            textSize = 12f
            typeface = Typeface.DEFAULT_BOLD
            setTextColor(if (granted) accentBlue else pauseAmber)
        })
        container.addView(overlayRow)

        container.addView(dialogDoneButton { dlg?.dismiss() })

        dlg = AlertDialog.Builder(this)
            .setView(container)
            .create()
        dlg.window?.setBackgroundDrawableResource(android.R.color.transparent)
        dlg.show()
    }

    private fun showLibraryDialog() {
        var showingVideos = true
        var dlg: AlertDialog? = null

        val root = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(18), dp(16), dp(18), dp(14))
            background = roundedCardBg(barColor, borderColor, 16)
        }

        root.addView(dialogTitle("Library"))

        val tabs = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            layoutParams = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT,
                ViewGroup.LayoutParams.WRAP_CONTENT
            ).apply { topMargin = dp(4); bottomMargin = dp(10) }
        }
        val vidTab = TextView(this).apply {
            text = "Videos"
            textSize = 12.5f
            typeface = Typeface.DEFAULT_BOLD
            gravity = Gravity.CENTER
            setPadding(0, dp(8), 0, dp(8))
            layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply { marginEnd = dp(4) }
        }
        val shotTab = TextView(this).apply {
            text = "Shots"
            textSize = 12.5f
            typeface = Typeface.DEFAULT_BOLD
            gravity = Gravity.CENTER
            setPadding(0, dp(8), 0, dp(8))
            layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply { marginStart = dp(4) }
        }
        tabs.addView(vidTab)
        tabs.addView(shotTab)
        root.addView(tabs)

        val listContainer = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        val scroll = ScrollView(this).apply {
            layoutParams = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT,
                dp(300)
            )
            addView(listContainer)
        }
        root.addView(scroll)

        fun renderList() {
            vidTab.background = roundedCardBg(if (showingVideos) accentBlue else cardColor, if (showingVideos) accentBlue else borderColor, 10)
            vidTab.setTextColor(if (showingVideos) Color.WHITE else textMuted)
            shotTab.background = roundedCardBg(if (!showingVideos) accentBlue else cardColor, if (!showingVideos) accentBlue else borderColor, 10)
            shotTab.setTextColor(if (!showingVideos) Color.WHITE else textMuted)

            listContainer.removeAllViews()
            val items = if (showingVideos) queryVideos() else queryScreenshots()
            if (items.isEmpty()) {
                listContainer.addView(TextView(this).apply {
                    text = if (showingVideos) "No recordings yet" else "No screenshots yet"
                    textSize = 13f
                    setTextColor(textMuted)
                    gravity = Gravity.CENTER
                    setPadding(0, dp(48), 0, dp(48))
                })
                return
            }

            items.forEach { entry ->
                val row = LinearLayout(this).apply {
                    orientation = LinearLayout.HORIZONTAL
                    gravity = Gravity.CENTER_VERTICAL
                    setPadding(dp(12), dp(10), dp(8), dp(10))
                    background = roundedCardBg(cardColor, borderColor, 12)
                    layoutParams = LinearLayout.LayoutParams(
                        ViewGroup.LayoutParams.MATCH_PARENT,
                        ViewGroup.LayoutParams.WRAP_CONTENT
                    ).apply { bottomMargin = dp(8) }
                    setOnClickListener { openMedia(entry) }
                }

                val info = LinearLayout(this).apply {
                    orientation = LinearLayout.VERTICAL
                    layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
                }
                info.addView(TextView(this).apply {
                    text = entry.name
                    textSize = 12.5f
                    typeface = Typeface.DEFAULT_BOLD
                    setTextColor(textPrimary)
                    maxLines = 1
                    ellipsize = TextUtils.TruncateAt.MIDDLE
                })
                val meta = if (entry.isVideo) {
                    "${formatDuration(entry.durationMs / 1000L)} · ${Formatter.formatShortFileSize(this, entry.sizeBytes)}"
                } else {
                    Formatter.formatShortFileSize(this, entry.sizeBytes)
                }
                info.addView(TextView(this).apply {
                    text = meta
                    textSize = 11f
                    setTextColor(textMuted)
                })
                row.addView(info)

                row.addView(smallIconBtn(R.drawable.ic_share, accentBlue) { shareMedia(entry) })
                row.addView(smallIconBtn(R.drawable.ic_delete, recRed) {
                    confirmDelete(entry) { renderList() }
                })

                listContainer.addView(row)
            }
        }

        vidTab.setOnClickListener {
            showingVideos = true
            renderList()
        }
        shotTab.setOnClickListener {
            showingVideos = false
            renderList()
        }
        renderList()

        root.addView(dialogDoneButton { dlg?.dismiss() })

        dlg = AlertDialog.Builder(this)
            .setView(root)
            .create()
        dlg.window?.setBackgroundDrawableResource(android.R.color.transparent)
        dlg.show()
    }

    private fun showDarkChoiceDialog(title: String, items: Array<String>, onPick: (Int) -> Unit) {
        var dlg: AlertDialog? = null
        val root = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(18), dp(16), dp(18), dp(14))
            background = roundedCardBg(barColor, borderColor, 16)
        }
        root.addView(dialogTitle(title))

        items.forEachIndexed { idx, label ->
            root.addView(TextView(this).apply {
                text = label
                textSize = 14f
                typeface = Typeface.DEFAULT_BOLD
                setTextColor(textPrimary)
                setPadding(dp(14), dp(12), dp(14), dp(12))
                background = roundedCardBg(cardColor, borderColor, 12)
                layoutParams = LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.MATCH_PARENT,
                    ViewGroup.LayoutParams.WRAP_CONTENT
                ).apply { bottomMargin = dp(8) }
                setOnClickListener {
                    dlg?.dismiss()
                    onPick(idx)
                }
            })
        }

        dlg = AlertDialog.Builder(this).setView(root).create()
        dlg.window?.setBackgroundDrawableResource(android.R.color.transparent)
        dlg.show()
    }

    private fun buildChipRow(options: List<String>, selected: String, onSelect: (String) -> Unit): LinearLayout {
        var current = selected
        val chips = mutableMapOf<String, TextView>()
        val row = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            layoutParams = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT,
                ViewGroup.LayoutParams.WRAP_CONTENT
            ).apply { bottomMargin = dp(10) }
        }
        fun refresh() {
            chips.forEach { (k, tv) ->
                val active = k == current
                tv.background = roundedCardBg(
                    if (active) accentBlue else cardColor,
                    if (active) accentBlue else borderColor,
                    10
                )
                tv.setTextColor(if (active) Color.WHITE else textMuted)
            }
        }
        options.forEachIndexed { i, opt ->
            val tv = TextView(this).apply {
                text = opt
                textSize = 12.5f
                typeface = Typeface.DEFAULT_BOLD
                gravity = Gravity.CENTER
                setPadding(0, dp(9), 0, dp(9))
                layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply {
                    if (i > 0) marginStart = dp(6)
                }
                setOnClickListener {
                    current = opt
                    refresh()
                    onSelect(opt)
                }
            }
            chips[opt] = tv
            row.addView(tv)
        }
        refresh()
        return row
    }

    private fun dialogTitle(text: String): TextView = TextView(this).apply {
        this.text = text
        textSize = 17f
        typeface = Typeface.DEFAULT_BOLD
        setTextColor(textPrimary)
        layoutParams = LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT,
            ViewGroup.LayoutParams.WRAP_CONTENT
        ).apply { bottomMargin = dp(12) }
    }

    private fun settingLabel(text: String): TextView = TextView(this).apply {
        this.text = text
        textSize = 11.5f
        setTextColor(textMuted)
        layoutParams = LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT,
            ViewGroup.LayoutParams.WRAP_CONTENT
        ).apply { bottomMargin = dp(6) }
    }

    private fun dialogDoneButton(onClick: () -> Unit): TextView = TextView(this).apply {
        text = "Done"
        textSize = 13.5f
        typeface = Typeface.DEFAULT_BOLD
        gravity = Gravity.CENTER
        setTextColor(Color.WHITE)
        setPadding(0, dp(10), 0, dp(10))
        background = roundedCardBg(cardColor, borderColor, 12)
        layoutParams = LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT,
            ViewGroup.LayoutParams.WRAP_CONTENT
        ).apply { topMargin = dp(12) }
        setOnClickListener { onClick() }
    }

    private fun smallIconBtn(iconRes: Int, tint: Int, onClick: () -> Unit): FrameLayout =
        FrameLayout(this).apply {
            layoutParams = LinearLayout.LayoutParams(dp(34), dp(34)).apply { marginStart = dp(4) }
            setOnClickListener { onClick() }
            addView(ImageView(this@MainActivity).apply {
                setImageResource(iconRes)
                imageTintList = ColorStateList.valueOf(tint)
                layoutParams = FrameLayout.LayoutParams(dp(18), dp(18), Gravity.CENTER)
            })
        }

    // ---- MediaStore Helpers ----
    private fun queryVideos(): List<MediaEntry> {
        val result = mutableListOf<MediaEntry>()
        val projection = arrayOf(
            MediaStore.Video.Media._ID,
            MediaStore.Video.Media.DISPLAY_NAME,
            MediaStore.Video.Media.SIZE,
            MediaStore.Video.Media.DURATION
        )
        val selection = "${MediaStore.Video.Media.DISPLAY_NAME} LIKE ?"
        val selectionArgs = arrayOf("SR_Master_%")
        val sort = "${MediaStore.Video.Media.DATE_ADDED} DESC"
        try {
            contentResolver.query(
                MediaStore.Video.Media.EXTERNAL_CONTENT_URI,
                projection, selection, selectionArgs, sort
            )?.use { cursor ->
                val idCol = cursor.getColumnIndexOrThrow(MediaStore.Video.Media._ID)
                val nameCol = cursor.getColumnIndexOrThrow(MediaStore.Video.Media.DISPLAY_NAME)
                val sizeCol = cursor.getColumnIndexOrThrow(MediaStore.Video.Media.SIZE)
                val durCol = cursor.getColumnIndexOrThrow(MediaStore.Video.Media.DURATION)
                while (cursor.moveToNext()) {
                    val id = cursor.getLong(idCol)
                    result.add(
                        MediaEntry(
                            uri = ContentUris.withAppendedId(MediaStore.Video.Media.EXTERNAL_CONTENT_URI, id),
                            name = cursor.getString(nameCol) ?: "SR_Master.mp4",
                            sizeBytes = cursor.getLong(sizeCol),
                            durationMs = cursor.getLong(durCol),
                            isVideo = true
                        )
                    )
                }
            }
        } catch (_: Exception) {}
        return result
    }

    private fun queryScreenshots(): List<MediaEntry> {
        val result = mutableListOf<MediaEntry>()
        val projection = arrayOf(
            MediaStore.Images.Media._ID,
            MediaStore.Images.Media.DISPLAY_NAME,
            MediaStore.Images.Media.SIZE
        )
        val selection = "${MediaStore.Images.Media.DISPLAY_NAME} LIKE ?"
        val selectionArgs = arrayOf("SR_Shot_%")
        val sort = "${MediaStore.Images.Media.DATE_ADDED} DESC"
        try {
            contentResolver.query(
                MediaStore.Images.Media.EXTERNAL_CONTENT_URI,
                projection, selection, selectionArgs, sort
            )?.use { cursor ->
                val idCol = cursor.getColumnIndexOrThrow(MediaStore.Images.Media._ID)
                val nameCol = cursor.getColumnIndexOrThrow(MediaStore.Images.Media.DISPLAY_NAME)
                val sizeCol = cursor.getColumnIndexOrThrow(MediaStore.Images.Media.SIZE)
                while (cursor.moveToNext()) {
                    val id = cursor.getLong(idCol)
                    result.add(
                        MediaEntry(
                            uri = ContentUris.withAppendedId(MediaStore.Images.Media.EXTERNAL_CONTENT_URI, id),
                            name = cursor.getString(nameCol) ?: "SR_Shot.png",
                            sizeBytes = cursor.getLong(sizeCol),
                            durationMs = 0L,
                            isVideo = false
                        )
                    )
                }
            }
        } catch (_: Exception) {}
        return result
    }

    private fun openMedia(entry: MediaEntry) {
        val intent = Intent(Intent.ACTION_VIEW).apply {
            setDataAndType(entry.uri, if (entry.isVideo) "video/mp4" else "image/png")
            addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        }
        try {
            startActivity(intent)
        } catch (_: Exception) {
            Toast.makeText(this, "No viewer app found", Toast.LENGTH_SHORT).show()
        }
    }

    private fun shareMedia(entry: MediaEntry) {
        val intent = Intent(Intent.ACTION_SEND).apply {
            type = if (entry.isVideo) "video/mp4" else "image/png"
            putExtra(Intent.EXTRA_STREAM, entry.uri)
            addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        }
        startActivity(Intent.createChooser(intent, "Share ${entry.name}"))
    }

    private fun confirmDelete(entry: MediaEntry, onDeleted: () -> Unit) {
        AlertDialog.Builder(this)
            .setTitle("Delete file?")
            .setMessage(entry.name)
            .setNegativeButton("Cancel", null)
            .setPositiveButton("Delete") { _, _ ->
                try {
                    contentResolver.delete(entry.uri, null, null)
                    onDeleted()
                } catch (_: Exception) {
                    Toast.makeText(this, "Unable to delete file", Toast.LENGTH_SHORT).show()
                }
            }
            .show()
    }

    // ---- Preferences & Sizing Helpers ----
    private fun getRegionMode(): String = when (prefs.getString("region_mode", "fullscreen")) {
        "manual" -> "manual"
        else -> "fullscreen"
    }
    private fun getResolutionLabel(): String = prefs.getString("resolution", "1080p") ?: "1080p"
    private fun getFps(): Int = prefs.getInt("fps", 30)
    private fun getQualityLabel(): String = when (prefs.getString("quality", "HD Eco")) {
        "Med", "Small" -> "Small"
        "Ultra" -> "Ultra"
        else -> "HD Eco"
    }
    private fun getCountdown(): Int = prefs.getInt("countdown", 3)
    private fun isMicEnabled(): Boolean = prefs.getBoolean("mic", true)

    private fun computeRecordDimensions(): Pair<Int, Int> {
        val dm = resources.displayMetrics
        val isLand = dm.widthPixels > dm.heightPixels
        val shortEdge = when (getResolutionLabel()) {
            "720p" -> 720
            "1440p" -> 1440
            "4K" -> 2160
            else -> 1080
        }
        val aspect = if (isLand) {
            dm.widthPixels.toFloat() / dm.heightPixels.coerceAtLeast(1)
        } else {
            dm.heightPixels.toFloat() / dm.widthPixels.coerceAtLeast(1)
        }
        val longEdge = (shortEdge * aspect).toInt()
        val w = if (isLand) longEdge else shortEdge
        val h = if (isLand) shortEdge else longEdge
        return ensureEven(w) to ensureEven(h)
    }

    private fun computeBitrate(): Int {
        // Screen-tuned HD bitrates (HEVC hardware devices get an extra ~50% reduction in ScreenRecordService)
        val base = when (getResolutionLabel()) {
            "720p" -> 1_600_000
            "1440p" -> 4_600_000
            "4K" -> 8_000_000
            else -> 2_800_000
        }
        val qualityMult = when (getQualityLabel()) {
            "Small" -> 0.65f
            "Ultra" -> 1.55f
            else -> 1.0f
        }
        val fps = getFps()
        val fpsMult = when {
            fps <= 15 -> 0.65f
            fps <= 24 -> 0.85f
            fps <= 30 -> 1.0f
            else -> 1.35f
        }
        return (base * qualityMult * fpsMult).toInt().coerceAtLeast(750_000)
    }

    private fun ensureEven(v: Int): Int = if (v % 2 == 0) v.coerceAtLeast(2) else (v - 1).coerceAtLeast(2)

    private fun hasPermission(perm: String): Boolean =
        ContextCompat.checkSelfPermission(this, perm) == PackageManager.PERMISSION_GRANTED

    private fun formatDuration(totalSec: Long): String {
        val s = totalSec.coerceAtLeast(0L)
        val h = s / 3600L
        val m = (s % 3600L) / 60L
        val sec = s % 60L
        return String.format("%02d:%02d:%02d", h, m, sec)
    }

    private fun horizontalDivider(color: Int): View = View(this).apply {
        setBackgroundColor(color)
        layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(1))
    }

    private fun roundedCardBg(fill: Int, stroke: Int, radiusDp: Int): GradientDrawable =
        GradientDrawable().apply {
            shape = GradientDrawable.RECTANGLE
            cornerRadius = dp(radiusDp).toFloat()
            setColor(fill)
            setStroke(dp(1), stroke)
        }

    private fun rippleRounded(fill: Int, radiusDp: Int): GradientDrawable =
        GradientDrawable().apply {
            shape = GradientDrawable.RECTANGLE
            cornerRadius = dp(radiusDp).toFloat()
            setColor(fill)
        }

    private fun dp(v: Int): Int =
        TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_DIP, v.toFloat(), resources.displayMetrics).toInt()
}
