package com.mosaddaq.srmaster.overlay

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.graphics.PointF
import android.graphics.Typeface
import android.view.MotionEvent
import android.view.View
import kotlin.math.atan2
import kotlin.math.cos
import kotlin.math.hypot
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
    var whiteboardActive: Boolean = false
        set(value) {
            field = value
            invalidate()
        }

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

    override fun onTouchEvent(event: MotionEvent): Boolean {
        if (currentTool == OverlayTool.POINTER) {
            return false
        }

        val x = event.x
        val y = event.y

        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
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
                    invalidate()
                    return true
                }
                val width = if (currentTool == OverlayTool.HIGHLIGHT) baseStrokeWidth * 3.4f else baseStrokeWidth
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
                if (currentTool == OverlayTool.ERASER) {
                    eraseNear(x, y)
                    return true
                }
                val s = activeStroke ?: return false
                when (s.tool) {
                    OverlayTool.PEN, OverlayTool.HIGHLIGHT -> s.points.add(PointF(x, y))
                    else -> {
                        if (s.points.size == 1) s.points.add(PointF(x, y))
                        else s.points[1].set(x, y)
                    }
                }
                invalidate()
                return true
            }

            MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                val s = activeStroke
                if (s != null) {
                    if (s.points.size >= 2 || s.tool == OverlayTool.PEN || s.tool == OverlayTool.HIGHLIGHT) {
                        strokes.add(s)
                    }
                    activeStroke = null
                    invalidate()
                }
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

        when (s.tool) {
            OverlayTool.PEN, OverlayTool.HIGHLIGHT -> {
                tempPath.reset()
                tempPath.moveTo(s.points[0].x, s.points[0].y)
                if (s.points.size == 1) {
                    canvas.drawPoint(s.points[0].x, s.points[0].y, drawPaint)
                } else {
                    for (i in 1 until s.points.size) {
                        tempPath.lineTo(s.points[i].x, s.points[i].y)
                    }
                    canvas.drawPath(tempPath, drawPaint)
                }
            }

            OverlayTool.RECT -> {
                if (s.points.size < 2) return
                val a = s.points[0]
                val b = s.points[1]
                canvas.drawRect(min(a.x, b.x), min(a.y, b.y), maxOf(a.x, b.x), maxOf(a.y, b.y), drawPaint)
            }

            OverlayTool.CIRCLE -> {
                if (s.points.size < 2) return
                val a = s.points[0]
                val b = s.points[1]
                canvas.drawOval(min(a.x, b.x), min(a.y, b.y), maxOf(a.x, b.x), maxOf(a.y, b.y), drawPaint)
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
                canvas.drawLine(a.x, a.y, b.x, b.y, drawPaint)
                val angle = atan2((b.y - a.y).toDouble(), (b.x - a.x).toDouble())
                val headLen = (s.strokeWidth * 3.8f).coerceAtLeast(24f)
                val w1x = (b.x - headLen * cos(angle - 0.52)).toFloat()
                val w1y = (b.y - headLen * sin(angle - 0.52)).toFloat()
                val w2x = (b.x - headLen * cos(angle + 0.52)).toFloat()
                val w2y = (b.y - headLen * sin(angle + 0.52)).toFloat()
                tempPath.reset()
                tempPath.moveTo(b.x, b.y)
                tempPath.lineTo(w1x, w1y)
                tempPath.moveTo(b.x, b.y)
                tempPath.lineTo(w2x, w2y)
                canvas.drawPath(tempPath, drawPaint)
            }

            OverlayTool.STEP -> {
                val pt = s.points[0]
                val r = 30f
                fillPaint.color = s.color
                canvas.drawCircle(pt.x, pt.y, r, fillPaint)
                drawPaint.color = Color.WHITE
                drawPaint.strokeWidth = 4f
                drawPaint.alpha = 255
                canvas.drawCircle(pt.x, pt.y, r, drawPaint)
                val fm = textPaint.fontMetrics
                val textY = pt.y - (fm.ascent + fm.descent) / 2f
                canvas.drawText(s.stepNumber.toString(), pt.x, textY, textPaint)
            }

            OverlayTool.POINTER, OverlayTool.ERASER -> Unit
        }
    }

    private fun eraseNear(x: Float, y: Float) {
        val threshold = 48f
        val removed = strokes.removeAll { s ->
            if (s.points.isEmpty()) return@removeAll false
            when (s.tool) {
                OverlayTool.PEN, OverlayTool.HIGHLIGHT -> s.points.any { pt -> hypot(pt.x - x, pt.y - y) <= threshold }
                OverlayTool.STEP -> hypot(s.points[0].x - x, s.points[0].y - y) <= threshold + 20f
                else -> {
                    if (s.points.size < 2) {
                        hypot(s.points[0].x - x, s.points[0].y - y) <= threshold
                    } else {
                        val a = s.points[0]
                        val b = s.points[1]
                        x in (min(a.x, b.x) - threshold)..(maxOf(a.x, b.x) + threshold) &&
                            y in (min(a.y, b.y) - threshold)..(maxOf(a.y, b.y) + threshold)
                    }
                }
            }
        }
        if (removed) invalidate()
    }

    fun undo() {
        if (strokes.isNotEmpty()) {
            val removed = strokes.removeAt(strokes.lastIndex)
            if (removed.tool == OverlayTool.STEP && stepCounter > 1) stepCounter--
            invalidate()
        }
    }

    fun clearAll() {
        if (strokes.isNotEmpty() || activeStroke != null) {
            strokes.clear()
            activeStroke = null
            stepCounter = 1
            invalidate()
        }
    }

    fun hasMarkings(): Boolean = strokes.isNotEmpty()
}
