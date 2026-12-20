package com.mosaddaq.srmaster.overlay

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.graphics.PointF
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
    ARROW,
    RECT,
    CIRCLE,
    TRIANGLE,
    ERASER
}

private data class DrawnStroke(
    val tool: OverlayTool,
    val color: Int,
    val strokeWidth: Float,
    val points: MutableList<PointF>
)

/**
 * Full-screen transparent overlay Canvas for live class / tutorial marking.
 * Drawings rendered here are composited on top of all apps and genuinely appear
 * in the recorded video output.
 */
class AnnotationOverlayView(context: Context) : View(context) {

    var currentTool: OverlayTool = OverlayTool.PEN
    var currentColor: Int = Color.parseColor("#FF4545")
    var baseStrokeWidth: Float = 8f

    private val strokes = mutableListOf<DrawnStroke>()
    private var activeStroke: DrawnStroke? = null

    private val drawPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeCap = Paint.Cap.ROUND
        strokeJoin = Paint.Join.ROUND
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
                val width = if (currentTool == OverlayTool.HIGHLIGHT) baseStrokeWidth * 3.2f else baseStrokeWidth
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
                        if (s.points.size == 1) {
                            s.points.add(PointF(x, y))
                        } else {
                            s.points[1].set(x, y)
                        }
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
                canvas.drawRect(
                    min(a.x, b.x),
                    min(a.y, b.y),
                    maxOf(a.x, b.x),
                    maxOf(a.y, b.y),
                    drawPaint
                )
            }

            OverlayTool.CIRCLE -> {
                if (s.points.size < 2) return
                val a = s.points[0]
                val b = s.points[1]
                canvas.drawOval(
                    min(a.x, b.x),
                    min(a.y, b.y),
                    maxOf(a.x, b.x),
                    maxOf(a.y, b.y),
                    drawPaint
                )
            }

            OverlayTool.TRIANGLE -> {
                if (s.points.size < 2) return
                val a = s.points[0]
                val b = s.points[1]
                val left = min(a.x, b.x)
                val right = maxOf(a.x, b.x)
                val top = min(a.y, b.y)
                val bottom = maxOf(a.y, b.y)
                val midX = (left + right) / 2f
                tempPath.reset()
                tempPath.moveTo(midX, top)
                tempPath.lineTo(right, bottom)
                tempPath.lineTo(left, bottom)
                tempPath.close()
                canvas.drawPath(tempPath, drawPaint)
            }

            OverlayTool.ARROW -> {
                if (s.points.size < 2) return
                val a = s.points[0]
                val b = s.points[1]
                canvas.drawLine(a.x, a.y, b.x, b.y, drawPaint)
                val angle = atan2((b.y - a.y).toDouble(), (b.x - a.x).toDouble())
                val headLen = (s.strokeWidth * 3.8f).coerceAtLeast(24f)
                val wing1X = (b.x - headLen * cos(angle - 0.52)).toFloat()
                val wing1Y = (b.y - headLen * sin(angle - 0.52)).toFloat()
                val wing2X = (b.x - headLen * cos(angle + 0.52)).toFloat()
                val wing2Y = (b.y - headLen * sin(angle + 0.52)).toFloat()
                tempPath.reset()
                tempPath.moveTo(b.x, b.y)
                tempPath.lineTo(wing1X, wing1Y)
                tempPath.moveTo(b.x, b.y)
                tempPath.lineTo(wing2X, wing2Y)
                canvas.drawPath(tempPath, drawPaint)
            }

            OverlayTool.POINTER, OverlayTool.ERASER -> Unit
        }
    }

    private fun eraseNear(x: Float, y: Float) {
        val threshold = 42f
        val removed = strokes.removeAll { s ->
            if (s.points.isEmpty()) return@removeAll false
            when (s.tool) {
                OverlayTool.PEN, OverlayTool.HIGHLIGHT -> {
                    s.points.any { pt -> hypot(pt.x - x, pt.y - y) <= threshold }
                }
                else -> {
                    if (s.points.size < 2) {
                        hypot(s.points[0].x - x, s.points[0].y - y) <= threshold
                    } else {
                        val a = s.points[0]
                        val b = s.points[1]
                        val minX = min(a.x, b.x) - threshold
                        val maxX = maxOf(a.x, b.x) + threshold
                        val minY = min(a.y, b.y) - threshold
                        val maxY = maxOf(a.y, b.y) + threshold
                        x in minX..maxX && y in minY..maxY
                    }
                }
            }
        }
        if (removed) invalidate()
    }

    fun undo() {
        if (strokes.isNotEmpty()) {
            strokes.removeAt(strokes.lastIndex)
            invalidate()
        }
    }

    fun clearAll() {
        if (strokes.isNotEmpty() || activeStroke != null) {
            strokes.clear()
            activeStroke = null
            invalidate()
        }
    }

    fun hasMarkings(): Boolean = strokes.isNotEmpty()
}
