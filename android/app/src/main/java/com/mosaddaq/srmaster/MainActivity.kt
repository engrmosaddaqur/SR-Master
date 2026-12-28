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
import android.graphics.Path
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
import android.text.InputType
import android.text.TextUtils
import android.text.format.Formatter
import android.util.TypedValue
import android.view.Gravity
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.SeekBar
import android.widget.TextView
import android.widget.Toast
import java.io.File
import kotlin.math.abs
import kotlin.math.atan2
import kotlin.math.cos
import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToInt
import kotlin.math.sin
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
import com.mosaddaq.srmaster.util.AppLogger
import com.mosaddaq.srmaster.util.UpdateChecker
import com.mosaddaq.srmaster.util.VideoTools
import com.mosaddaq.srmaster.util.VideoTrimmer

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

    private var bgColor = Color.parseColor("#1E1E1F")
    private var barColor = Color.parseColor("#19191B")
    private var cardColor = Color.parseColor("#2A2A2C")
    private var cardActiveColor = Color.parseColor("#1D2E3B")
    private var borderColor = Color.parseColor("#3A3A3D")
    private var dividerColor = Color.parseColor("#2C2C2E")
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
    private var shotPreviewBar: LinearLayout? = null
    private var shotPreviewThumb: ImageView? = null
    private var shotPreviewLabel: TextView? = null
    private var dismissedShotUri: String? = null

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
                    putExtra(ScreenRecordService.EXTRA_INTERNAL_AUDIO, isInternalAudioEnabled())
                    putExtra(ScreenRecordService.EXTRA_MIC_VOL, getMicVolume())
                    putExtra(ScreenRecordService.EXTRA_INTERNAL_VOL, getInternalVolume())
                    putExtra(ScreenRecordService.EXTRA_REGION_MODE, getRegionMode())
                    putExtra(ScreenRecordService.EXTRA_MANUAL_LEFT, prefs.getFloat("manual_left", 0.08f))
                    putExtra(ScreenRecordService.EXTRA_MANUAL_TOP, prefs.getFloat("manual_top", 0.15f))
                    putExtra(ScreenRecordService.EXTRA_MANUAL_RIGHT, prefs.getFloat("manual_right", 0.92f))
                    putExtra(ScreenRecordService.EXTRA_MANUAL_BOTTOM, prefs.getFloat("manual_bottom", 0.85f))
                    putExtra(ScreenRecordService.EXTRA_AUTO_STOP_MIN, getAutoStopMin())
                    putExtra(ScreenRecordService.EXTRA_FILE_PREFIX, getFilePrefix())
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

    private val cameraPermLauncher =
        registerForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
            if (granted) {
                if (Settings.canDrawOverlays(this)) {
                    FloatingOverlayService.toggleFacecam(this)
                } else {
                    openDrawTools()
                }
            } else {
                Toast.makeText(this, "Camera permission is required for Facecam PiP", Toast.LENGTH_SHORT).show()
            }
        }

    private fun applyThemePalette() {
        if (isTransparentTheme()) {
            bgColor = Color.parseColor("#16181F")
            barColor = Color.parseColor("#CC14171F")
            cardColor = Color.parseColor("#881F232E")
            cardActiveColor = Color.parseColor("#991D2E3B")
            borderColor = Color.parseColor("#44FFFFFF")
            dividerColor = Color.parseColor("#2AFFFFFF")
        } else {
            bgColor = Color.parseColor("#1E1E1F")
            barColor = Color.parseColor("#19191B")
            cardColor = Color.parseColor("#2A2A2C")
            cardActiveColor = Color.parseColor("#1D2E3B")
            borderColor = Color.parseColor("#3A3A3D")
            dividerColor = Color.parseColor("#2C2C2E")
        }
        window.statusBarColor = barColor
        window.navigationBarColor = barColor
        rootFrame?.setBackgroundColor(bgColor)
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        prefs = getSharedPreferences("sr_master_prefs", MODE_PRIVATE)

        WindowCompat.setDecorFitsSystemWindows(window, false)
        WindowInsetsControllerCompat(window, window.decorView).apply {
            isAppearanceLightStatusBars = false
            isAppearanceLightNavigationBars = false
        }

        val frame = FrameLayout(this)
        rootFrame = frame
        applyThemePalette()
        setContentView(frame)
        buildSimpleUi()
        handleAutoStartIntent(intent)
        val cleanupDays = getAutoCleanupDays()
        if (cleanupDays > 0) {
            Thread { VideoTools.cleanupOldCaptures(applicationContext, cleanupDays) }.start()
        }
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
        root.addView(buildPostScreenshotBar())
        root.addView(horizontalDivider(dividerColor))
        root.addView(buildFooterBar())

        frame.addView(root)
        ViewCompat.requestApplyInsets(root)
        refreshDynamicState()
    }

    private fun buildPostScreenshotBar(): LinearLayout {
        val bar = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            setPadding(dp(12), dp(8), dp(8), dp(8))
            background = roundedCardBg(cardColor, accentBlue, 12)
            layoutParams = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT,
                ViewGroup.LayoutParams.WRAP_CONTENT
            ).apply {
                leftMargin = dp(16)
                rightMargin = dp(16)
                bottomMargin = dp(10)
            }
            visibility = View.GONE
        }

        val thumb = ImageView(this).apply {
            scaleType = ImageView.ScaleType.CENTER_CROP
            background = roundedCardBg(barColor, borderColor, 8)
            clipToOutline = true
            layoutParams = LinearLayout.LayoutParams(dp(42), dp(42)).apply { marginEnd = dp(10) }
        }
        shotPreviewThumb = thumb
        bar.addView(thumb)

        val label = TextView(this).apply {
            text = "Screenshot saved"
            textSize = 12f
            typeface = Typeface.DEFAULT_BOLD
            setTextColor(textPrimary)
            maxLines = 1
            ellipsize = TextUtils.TruncateAt.END
            layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
        }
        shotPreviewLabel = label
        bar.addView(label)

        bar.addView(smallIconBtn(R.drawable.ic_draw, accentBlue) {
            RecordingState.lastShotUri?.let { showScreenshotEditorDialog(Uri.parse(it)) }
        })
        bar.addView(smallIconBtn(R.drawable.ic_share, textPrimary) {
            RecordingState.lastShotUri?.let {
                val uri = Uri.parse(it)
                val share = Intent(Intent.ACTION_SEND).apply {
                    type = "image/png"
                    putExtra(Intent.EXTRA_STREAM, uri)
                    addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
                }
                startActivity(Intent.createChooser(share, "Share screenshot"))
            }
        })
        bar.addView(smallIconBtn(R.drawable.ic_delete, recRed) {
            val uriStr = RecordingState.lastShotUri ?: return@smallIconBtn
            try {
                contentResolver.delete(Uri.parse(uriStr), null, null)
                RecordingState.lastShotUri = null
                refreshDynamicState()
                Toast.makeText(this, "Screenshot deleted", Toast.LENGTH_SHORT).show()
            } catch (_: Exception) {
                Toast.makeText(this, "Could not delete screenshot", Toast.LENGTH_SHORT).show()
            }
        })
        bar.addView(smallIconBtn(R.drawable.ic_close, textMuted) {
            dismissedShotUri = RecordingState.lastShotUri
            bar.visibility = View.GONE
        })

        shotPreviewBar = bar
        return bar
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

        val lastUriStr = RecordingState.lastShotUri
        if (!lastUriStr.isNullOrEmpty() && lastUriStr != dismissedShotUri) {
            shotPreviewBar?.visibility = View.VISIBLE
            shotPreviewLabel?.text = RecordingState.lastSavedName?.takeIf { it.isNotBlank() } ?: "Screenshot saved"
            try {
                val bmp = contentResolver.openInputStream(Uri.parse(lastUriStr))?.use {
                    val opts = BitmapFactory.Options().apply { inSampleSize = 8 }
                    BitmapFactory.decodeStream(it, null, opts)
                }
                if (bmp != null) shotPreviewThumb?.setImageBitmap(bmp)
            } catch (_: Exception) {}
        } else {
            shotPreviewBar?.visibility = View.GONE
        }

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
                RecordingState.lastShotUri = uri.toString()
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
        val outer = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(18), dp(14), dp(18), dp(14))
            background = roundedCardBg(barColor, borderColor, 16)
        }
        outer.addView(dialogTitle("Settings"))

        val container = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
        }
        val scroll = ScrollView(this).apply {
            layoutParams = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT,
                (resources.displayMetrics.heightPixels * 0.62f).toInt().coerceAtLeast(dp(280))
            )
            addView(container)
        }
        outer.addView(scroll)

        // Presets
        container.addView(settingLabel("Quick Presets"))
        val presetOptions = listOf("Tutorial", "Compact", "Silent")
        container.addView(buildChipRow(presetOptions, "") { picked ->
            val edit = prefs.edit()
            when (picked) {
                "Tutorial" -> edit.putString("resolution", "1080p").putInt("fps", 30).putString("quality", "HD Eco").putBoolean("mic", true).putInt("countdown", 3)
                "Compact" -> edit.putString("resolution", "720p").putInt("fps", 24).putString("quality", "Small").putBoolean("mic", true).putInt("countdown", 0)
                "Silent" -> edit.putString("resolution", "1080p").putInt("fps", 30).putString("quality", "HD Eco").putBoolean("mic", false).putInt("countdown", 3)
            }
            edit.apply()
            Toast.makeText(this, "$picked preset applied", Toast.LENGTH_SHORT).show()
            dlg?.dismiss()
            refreshDynamicState()
        })

        // Appearance
        container.addView(settingLabel("Appearance"))
        val themeOptions = listOf("Transparent Glass", "Solid Dark")
        val curTheme = if (isTransparentTheme()) "Transparent Glass" else "Solid Dark"
        container.addView(buildChipRow(themeOptions, curTheme) { picked ->
            val useGlass = picked == "Transparent Glass"
            prefs.edit().putBoolean("transparent_theme", useGlass).apply()
            applyThemePalette()
            FloatingOverlayService.notifyThemeChanged(this)
            dlg?.dismiss()
            buildSimpleUi()
        })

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

        // Internal Audio + Mix Balance
        val internalSupported = Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q
        container.addView(settingLabel(if (internalSupported) "Internal Audio (Mix with Mic)" else "Internal Audio (Requires Android 10+)"))
        val intChoices = listOf("Off", "On")
        val curInt = if (isInternalAudioEnabled() && internalSupported) "On" else "Off"
        container.addView(buildChipRow(intChoices, curInt) { picked ->
            if (!internalSupported && picked == "On") {
                Toast.makeText(this, "Internal audio requires Android 10 or newer", Toast.LENGTH_SHORT).show()
                return@buildChipRow
            }
            prefs.edit().putBoolean("internal_audio", picked == "On").apply()
        })

        if (internalSupported) {
            val micVolLabel = settingLabel("Mic Volume: ${(getMicVolume() * 100).roundToInt()}%")
            container.addView(micVolLabel)
            container.addView(SeekBar(this).apply {
                max = 150
                progress = (getMicVolume() * 100).roundToInt().coerceIn(0, 150)
                setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
                    override fun onProgressChanged(sb: SeekBar?, p: Int, fromUser: Boolean) {
                        micVolLabel.text = "Mic Volume: $p%"
                        if (fromUser) prefs.edit().putFloat("mic_volume", p / 100f).apply()
                    }
                    override fun onStartTrackingTouch(sb: SeekBar?) {}
                    override fun onStopTrackingTouch(sb: SeekBar?) {}
                })
            })

            val intVolLabel = settingLabel("Internal Volume: ${(getInternalVolume() * 100).roundToInt()}%")
            container.addView(intVolLabel)
            container.addView(SeekBar(this).apply {
                max = 150
                progress = (getInternalVolume() * 100).roundToInt().coerceIn(0, 150)
                setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
                    override fun onProgressChanged(sb: SeekBar?, p: Int, fromUser: Boolean) {
                        intVolLabel.text = "Internal Volume: $p%"
                        if (fromUser) prefs.edit().putFloat("internal_volume", p / 100f).apply()
                    }
                    override fun onStartTrackingTouch(sb: SeekBar?) {}
                    override fun onStopTrackingTouch(sb: SeekBar?) {}
                })
            })
        }

        // Facecam PiP toggle
        val facecamRow = makeSettingActionRow("Facecam PiP Overlay", if (hasPermission(Manifest.permission.CAMERA)) "Toggle" else "Grant") {
            dlg?.dismiss()
            if (!hasPermission(Manifest.permission.CAMERA)) {
                cameraPermLauncher.launch(Manifest.permission.CAMERA)
            } else if (!Settings.canDrawOverlays(this)) {
                openDrawTools()
            } else {
                FloatingOverlayService.toggleFacecam(this)
            }
        }
        container.addView(facecamRow)

        val granted = Settings.canDrawOverlays(this)
        container.addView(makeSettingActionRow("Floating Draw Tools", if (granted) "Allowed" else "Grant", if (granted) accentBlue else pauseAmber) {
            dlg?.dismiss()
            openDrawTools()
        })

        // GitHub Updates
        container.addView(settingLabel("GitHub Updates (owner/repo)").apply {
            layoutParams = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT,
                ViewGroup.LayoutParams.WRAP_CONTENT
            ).apply { topMargin = dp(12); bottomMargin = dp(4) }
        })
        val repoRow = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
        }
        val repoInput = EditText(this).apply {
            setText(getUpdateRepo())
            hint = "owner/repo"
            setHintTextColor(textMuted)
            setTextColor(textPrimary)
            textSize = 12.5f
            isSingleLine = true
            setPadding(dp(10), dp(8), dp(10), dp(8))
            background = roundedCardBg(cardColor, borderColor, 10)
            layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
        }
        val checkBtn = TextView(this).apply {
            text = "Check"
            textSize = 12f
            typeface = Typeface.DEFAULT_BOLD
            setTextColor(Color.WHITE)
            setPadding(dp(14), dp(9), dp(14), dp(9))
            background = roundedCardBg(accentBlue, accentBlue, 10)
            layoutParams = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT,
                ViewGroup.LayoutParams.WRAP_CONTENT
            ).apply { marginStart = dp(8) }
            setOnClickListener {
                val repo = repoInput.text.toString().trim()
                prefs.edit().putString("update_repo", repo).apply()
                text = "..."
                Thread {
                    val res = UpdateChecker.checkLatest(repo)
                    runOnUiThread {
                        text = "Check"
                        val b = AlertDialog.Builder(this@MainActivity)
                            .setTitle("SR Master Updates")
                            .setMessage(res.message)
                            .setPositiveButton("OK", null)
                        if (res.updateAvailable && res.releaseUrl.isNotBlank()) {
                            b.setNeutralButton("Open Release") { _, _ ->
                                startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(res.releaseUrl)))
                            }
                        }
                        b.show()
                    }
                }.start()
            }
        }
        repoRow.addView(repoInput)
        repoRow.addView(checkBtn)
        container.addView(repoRow)

        // Auto-Stop Duration
        val autoStopOptions = listOf("Off", "5m", "15m", "30m", "60m")
        val curStopLabel = if (getAutoStopMin() <= 0) "Off" else "${getAutoStopMin()}m"
        container.addView(settingLabel("Auto-Stop Recording").apply {
            layoutParams = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT,
                ViewGroup.LayoutParams.WRAP_CONTENT
            ).apply { topMargin = dp(12); bottomMargin = dp(4) }
        })
        container.addView(buildChipRow(autoStopOptions, curStopLabel) { picked ->
            val mins = if (picked == "Off") 0 else picked.removeSuffix("m").toIntOrNull() ?: 0
            prefs.edit().putInt("auto_stop_min", mins).apply()
        })

        // Auto-Delete Old Captures
        val cleanupOptions = listOf("Off", "7d", "14d", "30d")
        val curCleanLabel = if (getAutoCleanupDays() <= 0) "Off" else "${getAutoCleanupDays()}d"
        container.addView(settingLabel("Auto-Delete Old Captures"))
        container.addView(buildChipRow(cleanupOptions, curCleanLabel) { picked ->
            val days = if (picked == "Off") 0 else picked.removeSuffix("d").toIntOrNull() ?: 0
            prefs.edit().putInt("auto_cleanup_days", days).apply()
        })

        // Custom Filename Prefix
        container.addView(settingLabel("Filename Prefix"))
        val prefixInput = EditText(this).apply {
            setText(getFilePrefix())
            hint = "SR_Master"
            setHintTextColor(textMuted)
            setTextColor(textPrimary)
            textSize = 12.5f
            isSingleLine = true
            setPadding(dp(10), dp(8), dp(10), dp(8))
            background = roundedCardBg(cardColor, borderColor, 10)
            layoutParams = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT,
                ViewGroup.LayoutParams.WRAP_CONTENT
            ).apply { bottomMargin = dp(6) }
        }
        container.addView(prefixInput)

        // Export Diagnostic Log
        container.addView(makeSettingActionRow("Export Diagnostic Log", "Share") {
            val file = AppLogger.exportReport(this)
            val text = try { file.readText().take(8000) } catch (_: Exception) { "Diagnostic file saved: ${file.name}" }
            Toast.makeText(this, "Saved: ${file.name}", Toast.LENGTH_SHORT).show()
            val send = Intent(Intent.ACTION_SEND).apply {
                type = "text/plain"
                putExtra(Intent.EXTRA_SUBJECT, "SR Master Android Diagnostic Log")
                putExtra(Intent.EXTRA_TEXT, text)
            }
            startActivity(Intent.createChooser(send, "Share Diagnostic Log"))
        })

        outer.addView(dialogDoneButton {
            prefs.edit()
                .putString("update_repo", repoInput.text.toString().trim())
                .putString("file_prefix", prefixInput.text.toString().trim())
                .apply()
            dlg?.dismiss()
        })

        dlg = AlertDialog.Builder(this)
            .setView(outer)
            .create()
        dlg.window?.setBackgroundDrawableResource(android.R.color.transparent)
        dlg.show()
    }

    private fun makeSettingActionRow(
        title: String,
        badge: String,
        badgeColor: Int = accentBlue,
        onClick: () -> Unit
    ): LinearLayout = LinearLayout(this).apply {
        orientation = LinearLayout.HORIZONTAL
        gravity = Gravity.CENTER_VERTICAL
        setPadding(dp(12), dp(10), dp(12), dp(10))
        background = roundedCardBg(cardColor, borderColor, 12)
        layoutParams = LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT,
            ViewGroup.LayoutParams.WRAP_CONTENT
        ).apply { topMargin = dp(10) }
        setOnClickListener { onClick() }
        addView(TextView(this@MainActivity).apply {
            text = title
            textSize = 13f
            typeface = Typeface.DEFAULT_BOLD
            setTextColor(textPrimary)
            layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
        })
        addView(TextView(this@MainActivity).apply {
            text = badge
            textSize = 12f
            typeface = Typeface.DEFAULT_BOLD
            setTextColor(badgeColor)
        })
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

        val mergeBtn = TextView(this).apply {
            text = "Merge Clips"
            textSize = 12f
            typeface = Typeface.DEFAULT_BOLD
            gravity = Gravity.CENTER
            setTextColor(Color.WHITE)
            setPadding(dp(12), dp(7), dp(12), dp(7))
            background = roundedCardBg(Color.parseColor("#00A88F"), Color.parseColor("#00A88F"), 10)
            layoutParams = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT,
                ViewGroup.LayoutParams.WRAP_CONTENT
            ).apply { bottomMargin = dp(8) }
        }
        root.addView(mergeBtn)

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
            mergeBtn.visibility = if (showingVideos) View.VISIBLE else View.GONE

            listContainer.removeAllViews()
            val items = if (showingVideos) queryVideos() else queryScreenshots()
            mergeBtn.setOnClickListener {
                val videos = queryVideos()
                if (videos.size < 2) {
                    Toast.makeText(this, "Need at least 2 videos to merge", Toast.LENGTH_SHORT).show()
                    return@setOnClickListener
                }
                val labels = videos.map { "${it.name} (${formatDuration(it.durationMs / 1000L)})" }.toTypedArray()
                val checked = BooleanArray(videos.size)
                AlertDialog.Builder(this)
                    .setTitle("Select Clips to Merge")
                    .setMultiChoiceItems(labels, checked) { _, idx, isChecked ->
                        checked[idx] = isChecked
                    }
                    .setNegativeButton("Cancel", null)
                    .setPositiveButton("Merge") { _, _ ->
                        val pickedUris = videos.filterIndexed { i, _ -> checked[i] }.map { it.uri }
                        if (pickedUris.size < 2) {
                            Toast.makeText(this, "Select at least 2 videos", Toast.LENGTH_SHORT).show()
                            return@setPositiveButton
                        }
                        Toast.makeText(this, "Merging ${pickedUris.size} clips...", Toast.LENGTH_SHORT).show()
                        Thread {
                            val (ok, msg) = VideoTools.mergeToGallery(this, pickedUris)
                            runOnUiThread {
                                Toast.makeText(this, msg, Toast.LENGTH_LONG).show()
                                if (ok) renderList()
                            }
                        }.start()
                    }
                    .show()
            }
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

                if (entry.isVideo) {
                    row.addView(TextView(this).apply {
                        text = "Trim"
                        textSize = 11f
                        typeface = Typeface.DEFAULT_BOLD
                        setTextColor(Color.WHITE)
                        setPadding(dp(8), dp(4), dp(8), dp(4))
                        background = roundedCardBg(Color.parseColor("#00A88F"), Color.parseColor("#00A88F"), 8)
                        layoutParams = LinearLayout.LayoutParams(
                            ViewGroup.LayoutParams.WRAP_CONTENT,
                            ViewGroup.LayoutParams.WRAP_CONTENT
                        ).apply { marginEnd = dp(4) }
                        setOnClickListener {
                            showVideoTrimDialog(entry) { renderList() }
                        }
                    })
                } else {
                    row.addView(smallIconBtn(R.drawable.ic_draw, Color.parseColor("#00C9A7")) {
                        showScreenshotEditorDialog(entry.uri)
                    })
                }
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
    private fun isTransparentTheme(): Boolean = prefs.getBoolean("transparent_theme", true)
    private fun isInternalAudioEnabled(): Boolean = prefs.getBoolean("internal_audio", false)
    private fun getMicVolume(): Float = prefs.getFloat("mic_volume", 1.0f).coerceIn(0f, 1.5f)
    private fun getInternalVolume(): Float = prefs.getFloat("internal_volume", 1.0f).coerceIn(0f, 1.5f)
    private fun getUpdateRepo(): String = prefs.getString("update_repo", "") ?: ""
    private fun getAutoStopMin(): Int = prefs.getInt("auto_stop_min", 0).coerceIn(0, 240)
    private fun getAutoCleanupDays(): Int = prefs.getInt("auto_cleanup_days", 0).coerceIn(0, 365)
    private fun getFilePrefix(): String = (prefs.getString("file_prefix", "") ?: "").trim()

    private fun showVideoTrimDialog(entry: MediaEntry, onTrimmed: () -> Unit) {
        val totalSec = (entry.durationMs / 1000L).coerceAtLeast(2L)
        val root = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(18), dp(14), dp(18), dp(10))
        }
        val startInput = EditText(this).apply {
            hint = "Start (sec)"
            setText("0")
            inputType = InputType.TYPE_CLASS_NUMBER or InputType.TYPE_NUMBER_FLAG_DECIMAL
        }
        val endInput = EditText(this).apply {
            hint = "End (sec)"
            setText(totalSec.toString())
            inputType = InputType.TYPE_CLASS_NUMBER or InputType.TYPE_NUMBER_FLAG_DECIMAL
        }
        root.addView(TextView(this).apply {
            text = "Trim ${entry.name}\nDuration: ${formatDuration(totalSec)}"
            textSize = 12f
            setPadding(0, 0, 0, dp(8))
        })
        root.addView(startInput)
        root.addView(endInput)

        AlertDialog.Builder(this)
            .setTitle("Quick Trim Video")
            .setView(root)
            .setNegativeButton("Cancel", null)
            .setPositiveButton("Trim") { _, _ ->
                val s = startInput.text.toString().toDoubleOrNull() ?: 0.0
                val e = endInput.text.toString().toDoubleOrNull() ?: totalSec.toDouble()
                Toast.makeText(this, "Trimming video...", Toast.LENGTH_SHORT).show()
                Thread {
                    val (ok, msg) = VideoTrimmer.trimToGallery(
                        this,
                        entry.uri,
                        (s * 1000.0).toLong(),
                        (e * 1000.0).toLong()
                    )
                    runOnUiThread {
                        Toast.makeText(this, msg, Toast.LENGTH_LONG).show()
                        if (ok) onTrimmed()
                    }
                }.start()
            }
            .show()
    }

    private fun showScreenshotEditorDialog(srcUri: Uri) {
        val loaded = try {
            contentResolver.openInputStream(srcUri)?.use { BitmapFactory.decodeStream(it) }
        } catch (_: Exception) { null }
        if (loaded == null) {
            Toast.makeText(this, "Could not open screenshot", Toast.LENGTH_SHORT).show()
            return
        }
        val mutable = loaded.copy(Bitmap.Config.ARGB_8888, true)
        if (mutable !== loaded && !loaded.isRecycled) loaded.recycle()

        val dialog = Dialog(this, android.R.style.Theme_Black_NoTitleBar_Fullscreen)
        val drawCanvasView = SimpleAnnotateView(this, mutable)

        val container = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setBackgroundColor(Color.parseColor("#111318"))
        }

        val bar = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            setBackgroundColor(barColor)
            setPadding(dp(10), dp(12), dp(10), dp(10))
        }

        listOf("#FF3B4E", "#0EA5E9", "#FACC15", "#22C55E").forEach { hex ->
            bar.addView(View(this).apply {
                layoutParams = LinearLayout.LayoutParams(dp(26), dp(26)).apply { marginEnd = dp(8) }
                background = GradientDrawable().apply {
                    shape = GradientDrawable.OVAL
                    setColor(Color.parseColor(hex))
                    setStroke(dp(1), Color.WHITE)
                }
                setOnClickListener { drawCanvasView.strokeColor = Color.parseColor(hex) }
            })
        }
        bar.addView(View(this).apply {
            layoutParams = LinearLayout.LayoutParams(0, 1, 1f)
        })
        bar.addView(TextView(this).apply {
            text = "Undo"
            setTextColor(textPrimary)
            textSize = 12f
            typeface = Typeface.DEFAULT_BOLD
            setPadding(dp(10), dp(6), dp(10), dp(6))
            setOnClickListener { drawCanvasView.undo() }
        })
        bar.addView(TextView(this).apply {
            text = "Save"
            setTextColor(Color.WHITE)
            textSize = 12f
            typeface = Typeface.DEFAULT_BOLD
            setPadding(dp(12), dp(6), dp(12), dp(6))
            background = roundedCardBg(accentBlue, accentBlue, 8)
            layoutParams = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT,
                ViewGroup.LayoutParams.WRAP_CONTENT
            ).apply { marginStart = dp(6) }
            setOnClickListener {
                val outBmp = drawCanvasView.renderToBitmap()
                val fileName = "SR_Shot_Edit_${System.currentTimeMillis()}.png"
                val values = ContentValues().apply {
                    put(MediaStore.Images.Media.DISPLAY_NAME, fileName)
                    put(MediaStore.Images.Media.MIME_TYPE, "image/png")
                    if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                        put(MediaStore.Images.Media.RELATIVE_PATH, "${Environment.DIRECTORY_PICTURES}/SRMaster")
                    }
                }
                val outUri = contentResolver.insert(MediaStore.Images.Media.EXTERNAL_CONTENT_URI, values)
                if (outUri != null) {
                    contentResolver.openOutputStream(outUri)?.use { out ->
                        outBmp.compress(Bitmap.CompressFormat.PNG, 100, out)
                    }
                    RecordingState.lastSavedName = fileName
                    RecordingState.lastShotUri = outUri.toString()
                    dismissedShotUri = null
                    Toast.makeText(this@MainActivity, "Edited screenshot saved", Toast.LENGTH_SHORT).show()
                    refreshDynamicState()
                }
                if (!outBmp.isRecycled) outBmp.recycle()
                dialog.dismiss()
            }
        })
        bar.addView(TextView(this).apply {
            text = "Close"
            setTextColor(textMuted)
            textSize = 12f
            setPadding(dp(10), dp(6), dp(6), dp(6))
            setOnClickListener { dialog.dismiss() }
        })

        val toolBar = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            setBackgroundColor(Color.parseColor("#1A1C22"))
            setPadding(dp(10), dp(6), dp(10), dp(8))
        }
        val toolChips = mutableMapOf<String, TextView>()
        val toolNames = listOf("Pen", "Arrow", "Rect", "Text", "Blur")
        fun selectTool(name: String) {
            drawCanvasView.activeTool = name
            toolChips.forEach { (k, v) ->
                val active = k == name
                v.background = roundedCardBg(if (active) accentBlue else cardColor, if (active) accentBlue else borderColor, 8)
                v.setTextColor(if (active) Color.WHITE else textMuted)
            }
        }
        toolNames.forEach { name ->
            val chip = TextView(this).apply {
                text = name
                textSize = 11.5f
                typeface = Typeface.DEFAULT_BOLD
                gravity = Gravity.CENTER
                setPadding(dp(10), dp(6), dp(10), dp(6))
                layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply {
                    marginEnd = if (name != toolNames.last()) dp(6) else 0
                }
                setOnClickListener { selectTool(name) }
            }
            toolChips[name] = chip
            toolBar.addView(chip)
        }
        selectTool("Pen")

        drawCanvasView.onRequestText = { x, y ->
            val input = EditText(this).apply {
                hint = "Enter label..."
                isSingleLine = true
            }
            AlertDialog.Builder(this)
                .setTitle("Add Text")
                .setView(input)
                .setNegativeButton("Cancel", null)
                .setPositiveButton("Add") { _, _ ->
                    val txt = input.text.toString().trim()
                    if (txt.isNotEmpty()) drawCanvasView.addTextItem(x, y, txt)
                }
                .show()
        }

        container.addView(bar)
        container.addView(toolBar)
        container.addView(drawCanvasView, LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f
        ))
        dialog.setContentView(container)
        dialog.show()
    }

    private sealed class AnnotateItem {
        data class Stroke(val path: Path, val color: Int) : AnnotateItem()
        data class Arrow(val x1: Float, val y1: Float, val x2: Float, val y2: Float, val color: Int) : AnnotateItem()
        data class RectBox(val rect: RectF, val color: Int) : AnnotateItem()
        data class TextLabel(val x: Float, val y: Float, val text: String, val color: Int) : AnnotateItem()
        data class BlurBlock(val rect: RectF) : AnnotateItem()
    }

    private class SimpleAnnotateView(context: Context, private val baseBmp: Bitmap) : View(context) {
        var strokeColor: Int = Color.parseColor("#FF3B4E")
        var activeTool: String = "Pen"
        var onRequestText: ((Float, Float) -> Unit)? = null

        private val items = mutableListOf<AnnotateItem>()
        private var currentPath: Path? = null
        private var dragStartX = 0f
        private var dragStartY = 0f
        private var dragCurX = 0f
        private var dragCurY = 0f
        private var isDragging = false
        private val imageRect = RectF()
        private val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            style = Paint.Style.STROKE
            strokeWidth = 9f
            strokeCap = Paint.Cap.ROUND
            strokeJoin = Paint.Join.ROUND
        }
        private val fillPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            style = Paint.Style.FILL
        }
        private val textPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            textSize = 40f
            typeface = Typeface.DEFAULT_BOLD
            setShadowLayer(4f, 0f, 2f, Color.BLACK)
        }

        override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
            super.onSizeChanged(w, h, oldw, oldh)
            val scale = min(w.toFloat() / baseBmp.width.coerceAtLeast(1), h.toFloat() / baseBmp.height.coerceAtLeast(1))
            val dw = baseBmp.width * scale
            val dh = baseBmp.height * scale
            imageRect.set((w - dw) / 2f, (h - dh) / 2f, (w + dw) / 2f, (h + dh) / 2f)
        }

        override fun onDraw(canvas: Canvas) {
            super.onDraw(canvas)
            canvas.drawBitmap(baseBmp, null, imageRect, null)
            items.forEach { drawItem(canvas, it, isExport = false) }
            if (isDragging) {
                when (activeTool) {
                    "Pen" -> currentPath?.let {
                        paint.color = strokeColor
                        canvas.drawPath(it, paint)
                    }
                    "Arrow" -> drawArrow(canvas, dragStartX, dragStartY, dragCurX, dragCurY, strokeColor)
                    "Rect" -> {
                        paint.color = strokeColor
                        canvas.drawRect(makeRect(dragStartX, dragStartY, dragCurX, dragCurY), paint)
                    }
                    "Blur" -> {
                        val r = makeRect(dragStartX, dragStartY, dragCurX, dragCurY)
                        drawMosaic(canvas, r, isExport = false)
                        paint.color = Color.WHITE
                        paint.strokeWidth = 2f
                        canvas.drawRect(r, paint)
                        paint.strokeWidth = 9f
                    }
                }
            }
        }

        private fun drawItem(canvas: Canvas, item: AnnotateItem, isExport: Boolean) {
            when (item) {
                is AnnotateItem.Stroke -> {
                    paint.color = item.color
                    canvas.drawPath(item.path, paint)
                }
                is AnnotateItem.Arrow -> drawArrow(canvas, item.x1, item.y1, item.x2, item.y2, item.color)
                is AnnotateItem.RectBox -> {
                    paint.color = item.color
                    canvas.drawRect(item.rect, paint)
                }
                is AnnotateItem.TextLabel -> {
                    textPaint.color = item.color
                    canvas.drawText(item.text, item.x, item.y, textPaint)
                }
                is AnnotateItem.BlurBlock -> drawMosaic(canvas, item.rect, isExport)
            }
        }

        private fun drawArrow(canvas: Canvas, x1: Float, y1: Float, x2: Float, y2: Float, color: Int) {
            paint.color = color
            canvas.drawLine(x1, y1, x2, y2, paint)
            val angle = atan2((y2 - y1).toDouble(), (x2 - x1).toDouble())
            val headLen = 28.0
            val p1x = (x2 - headLen * cos(angle - 0.52)).toFloat()
            val p1y = (y2 - headLen * sin(angle - 0.52)).toFloat()
            val p2x = (x2 - headLen * cos(angle + 0.52)).toFloat()
            val p2y = (y2 - headLen * sin(angle + 0.52)).toFloat()
            canvas.drawLine(x2, y2, p1x, p1y, paint)
            canvas.drawLine(x2, y2, p2x, p2y, paint)
        }

        private fun drawMosaic(canvas: Canvas, viewRect: RectF, isExport: Boolean) {
            val iw = imageRect.width().coerceAtLeast(1f)
            val ih = imageRect.height().coerceAtLeast(1f)
            val bw = baseBmp.width
            val bh = baseBmp.height
            val clipped = RectF(
                max(viewRect.left, imageRect.left),
                max(viewRect.top, imageRect.top),
                min(viewRect.right, imageRect.right),
                min(viewRect.bottom, imageRect.bottom)
            )
            if (clipped.width() < 4f || clipped.height() < 4f) return
            val step = if (isExport) 18f else 18f
            var y = clipped.top
            while (y < clipped.bottom) {
                var x = clipped.left
                while (x < clipped.right) {
                    val sampleX = (((x + step / 2f - imageRect.left) / iw) * bw).toInt().coerceIn(0, bw - 1)
                    val sampleY = (((y + step / 2f - imageRect.top) / ih) * bh).toInt().coerceIn(0, bh - 1)
                    fillPaint.color = baseBmp.getPixel(sampleX, sampleY)
                    canvas.drawRect(x, y, min(x + step, clipped.right), min(y + step, clipped.bottom), fillPaint)
                    x += step
                }
                y += step
            }
        }

        private fun makeRect(x1: Float, y1: Float, x2: Float, y2: Float): RectF =
            RectF(min(x1, x2), min(y1, y2), max(x1, x2), max(y1, y2))

        override fun onTouchEvent(event: MotionEvent): Boolean {
            when (event.actionMasked) {
                MotionEvent.ACTION_DOWN -> {
                    dragStartX = event.x
                    dragStartY = event.y
                    dragCurX = event.x
                    dragCurY = event.y
                    if (activeTool == "Text") {
                        onRequestText?.invoke(event.x, event.y)
                        return true
                    }
                    isDragging = true
                    if (activeTool == "Pen") {
                        currentPath = Path().apply { moveTo(event.x, event.y) }
                    }
                    invalidate()
                    return true
                }
                MotionEvent.ACTION_MOVE -> {
                    dragCurX = event.x
                    dragCurY = event.y
                    if (activeTool == "Pen") {
                        currentPath?.lineTo(event.x, event.y)
                    }
                    invalidate()
                    return true
                }
                MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                    if (isDragging) {
                        when (activeTool) {
                            "Pen" -> currentPath?.let { items.add(AnnotateItem.Stroke(it, strokeColor)) }
                            "Arrow" -> if (abs(dragCurX - dragStartX) > 6f || abs(dragCurY - dragStartY) > 6f) {
                                items.add(AnnotateItem.Arrow(dragStartX, dragStartY, dragCurX, dragCurY, strokeColor))
                            }
                            "Rect" -> {
                                val r = makeRect(dragStartX, dragStartY, dragCurX, dragCurY)
                                if (r.width() > 6f && r.height() > 6f) items.add(AnnotateItem.RectBox(r, strokeColor))
                            }
                            "Blur" -> {
                                val r = makeRect(dragStartX, dragStartY, dragCurX, dragCurY)
                                if (r.width() > 6f && r.height() > 6f) items.add(AnnotateItem.BlurBlock(r))
                            }
                        }
                    }
                    isDragging = false
                    currentPath = null
                    invalidate()
                    return true
                }
            }
            return super.onTouchEvent(event)
        }

        fun addTextItem(x: Float, y: Float, text: String) {
            items.add(AnnotateItem.TextLabel(x, y, text, strokeColor))
            invalidate()
        }

        fun undo() {
            if (items.isNotEmpty()) {
                items.removeAt(items.lastIndex)
                invalidate()
            }
        }

        fun renderToBitmap(): Bitmap {
            val out = baseBmp.copy(Bitmap.Config.ARGB_8888, true)
            val c = Canvas(out)
            val sx = baseBmp.width.toFloat() / imageRect.width().coerceAtLeast(1f)
            val sy = baseBmp.height.toFloat() / imageRect.height().coerceAtLeast(1f)
            c.save()
            c.scale(sx, sy)
            c.translate(-imageRect.left, -imageRect.top)
            items.forEach { drawItem(c, it, isExport = true) }
            c.restore()
            return out
        }
    }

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
