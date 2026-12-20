package com.mosaddaq.srmaster

import android.Manifest
import android.app.Activity
import android.app.AlertDialog
import android.content.BroadcastReceiver
import android.content.ContentUris
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.PackageManager
import android.content.res.ColorStateList
import android.graphics.Color
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.LayerDrawable
import android.media.projection.MediaProjectionManager
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.Environment
import android.os.Handler
import android.os.Looper
import android.os.StatFs
import android.provider.MediaStore
import android.provider.Settings
import android.text.TextUtils
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.TextView
import android.widget.Toast
import androidx.activity.result.contract.ActivityResultContracts
import androidx.appcompat.app.AppCompatActivity
import androidx.core.content.ContextCompat
import androidx.core.view.ViewCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import com.mosaddaq.srmaster.capture.RecordingState
import com.mosaddaq.srmaster.capture.ScreenRecordService
import com.mosaddaq.srmaster.overlay.FloatingOverlayService
import java.util.Locale

private enum class StudioTab(val title: String) {
    HOME("Home"),
    RECORD("Record"),
    VIDEOS("Videos"),
    TOOLS("Tools"),
    SETTINGS("Settings")
}

private data class Palette(
    val isDark: Boolean,
    val bg: Int,
    val surface: Int,
    val panel: Int,
    val border: Int,
    val accent: Int,
    val teal: Int,
    val rec: Int,
    val text: Int,
    val muted: Int
)

private data class MediaItem(
    val uri: Uri,
    val name: String,
    val sizeBytes: Long,
    val durationMs: Long,
    val isVideo: Boolean
)

class MainActivity : AppCompatActivity() {

    private val prefs by lazy { getSharedPreferences("sr_master_prefs", Context.MODE_PRIVATE) }
    private val mainHandler = Handler(Looper.getMainLooper())

    private var activeTab: StudioTab = StudioTab.HOME
    private var showVideosFilter: Boolean = true
    private var mediaPage: Int = 0
    private var pendingAction: String = ACTION_REQ_RECORD
    private var countdownRemaining: Int = 0

    private lateinit var rootView: LinearLayout
    private lateinit var headerBar: LinearLayout
    private lateinit var headerTitle: TextView
    private lateinit var headerThemeBtn: ImageView
    private lateinit var contentFrame: FrameLayout
    private lateinit var bottomNavBar: LinearLayout

    // Live references updated on state broadcasts without rebuilding whole screen
    private var liveTimerText: TextView? = null
    private var liveStatusText: TextView? = null
    private var liveStatusDot: View? = null

    private val countdownRunnable = object : Runnable {
        override fun run() {
            if (countdownRemaining > 0) {
                countdownRemaining--
                updateLiveReadout()
                if (countdownRemaining > 0) {
                    mainHandler.postDelayed(this, 1000L)
                } else {
                    launchProjectionConsent()
                }
            }
        }
    }

    private val stateReceiver = object : BroadcastReceiver() {
        override fun onReceive(context: Context?, intent: Intent?) {
            if (intent?.action == ScreenRecordService.ACTION_STATE_CHANGED) {
                if (activeTab == StudioTab.RECORD) {
                    updateLiveReadout()
                }
                if (!RecordingState.isRecording) {
                    renderActiveTab()
                } else if (activeTab == StudioTab.HOME) {
                    renderActiveTab()
                }
            }
        }
    }

    private val projectionLauncher = registerForActivityResult(
        ActivityResultContracts.StartActivityForResult()
    ) { result ->
        if (result.resultCode == Activity.RESULT_OK && result.data != null) {
            if (pendingAction == ACTION_REQ_SCREENSHOT) {
                val intent = Intent(this, ScreenRecordService::class.java).apply {
                    action = ScreenRecordService.ACTION_SCREENSHOT
                    putExtra(ScreenRecordService.EXTRA_RESULT_CODE, result.resultCode)
                    putExtra(ScreenRecordService.EXTRA_RESULT_DATA, result.data)
                }
                ContextCompat.startForegroundService(this, intent)
                toast("Capturing screenshot...")
            } else {
                val (w, h) = selectedDimensions()
                val intent = Intent(this, ScreenRecordService::class.java).apply {
                    action = ScreenRecordService.ACTION_START
                    putExtra(ScreenRecordService.EXTRA_RESULT_CODE, result.resultCode)
                    putExtra(ScreenRecordService.EXTRA_RESULT_DATA, result.data)
                    putExtra(ScreenRecordService.EXTRA_WIDTH, w)
                    putExtra(ScreenRecordService.EXTRA_HEIGHT, h)
                    putExtra(ScreenRecordService.EXTRA_FPS, prefFps())
                    putExtra(ScreenRecordService.EXTRA_BITRATE, prefBitrate())
                    putExtra(ScreenRecordService.EXTRA_MIC, prefMic() && hasMicPermission())
                }
                ContextCompat.startForegroundService(this, intent)
                RecordingState.isRecording = true
                RecordingState.isPaused = false
                RecordingState.statusMessage = "Recording"
                activeTab = StudioTab.RECORD
                renderShell()
            }
        } else {
            toast("Screen capture permission denied")
        }
    }

    private val permissionLauncher = registerForActivityResult(
        ActivityResultContracts.RequestMultiplePermissions()
    ) {
        if (pendingAction == ACTION_REQ_RECORD) {
            val cd = prefCountdown()
            if (cd > 0) {
                countdownRemaining = cd
                activeTab = StudioTab.RECORD
                renderShell()
                mainHandler.removeCallbacks(countdownRunnable)
                mainHandler.postDelayed(countdownRunnable, 1000L)
            } else {
                launchProjectionConsent()
            }
        } else {
            launchProjectionConsent()
        }
    }

    companion object {
        private const val ACTION_REQ_RECORD = "record"
        private const val ACTION_REQ_SCREENSHOT = "screenshot"
        private const val ITEMS_PER_PAGE = 4
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        buildShell()
        renderShell()

        val filter = IntentFilter(ScreenRecordService.ACTION_STATE_CHANGED)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            registerReceiver(stateReceiver, filter, Context.RECEIVER_NOT_EXPORTED)
        } else {
            registerReceiver(stateReceiver, filter)
        }
    }

    override fun onResume() {
        super.onResume()
        renderActiveTab()
    }

    override fun onDestroy() {
        mainHandler.removeCallbacks(countdownRunnable)
        try {
            unregisterReceiver(stateReceiver)
        } catch (_: IllegalArgumentException) {
        }
        super.onDestroy()
    }

    // ---- Preferences ----
    private fun isDark(): Boolean = prefs.getBoolean("dark_mode", true)
    private fun setDark(dark: Boolean) {
        prefs.edit().putBoolean("dark_mode", dark).apply()
        renderShell()
    }

    private fun prefRes(): String = prefs.getString("resolution", "1080p") ?: "1080p"
    private fun setPrefRes(v: String) = prefs.edit().putString("resolution", v).apply()

    private fun prefFps(): Int = prefs.getInt("fps", 30)
    private fun setPrefFps(v: Int) = prefs.edit().putInt("fps", v).apply()

    private fun prefQuality(): String = prefs.getString("quality", "High") ?: "High"
    private fun setPrefQuality(v: String) = prefs.edit().putString("quality", v).apply()

    private fun prefCountdown(): Int = prefs.getInt("countdown", 0)
    private fun setPrefCountdown(v: Int) = prefs.edit().putInt("countdown", v).apply()

    private fun prefMic(): Boolean = prefs.getBoolean("mic", true)
    private fun setPrefMic(v: Boolean) = prefs.edit().putBoolean("mic", v).apply()

    private fun selectedDimensions(): Pair<Int, Int> {
        val landscape = resources.displayMetrics.widthPixels > resources.displayMetrics.heightPixels
        val (shortSide, longSide) = when (prefRes()) {
            "720p" -> 720 to 1280
            "1440p" -> 1440 to 2560
            "4K" -> 2160 to 3840
            else -> 1080 to 1920
        }
        return if (landscape) longSide to shortSide else shortSide to longSide
    }

    private fun prefBitrate(): Int {
        val base = when (prefRes()) {
            "720p" -> 4_500_000
            "1440p" -> 14_000_000
            "4K" -> 24_000_000
            else -> 8_000_000
        }
        return when (prefQuality()) {
            "Med" -> (base * 0.7).toInt()
            "Ultra" -> (base * 1.45).toInt()
            else -> base
        }
    }

    private fun palette(): Palette = if (isDark()) {
        Palette(
            isDark = true,
            bg = Color.parseColor("#111318"),
            surface = Color.parseColor("#191D24"),
            panel = Color.parseColor("#222833"),
            border = Color.parseColor("#2B3240"),
            accent = Color.parseColor("#6C63FF"),
            teal = Color.parseColor("#00C9A7"),
            rec = Color.parseColor("#FF4545"),
            text = Color.parseColor("#F4F5F7"),
            muted = Color.parseColor("#A3AAB5")
        )
    } else {
        Palette(
            isDark = false,
            bg = Color.parseColor("#F4F6F9"),
            surface = Color.parseColor("#FFFFFF"),
            panel = Color.parseColor("#EAEFF5"),
            border = Color.parseColor("#D5DCE6"),
            accent = Color.parseColor("#5B52EE"),
            teal = Color.parseColor("#009E82"),
            rec = Color.parseColor("#E03131"),
            text = Color.parseColor("#111318"),
            muted = Color.parseColor("#5A6475")
        )
    }

    // ---- Shell (Top Bar + Fit-to-Screen Body + 5-Tab Bottom Bar) ----
    private fun buildShell() {
        rootView = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            layoutParams = LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                LinearLayout.LayoutParams.MATCH_PARENT
            )
        }

        ViewCompat.setOnApplyWindowInsetsListener(rootView) { view, insets ->
            val bars = insets.getInsets(WindowInsetsCompat.Type.systemBars())
            view.setPadding(bars.left, bars.top, bars.right, bars.bottom)
            insets
        }

        // Fixed compact top bar (52dp)
        headerBar = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            setPadding(dp(14), dp(8), dp(14), dp(8))
            layoutParams = LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                dp(52)
            )
        }

        val logoView = ImageView(this).apply {
            setImageResource(R.drawable.ic_sr_logo)
            layoutParams = LinearLayout.LayoutParams(dp(30), dp(30)).apply {
                marginEnd = dp(10)
            }
        }
        headerTitle = TextView(this).apply {
            textSize = 18f
            typeface = Typeface.DEFAULT_BOLD
            layoutParams = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f)
        }
        headerThemeBtn = ImageView(this).apply {
            scaleType = ImageView.ScaleType.CENTER_INSIDE
            setPadding(dp(8), dp(8), dp(8), dp(8))
            layoutParams = LinearLayout.LayoutParams(dp(36), dp(36))
            setOnClickListener { setDark(!isDark()) }
        }
        headerBar.addView(logoView)
        headerBar.addView(headerTitle)
        headerBar.addView(headerThemeBtn)

        // Fit-to-screen content frame (NO ScrollView!)
        contentFrame = FrameLayout(this).apply {
            clipChildren = true
            setPadding(dp(12), dp(10), dp(12), dp(10))
            layoutParams = LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                0,
                1f
            )
        }

        // Fixed 5-tab bottom navigation bar (62dp)
        bottomNavBar = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            layoutParams = LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                dp(62)
            )
        }

        rootView.addView(headerBar)
        rootView.addView(contentFrame)
        rootView.addView(bottomNavBar)
        setContentView(rootView)
    }

    private fun renderShell() {
        val p = palette()
        rootView.setBackgroundColor(p.bg)
        window.statusBarColor = p.surface
        window.navigationBarColor = p.surface
        WindowInsetsControllerCompat(window, rootView).apply {
            isAppearanceLightStatusBars = !p.isDark
            isAppearanceLightNavigationBars = !p.isDark
        }

        headerBar.background = edgeBorderDrawable(p.surface, p.border, topBorder = false, bottomBorder = true)
        headerTitle.text = activeTab.title
        headerTitle.setTextColor(p.text)
        headerThemeBtn.setImageResource(if (p.isDark) R.drawable.ic_sun else R.drawable.ic_moon)
        headerThemeBtn.imageTintList = ColorStateList.valueOf(p.text)
        headerThemeBtn.background = roundedRect(p.panel, 10, p.border, 1)

        renderBottomNav(p)
        renderActiveTab()
    }

    private fun renderBottomNav(p: Palette) {
        bottomNavBar.removeAllViews()
        bottomNavBar.background = edgeBorderDrawable(p.surface, p.border, topBorder = true, bottomBorder = false)

        val tabs = listOf(
            StudioTab.HOME to R.drawable.ic_nav_home,
            StudioTab.RECORD to R.drawable.ic_nav_record,
            StudioTab.VIDEOS to R.drawable.ic_nav_videos,
            StudioTab.TOOLS to R.drawable.ic_nav_tools,
            StudioTab.SETTINGS to R.drawable.ic_nav_settings
        )

        tabs.forEach { (tab, iconRes) ->
            val selected = tab == activeTab
            val tint = if (selected) p.accent else p.muted
            val item = LinearLayout(this).apply {
                orientation = LinearLayout.VERTICAL
                gravity = Gravity.CENTER_HORIZONTAL or Gravity.CENTER_VERTICAL
                layoutParams = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.MATCH_PARENT, 1f)
                setOnClickListener {
                    if (activeTab != tab) {
                        activeTab = tab
                        renderShell()
                    }
                }
            }
            val bar = View(this).apply {
                background = roundedRect(if (selected) p.accent else Color.TRANSPARENT, 2)
                layoutParams = LinearLayout.LayoutParams(dp(28), dp(3)).apply {
                    bottomMargin = dp(5)
                }
            }
            val icon = ImageView(this).apply {
                setImageResource(iconRes)
                imageTintList = ColorStateList.valueOf(tint)
                layoutParams = LinearLayout.LayoutParams(dp(21), dp(21))
            }
            val label = TextView(this).apply {
                text = tab.title
                textSize = 10.5f
                typeface = if (selected) Typeface.DEFAULT_BOLD else Typeface.DEFAULT
                setTextColor(tint)
                setPadding(0, dp(3), 0, 0)
                maxLines = 1
            }
            item.addView(bar)
            item.addView(icon)
            item.addView(label)
            bottomNavBar.addView(item)
        }
    }

    private fun renderActiveTab() {
        liveTimerText = null
        liveStatusText = null
        liveStatusDot = null
        contentFrame.removeAllViews()
        val p = palette()
        val view = when (activeTab) {
            StudioTab.HOME -> buildHomeView(p)
            StudioTab.RECORD -> buildRecordView(p)
            StudioTab.VIDEOS -> buildVideosView(p)
            StudioTab.TOOLS -> buildToolsView(p)
            StudioTab.SETTINGS -> buildSettingsView(p)
        }
        contentFrame.addView(
            view,
            FrameLayout.LayoutParams(
                FrameLayout.LayoutParams.MATCH_PARENT,
                FrameLayout.LayoutParams.MATCH_PARENT
            )
        )
    }

    // ---- HOME TAB (Zero-scroll, icon-first layout matching Web Studio) ----
    private fun buildHomeView(p: Palette): View {
        val videos = queryMedia(isVideo = true)
        val shots = queryMedia(isVideo = false)
        val latest = videos.firstOrNull() ?: shots.firstOrNull()
        val totalMediaBytes = videos.sumOf { it.sizeBytes } + shots.sumOf { it.sizeBytes }

        val wrapper = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
        }

        // 1. Compact Hero Card
        val heroCard = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            background = roundedRect(p.surface, 16, p.border, 1)
            setPadding(dp(12), dp(12), dp(12), dp(12))
            layoutParams = LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                LinearLayout.LayoutParams.WRAP_CONTENT
            )
        }

        val heroTop = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
        }
        val emblemBox = FrameLayout(this).apply {
            background = roundedRect(p.panel, 12, p.border, 1)
            layoutParams = LinearLayout.LayoutParams(dp(46), dp(46)).apply { marginEnd = dp(12) }
        }
        emblemBox.addView(ImageView(this).apply {
            setImageResource(R.drawable.ic_sr_logo)
            layoutParams = FrameLayout.LayoutParams(dp(34), dp(34), Gravity.CENTER)
        })

        val heroCopy = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            layoutParams = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f)
        }
        heroCopy.addView(TextView(this).apply {
            text = "SR Master Studio"
            textSize = 17.5f
            typeface = Typeface.DEFAULT_BOLD
            setTextColor(p.text)
            maxLines = 1
        })
        heroCopy.addView(TextView(this).apply {
            text = "${prefRes().uppercase(Locale.ROOT)} · ${prefFps()} FPS · MP4"
            textSize = 11f
            typeface = Typeface.MONOSPACE
            setTextColor(p.muted)
            setPadding(0, dp(2), 0, 0)
            maxLines = 1
        })
        heroTop.addView(emblemBox)
        heroTop.addView(heroCopy)
        heroCard.addView(heroTop)

        val heroBtns = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            layoutParams = LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                dp(40)
            ).apply { topMargin = dp(10) }
        }
        val recBtn = iconButton(
            label = if (RecordingState.isRecording) "Live Console" else "Record",
            iconRes = R.drawable.ic_videocam,
            bgColor = if (RecordingState.isRecording) p.rec else p.accent,
            textColor = Color.WHITE,
            borderColor = null
        ) {
            if (RecordingState.isRecording) {
                activeTab = StudioTab.RECORD
                renderShell()
            } else {
                startRecordFlow()
            }
        }
        recBtn.layoutParams = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.MATCH_PARENT, 1f).apply {
            marginEnd = dp(4)
        }
        val shotBtn = iconButton(
            label = "Screenshot",
            iconRes = R.drawable.ic_camera,
            bgColor = p.panel,
            textColor = p.text,
            borderColor = p.border
        ) { startScreenshotFlow() }
        shotBtn.layoutParams = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.MATCH_PARENT, 1f).apply {
            marginStart = dp(4)
        }
        heroBtns.addView(recBtn)
        heroBtns.addView(shotBtn)
        heroCard.addView(heroBtns)
        wrapper.addView(heroCard)

        // 2. Compact 4-Stat Icon Strip
        val statsRow = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            layoutParams = LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                LinearLayout.LayoutParams.WRAP_CONTENT
            ).apply { topMargin = dp(10) }
        }
        statsRow.addView(miniStatCard(R.drawable.ic_videocam, p.accent, videos.size.toString(), "Videos", p, marginEnd = true) {
            showVideosFilter = true; activeTab = StudioTab.VIDEOS; renderShell()
        })
        statsRow.addView(miniStatCard(R.drawable.ic_storage, p.teal, formatBytes(totalMediaBytes), "Used", p, marginStart = true, marginEnd = true) {
            activeTab = StudioTab.TOOLS; renderShell()
        })
        statsRow.addView(miniStatCard(R.drawable.ic_nav_settings, Color.parseColor("#38BDF8"), prefRes().uppercase(Locale.ROOT), "${prefFps()} FPS", p, marginStart = true, marginEnd = true) {
            activeTab = StudioTab.SETTINGS; renderShell()
        })
        statsRow.addView(miniStatCard(R.drawable.ic_mic, p.rec, if (prefMic()) "ON" else "OFF", "Mic", p, marginStart = true) {
            setPrefMic(!prefMic()); renderActiveTab()
        })
        wrapper.addView(statsRow)

        // 3. 3x2 Icon Action Grid (fills remaining height cleanly, zero scroll)
        val gridWrap = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            layoutParams = LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                0,
                1f
            ).apply { topMargin = dp(10); bottomMargin = dp(10) }
        }
        val rowA = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            layoutParams = LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, 0, 1f).apply {
                bottomMargin = dp(4)
            }
        }
        val rowB = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            layoutParams = LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, 0, 1f).apply {
                topMargin = dp(4)
            }
        }

        rowA.addView(homeIconTile(R.drawable.ic_nav_record, p.accent, "Screen", p, marginEnd = true) {
            activeTab = StudioTab.RECORD; renderShell()
        })
        rowA.addView(homeIconTile(R.drawable.ic_mic, p.teal, if (prefMic()) "Mic On" else "Mic Off", p, marginStart = true, marginEnd = true) {
            setPrefMic(!prefMic()); renderActiveTab()
        })
        rowA.addView(homeIconTile(R.drawable.ic_camera, Color.parseColor("#F59E0B"), "Shots", p, marginStart = true) {
            showVideosFilter = false; activeTab = StudioTab.VIDEOS; renderShell()
        })

        rowB.addView(homeIconTile(R.drawable.ic_nav_videos, Color.parseColor("#38BDF8"), "Library", p, marginEnd = true) {
            showVideosFilter = true; activeTab = StudioTab.VIDEOS; renderShell()
        })
        rowB.addView(homeIconTile(R.drawable.ic_nav_tools, p.rec, "Tools", p, marginStart = true, marginEnd = true) {
            activeTab = StudioTab.TOOLS; renderShell()
        })
        rowB.addView(homeIconTile(R.drawable.ic_nav_settings, Color.parseColor("#818CF8"), "Settings", p, marginStart = true) {
            activeTab = StudioTab.SETTINGS; renderShell()
        })

        gridWrap.addView(rowA)
        gridWrap.addView(rowB)
        wrapper.addView(gridWrap)

        // 4. Compact Last Capture Strip
        val lastStrip = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            background = roundedRect(p.surface, 14, p.border, 1)
            setPadding(dp(12), dp(10), dp(12), dp(10))
            layoutParams = LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                LinearLayout.LayoutParams.WRAP_CONTENT
            )
            setOnClickListener {
                if (latest != null) openMedia(latest) else startRecordFlow()
            }
        }
        val playBadge = FrameLayout(this).apply {
            background = roundedRect(Color.argb(38, Color.red(p.accent), Color.green(p.accent), Color.blue(p.accent)), 10)
            layoutParams = LinearLayout.LayoutParams(dp(36), dp(36)).apply { marginEnd = dp(10) }
        }
        playBadge.addView(ImageView(this).apply {
            setImageResource(if (latest != null) R.drawable.ic_play else R.drawable.ic_videocam)
            imageTintList = ColorStateList.valueOf(p.accent)
            layoutParams = FrameLayout.LayoutParams(dp(18), dp(18), Gravity.CENTER)
        })
        val lastCopy = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            layoutParams = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f)
        }
        lastCopy.addView(TextView(this).apply {
            text = latest?.name ?: "No recordings yet"
            textSize = 12f
            typeface = Typeface.DEFAULT_BOLD
            setTextColor(p.text)
            maxLines = 1
            ellipsize = TextUtils.TruncateAt.MIDDLE
        })
        lastCopy.addView(TextView(this).apply {
            text = if (latest != null) {
                val meta = if (latest.isVideo) formatDuration(latest.durationMs) else "PNG"
                "$meta · ${formatBytes(latest.sizeBytes)}"
            } else {
                "Tap to start your first capture"
            }
            textSize = 10.5f
            typeface = Typeface.MONOSPACE
            setTextColor(p.muted)
            maxLines = 1
        })
        lastStrip.addView(playBadge)
        lastStrip.addView(lastCopy)
        wrapper.addView(lastStrip)

        return wrapper
    }

    private fun miniStatCard(
        iconRes: Int,
        tint: Int,
        value: String,
        label: String,
        p: Palette,
        marginStart: Boolean = false,
        marginEnd: Boolean = false,
        onClick: () -> Unit
    ): View = LinearLayout(this).apply {
        orientation = LinearLayout.VERTICAL
        background = roundedRect(p.surface, 12, p.border, 1)
        setPadding(dp(8), dp(9), dp(8), dp(9))
        layoutParams = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f).apply {
            if (marginStart) this.marginStart = dp(3)
            if (marginEnd) this.marginEnd = dp(3)
        }
        setOnClickListener { onClick() }
        addView(ImageView(this@MainActivity).apply {
            setImageResource(iconRes)
            imageTintList = ColorStateList.valueOf(tint)
            layoutParams = LinearLayout.LayoutParams(dp(15), dp(15))
        })
        addView(TextView(this@MainActivity).apply {
            text = value
            textSize = 13f
            typeface = Typeface.DEFAULT_BOLD
            setTextColor(p.text)
            setPadding(0, dp(5), 0, dp(1))
            maxLines = 1
        })
        addView(TextView(this@MainActivity).apply {
            text = label
            textSize = 10f
            setTextColor(p.muted)
            maxLines = 1
        })
    }

    private fun homeIconTile(
        iconRes: Int,
        tint: Int,
        label: String,
        p: Palette,
        marginStart: Boolean = false,
        marginEnd: Boolean = false,
        onClick: () -> Unit
    ): View = LinearLayout(this).apply {
        orientation = LinearLayout.VERTICAL
        gravity = Gravity.CENTER
        background = roundedRect(p.surface, 16, p.border, 1)
        setPadding(dp(8), dp(10), dp(8), dp(10))
        layoutParams = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.MATCH_PARENT, 1f).apply {
            if (marginStart) this.marginStart = dp(4)
            if (marginEnd) this.marginEnd = dp(4)
        }
        setOnClickListener { onClick() }
        val badge = FrameLayout(this@MainActivity).apply {
            background = roundedRect(Color.argb(34, Color.red(tint), Color.green(tint), Color.blue(tint)), 14)
            layoutParams = LinearLayout.LayoutParams(dp(44), dp(44)).apply { bottomMargin = dp(8) }
        }
        badge.addView(ImageView(this@MainActivity).apply {
            setImageResource(iconRes)
            imageTintList = ColorStateList.valueOf(tint)
            layoutParams = FrameLayout.LayoutParams(dp(22), dp(22), Gravity.CENTER)
        })
        addView(badge)
        addView(TextView(this@MainActivity).apply {
            text = label
            textSize = 12f
            typeface = Typeface.DEFAULT_BOLD
            setTextColor(p.text)
            maxLines = 1
        })
    }

    // ---- RECORD TAB (Live console, fit-to-screen) ----
    private fun buildRecordView(p: Palette): View {
        val wrapper = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }

        // Status / Timer Monitor Card
        val monitorCard = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            gravity = Gravity.CENTER
            background = roundedRect(p.surface, 18, p.border, 1)
            setPadding(dp(18), dp(16), dp(18), dp(16))
            layoutParams = LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                0,
                1.3f
            )
        }

        val badgeRow = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
        }
        val dot = View(this).apply {
            background = roundedRect(p.teal, 6)
            layoutParams = LinearLayout.LayoutParams(dp(10), dp(10)).apply { marginEnd = dp(8) }
        }
        val statusTv = TextView(this).apply {
            textSize = 12.5f
            typeface = Typeface.DEFAULT_BOLD
            setTextColor(p.text)
        }
        liveStatusDot = dot
        liveStatusText = statusTv
        badgeRow.addView(dot)
        badgeRow.addView(statusTv)

        val timerTv = TextView(this).apply {
            textSize = 42f
            typeface = Typeface.create(Typeface.MONOSPACE, Typeface.BOLD)
            setTextColor(p.text)
            setPadding(0, dp(10), 0, dp(6))
        }
        liveTimerText = timerTv

        val profileTv = TextView(this).apply {
            text = "${prefRes()} · ${prefFps()} FPS · ${prefQuality()} · ${if (prefMic()) "Mic ON" else "Muted"}"
            textSize = 11.5f
            typeface = Typeface.MONOSPACE
            setTextColor(p.muted)
        }

        monitorCard.addView(badgeRow)
        monitorCard.addView(timerTv)
        monitorCard.addView(profileTv)
        updateLiveReadout()

        // Quick Controls Card
        val optionsCard = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            gravity = Gravity.CENTER_VERTICAL
            background = roundedRect(p.surface, 16, p.border, 1)
            setPadding(dp(14), dp(12), dp(14), dp(12))
            layoutParams = LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                0,
                0.95f
            ).apply { topMargin = dp(10) }
        }
        optionsCard.addView(sectionLabel("Resolution", p))
        optionsCard.addView(chipRow(listOf("720p", "1080p", "1440p", "4K"), prefRes(), p) {
            setPrefRes(it); renderActiveTab()
        })
        optionsCard.addView(sectionLabel("Frame Rate", p, topPad = 10))
        optionsCard.addView(chipRow(listOf("24", "30", "60"), prefFps().toString(), p) {
            setPrefFps(it.toInt()); renderActiveTab()
        })
        optionsCard.addView(sectionLabel("Audio & Timer", p, topPad = 10))
        val micRow = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
        val micBtn = chipButton(if (prefMic()) "Mic: ON" else "Mic: OFF", prefMic(), p) {
            setPrefMic(!prefMic()); renderActiveTab()
        }
        val cdBtn = chipButton("Delay: ${prefCountdown()}s", prefCountdown() > 0, p) {
            val next = when (prefCountdown()) { 0 -> 3; 3 -> 5; 5 -> 10; else -> 0 }
            setPrefCountdown(next); renderActiveTab()
        }
        micBtn.layoutParams = LinearLayout.LayoutParams(0, dp(36), 1f).apply { marginEnd = dp(6) }
        cdBtn.layoutParams = LinearLayout.LayoutParams(0, dp(36), 1f).apply { marginStart = dp(6) }
        micRow.addView(micBtn)
        micRow.addView(cdBtn)
        optionsCard.addView(micRow)

        // Transport Buttons Row
        val transportRow = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            layoutParams = LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                dp(54)
            ).apply { topMargin = dp(12) }
        }

        if (RecordingState.isRecording) {
            val pauseBtn = iconButton(
                label = if (RecordingState.isPaused) "Resume" else "Pause",
                iconRes = if (RecordingState.isPaused) R.drawable.ic_play else R.drawable.ic_pause,
                bgColor = p.panel,
                textColor = p.text,
                borderColor = p.border
            ) {
                val act = if (RecordingState.isPaused) ScreenRecordService.ACTION_RESUME else ScreenRecordService.ACTION_PAUSE
                startService(Intent(this, ScreenRecordService::class.java).apply { action = act })
            }
            pauseBtn.layoutParams = LinearLayout.LayoutParams(0, dp(50), 1f).apply { marginEnd = dp(6) }

            val stopBtn = iconButton(
                label = "Stop & Save",
                iconRes = R.drawable.ic_stop,
                bgColor = p.rec,
                textColor = Color.WHITE,
                borderColor = null
            ) {
                startService(Intent(this, ScreenRecordService::class.java).apply { action = ScreenRecordService.ACTION_STOP })
            }
            stopBtn.layoutParams = LinearLayout.LayoutParams(0, dp(50), 1.3f).apply { marginStart = dp(6) }

            transportRow.addView(pauseBtn)
            transportRow.addView(stopBtn)
        } else {
            val startBtn = iconButton(
                label = if (countdownRemaining > 0) "Starting in ${countdownRemaining}s..." else "Start Recording",
                iconRes = R.drawable.ic_videocam,
                bgColor = p.accent,
                textColor = Color.WHITE,
                borderColor = null
            ) {
                if (countdownRemaining > 0) {
                    countdownRemaining = 0
                    mainHandler.removeCallbacks(countdownRunnable)
                    renderActiveTab()
                } else {
                    startRecordFlow()
                }
            }
            startBtn.layoutParams = LinearLayout.LayoutParams(0, dp(50), 1.7f).apply { marginEnd = dp(6) }

            val shotBtn = iconButton(
                label = "Shot",
                iconRes = R.drawable.ic_camera,
                bgColor = p.panel,
                textColor = p.text,
                borderColor = p.border
            ) { startScreenshotFlow() }
            shotBtn.layoutParams = LinearLayout.LayoutParams(0, dp(50), 0.9f).apply { marginStart = dp(6) }

            transportRow.addView(startBtn)
            transportRow.addView(shotBtn)
        }

        wrapper.addView(monitorCard)
        wrapper.addView(optionsCard)
        wrapper.addView(transportRow)
        return wrapper
    }

    private fun updateLiveReadout() {
        val p = palette()
        val dotColor = when {
            countdownRemaining > 0 -> p.accent
            RecordingState.isRecording && RecordingState.isPaused -> Color.parseColor("#F59E0B")
            RecordingState.isRecording -> p.rec
            else -> p.teal
        }
        liveStatusDot?.background = roundedRect(dotColor, 6)
        liveStatusText?.text = when {
            countdownRemaining > 0 -> "Starting in ${countdownRemaining}s"
            RecordingState.isRecording && RecordingState.isPaused -> "PAUSED"
            RecordingState.isRecording -> "RECORDING"
            else -> RecordingState.statusMessage.uppercase(Locale.ROOT)
        }
        val secs = RecordingState.elapsedSeconds
        val hh = secs / 3600
        val mm = (secs % 3600) / 60
        val ss = secs % 60
        liveTimerText?.text = if (countdownRemaining > 0) {
            "00:00:%02d".format(Locale.ROOT, countdownRemaining)
        } else {
            "%02d:%02d:%02d".format(Locale.ROOT, hh, mm, ss)
        }
    }

    // ---- VIDEOS TAB (Real MediaStore library, paginated 4/page — ZERO SCROLL) ----
    private fun buildVideosView(p: Palette): View {
        val allItems = queryMedia(isVideo = showVideosFilter)
        val totalPages = ((allItems.size - 1).coerceAtLeast(0) / ITEMS_PER_PAGE) + 1
        mediaPage = mediaPage.coerceIn(0, totalPages - 1)
        val pageItems = allItems.drop(mediaPage * ITEMS_PER_PAGE).take(ITEMS_PER_PAGE)

        val wrapper = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }

        // Filter & Pagination Header
        val topBar = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            layoutParams = LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                dp(40)
            ).apply { bottomMargin = dp(8) }
        }
        val vidCount = queryMedia(isVideo = true).size
        val shotCount = queryMedia(isVideo = false).size
        val vidTab = chipButton("Videos ($vidCount)", showVideosFilter, p) {
            showVideosFilter = true; mediaPage = 0; renderActiveTab()
        }
        val shotTab = chipButton("Shots ($shotCount)", !showVideosFilter, p) {
            showVideosFilter = false; mediaPage = 0; renderActiveTab()
        }
        vidTab.layoutParams = LinearLayout.LayoutParams(0, dp(34), 1f).apply { marginEnd = dp(5) }
        shotTab.layoutParams = LinearLayout.LayoutParams(0, dp(34), 1f).apply { marginStart = dp(5) }
        topBar.addView(vidTab)
        topBar.addView(shotTab)
        wrapper.addView(topBar)

        // List area (4 equal weighted slots — zero scroll!)
        val listContainer = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            layoutParams = LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                0,
                1f
            )
        }

        if (pageItems.isEmpty()) {
            val emptyCard = LinearLayout(this).apply {
                orientation = LinearLayout.VERTICAL
                gravity = Gravity.CENTER
                background = roundedRect(p.surface, 16, p.border, 1)
                setPadding(dp(20), dp(20), dp(20), dp(20))
                layoutParams = LinearLayout.LayoutParams(
                    LinearLayout.LayoutParams.MATCH_PARENT,
                    LinearLayout.LayoutParams.MATCH_PARENT
                )
            }
            emptyCard.addView(ImageView(this).apply {
                setImageResource(if (showVideosFilter) R.drawable.ic_videocam else R.drawable.ic_camera)
                imageTintList = ColorStateList.valueOf(p.muted)
                layoutParams = LinearLayout.LayoutParams(dp(36), dp(36))
            })
            emptyCard.addView(TextView(this).apply {
                text = if (showVideosFilter) "No recordings yet" else "No screenshots yet"
                textSize = 15f
                typeface = Typeface.DEFAULT_BOLD
                setTextColor(p.text)
                setPadding(0, dp(10), 0, dp(4))
            })
            emptyCard.addView(TextView(this).apply {
                text = "Tap below to capture your first ${if (showVideosFilter) "video" else "screenshot"}."
                textSize = 12f
                setTextColor(p.muted)
                setPadding(0, 0, 0, dp(14))
            })
            val cta = iconButton(
                label = if (showVideosFilter) "Quick Record" else "Take Screenshot",
                iconRes = if (showVideosFilter) R.drawable.ic_videocam else R.drawable.ic_camera,
                bgColor = p.accent,
                textColor = Color.WHITE,
                borderColor = null
            ) {
                if (showVideosFilter) startRecordFlow() else startScreenshotFlow()
            }
            cta.layoutParams = LinearLayout.LayoutParams(dp(200), dp(42))
            emptyCard.addView(cta)
            listContainer.addView(emptyCard)
        } else {
            for (i in 0 until ITEMS_PER_PAGE) {
                val item = pageItems.getOrNull(i)
                if (item != null) {
                    listContainer.addView(buildMediaRow(item, p))
                } else {
                    listContainer.addView(View(this).apply {
                        layoutParams = LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, 0, 1f)
                    })
                }
            }
        }
        wrapper.addView(listContainer)

        // Compact Pagination Bar
        if (allItems.size > ITEMS_PER_PAGE) {
            val pager = LinearLayout(this).apply {
                orientation = LinearLayout.HORIZONTAL
                gravity = Gravity.CENTER_VERTICAL
                layoutParams = LinearLayout.LayoutParams(
                    LinearLayout.LayoutParams.MATCH_PARENT,
                    dp(38)
                ).apply { topMargin = dp(8) }
            }
            val prevBtn = chipButton("Prev", false, p) {
                if (mediaPage > 0) { mediaPage--; renderActiveTab() }
            }
            val pageInfo = TextView(this).apply {
                text = "Page ${mediaPage + 1} / $totalPages"
                textSize = 11.5f
                typeface = Typeface.MONOSPACE
                gravity = Gravity.CENTER
                setTextColor(p.muted)
                layoutParams = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f)
            }
            val nextBtn = chipButton("Next", false, p) {
                if (mediaPage < totalPages - 1) { mediaPage++; renderActiveTab() }
            }
            prevBtn.layoutParams = LinearLayout.LayoutParams(dp(78), dp(34))
            nextBtn.layoutParams = LinearLayout.LayoutParams(dp(78), dp(34))
            pager.addView(prevBtn)
            pager.addView(pageInfo)
            pager.addView(nextBtn)
            wrapper.addView(pager)
        }

        return wrapper
    }

    private fun buildMediaRow(item: MediaItem, p: Palette): View {
        val row = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            background = roundedRect(p.surface, 14, p.border, 1)
            setPadding(dp(12), dp(8), dp(8), dp(8))
            layoutParams = LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                0,
                1f
            ).apply { bottomMargin = dp(8) }
        }

        val info = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            layoutParams = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f)
            setOnClickListener { openMedia(item) }
        }
        info.addView(TextView(this).apply {
            text = item.name
            textSize = 12.5f
            typeface = Typeface.DEFAULT_BOLD
            setTextColor(p.text)
            maxLines = 1
            ellipsize = TextUtils.TruncateAt.MIDDLE
        })
        val dur = if (item.isVideo) "${formatDuration(item.durationMs)} · " else "PNG · "
        info.addView(TextView(this).apply {
            text = "$dur${formatBytes(item.sizeBytes)}"
            textSize = 11f
            typeface = Typeface.MONOSPACE
            setTextColor(p.muted)
            setPadding(0, dp(2), 0, 0)
        })

        row.addView(info)
        row.addView(miniIconAction(R.drawable.ic_play, p.accent, p.panel) { openMedia(item) })
        row.addView(miniIconAction(R.drawable.ic_share, p.teal, p.panel) { shareMedia(item) })
        row.addView(miniIconAction(R.drawable.ic_delete, p.rec, p.panel) { confirmDelete(item) })
        return row
    }

    // ---- TOOLS TAB (2x2 Fit-to-Screen Utility Grid, zero scroll) ----
    private fun buildToolsView(p: Palette): View {
        val wrapper = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }

        val row1 = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            layoutParams = LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, 0, 1f).apply {
                bottomMargin = dp(10)
            }
        }
        val row2 = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            layoutParams = LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, 0, 1f)
        }

        row1.addView(toolCard(
            title = "Screen Shot",
            subtitle = "Capture full display as PNG to Pictures/SRMaster",
            iconRes = R.drawable.ic_camera,
            accent = p.teal,
            p = p,
            marginEnd = true
        ) { startScreenshotFlow() })

        row1.addView(toolCard(
            title = "Floating Tools",
            subtitle = "Show floating control button & live marking pen",
            iconRes = R.drawable.ic_draw,
            accent = p.accent,
            p = p,
            marginStart = true
        ) {
            if (Settings.canDrawOverlays(this)) {
                FloatingOverlayService.toggleTools(this)
                toast("Floating tools toggled")
            } else {
                promptOverlayPermission {
                    toast("Enable permission, then tap Floating Tools again")
                }
            }
        })

        val (freeBytes, totalBytes) = deviceStorageStats()
        row2.addView(toolCard(
            title = "Storage Check",
            subtitle = "${formatGb(freeBytes)} free of ${formatGb(totalBytes)}",
            iconRes = R.drawable.ic_storage,
            accent = Color.parseColor("#F59E0B"),
            p = p,
            marginEnd = true
        ) {
            val v = queryMedia(true).sumOf { it.sizeBytes }
            val s = queryMedia(false).sumOf { it.sizeBytes }
            AlertDialog.Builder(this)
                .setTitle("SR Master Storage")
                .setMessage("Videos: ${formatBytes(v)}\nScreenshots: ${formatBytes(s)}\nDevice Free: ${formatGb(freeBytes)} / ${formatGb(totalBytes)}")
                .setPositiveButton("OK", null)
                .show()
        })

        row2.addView(toolCard(
            title = "Share Latest",
            subtitle = "Send your newest recording or screenshot",
            iconRes = R.drawable.ic_share,
            accent = p.rec,
            p = p,
            marginStart = true
        ) {
            val latest = queryMedia(true).firstOrNull() ?: queryMedia(false).firstOrNull()
            if (latest != null) shareMedia(latest) else toast("No captures saved yet")
        })

        wrapper.addView(row1)
        wrapper.addView(row2)
        return wrapper
    }

    private fun toolCard(
        title: String,
        subtitle: String,
        iconRes: Int,
        accent: Int,
        p: Palette,
        marginStart: Boolean = false,
        marginEnd: Boolean = false,
        onClick: () -> Unit
    ): View {
        val card = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            gravity = Gravity.CENTER_VERTICAL
            background = roundedRect(p.surface, 18, p.border, 1)
            setPadding(dp(16), dp(16), dp(16), dp(16))
            layoutParams = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.MATCH_PARENT, 1f).apply {
                if (marginStart) this.marginStart = dp(5)
                if (marginEnd) this.marginEnd = dp(5)
            }
            setOnClickListener { onClick() }
        }
        val iconBox = FrameLayout(this).apply {
            background = roundedRect(Color.argb(38, Color.red(accent), Color.green(accent), Color.blue(accent)), 12)
            layoutParams = LinearLayout.LayoutParams(dp(44), dp(44)).apply { bottomMargin = dp(12) }
        }
        iconBox.addView(ImageView(this).apply {
            setImageResource(iconRes)
            imageTintList = ColorStateList.valueOf(accent)
            layoutParams = FrameLayout.LayoutParams(dp(22), dp(22), Gravity.CENTER)
        })
        card.addView(iconBox)
        card.addView(TextView(this).apply {
            text = title
            textSize = 15f
            typeface = Typeface.DEFAULT_BOLD
            setTextColor(p.text)
        })
        card.addView(TextView(this).apply {
            text = subtitle
            textSize = 11.5f
            setTextColor(p.muted)
            setPadding(0, dp(5), 0, 0)
            maxLines = 3
        })
        return card
    }

    // ---- SETTINGS TAB (Compact Fit-to-Screen Preferences, zero scroll) ----
    private fun buildSettingsView(p: Palette): View {
        val wrapper = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }

        val card = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            gravity = Gravity.CENTER_VERTICAL
            background = roundedRect(p.surface, 18, p.border, 1)
            setPadding(dp(16), dp(14), dp(16), dp(14))
            layoutParams = LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                0,
                1f
            )
        }

        card.addView(sectionLabel("Video Resolution", p))
        card.addView(chipRow(listOf("720p", "1080p", "1440p", "4K"), prefRes(), p) {
            setPrefRes(it); renderActiveTab()
        })

        card.addView(sectionLabel("Frame Rate (FPS)", p, topPad = 14))
        card.addView(chipRow(listOf("15", "24", "30", "60"), prefFps().toString(), p) {
            setPrefFps(it.toInt()); renderActiveTab()
        })

        card.addView(sectionLabel("Video Quality", p, topPad = 14))
        card.addView(chipRow(listOf("Med", "High", "Ultra"), prefQuality(), p) {
            setPrefQuality(it); renderActiveTab()
        })

        card.addView(sectionLabel("Recording Countdown", p, topPad = 14))
        card.addView(chipRow(listOf("0s", "3s", "5s", "10s"), "${prefCountdown()}s", p) {
            setPrefCountdown(it.removeSuffix("s").toInt()); renderActiveTab()
        })

        card.addView(sectionLabel("Audio & Appearance", p, topPad = 14))
        val toggleRow = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
        val micBtn = chipButton(if (prefMic()) "Mic: Enabled" else "Mic: Muted", prefMic(), p) {
            setPrefMic(!prefMic()); renderActiveTab()
        }
        val themeBtn = chipButton(if (p.isDark) "Theme: Dark" else "Theme: Light", p.isDark, p) {
            setDark(!p.isDark)
        }
        micBtn.layoutParams = LinearLayout.LayoutParams(0, dp(38), 1f).apply { marginEnd = dp(6) }
        themeBtn.layoutParams = LinearLayout.LayoutParams(0, dp(38), 1f).apply { marginStart = dp(6) }
        toggleRow.addView(micBtn)
        toggleRow.addView(themeBtn)
        card.addView(toggleRow)

        val footer = TextView(this).apply {
            text = "SR Master v1.0.0 · Developed by Mosaddaq\nH.264 MP4 · AAC 48kHz · API 26–35"
            textSize = 11f
            typeface = Typeface.MONOSPACE
            gravity = Gravity.CENTER
            setTextColor(p.muted)
            setPadding(0, dp(10), 0, dp(2))
        }

        wrapper.addView(card)
        wrapper.addView(footer)
        return wrapper
    }

    // ---- Capture Flows ----
    private fun startRecordFlow() {
        pendingAction = ACTION_REQ_RECORD
        val needed = mutableListOf<String>()
        if (prefMic() && !hasMicPermission()) needed += Manifest.permission.RECORD_AUDIO
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU &&
            ContextCompat.checkSelfPermission(this, Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED
        ) {
            needed += Manifest.permission.POST_NOTIFICATIONS
        }
        if (needed.isNotEmpty()) {
            permissionLauncher.launch(needed.toTypedArray())
        } else {
            val cd = prefCountdown()
            if (cd > 0) {
                countdownRemaining = cd
                activeTab = StudioTab.RECORD
                renderShell()
                mainHandler.removeCallbacks(countdownRunnable)
                mainHandler.postDelayed(countdownRunnable, 1000L)
            } else {
                launchProjectionConsent()
            }
        }
    }

    private fun startScreenshotFlow() {
        pendingAction = ACTION_REQ_SCREENSHOT
        val needed = mutableListOf<String>()
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU &&
            ContextCompat.checkSelfPermission(this, Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED
        ) {
            needed += Manifest.permission.POST_NOTIFICATIONS
        }
        if (needed.isNotEmpty()) {
            permissionLauncher.launch(needed.toTypedArray())
        } else {
            launchProjectionConsent()
        }
    }

    private fun launchProjectionConsent() {
        if (pendingAction == ACTION_REQ_RECORD && !Settings.canDrawOverlays(this)) {
            promptOverlayPermission(onSkip = { openMediaProjectionDialog() })
            return
        }
        openMediaProjectionDialog()
    }

    private fun openMediaProjectionDialog() {
        val mgr = getSystemService(Context.MEDIA_PROJECTION_SERVICE) as MediaProjectionManager
        projectionLauncher.launch(mgr.createScreenCaptureIntent())
    }

    private fun promptOverlayPermission(onSkip: () -> Unit) {
        AlertDialog.Builder(this)
            .setTitle("Enable Floating Button & Tools")
            .setMessage("Allow SR Master to draw over other apps so the floating red button and live marking tools appear while recording.")
            .setPositiveButton("Allow") { _, _ ->
                val intent = Intent(
                    Settings.ACTION_MANAGE_OVERLAY_PERMISSION,
                    Uri.parse("package:$packageName")
                )
                try {
                    startActivity(intent)
                } catch (_: Exception) {
                    toast("Open Settings > Display over other apps")
                }
            }
            .setNegativeButton("Continue Without") { _, _ -> onSkip() }
            .show()
    }

    private fun hasMicPermission(): Boolean =
        ContextCompat.checkSelfPermission(this, Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED

    // ---- MediaStore Helpers ----
    private fun queryMedia(isVideo: Boolean): List<MediaItem> {
        val list = mutableListOf<MediaItem>()
        val uri = if (isVideo) MediaStore.Video.Media.EXTERNAL_CONTENT_URI else MediaStore.Images.Media.EXTERNAL_CONTENT_URI
        val cols = if (isVideo) {
            arrayOf(
                MediaStore.Video.Media._ID,
                MediaStore.Video.Media.DISPLAY_NAME,
                MediaStore.Video.Media.SIZE,
                MediaStore.Video.Media.DURATION
            )
        } else {
            arrayOf(
                MediaStore.Images.Media._ID,
                MediaStore.Images.Media.DISPLAY_NAME,
                MediaStore.Images.Media.SIZE
            )
        }
        val selection = "${MediaStore.MediaColumns.DISPLAY_NAME} LIKE ?"
        val selectionArgs = arrayOf(if (isVideo) "SR_Master_%" else "SR_Shot_%")
        val sort = "${MediaStore.MediaColumns.DATE_ADDED} DESC"
        try {
            contentResolver.query(uri, cols, selection, selectionArgs, sort)?.use { c ->
                while (c.moveToNext()) {
                    val id = c.getLong(0)
                    val name = c.getString(1) ?: "capture"
                    val size = c.getLong(2)
                    val dur = if (isVideo) c.getLong(3) else 0L
                    list += MediaItem(ContentUris.withAppendedId(uri, id), name, size, dur, isVideo)
                }
            }
        } catch (_: Exception) {
        }
        return list
    }

    private fun deviceStorageStats(): Pair<Long, Long> {
        return try {
            val stat = StatFs(Environment.getDataDirectory().path)
            stat.availableBytes to stat.totalBytes
        } catch (_: Exception) {
            0L to 1L
        }
    }

    private fun openMedia(item: MediaItem) {
        val intent = Intent(Intent.ACTION_VIEW).apply {
            setDataAndType(item.uri, if (item.isVideo) "video/mp4" else "image/png")
            addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        }
        try { startActivity(intent) } catch (_: Exception) { toast("No viewer app installed") }
    }

    private fun shareMedia(item: MediaItem) {
        val intent = Intent(Intent.ACTION_SEND).apply {
            type = if (item.isVideo) "video/mp4" else "image/png"
            putExtra(Intent.EXTRA_STREAM, item.uri)
            addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        }
        try { startActivity(Intent.createChooser(intent, "Share via")) } catch (_: Exception) { toast("Share unavailable") }
    }

    private fun confirmDelete(item: MediaItem) {
        AlertDialog.Builder(this)
            .setTitle("Delete file?")
            .setMessage(item.name)
            .setNegativeButton("Cancel", null)
            .setPositiveButton("Delete") { _, _ ->
                try {
                    contentResolver.delete(item.uri, null, null)
                    toast("Deleted")
                } catch (_: Exception) {
                    toast("Could not delete")
                }
                renderActiveTab()
            }
            .show()
    }

    // ---- UI Helpers ----
    private fun sectionLabel(text: String, p: Palette, topPad: Int = 0): TextView = TextView(this).apply {
        this.text = text
        textSize = 11.5f
        typeface = Typeface.DEFAULT_BOLD
        setTextColor(p.muted)
        setPadding(0, dp(topPad), 0, dp(6))
    }

    private fun chipRow(values: List<String>, active: String, p: Palette, onSelect: (String) -> Unit): View {
        val row = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
        values.forEachIndexed { idx, v ->
            val btn = chipButton(v, v == active, p) { onSelect(v) }
            btn.layoutParams = LinearLayout.LayoutParams(0, dp(36), 1f).apply {
                if (idx > 0) marginStart = dp(4)
                if (idx < values.lastIndex) marginEnd = dp(4)
            }
            row.addView(btn)
        }
        return row
    }

    private fun chipButton(label: String, selected: Boolean, p: Palette, onClick: () -> Unit): TextView = TextView(this).apply {
        text = label
        textSize = 12f
        typeface = if (selected) Typeface.DEFAULT_BOLD else Typeface.DEFAULT
        gravity = Gravity.CENTER
        setTextColor(if (selected) Color.WHITE else p.text)
        background = roundedRect(if (selected) p.accent else p.panel, 10, if (selected) null else p.border, 1)
        setOnClickListener { onClick() }
    }

    private fun iconButton(
        label: String,
        iconRes: Int,
        bgColor: Int,
        textColor: Int,
        borderColor: Int?,
        onClick: () -> Unit
    ): LinearLayout = LinearLayout(this).apply {
        orientation = LinearLayout.HORIZONTAL
        gravity = Gravity.CENTER
        background = roundedRect(bgColor, 14, borderColor, 1)
        setPadding(dp(14), 0, dp(14), 0)
        setOnClickListener { onClick() }
        addView(ImageView(this@MainActivity).apply {
            setImageResource(iconRes)
            imageTintList = ColorStateList.valueOf(textColor)
            layoutParams = LinearLayout.LayoutParams(dp(18), dp(18)).apply { marginEnd = dp(8) }
        })
        addView(TextView(this@MainActivity).apply {
            text = label
            textSize = 13.5f
            typeface = Typeface.DEFAULT_BOLD
            setTextColor(textColor)
            maxLines = 1
        })
    }

    private fun miniIconAction(iconRes: Int, tint: Int, bg: Int, onClick: () -> Unit): ImageView = ImageView(this).apply {
        setImageResource(iconRes)
        imageTintList = ColorStateList.valueOf(tint)
        background = roundedRect(bg, 10)
        setPadding(dp(8), dp(8), dp(8), dp(8))
        layoutParams = LinearLayout.LayoutParams(dp(34), dp(34)).apply { marginStart = dp(6) }
        setOnClickListener { onClick() }
    }

    private fun roundedRect(fill: Int, radiusDp: Int, strokeColor: Int? = null, strokeWidthDp: Int = 1): GradientDrawable =
        GradientDrawable().apply {
            shape = GradientDrawable.RECTANGLE
            cornerRadius = dp(radiusDp).toFloat()
            setColor(fill)
            if (strokeColor != null) setStroke(dp(strokeWidthDp), strokeColor)
        }

    private fun edgeBorderDrawable(
        fill: Int,
        border: Int,
        topBorder: Boolean,
        bottomBorder: Boolean
    ): LayerDrawable {
        val strokePx = dp(1)
        val borderLayer = GradientDrawable().apply { setColor(border) }
        val fillLayer = GradientDrawable().apply { setColor(fill) }
        val ld = LayerDrawable(arrayOf(borderLayer, fillLayer))
        ld.setLayerInset(1, 0, if (topBorder) strokePx else 0, 0, if (bottomBorder) strokePx else 0)
        return ld
    }

    private fun dp(value: Int): Int =
        TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_DIP, value.toFloat(), resources.displayMetrics).toInt()

    private fun formatBytes(bytes: Long): String = when {
        bytes >= 1_073_741_824L -> "%.1f GB".format(Locale.ROOT, bytes / 1_073_741_824.0)
        bytes >= 1_048_576L -> "%.1f MB".format(Locale.ROOT, bytes / 1_048_576.0)
        bytes >= 1_024L -> "%.0f KB".format(Locale.ROOT, bytes / 1_024.0)
        else -> "$bytes B"
    }

    private fun formatGb(bytes: Long): String = "%.1f GB".format(Locale.ROOT, bytes / 1_073_741_824.0)

    private fun formatDuration(ms: Long): String {
        val s = (ms / 1000L).coerceAtLeast(0L)
        return "%02d:%02d".format(Locale.ROOT, s / 60, s % 60)
    }

    private fun toast(msg: String) = Toast.makeText(this, msg, Toast.LENGTH_SHORT).show()
}
