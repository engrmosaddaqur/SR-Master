import { useEffect, useRef, useState } from 'react';
import { Check, Crop, Maximize2, X } from 'lucide-react';
import type { ScreenshotFormat } from '../types';

interface CropRect {
  x: number;
  y: number;
  w: number;
  h: number;
}

interface RegionCropModalProps {
  imageBlob: Blob;
  format: ScreenshotFormat;
  quality: number;
  sourceLabel: string;
  onConfirm: (result: {
    blob: Blob;
    thumbnailDataUrl: string;
    width: number;
    height: number;
    sourceLabel: string;
  }) => void;
  onCancel: () => void;
}

export function RegionCropModal({
  imageBlob,
  format,
  quality,
  sourceLabel,
  onConfirm,
  onCancel,
}: RegionCropModalProps) {
  const imgRef = useRef<HTMLImageElement | null>(null);
  const [imageUrl, setImageUrl] = useState<string>('');
  const [natSize, setNatSize] = useState<{ w: number; h: number }>({ w: 0, h: 0 });
  const [selection, setSelection] = useState<CropRect | null>(null);
  const [dragStart, setDragStart] = useState<{ x: number; y: number } | null>(null);
  const [saving, setSaving] = useState(false);

  useEffect(() => {
    const url = URL.createObjectURL(imageBlob);
    setImageUrl(url);
    return () => URL.revokeObjectURL(url);
  }, [imageBlob]);

  const toPixelRect = (rect: CropRect | null) => {
    const img = imgRef.current;
    if (!img || !rect || rect.w < 4 || rect.h < 4) return null;
    const scaleX = img.naturalWidth / Math.max(1, img.clientWidth);
    const scaleY = img.naturalHeight / Math.max(1, img.clientHeight);
    const sx = Math.max(0, Math.round(rect.x * scaleX));
    const sy = Math.max(0, Math.round(rect.y * scaleY));
    const sw = Math.max(2, Math.min(img.naturalWidth - sx, Math.round(rect.w * scaleX)));
    const sh = Math.max(2, Math.min(img.naturalHeight - sy, Math.round(rect.h * scaleY)));
    return { sx, sy, sw, sh };
  };

  const handleConfirm = async (useFull = false) => {
    const img = imgRef.current;
    if (!img || saving) return;
    setSaving(true);
    try {
      const px = useFull
        ? { sx: 0, sy: 0, sw: img.naturalWidth, sh: img.naturalHeight }
        : toPixelRect(selection) ?? { sx: 0, sy: 0, sw: img.naturalWidth, sh: img.naturalHeight };

      const canvas = document.createElement('canvas');
      canvas.width = px.sw;
      canvas.height = px.sh;
      const ctx = canvas.getContext('2d');
      if (!ctx) return;
      ctx.drawImage(img, px.sx, px.sy, px.sw, px.sh, 0, 0, px.sw, px.sh);

      const thumbCanvas = document.createElement('canvas');
      const scale = Math.min(1, 480 / Math.max(1, px.sw));
      thumbCanvas.width = Math.max(1, Math.round(px.sw * scale));
      thumbCanvas.height = Math.max(1, Math.round(px.sh * scale));
      thumbCanvas.getContext('2d')?.drawImage(canvas, 0, 0, thumbCanvas.width, thumbCanvas.height);
      const thumbnailDataUrl = thumbCanvas.toDataURL('image/jpeg', 0.82);

      const mime = format === 'jpg' ? 'image/jpeg' : 'image/png';
      const blob = await new Promise<Blob>((resolve, reject) => {
        canvas.toBlob(
          (b) => (b ? resolve(b) : reject(new Error('Failed to crop image.'))),
          mime,
          format === 'jpg' ? quality : undefined
        );
      });

      onConfirm({
        blob,
        thumbnailDataUrl,
        width: px.sw,
        height: px.sh,
        sourceLabel: useFull ? sourceLabel : `${sourceLabel} (Region)`,
      });
    } finally {
      setSaving(false);
    }
  };

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        e.preventDefault();
        onCancel();
      } else if (e.key === 'Enter' && selection && selection.w >= 8 && selection.h >= 8) {
        e.preventDefault();
        void handleConfirm(false);
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  });

  const getLocalPoint = (e: React.PointerEvent<HTMLDivElement>) => {
    const img = imgRef.current;
    if (!img) return { x: 0, y: 0 };
    const r = img.getBoundingClientRect();
    return {
      x: Math.max(0, Math.min(r.width, e.clientX - r.left)),
      y: Math.max(0, Math.min(r.height, e.clientY - r.top)),
    };
  };

  const handlePointerDown = (e: React.PointerEvent<HTMLDivElement>) => {
    if (e.button !== 0) return;
    e.currentTarget.setPointerCapture(e.pointerId);
    const pt = getLocalPoint(e);
    setDragStart(pt);
    setSelection({ x: pt.x, y: pt.y, w: 0, h: 0 });
  };

  const handlePointerMove = (e: React.PointerEvent<HTMLDivElement>) => {
    if (!dragStart) return;
    const pt = getLocalPoint(e);
    setSelection({
      x: Math.min(dragStart.x, pt.x),
      y: Math.min(dragStart.y, pt.y),
      w: Math.abs(pt.x - dragStart.x),
      h: Math.abs(pt.y - dragStart.y),
    });
  };

  const handlePointerUp = () => {
    if (!dragStart) return;
    setDragStart(null);
    if (selection && (selection.w < 8 || selection.h < 8)) {
      setSelection(null);
    }
  };

  const pxInfo = toPixelRect(selection);

  return (
    <div className="fixed inset-0 z-50 bg-[#080A10]/95 backdrop-blur-sm flex flex-col select-none">
      <div className="px-4 py-3 border-b border-white/10 bg-[#12151C] flex flex-wrap items-center justify-between gap-3">
        <div className="flex items-center gap-2.5 text-sm text-[#F5F5F7]">
          <Crop className="w-4 h-4 text-[#38BDF8]" />
          <span className="font-semibold">Select Screenshot Region</span>
          <span className="hidden sm:inline text-xs text-[#9A9AA3]">
            Drag over the image · Enter to copy · Esc to cancel
          </span>
        </div>

        <div className="flex items-center gap-2">
          {pxInfo && (
            <span className="px-2.5 py-1 rounded-md bg-[#1C1F26] border border-[#2563EB]/60 text-[11px] font-mono tabular-nums text-[#38BDF8]">
              {pxInfo.sw} × {pxInfo.sh} px
            </span>
          )}
          <button
            type="button"
            disabled={saving}
            onClick={() => void handleConfirm(true)}
            className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg bg-[#2A2A2C] hover:bg-[#2C3442] text-xs font-medium text-[#F5F5F7] cursor-pointer disabled:opacity-50"
          >
            <Maximize2 className="w-3.5 h-3.5" />
            Full Image
          </button>
          <button
            type="button"
            disabled={saving || !pxInfo}
            onClick={() => void handleConfirm(false)}
            className="inline-flex items-center gap-1.5 px-3.5 py-1.5 rounded-lg bg-[#2563EB] hover:bg-[#1D4ED8] text-xs font-semibold text-white cursor-pointer disabled:opacity-40"
          >
            <Check className="w-3.5 h-3.5" />
            {saving ? 'Copying…' : 'Copy & Save Region'}
          </button>
          <button
            type="button"
            onClick={onCancel}
            aria-label="Cancel region selection"
            className="p-1.5 rounded-lg text-[#9A9AA3] hover:text-white hover:bg-white/10 cursor-pointer"
          >
            <X className="w-4 h-4" />
          </button>
        </div>
      </div>

      <div className="flex-1 flex items-center justify-center p-4 overflow-hidden">
        {imageUrl && (
          <div
            className="relative inline-block overflow-hidden rounded-lg border border-white/15 cursor-crosshair touch-none"
            onPointerDown={handlePointerDown}
            onPointerMove={handlePointerMove}
            onPointerUp={handlePointerUp}
          >
            <img
              ref={imgRef}
              src={imageUrl}
              alt="Capture preview for region selection"
              draggable={false}
              onLoad={(e) => {
                const el = e.currentTarget;
                setNatSize({ w: el.naturalWidth, h: el.naturalHeight });
              }}
              className="block max-w-[92vw] max-h-[82vh] w-auto h-auto object-contain pointer-events-none"
            />

            {selection && selection.w >= 4 && selection.h >= 4 && (
              <div
                className="pointer-events-none absolute border-2 border-[#2563EB]"
                style={{
                  left: `${selection.x}px`,
                  top: `${selection.y}px`,
                  width: `${selection.w}px`,
                  height: `${selection.h}px`,
                  boxShadow: '0 0 0 9999px rgba(8, 10, 16, 0.58)',
                }}
              >
                {pxInfo && (
                  <div className="absolute -top-6 left-0 px-1.5 py-0.5 rounded bg-[#1C1C1E] border border-[#38BDF8]/80 text-[10px] font-mono tabular-nums text-white whitespace-nowrap">
                    {pxInfo.sw} × {pxInfo.sh}
                  </div>
                )}
              </div>
            )}

            {!selection && natSize.w > 0 && (
              <div className="pointer-events-none absolute inset-0 bg-[#080A10]/30 flex items-center justify-center">
                <span className="px-3.5 py-1.5 rounded-lg bg-[#1C1C1E]/90 border border-white/15 text-xs font-medium text-white">
                  Click and drag to select an area ({natSize.w} × {natSize.h})
                </span>
              </div>
            )}
          </div>
        )}
      </div>
    </div>
  );
}
