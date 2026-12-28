import { useCallback, useEffect, useRef, useState } from 'react';
import {
  ArrowUpRight,
  Copy,
  EyeOff,
  Pen,
  Save,
  Square,
  Trash2,
  Type,
  Undo2,
  X,
} from 'lucide-react';
import type { MediaRecordFull, ScreenshotFormat } from '../types';
import { copyImageBlobToClipboard } from '../utils/mediaTools';

type EditorTool = 'pen' | 'arrow' | 'rect' | 'text' | 'blur';

type DrawItem =
  | { kind: 'pen'; points: { x: number; y: number }[]; color: string; size: number }
  | { kind: 'arrow'; x1: number; y1: number; x2: number; y2: number; color: string; size: number }
  | { kind: 'rect'; x1: number; y1: number; x2: number; y2: number; color: string; size: number }
  | { kind: 'text'; x: number; y: number; text: string; color: string; size: number }
  | { kind: 'blur'; x1: number; y1: number; x2: number; y2: number };

const COLORS = ['#FF3B4E', '#0EA5E9', '#FACC15', '#22C55E', '#FFFFFF', '#111827'];

interface ScreenshotAnnotatorModalProps {
  record: MediaRecordFull | null;
  format: ScreenshotFormat;
  quality: number;
  onClose: () => void;
  onSaveCopy: (record: MediaRecordFull) => Promise<void>;
  onNotice: (msg: string) => void;
  onError: (msg: string) => void;
}

export function ScreenshotAnnotatorModal({
  record,
  format,
  quality,
  onClose,
  onSaveCopy,
  onNotice,
  onError,
}: ScreenshotAnnotatorModalProps) {
  const [tool, setTool] = useState<EditorTool>('pen');
  const [color, setColor] = useState<string>('#FF3B4E');
  const [size, setSize] = useState<number>(4);
  const [items, setItems] = useState<DrawItem[]>([]);
  const [draft, setDraft] = useState<DrawItem | null>(null);
  const [textDraft, setTextDraft] = useState<{ x: number; y: number; value: string } | null>(null);
  const [imgLoaded, setImgLoaded] = useState<HTMLImageElement | null>(null);
  const [saving, setSaving] = useState(false);

  const canvasRef = useRef<HTMLCanvasElement | null>(null);
  const sourceCanvasRef = useRef<HTMLCanvasElement | null>(null);
  const draggingRef = useRef(false);

  // Load image into an offscreen source canvas so Blur mosaic can sample exact original pixels cleanly
  useEffect(() => {
    if (!record) {
      setImgLoaded(null);
      setItems([]);
      setDraft(null);
      setTextDraft(null);
      return;
    }
    const url = URL.createObjectURL(record.blob);
    const img = new Image();
    img.onload = () => {
      const off = document.createElement('canvas');
      off.width = img.naturalWidth || img.width;
      off.height = img.naturalHeight || img.height;
      const octx = off.getContext('2d');
      octx?.drawImage(img, 0, 0);
      sourceCanvasRef.current = off;
      setImgLoaded(img);
      setItems([]);
      setDraft(null);
    };
    img.onerror = () => {
      onError('Could not load screenshot image for editing.');
      onClose();
    };
    img.src = url;
    return () => {
      URL.revokeObjectURL(url);
    };
  }, [onClose, onError, record]);

  const drawItem = useCallback(
    (ctx: CanvasRenderingContext2D, item: DrawItem, w: number, h: number) => {
      ctx.save();
      if (item.kind === 'pen') {
        if (item.points.length < 2) {
          ctx.restore();
          return;
        }
        ctx.strokeStyle = item.color;
        ctx.lineWidth = item.size;
        ctx.lineCap = 'round';
        ctx.lineJoin = 'round';
        ctx.beginPath();
        ctx.moveTo(item.points[0].x * w, item.points[0].y * h);
        for (let i = 1; i < item.points.length; i += 1) {
          ctx.lineTo(item.points[i].x * w, item.points[i].y * h);
        }
        ctx.stroke();
      } else if (item.kind === 'arrow') {
        const x1 = item.x1 * w;
        const y1 = item.y1 * h;
        const x2 = item.x2 * w;
        const y2 = item.y2 * h;
        ctx.strokeStyle = item.color;
        ctx.lineWidth = item.size;
        ctx.lineCap = 'round';
        ctx.beginPath();
        ctx.moveTo(x1, y1);
        ctx.lineTo(x2, y2);
        ctx.stroke();
        const angle = Math.atan2(y2 - y1, x2 - x1);
        const head = Math.max(14, item.size * 4.5);
        ctx.beginPath();
        ctx.moveTo(x2, y2);
        ctx.lineTo(x2 - head * Math.cos(angle - 0.5), y2 - head * Math.sin(angle - 0.5));
        ctx.moveTo(x2, y2);
        ctx.lineTo(x2 - head * Math.cos(angle + 0.5), y2 - head * Math.sin(angle + 0.5));
        ctx.stroke();
      } else if (item.kind === 'rect') {
        const rx = Math.min(item.x1, item.x2) * w;
        const ry = Math.min(item.y1, item.y2) * h;
        const rw = Math.abs(item.x2 - item.x1) * w;
        const rh = Math.abs(item.y2 - item.y1) * h;
        ctx.strokeStyle = item.color;
        ctx.lineWidth = item.size;
        ctx.strokeRect(rx, ry, rw, rh);
      } else if (item.kind === 'text') {
        const fs = Math.max(18, Math.round((Math.max(w, h) / 1100) * (16 + item.size * 3.5)));
        ctx.font = `700 ${fs}px system-ui, -apple-system, sans-serif`;
        ctx.fillStyle = item.color;
        ctx.shadowColor = 'rgba(0,0,0,0.75)';
        ctx.shadowBlur = 4;
        ctx.textBaseline = 'middle';
        ctx.fillText(item.text, item.x * w, item.y * h);
      } else if (item.kind === 'blur') {
        const src = sourceCanvasRef.current;
        if (!src) {
          ctx.restore();
          return;
        }
        const rx = Math.max(0, Math.floor(Math.min(item.x1, item.x2) * w));
        const ry = Math.max(0, Math.floor(Math.min(item.y1, item.y2) * h));
        const rw = Math.min(w - rx, Math.ceil(Math.abs(item.x2 - item.x1) * w));
        const rh = Math.min(h - ry, Math.ceil(Math.abs(item.y2 - item.y1) * h));
        if (rw >= 4 && rh >= 4) {
          const sctx = src.getContext('2d');
          const step = Math.max(10, Math.round(Math.max(w, h) / 90));
          if (sctx) {
            const imgData = sctx.getImageData(rx, ry, rw, rh).data;
            for (let by = 0; by < rh; by += step) {
              for (let bx = 0; bx < rw; bx += step) {
                const sx = Math.min(rw - 1, bx + Math.floor(step / 2));
                const sy = Math.min(rh - 1, by + Math.floor(step / 2));
                const idx = (sy * rw + sx) * 4;
                ctx.fillStyle = `rgb(${imgData[idx]}, ${imgData[idx + 1]}, ${imgData[idx + 2]})`;
                ctx.fillRect(rx + bx, ry + by, Math.min(step, rw - bx), Math.min(step, rh - by));
              }
            }
          }
        }
      }
      ctx.restore();
    },
    []
  );

  // Render image + annotations to visible canvas
  useEffect(() => {
    const canvas = canvasRef.current;
    const src = sourceCanvasRef.current;
    if (!canvas || !src || !imgLoaded) return;
    canvas.width = src.width;
    canvas.height = src.height;
    const ctx = canvas.getContext('2d');
    if (!ctx) return;
    ctx.drawImage(src, 0, 0);
    for (const item of items) {
      drawItem(ctx, item, canvas.width, canvas.height);
    }
    if (draft) {
      drawItem(ctx, draft, canvas.width, canvas.height);
      if (draft.kind === 'blur') {
        const rx = Math.min(draft.x1, draft.x2) * canvas.width;
        const ry = Math.min(draft.y1, draft.y2) * canvas.height;
        const rw = Math.abs(draft.x2 - draft.x1) * canvas.width;
        const rh = Math.abs(draft.y2 - draft.y1) * canvas.height;
        ctx.save();
        ctx.strokeStyle = 'rgba(255,255,255,0.85)';
        ctx.lineWidth = 2;
        ctx.setLineDash([6, 4]);
        ctx.strokeRect(rx, ry, rw, rh);
        ctx.restore();
      }
    }
  }, [draft, drawItem, imgLoaded, items]);

  if (!record) return null;

  const getNormPoint = (e: React.PointerEvent<HTMLCanvasElement>) => {
    const rect = e.currentTarget.getBoundingClientRect();
    return {
      x: Math.max(0, Math.min(1, (e.clientX - rect.left) / Math.max(rect.width, 1))),
      y: Math.max(0, Math.min(1, (e.clientY - rect.top) / Math.max(rect.height, 1))),
    };
  };

  const handlePointerDown = (e: React.PointerEvent<HTMLCanvasElement>) => {
    const pt = getNormPoint(e);
    if (tool === 'text') {
      setTextDraft({ x: pt.x, y: pt.y, value: '' });
      return;
    }
    e.currentTarget.setPointerCapture(e.pointerId);
    draggingRef.current = true;
    if (tool === 'pen') {
      setDraft({ kind: 'pen', points: [pt], color, size: size * 2 });
    } else if (tool === 'arrow') {
      setDraft({ kind: 'arrow', x1: pt.x, y1: pt.y, x2: pt.x, y2: pt.y, color, size: size * 1.6 });
    } else if (tool === 'rect') {
      setDraft({ kind: 'rect', x1: pt.x, y1: pt.y, x2: pt.x, y2: pt.y, color, size: size * 1.5 });
    } else if (tool === 'blur') {
      setDraft({ kind: 'blur', x1: pt.x, y1: pt.y, x2: pt.x, y2: pt.y });
    }
  };

  const handlePointerMove = (e: React.PointerEvent<HTMLCanvasElement>) => {
    if (!draggingRef.current || !draft) return;
    const pt = getNormPoint(e);
    if (draft.kind === 'pen') {
      setDraft({ ...draft, points: [...draft.points, pt] });
    } else if (draft.kind !== 'text') {
      setDraft({ ...draft, x2: pt.x, y2: pt.y });
    }
  };

  const handlePointerUp = () => {
    if (!draggingRef.current) return;
    draggingRef.current = false;
    if (draft) {
      if (draft.kind === 'pen' && draft.points.length >= 2) {
        setItems((prev) => [...prev, draft]);
      } else if (
        draft.kind !== 'pen' &&
        draft.kind !== 'text' &&
        (Math.abs(draft.x2 - draft.x1) > 0.006 || Math.abs(draft.y2 - draft.y1) > 0.006)
      ) {
        setItems((prev) => [...prev, draft]);
      }
    }
    setDraft(null);
  };

  const commitText = () => {
    if (!textDraft) return;
    const clean = textDraft.value.trim();
    if (clean) {
      setItems((prev) => [
        ...prev,
        { kind: 'text', x: textDraft.x, y: textDraft.y, text: clean, color, size },
      ]);
    }
    setTextDraft(null);
  };

  const renderExportBlob = async (): Promise<{ blob: Blob; thumb: string; w: number; h: number }> => {
    const canvas = canvasRef.current;
    if (!canvas) throw new Error('Canvas not ready.');
    const mime = format === 'jpg' ? 'image/jpeg' : 'image/png';
    const blob = await new Promise<Blob>((resolve, reject) => {
      canvas.toBlob(
        (b) => (b ? resolve(b) : reject(new Error('Could not encode edited screenshot.'))),
        mime,
        format === 'jpg' ? quality : undefined
      );
    });
    const thumbCanvas = document.createElement('canvas');
    const scale = Math.min(1, 480 / Math.max(canvas.width, 1));
    thumbCanvas.width = Math.max(1, Math.round(canvas.width * scale));
    thumbCanvas.height = Math.max(1, Math.round(canvas.height * scale));
    thumbCanvas.getContext('2d')?.drawImage(canvas, 0, 0, thumbCanvas.width, thumbCanvas.height);
    return {
      blob,
      thumb: thumbCanvas.toDataURL('image/jpeg', 0.82),
      w: canvas.width,
      h: canvas.height,
    };
  };

  const handleSave = async () => {
    setSaving(true);
    try {
      const { blob, thumb, w, h } = await renderExportBlob();
      const name = `${record.name}_Edit`;
      await onSaveCopy({
        id: `${Date.now()}_${Math.random().toString(36).slice(2, 8)}`,
        kind: 'screenshot',
        name,
        mimeType: format === 'jpg' ? 'image/jpeg' : 'image/png',
        extension: format,
        size: blob.size,
        duration: 0,
        width: w,
        height: h,
        createdAt: Date.now(),
        thumbnailDataUrl: thumb,
        sourceLabel: `Edited from ${record.name}`,
        blob,
      });
      onNotice(`Saved annotated screenshot "${name}.${format}" to library.`);
      onClose();
    } catch {
      onError('Failed to save annotated screenshot.');
    } finally {
      setSaving(false);
    }
  };

  const handleCopy = async () => {
    try {
      const { blob } = await renderExportBlob();
      const ok = await copyImageBlobToClipboard(blob);
      if (ok) onNotice('Copied annotated screenshot to clipboard.');
      else onError('Clipboard copy is blocked by this browser context.');
    } catch {
      onError('Failed to copy annotated screenshot.');
    }
  };

  const toolButtons: { id: EditorTool; label: string; icon: typeof Pen }[] = [
    { id: 'pen', label: 'Pen', icon: Pen },
    { id: 'arrow', label: 'Arrow', icon: ArrowUpRight },
    { id: 'rect', label: 'Rect', icon: Square },
    { id: 'text', label: 'Text', icon: Type },
    { id: 'blur', label: 'Blur', icon: EyeOff },
  ];

  return (
    <div className="fixed inset-0 z-50 bg-black/85 backdrop-blur-sm flex flex-col">
      {/* Top Toolbar */}
      <div className="px-4 py-3 bg-[#19191B] border-b border-white/10 flex flex-wrap items-center justify-between gap-3">
        <div className="flex flex-wrap items-center gap-2">
          <div className="inline-flex items-center gap-1 bg-[#262629] p-1 rounded-xl border border-white/10">
            {toolButtons.map(({ id, label, icon: Icon }) => (
              <button
                key={id}
                type="button"
                onClick={() => setTool(id)}
                className={`inline-flex items-center gap-1.5 px-2.5 py-1.5 rounded-lg text-xs font-medium cursor-pointer transition-colors ${
                  tool === id ? 'bg-[#0EA5E9] text-white' : 'text-[#9A9AA3] hover:text-white'
                }`}
              >
                <Icon className="w-3.5 h-3.5" />
                <span>{label}</span>
              </button>
            ))}
          </div>

          <div className="flex items-center gap-1.5 px-2">
            {COLORS.map((hex) => (
              <button
                key={hex}
                type="button"
                aria-label={`Color ${hex}`}
                onClick={() => setColor(hex)}
                className={`w-6 h-6 rounded-full cursor-pointer border-2 transition-transform ${
                  color === hex ? 'border-white scale-110' : 'border-white/30'
                }`}
                style={{ backgroundColor: hex }}
              />
            ))}
          </div>

          <select
            aria-label="Stroke size"
            value={size}
            onChange={(e) => setSize(Number(e.target.value))}
            className="rounded-lg bg-[#262629] border border-white/10 px-2.5 py-1.5 text-xs text-white"
          >
            <option value={2}>Thin</option>
            <option value={4}>Medium</option>
            <option value={7}>Thick</option>
          </select>
        </div>

        <div className="flex items-center gap-2">
          <button
            type="button"
            disabled={items.length === 0}
            onClick={() => setItems((prev) => prev.slice(0, -1))}
            className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg bg-[#262629] hover:bg-[#323236] text-xs font-medium text-white cursor-pointer disabled:opacity-40"
          >
            <Undo2 className="w-3.5 h-3.5" />
            Undo
          </button>
          <button
            type="button"
            disabled={items.length === 0}
            onClick={() => setItems([])}
            className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg bg-[#262629] hover:bg-[#323236] text-xs font-medium text-white cursor-pointer disabled:opacity-40"
          >
            <Trash2 className="w-3.5 h-3.5" />
            Clear
          </button>
          <button
            type="button"
            onClick={() => void handleCopy()}
            className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg bg-[#262629] hover:bg-[#323236] text-xs font-medium text-white cursor-pointer"
          >
            <Copy className="w-3.5 h-3.5" />
            Copy
          </button>
          <button
            type="button"
            disabled={saving}
            onClick={() => void handleSave()}
            className="inline-flex items-center gap-1.5 px-3.5 py-1.5 rounded-lg bg-[#0EA5E9] hover:bg-[#0284C7] text-xs font-semibold text-white cursor-pointer disabled:opacity-60"
          >
            <Save className="w-3.5 h-3.5" />
            {saving ? 'Saving…' : 'Save Copy'}
          </button>
          <button
            type="button"
            onClick={onClose}
            aria-label="Close editor"
            className="p-1.5 rounded-lg text-[#9A9AA3] hover:bg-white/10 hover:text-white cursor-pointer"
          >
            <X className="w-4 h-4" />
          </button>
        </div>
      </div>

      {/* Canvas Stage */}
      <div className="flex-1 min-h-0 flex items-center justify-center p-4 overflow-auto relative">
        <canvas
          ref={canvasRef}
          onPointerDown={handlePointerDown}
          onPointerMove={handlePointerMove}
          onPointerUp={handlePointerUp}
          onPointerCancel={handlePointerUp}
          className="max-w-full max-h-full object-contain rounded-lg shadow-2xl cursor-crosshair touch-none"
        />

        {textDraft && (
          <div className="absolute inset-0 bg-black/50 flex items-center justify-center p-4">
            <form
              className="w-full max-w-sm rounded-2xl border border-white/15 bg-[#1E1E22] p-4 space-y-3 shadow-2xl"
              onSubmit={(e) => {
                e.preventDefault();
                commitText();
              }}
            >
              <div className="text-sm font-semibold text-white">Add Text Label</div>
              <input
                type="text"
                autoFocus
                value={textDraft.value}
                onChange={(e) => setTextDraft({ ...textDraft, value: e.target.value })}
                placeholder="Type label text…"
                className="w-full rounded-lg border border-white/15 bg-[#2B2B31] px-3 py-2 text-sm text-white focus:outline-none focus:border-[#0EA5E9]"
              />
              <div className="flex justify-end gap-2">
                <button
                  type="button"
                  onClick={() => setTextDraft(null)}
                  className="px-3 py-1.5 rounded-lg bg-white/10 text-xs text-white cursor-pointer"
                >
                  Cancel
                </button>
                <button
                  type="submit"
                  className="px-3.5 py-1.5 rounded-lg bg-[#0EA5E9] text-xs font-semibold text-white cursor-pointer"
                >
                  Add
                </button>
              </div>
            </form>
          </div>
        )}
      </div>
    </div>
  );
}
