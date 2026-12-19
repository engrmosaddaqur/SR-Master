import type { AnnotationStroke, LaserPoint } from '../types';

/**
 * Shared canvas rendering & geometric hit-testing engine for SR Master's
 * live online class annotation tools. Used by both the idle preview overlay
 * canvas and the live MediaRecorder compositor canvas so output is 100% WYSIWYG.
 */

export function renderAnnotationStroke(
  ctx: CanvasRenderingContext2D,
  s: AnnotationStroke,
  w: number,
  h: number
): void {
  if (s.points.length === 0) return;

  const base = Math.max(1.5, Math.min(w, h) / 360);
  const sizeMult = Math.max(0.6, Math.min(4.5, s.size || 2));
  const strokeW = base * sizeMult * 1.15;

  ctx.save();
  ctx.strokeStyle = s.color;
  ctx.fillStyle = s.color;
  ctx.lineCap = 'round';
  ctx.lineJoin = 'round';

  switch (s.tool) {
    case 'pen': {
      ctx.lineWidth = strokeW * 1.3;
      ctx.beginPath();
      ctx.moveTo(s.points[0].x * w, s.points[0].y * h);
      if (s.points.length === 1) {
        ctx.arc(s.points[0].x * w, s.points[0].y * h, strokeW * 0.65, 0, Math.PI * 2);
        ctx.fill();
      } else {
        for (let i = 1; i < s.points.length; i++) {
          ctx.lineTo(s.points[i].x * w, s.points[i].y * h);
        }
        ctx.stroke();
      }
      break;
    }

    case 'pencil': {
      ctx.globalAlpha = 0.85;
      ctx.lineWidth = Math.max(1, strokeW * 0.58);
      ctx.beginPath();
      ctx.moveTo(s.points[0].x * w, s.points[0].y * h);
      if (s.points.length === 1) {
        ctx.arc(s.points[0].x * w, s.points[0].y * h, Math.max(1, strokeW * 0.3), 0, Math.PI * 2);
        ctx.fill();
      } else {
        for (let i = 1; i < s.points.length; i++) {
          ctx.lineTo(s.points[i].x * w, s.points[i].y * h);
        }
        ctx.stroke();
      }
      break;
    }

    case 'highlighter': {
      ctx.globalAlpha = 0.34;
      ctx.lineWidth = strokeW * 4.4;
      ctx.beginPath();
      ctx.moveTo(s.points[0].x * w, s.points[0].y * h);
      if (s.points.length === 1) {
        ctx.arc(s.points[0].x * w, s.points[0].y * h, strokeW * 2.2, 0, Math.PI * 2);
        ctx.fill();
      } else {
        for (let i = 1; i < s.points.length; i++) {
          ctx.lineTo(s.points[i].x * w, s.points[i].y * h);
        }
        ctx.stroke();
      }
      break;
    }

    case 'line': {
      if (s.points.length < 2) break;
      const p0 = s.points[0];
      const p1 = s.points[s.points.length - 1];
      ctx.lineWidth = strokeW * 1.25;
      ctx.beginPath();
      ctx.moveTo(p0.x * w, p0.y * h);
      ctx.lineTo(p1.x * w, p1.y * h);
      ctx.stroke();
      break;
    }

    case 'arrow': {
      if (s.points.length < 2) break;
      const p0 = s.points[0];
      const p1 = s.points[s.points.length - 1];
      const x0 = p0.x * w;
      const y0 = p0.y * h;
      const x1 = p1.x * w;
      const y1 = p1.y * h;
      const angle = Math.atan2(y1 - y0, x1 - x0);
      const headLen = Math.max(10, strokeW * 4.2);

      ctx.lineWidth = strokeW * 1.3;
      ctx.beginPath();
      ctx.moveTo(x0, y0);
      ctx.lineTo(x1 - headLen * 0.65 * Math.cos(angle), y1 - headLen * 0.65 * Math.sin(angle));
      ctx.stroke();

      ctx.beginPath();
      ctx.moveTo(x1, y1);
      ctx.lineTo(x1 - headLen * Math.cos(angle - Math.PI / 6), y1 - headLen * Math.sin(angle - Math.PI / 6));
      ctx.lineTo(x1 - headLen * Math.cos(angle + Math.PI / 6), y1 - headLen * Math.sin(angle + Math.PI / 6));
      ctx.closePath();
      ctx.fill();
      break;
    }

    case 'box': {
      if (s.points.length < 2) break;
      const p0 = s.points[0];
      const p1 = s.points[s.points.length - 1];
      const rx = Math.min(p0.x, p1.x) * w;
      const ry = Math.min(p0.y, p1.y) * h;
      const rw = Math.abs(p1.x - p0.x) * w;
      const rh = Math.abs(p1.y - p0.y) * h;
      ctx.lineWidth = strokeW * 1.3;
      if (s.filled) {
        ctx.save();
        ctx.globalAlpha = 0.22;
        ctx.fillRect(rx, ry, rw, rh);
        ctx.restore();
      }
      ctx.strokeRect(rx, ry, rw, rh);
      break;
    }

    case 'circle': {
      if (s.points.length < 2) break;
      const p0 = s.points[0];
      const p1 = s.points[s.points.length - 1];
      const cx = ((p0.x + p1.x) / 2) * w;
      const cy = ((p0.y + p1.y) / 2) * h;
      const rx = Math.max(1, (Math.abs(p1.x - p0.x) / 2) * w);
      const ry = Math.max(1, (Math.abs(p1.y - p0.y) / 2) * h);
      ctx.lineWidth = strokeW * 1.3;
      ctx.beginPath();
      ctx.ellipse(cx, cy, rx, ry, 0, 0, Math.PI * 2);
      if (s.filled) {
        ctx.save();
        ctx.globalAlpha = 0.22;
        ctx.fill();
        ctx.restore();
      }
      ctx.stroke();
      break;
    }

    case 'triangle': {
      if (s.points.length < 2) break;
      const p0 = s.points[0];
      const p1 = s.points[s.points.length - 1];
      const minX = Math.min(p0.x, p1.x) * w;
      const maxX = Math.max(p0.x, p1.x) * w;
      const minY = Math.min(p0.y, p1.y) * h;
      const maxY = Math.max(p0.y, p1.y) * h;
      const topX = (minX + maxX) / 2;

      ctx.lineWidth = strokeW * 1.3;
      ctx.beginPath();
      ctx.moveTo(topX, minY);
      ctx.lineTo(maxX, maxY);
      ctx.lineTo(minX, maxY);
      ctx.closePath();
      if (s.filled) {
        ctx.save();
        ctx.globalAlpha = 0.22;
        ctx.fill();
        ctx.restore();
      }
      ctx.stroke();
      break;
    }

    case 'text': {
      const label = (s.text || '').trim();
      if (!label) break;
      const p = s.points[0];
      const fontSize = Math.max(14, Math.round(base * (6 + sizeMult * 2.5)));
      ctx.font = `700 ${fontSize}px "Plus Jakarta Sans", system-ui, sans-serif`;
      ctx.textBaseline = 'top';
      const lines = label.split('\n');
      const lineHeight = fontSize * 1.25;
      const maxLineW = Math.max(...lines.map((l) => ctx.measureText(l).width));
      const padX = fontSize * 0.42;
      const padY = fontSize * 0.25;
      const x = p.x * w;
      const y = p.y * h;

      // Subtle dark scrim for crisp readability over slides or video
      ctx.save();
      ctx.fillStyle = s.color.toLowerCase() === '#111318' ? 'rgba(255,255,255,0.88)' : 'rgba(17,19,24,0.78)';
      ctx.beginPath();
      ctx.roundRect(x - padX, y - padY, maxLineW + padX * 2, lines.length * lineHeight + padY * 2, 8);
      ctx.fill();
      ctx.restore();

      ctx.fillStyle = s.color;
      lines.forEach((line, idx) => {
        ctx.fillText(line, x, y + idx * lineHeight);
      });
      break;
    }
  }

  ctx.restore();
}

export function renderLaserTrail(
  ctx: CanvasRenderingContext2D,
  points: LaserPoint[],
  w: number,
  h: number,
  now: number,
  color = '#FF4545',
  ttlMs = 950
): void {
  const live = points.filter((p) => now - p.createdAt < ttlMs);
  if (live.length === 0) return;

  ctx.save();
  ctx.lineCap = 'round';
  ctx.lineJoin = 'round';

  for (let i = 1; i < live.length; i++) {
    const prev = live[i - 1];
    const curr = live[i];
    const age = (now - curr.createdAt) / ttlMs;
    const alpha = Math.max(0, 1 - age);
    ctx.strokeStyle = color;
    ctx.globalAlpha = alpha * 0.72;
    ctx.lineWidth = Math.max(2, (Math.min(w, h) / 140) * alpha);
    ctx.beginPath();
    ctx.moveTo(prev.x * w, prev.y * h);
    ctx.lineTo(curr.x * w, curr.y * h);
    ctx.stroke();
  }

  const tip = live[live.length - 1];
  const tipAge = (now - tip.createdAt) / ttlMs;
  const tipAlpha = Math.max(0, 1 - tipAge);
  const r = Math.max(6, Math.min(w, h) / 85);

  ctx.globalAlpha = tipAlpha * 0.35;
  ctx.fillStyle = color;
  ctx.beginPath();
  ctx.arc(tip.x * w, tip.y * h, r * 2.1, 0, Math.PI * 2);
  ctx.fill();

  ctx.globalAlpha = tipAlpha;
  ctx.fillStyle = '#FFFFFF';
  ctx.beginPath();
  ctx.arc(tip.x * w, tip.y * h, r * 0.68, 0, Math.PI * 2);
  ctx.fill();
  ctx.restore();
}

function distToSegment(px: number, py: number, x1: number, y1: number, x2: number, y2: number): number {
  const dx = x2 - x1;
  const dy = y2 - y1;
  const lenSq = dx * dx + dy * dy;
  if (lenSq === 0) return Math.hypot(px - x1, py - y1);
  let t = ((px - x1) * dx + (py - y1) * dy) / lenSq;
  t = Math.max(0, Math.min(1, t));
  return Math.hypot(px - (x1 + t * dx), py - (y1 + t * dy));
}

/**
 * Geometric hit-testing for the Marking Remover / Eraser tool.
 * Returns true if normalized point (nx, ny) hits the given stroke.
 */
export function hitTestAnnotation(stroke: AnnotationStroke, nx: number, ny: number, tol = 0.025): boolean {
  const pts = stroke.points;
  if (pts.length === 0) return false;

  if (stroke.tool === 'text') {
    const p = pts[0];
    const approxW = Math.max(0.08, Math.min(0.45, ((stroke.text?.length || 4) * 0.014) * (0.7 + stroke.size * 0.2)));
    const approxH = 0.055 * (0.8 + stroke.size * 0.2);
    return nx >= p.x - tol && nx <= p.x + approxW + tol && ny >= p.y - tol && ny <= p.y + approxH + tol;
  }

  if (stroke.tool === 'pen' || stroke.tool === 'pencil' || stroke.tool === 'highlighter') {
    const effTol = stroke.tool === 'highlighter' ? tol * 1.55 : tol;
    if (pts.length === 1) {
      return Math.hypot(nx - pts[0].x, ny - pts[0].y) <= effTol;
    }
    for (let i = 1; i < pts.length; i++) {
      if (distToSegment(nx, ny, pts[i - 1].x, pts[i - 1].y, pts[i].x, pts[i].y) <= effTol) {
        return true;
      }
    }
    return false;
  }

  if (pts.length < 2) return false;
  const p0 = pts[0];
  const p1 = pts[pts.length - 1];

  if (stroke.tool === 'line' || stroke.tool === 'arrow') {
    return distToSegment(nx, ny, p0.x, p0.y, p1.x, p1.y) <= tol;
  }

  const minX = Math.min(p0.x, p1.x);
  const maxX = Math.max(p0.x, p1.x);
  const minY = Math.min(p0.y, p1.y);
  const maxY = Math.max(p0.y, p1.y);

  if (stroke.tool === 'box') {
    if (stroke.filled && nx >= minX && nx <= maxX && ny >= minY && ny <= maxY) return true;
    const onTop = distToSegment(nx, ny, minX, minY, maxX, minY) <= tol;
    const onBot = distToSegment(nx, ny, minX, maxY, maxX, maxY) <= tol;
    const onLeft = distToSegment(nx, ny, minX, minY, minX, maxY) <= tol;
    const onRight = distToSegment(nx, ny, maxX, minY, maxX, maxY) <= tol;
    return onTop || onBot || onLeft || onRight;
  }

  if (stroke.tool === 'circle') {
    const cx = (minX + maxX) / 2;
    const cy = (minY + maxY) / 2;
    const rx = Math.max(0.01, (maxX - minX) / 2);
    const ry = Math.max(0.01, (maxY - minY) / 2);
    const normDist = Math.hypot((nx - cx) / rx, (ny - cy) / ry);
    if (stroke.filled && normDist <= 1.08) return true;
    return Math.abs(normDist - 1) <= Math.max(0.18, tol / Math.min(rx, ry));
  }

  if (stroke.tool === 'triangle') {
    const topX = (minX + maxX) / 2;
    const d1 = distToSegment(nx, ny, topX, minY, maxX, maxY);
    const d2 = distToSegment(nx, ny, maxX, maxY, minX, maxY);
    const d3 = distToSegment(nx, ny, minX, maxY, topX, minY);
    if (d1 <= tol || d2 <= tol || d3 <= tol) return true;
    if (stroke.filled) {
      // Quick bounding box interior check for filled triangle erase usability
      return nx >= minX && nx <= maxX && ny >= minY && ny <= maxY;
    }
    return false;
  }

  return false;
}

export function clampZoomLevel(level: number): number {
  return Math.max(1, Math.min(4, Math.round(level * 100) / 100));
}

export function clampZoomCenter(cx: number, cy: number, zoom: number): { x: number; y: number } {
  const z = Math.max(1, zoom);
  const halfSpan = 0.5 / z;
  return {
    x: Math.max(halfSpan, Math.min(1 - halfSpan, cx)),
    y: Math.max(halfSpan, Math.min(1 - halfSpan, cy)),
  };
}

/**
 * Converts a normalized (0..1) pointer position on the stage element into
 * normalized (0..1) world coordinates inside the zoomed video frame.
 */
export function stageToWorldPoint(
  stageX: number,
  stageY: number,
  zoom: number,
  cx: number,
  cy: number
): { x: number; y: number } {
  const z = Math.max(1, zoom);
  const clamped = clampZoomCenter(cx, cy, z);
  return {
    x: Math.max(0, Math.min(1, clamped.x + (stageX - 0.5) / z)),
    y: Math.max(0, Math.min(1, clamped.y + (stageY - 0.5) / z)),
  };
}

/**
 * Converts normalized (0..1) world coordinates back to normalized (0..1)
 * position on the stage element for DOM overlays like inline text input.
 */
export function worldToStagePoint(
  worldX: number,
  worldY: number,
  zoom: number,
  cx: number,
  cy: number
): { x: number; y: number } {
  const z = Math.max(1, zoom);
  const clamped = clampZoomCenter(cx, cy, z);
  return {
    x: 0.5 + (worldX - clamped.x) * z,
    y: 0.5 + (worldY - clamped.y) * z,
  };
}

