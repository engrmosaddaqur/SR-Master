package com.mosaddaq.srmaster.overlay

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Color
import android.graphics.Outline
import android.graphics.PixelFormat
import android.graphics.SurfaceTexture
import android.graphics.drawable.GradientDrawable
import android.hardware.camera2.CameraCaptureSession
import android.hardware.camera2.CameraCharacteristics
import android.hardware.camera2.CameraDevice
import android.hardware.camera2.CameraManager
import android.os.Handler
import android.os.HandlerThread
import android.util.TypedValue
import android.view.Gravity
import android.view.MotionEvent
import android.view.Surface
import android.view.TextureView
import android.view.View
import android.view.ViewOutlineProvider
import android.view.WindowManager
import android.widget.FrameLayout
import android.widget.TextView
import com.mosaddaq.srmaster.util.AppLogger
import kotlin.math.abs

/**
 * Movable circular/rounded Camera2 Facecam PiP overlay for Android.
 * Prefers front-facing camera with automatic back-camera fallback.
 */
class FloatingFacecamManager(private val context: Context, private val wm: WindowManager) {

    private var rootView: FrameLayout? = null
    private var textureView: TextureView? = null
    private var params: WindowManager.LayoutParams? = null
    private var cameraDevice: CameraDevice? = null
    private var captureSession: CameraCaptureSession? = null
    private var bgThread: HandlerThread? = null
    private var bgHandler: Handler? = null
    private var isCircle = true
    private var useFrontCamera = true
    private var sizeTier = 1 // 0=S(92dp), 1=M(116dp), 2=L(148dp)
    private var lastTapMs = 0L

    val isShowing: Boolean get() = rootView != null

    @SuppressLint("ClickableViewAccessibility")
    fun show() {
        if (rootView != null) return
        val sizePx = dp(112)

        val container = FrameLayout(context).apply {
            background = GradientDrawable().apply {
                shape = GradientDrawable.RECTANGLE
                cornerRadius = (sizePx / 2f)
                setColor(Color.parseColor("#14161C"))
                setStroke(dp(2), Color.parseColor("#0EA5E9"))
            }
            clipToOutline = true
            outlineProvider = object : ViewOutlineProvider() {
                override fun getOutline(view: View, outline: Outline) {
                    val r = if (isCircle) view.width / 2f else dp(14).toFloat()
                    outline.setRoundRect(0, 0, view.width, view.height, r)
                }
            }
        }

        val tv = TextureView(context)
        tv.surfaceTextureListener = object : TextureView.SurfaceTextureListener {
            override fun onSurfaceTextureAvailable(st: SurfaceTexture, w: Int, h: Int) {
                openCamera(st, w, h)
            }
            override fun onSurfaceTextureSizeChanged(st: SurfaceTexture, w: Int, h: Int) {}
            override fun onSurfaceTextureDestroyed(st: SurfaceTexture): Boolean {
                closeCamera()
                return true
            }
            override fun onSurfaceTextureUpdated(st: SurfaceTexture) {}
        }
        container.addView(
            tv,
            FrameLayout.LayoutParams(
                FrameLayout.LayoutParams.MATCH_PARENT,
                FrameLayout.LayoutParams.MATCH_PARENT
            )
        )

        val closeBadge = TextView(context).apply {
            text = "×"
            textSize = 13f
            setTextColor(Color.WHITE)
            gravity = Gravity.CENTER
            background = GradientDrawable().apply {
                shape = GradientDrawable.OVAL
                setColor(Color.parseColor("#CC16181F"))
            }
            setOnClickListener { hide() }
        }
        container.addView(
            closeBadge,
            FrameLayout.LayoutParams(dp(24), dp(24), Gravity.TOP or Gravity.END).apply {
                topMargin = dp(4)
                marginEnd = dp(4)
            }
        )

        val flipBadge = TextView(context).apply {
            text = "↻"
            textSize = 12f
            setTextColor(Color.WHITE)
            gravity = Gravity.CENTER
            background = GradientDrawable().apply {
                shape = GradientDrawable.OVAL
                setColor(Color.parseColor("#CC16181F"))
            }
            setOnClickListener { flipCamera() }
        }
        container.addView(
            flipBadge,
            FrameLayout.LayoutParams(dp(24), dp(24), Gravity.BOTTOM or Gravity.START).apply {
                bottomMargin = dp(4)
                marginStart = dp(4)
            }
        )

        val sizeBadge = TextView(context).apply {
            text = "M"
            textSize = 9.5f
            setTextColor(Color.WHITE)
            gravity = Gravity.CENTER
            background = GradientDrawable().apply {
                shape = GradientDrawable.OVAL
                setColor(Color.parseColor("#CC0EA5E9"))
            }
            setOnClickListener {
                cycleSize()
                text = when (sizeTier) { 0 -> "S"; 2 -> "L"; else -> "M" }
            }
        }
        container.addView(
            sizeBadge,
            FrameLayout.LayoutParams(dp(22), dp(22), Gravity.BOTTOM or Gravity.END).apply {
                bottomMargin = dp(4)
                marginEnd = dp(4)
            }
        )

        val lp = WindowManager.LayoutParams(
            sizePx,
            sizePx,
            WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
            WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or WindowManager.LayoutParams.FLAG_LAYOUT_NO_LIMITS,
            PixelFormat.TRANSLUCENT
        ).apply {
            gravity = Gravity.TOP or Gravity.START
            x = dp(18)
            y = dp(140)
        }

        var startX = 0
        var startY = 0
        var downX = 0f
        var downY = 0f
        var moved = false

        container.setOnTouchListener { _, ev ->
            when (ev.actionMasked) {
                MotionEvent.ACTION_DOWN -> {
                    startX = lp.x
                    startY = lp.y
                    downX = ev.rawX
                    downY = ev.rawY
                    moved = false
                    true
                }
                MotionEvent.ACTION_MOVE -> {
                    val dx = (ev.rawX - downX).toInt()
                    val dy = (ev.rawY - downY).toInt()
                    if (abs(dx) > 8 || abs(dy) > 8) moved = true
                    if (moved) {
                        lp.x = startX + dx
                        lp.y = startY + dy
                        try { wm.updateViewLayout(container, lp) } catch (_: Exception) {}
                    }
                    true
                }
                MotionEvent.ACTION_UP -> {
                    if (!moved) {
                        val now = System.currentTimeMillis()
                        if (now - lastTapMs <= 300L) {
                            toggleShape()
                            lastTapMs = 0L
                        } else {
                            lastTapMs = now
                        }
                    }
                    true
                }
                else -> false
            }
        }

        textureView = tv
        rootView = container
        params = lp
        startBgThread()
        try {
            wm.addView(container, lp)
            AppLogger.info(context, "Facecam overlay shown.")
        } catch (ex: Exception) {
            AppLogger.error(context, "Failed to show facecam overlay", ex)
            rootView = null
            params = null
            stopBgThread()
        }
    }

    fun hide() {
        closeCamera()
        rootView?.let {
            try { wm.removeView(it) } catch (_: Exception) {}
        }
        rootView = null
        textureView = null
        params = null
        stopBgThread()
    }

    private fun sizeBaseDp(): Int = when (sizeTier) { 0 -> 92; 2 -> 148; else -> 116 }

    private fun cycleSize() {
        sizeTier = (sizeTier + 1) % 3
        applyGeometry()
    }

    private fun toggleShape() {
        isCircle = !isCircle
        applyGeometry()
    }

    private fun applyGeometry() {
        val v = rootView ?: return
        val lp = params ?: return
        val base = sizeBaseDp()
        lp.width = if (isCircle) dp(base) else dp((base * 1.24f).toInt())
        lp.height = if (isCircle) dp(base) else dp((base * 0.84f).toInt())
        v.background = GradientDrawable().apply {
            shape = GradientDrawable.RECTANGLE
            cornerRadius = if (isCircle) lp.width / 2f else dp(14).toFloat()
            setColor(Color.parseColor("#14161C"))
            setStroke(dp(2), Color.parseColor("#0EA5E9"))
        }
        v.invalidateOutline()
        try { wm.updateViewLayout(v, lp) } catch (_: Exception) {}
    }

    private fun flipCamera() {
        useFrontCamera = !useFrontCamera
        val tv = textureView ?: return
        val st = tv.surfaceTexture ?: return
        closeCamera()
        openCamera(st, tv.width.coerceAtLeast(320), tv.height.coerceAtLeast(240))
    }

    private fun startBgThread() {
        if (bgThread != null) return
        val ht = HandlerThread("SRMasterFacecam").apply { start() }
        bgThread = ht
        bgHandler = Handler(ht.looper)
    }

    private fun stopBgThread() {
        try { bgThread?.quitSafely() } catch (_: Exception) {}
        bgThread = null
        bgHandler = null
    }

    @SuppressLint("MissingPermission")
    private fun openCamera(st: SurfaceTexture, width: Int, height: Int) {
        try {
            val mgr = context.getSystemService(Context.CAMERA_SERVICE) as CameraManager
            val desiredFacing = if (useFrontCamera) CameraCharacteristics.LENS_FACING_FRONT else CameraCharacteristics.LENS_FACING_BACK
            var targetId: String? = null
            for (id in mgr.cameraIdList) {
                val facing = mgr.getCameraCharacteristics(id).get(CameraCharacteristics.LENS_FACING)
                if (facing == desiredFacing) {
                    targetId = id
                    break
                }
            }
            if (targetId == null) targetId = mgr.cameraIdList.firstOrNull()
            val camId = targetId ?: return

            mgr.openCamera(camId, object : CameraDevice.StateCallback() {
                override fun onOpened(camera: CameraDevice) {
                    cameraDevice = camera
                    try {
                        st.setDefaultBufferSize(width.coerceAtLeast(320), height.coerceAtLeast(240))
                        val surface = Surface(st)
                        val req = camera.createCaptureRequest(CameraDevice.TEMPLATE_PREVIEW).apply {
                            addTarget(surface)
                        }
                        @Suppress("DEPRECATION")
                        camera.createCaptureSession(listOf(surface), object : CameraCaptureSession.StateCallback() {
                            override fun onConfigured(session: CameraCaptureSession) {
                                captureSession = session
                                try {
                                    session.setRepeatingRequest(req.build(), null, bgHandler)
                                } catch (_: Exception) {}
                            }
                            override fun onConfigureFailed(session: CameraCaptureSession) {}
                        }, bgHandler)
                    } catch (ex: Exception) {
                        AppLogger.error(context, "Facecam preview failed", ex)
                    }
                }
                override fun onDisconnected(camera: CameraDevice) { closeCamera() }
                override fun onError(camera: CameraDevice, error: Int) { closeCamera() }
            }, bgHandler)
        } catch (ex: Exception) {
            AppLogger.warn(context, "Facecam unavailable: ${ex.message}")
        }
    }

    private fun closeCamera() {
        try { captureSession?.close() } catch (_: Exception) {}
        captureSession = null
        try { cameraDevice?.close() } catch (_: Exception) {}
        cameraDevice = null
    }

    private fun dp(v: Int): Int =
        TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_DIP, v.toFloat(), context.resources.displayMetrics).toInt()
}
