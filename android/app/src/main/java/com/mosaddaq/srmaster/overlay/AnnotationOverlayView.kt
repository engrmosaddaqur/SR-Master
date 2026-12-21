package com.mosaddaq.srmaster.overlay

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.graphics.PointF
import android.graphics.RectF
import android.graphics.Typeface
import android.view.MotionEvent
import android.view.View
import kotlin.math.abs
import kotlin.math.atan2
import kotlin.math.cos
import kotlin.math.hypot
import kotlin.math.max
import kotlin.math.min
import kotlin.math.sin

enum class OverlayTool {
    POINTER,
    PEN,
    HIGHLIGHT,
    RECT,
    CIRCLE,
    ARROW,
    LINE,
    STEP,
    ERASER
}

private data class DrawnStroke(
    val tool: OverlayTool,
    val color: Int,
    val strokeWidth: Float,
    val points: MutableList<PointF>,
    val stepNumber: Int = 0
)

/**
 * Full-screen transparent overlay Canvas for live screen marking.
 * Drawings rendered here are composited on top of apps and genuinely appear
 * inside the recorded video output.
 */
class AnnotationOverlayView(context: Context) : View(context) {

    var currentTool: OverlayTool = OverlayTool.POINTER
    var currentColor: Int = Color.parseColor("#FF3B4E")
    var baseStrokeWidth: Float = 8f
        set(value) {
            field = value.coerceIn(2f, 36f)
        }
    var whiteboardActive: Boolean = false
        set(value) {
            field = value
            invalidate()
        }

    var onMarkingsChanged: ((Boolean) -> Unit)? = null
    var onUserInteraction: (() -> Unit)? = null

    private val strokes = mutableListOf<DrawnStroke>()
    private var activeStroke: DrawnStroke? = null
    private var stepCounter: Int = 1

    private val drawPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeCap = Paint.Cap.ROUND
        strokeJoin = Paint.Join.ROUND
    }
    private val fillPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.FILL
    }
    private val textPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.WHITE
        textAlign = Paint.Align.CENTER
        typeface = Typeface.DEFAULT_BOLD
        textSize = 36f
    }
    private val tempPath = Path()
    private val tempRect = RectF()

    override fun onTouchEvent(event: MotionEvent): Boolean {
        if (currentTool == OverlayTool.POINTER) {
            return false
        }

        val x = event.x
        val y = event.y

        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                onUserInteraction?.invoke()
                if (currentTool == OverlayTool.ERASER) {
                    eraseNear(x, y)
                    return true
                }
                if (currentTool == OverlayTool.STEP) {
                    strokes.add(
                        DrawnStroke(
                            tool = OverlayTool.STEP,
                            color = currentColor,
                            strokeWidth = baseStrokeWidth,
                            points = mutableListOf(PointF(x, y)),
                            stepNumber = stepCounter++
                        )
                    )
                    onMarkingsChanged?.invoke(true)
                    invalidate()
                    return true
                }
                val width = if (currentTool == OverlayTool.HIGHLIGHT) max(14f, baseStrokeWidth * 2.2f) else baseStrokeWidth
                activeStroke = DrawnStroke(
                    tool = currentTool,
                    color = currentColor,
                    strokeWidth = width,
                    points = mutableListOf(PointF(x, y))
                )
                invalidate()
                return true
            }

            MotionEvent.ACTION_MOVE -> {
                onUserInteraction?.invoke()
                if (currentTool == OverlayTool.ERASER) {
                    eraseNear(x, y)
                    return true
                }
                val s = activeStroke ?: return false
                when (s.tool) {
                    OverlayTool.PEN, OverlayTool.HIGHLIGHT -> {
                        val last = s.points.last()
                        if (hypot(x - last.x, y - last.y) >= 2.0f) {
                            s.points.add(PointF(x, y))
                        }
                    }
                    else -> {
                        if (s.points.size == 1) s.points.add(PointF(x, y))
                        else s.points[1].set(x, y)
                    }
                }
                invalidate()
                return true
            }

            MotionEvent.ACTION_UP -> {
                onUserInteraction?.invoke()
                val s = activeStroke
                if (s != null) {
                    val isShape = s.tool == OverlayTool.RECT ||
                        s.tool == OverlayTool.CIRCLE ||
                        s.tool == OverlayTool.LINE ||
                        s.tool == OverlayTool.ARROW
                    val validShape = s.points.size >= 2 &&
                        hypot(s.points[1].x - s.points[0].x, s.points[1].y - s.points[0].y) >= 8f
                    if (validShape || (!isShape && (s.tool == OverlayTool.PEN || s.tool == OverlayTool.HIGHLIGHT))) {
                        strokes.add(s)
                        onMarkingsChanged?.invoke(true)
                    }
                    activeStroke = null
                    invalidate()
                }
                return true
            }

            MotionEvent.ACTION_CANCEL -> {
                activeStroke = null
                invalidate()
                return true
            }
        }
        return super.onTouchEvent(event)
    }

    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)
        if (whiteboardActive) {
            canvas.drawColor(Color.parseColor("#16181D"))
        }
        for (stroke in strokes) {
            renderStroke(canvas, stroke)
        }
        activeStroke?.let { renderStroke(canvas, it) }
    }

    private fun renderStroke(canvas: Canvas, s: DrawnStroke) {
        if (s.points.isEmpty()) return
        drawPaint.color = s.color
        drawPaint.alpha = if (s.tool == OverlayTool.HIGHLIGHT) 105 else 255
        drawPaint.strokeWidth = s.strokeWidth
        drawPaint.style = Paint.Style.STROKE
        drawPaint.strokeCap = Paint.Cap.ROUND

        when (s.tool) {
            OverlayTool.PEN, OverlayTool.HIGHLIGHT -> {
                tempPath.reset()
                if (s.points.size == 1) {
                    canvas.drawPoint(s.points[0].x, s.points[0].y, drawPaint)
                } else {
                    // Quadratic Bézier smoothing for crisp ink curves
                    tempPath.moveTo(s.points[0].x, s.points[0].y)
                    for (i in 1 until s.points.size) {
                        val prev = s.points[i - 1]
                        val curr = s.points[i]
                        val midX = (prev.x + curr.x) / 2f
                        val midY = (prev.y + curr.y) / 2f
                        tempPath.quadTo(prev.x, prev.y, midX, midY)
                    }
                    val last = s.points.last()
                    tempPath.lineTo(last.x, last.y)
                    canvas.drawPath(tempPath, drawPaint)
                }
            }

            OverlayTool.RECT -> {
                if (s.points.size < 2) return
                val a = s.points[0]
                val b = s.points[1]
                tempRect.set(min(a.x, b.x), min(a.y, b.y), max(a.x, b.x), max(a.y, b.y))
                canvas.drawRoundRect(tempRect, 6f, 6f, drawPaint)
            }

            OverlayTool.CIRCLE -> {
                if (s.points.size < 2) return
                val a = s.points[0]
                val b = s.points[1]
                tempRect.set(min(a.x, b.x), min(a.y, b.y), max(a.x, b.x), max(a.y, b.y))
                canvas.drawOval(tempRect, drawPaint)
            }

            OverlayTool.LINE -> {
                if (s.points.size < 2) return
                val a = s.points[0]
                val b = s.points[1]
                canvas.drawLine(a.x, a.y, b.x, b.y, drawPaint)
            }

            OverlayTool.ARROW -> {
                if (s.points.size < 2) return
                val a = s.points[0]
                val b = s.points[1]
                val dx = b.x - a.x
                val dy = b.y - a.y
                val len = hypot(dx, dy)
                val headLen = (s.strokeWidth * 3.4f).coerceAtLeast(24f)

                var shaftEndX = b.x
                var shaftEndY = b.y
                if (len > headLen * 0.7f) {
                    val shrink = headLen * 0.65f
                    shaftEndX = b.x - (dx / len) * shrink
                    shaftEndY = b.y - (dy / len) * shrink
                }

                drawPaint.strokeCap = Paint.Cap.BUTT
                canvas.drawLine(a.x, a.y, shaftEndX, shaftEndY, drawPaint)
                drawPaint.strokeCap = Paint.Cap.ROUND

                if (len > 8f) {
                    val angle = atan2(dy.toDouble(), dx.toDouble())
                    val headAngle = 0.50
                    val w1x = (b.x - headLen * cos(angle - headAngle)).toFloat()
                    val w1y = (b.y - headLen * sin(angle - headAngle)).toFloat()
                    val w2x = (b.x - headLen * cos(angle + headAngle)).toFloat()
                    val w2y = (b.y - headLen * sin(angle + headAngle)).toFloat()
                    tempPath.reset()
                    tempPath.moveTo(b.x, b.y)
                    tempPath.lineTo(w1x, w1y)
                    tempPath.lineTo(w2x, w2y)
                    tempPath.close()
                    fillPaint.color = s.color
                    fillPaint.alpha = 255
                    canvas.drawPath(tempPath, fillPaint)
                }
            }

            OverlayTool.STEP -> {
                val pt = s.points[0]
                val r = (24f + s.strokeWidth * 1.1f).coerceIn(26f, 44f)
                fillPaint.color = s.color
                fillPaint.alpha = 255
                canvas.drawCircle(pt.x, pt.y, r, fillPaint)
                drawPaint.color = Color.WHITE
                drawPaint.strokeWidth = 4f
                drawPaint.alpha = 255
                canvas.drawCircle(pt.x, pt.y, r, drawPaint)
                textPaint.textSize = r * 1.05f
                val fm = textPaint.fontMetrics
                val textY = pt.y - (fm.ascent + fm.descent) / 2f
                canvas.drawText(s.stepNumber.toString(), pt.x, textY, textPaint)
            }

            OverlayTool.POINTER, OverlayTool.ERASER -> Unit
        }
    }

    private fun eraseNear(x: Float, y: Float) {
        val threshold = max(36f, baseStrokeWidth * 3.5f)
        val removed = strokes.removeAll { s ->
            if (s.points.isEmpty()) return@removeAll false
            when (s.tool) {
                OverlayTool.PEN, OverlayTool.HIGHLIGHT ->
                    s.points.any { pt -> hypot(pt.x - x, pt.y - y) <= threshold + s.strokeWidth * 0.5f }
                OverlayTool.STEP -> {
                    val r = (24f + s.strokeWidth * 1.1f).coerceIn(26f, 44f)
                    hypot(s.points[0].x - x, s.points[0].y - y) <= r + threshold * 0.45f
                }
                OverlayTool.LINE, OverlayTool.ARROW -> {
                    if (s.points.size < 2) {
                        hypot(s.points[0].x - x, s.points[0].y - y) <= threshold
                    } else {
                        distanceToSegment(x, y, s.points[0].x, s.points[0].y, s.points[1].x, s.points[1].y) <= threshold
                    }
                }
                OverlayTool.RECT -> {
                    if (s.points.size < 2) {
                        hypot(s.points[0].x - x, s.points[0].y - y) <= threshold
                    } else {
                        val l = min(s.points[0].x, s.points[1].x)
                        val r = max(s.points[0].x, s.points[1].x)
                        val t = min(s.points[0].y, s.points[1].y)
                        val b = max(s.points[0].y, s.points[1].y)
                        distanceToSegment(x, y, l, t, r, t) <= threshold ||
                            distanceToSegment(x, y, r, t, r, b) <= threshold ||
                            distanceToSegment(x, y, r, b, l, b) <= threshold ||
                            distanceToSegment(x, y, l, b, l, t) <= threshold
                    }
                }
                OverlayTool.CIRCLE -> {
                    if (s.points.size < 2) {
                        hypot(s.points[0].x - x, s.points[0].y - y) <= threshold
                    } else {
                        val l = min(s.points[0].x, s.points[1].x)
                        val r = max(s.points[0].x, s.points[1].x)
                        val t = min(s.points[0].y, s.points[1].y)
                        val b = max(s.points[0].y, s.points[1].y)
                        val cx = (l + r) / 2f
                        val cy = (t + b) / 2f
                        val rx = max(1f, (r - l) / 2f)
                        val ry = max(1f, (b - t) / 2f)
                        val nx = (x - cx) / rx
                        val ny = (y - cy) / ry
                        val dNorm = hypot(nx, ny)
                        abs(dNorm - 1f) * min(rx, ry) <= threshold
                    }
                }
                OverlayTool.POINTER, OverlayTool.ERASER -> false
            }
        }
        if (removed) {
            onMarkingsChanged?.invoke(strokes.isNotEmpty())
            invalidate()
        }
    }

    private fun distanceToSegment(px: Float, py: Float, x1: Float, y1: Float, x2: Float, y2: Float): Float {
        val dx = x2 - x1
        val dy = y2 - y1
        val lenSq = dx * dx + dy * dy
        if (lenSq < 0.001f) return hypot(px - x1, py - y1)
        val t = (((px - x1) * dx + (py - y1) * dy) / lenSq).coerceIn(0f, 1f)
        val projX = x1 + t * dx
        val projY = y1 + t * dy
        return hypot(px - projX, py - projY)
    }

    fun undo() {
        if (strokes.isNotEmpty()) {
            val removed = strokes.removeAt(strokes.lastIndex)
            if (removed.tool == OverlayTool.STEP && stepCounter > 1) stepCounter--
            onMarkingsChanged?.invoke(strokes.isNotEmpty())
            invalidate()
        }
    }

    fun clearAll() {
        if (strokes.isNotEmpty() || activeStroke != null) {
            strokes.clear()
            activeStroke = null
            stepCounter = 1
            onMarkingsChanged?.invoke(false)
            invalidate()
        }
    }

    fun hasMarkings(): Boolean = strokes.isNotEmpty()
}
