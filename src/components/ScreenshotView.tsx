import { useState } from 'react';
import { Camera, Copy, Crop, Download, Image as ImageIcon, Pencil, Trash2 } from 'lucide-react';
import type { AppSettings, MediaRecordMeta, ScreenshotFormat } from '../types';
import { formatBytes, formatDate } from '../utils/format';

interface ScreenshotViewProps {
  settings: AppSettings;
  onUpdateSettings: (patch: Partial<AppSettings>) => void;
  records: MediaRecordMeta[];
  onTakeScreenshot: (format: ScreenshotFormat) => Promise<void>;
  onTakeRegionScreenshot: (format: ScreenshotFormat) => Promise<void>;
  onOpenRecord: (record: MediaRecordMeta) => void;
  onAnnotateRecord?: (record: MediaRecordMeta) => void;
  onCopyRecord: (record: MediaRecordMeta) => void;
  onDownloadRecord: (record: MediaRecordMeta) => void;
  onDeleteRecord: (record: MediaRecordMeta) => void;
}

export function ScreenshotView({
  settings,
  onUpdateSettings,
  records,
  onTakeScreenshot,
  onTakeRegionScreenshot,
  onOpenRecord,
  onAnnotateRecord,
  onCopyRecord,
  onDownloadRecord,
  onDeleteRecord,
}: ScreenshotViewProps) {
  const [capturing, setCapturing] = useState(false);
  const shots = records.filter((r) => r.kind === 'screenshot');

  const handleCapture = async () => {
    setCapturing(true);
    try {
      await onTakeScreenshot(settings.defaultScreenshotFormat);
    } finally {
      setCapturing(false);
    }
  };

  const handleRegionCapture = async () => {
    setCapturing(true);
    try {
      await onTakeRegionScreenshot(settings.defaultScreenshotFormat);
    } finally {
      setCapturing(false);
    }
  };

  return (
    <div className="space-y-6">
      <section className="rounded-2xl border border-slate-200 dark:border-[#3A3A3D] bg-white dark:bg-[#262629] p-6 flex flex-col md:flex-row md:items-center md:justify-between gap-6">
        <div>
          <h2 className="text-xl font-bold text-slate-900 dark:text-[#F5F5F7]">Screenshot Tool</h2>
          <p className="mt-1 text-sm text-slate-600 dark:text-[#9A9AA3]">
            Grab a crisp full-screen, window, or browser tab image — saved as PNG or JPG and automatically copied to your clipboard.
          </p>
        </div>

        <div className="flex flex-wrap items-center gap-3">
          <div className="inline-flex p-1 rounded-xl bg-slate-100 dark:bg-[#323236]">
            {(['png', 'jpg'] as ScreenshotFormat[]).map((fmt) => (
              <button
                key={fmt}
                type="button"
                onClick={() => onUpdateSettings({ defaultScreenshotFormat: fmt })}
                className={`px-3.5 py-1.5 rounded-lg text-xs font-semibold uppercase transition-colors cursor-pointer ${
                  settings.defaultScreenshotFormat === fmt
                    ? 'bg-white dark:bg-[#262629] text-slate-900 dark:text-[#F5F5F7] shadow-sm'
                    : 'text-slate-600 dark:text-[#9A9AA3]'
                }`}
              >
                {fmt}
              </button>
            ))}
          </div>

          <button
            type="button"
            disabled={capturing}
            onClick={handleRegionCapture}
            className="inline-flex items-center gap-2 px-4 py-2.5 rounded-xl bg-[#2563EB] hover:bg-[#1D4ED8] text-white text-sm font-semibold transition-colors whitespace-nowrap cursor-pointer disabled:opacity-60"
          >
            <Crop className="w-4 h-4" />
            Select Region
          </button>

          <button
            type="button"
            disabled={capturing}
            onClick={handleCapture}
            className="inline-flex items-center gap-2 px-5 py-2.5 rounded-xl bg-[#2563EB] hover:bg-[#1D4ED8] text-white text-sm font-semibold transition-colors whitespace-nowrap cursor-pointer disabled:opacity-60"
          >
            <Camera className="w-4 h-4" />
            {capturing ? 'Capturing…' : 'Capture Screenshot'}
          </button>
        </div>
      </section>

      {settings.defaultScreenshotFormat === 'jpg' && (
        <div className="rounded-xl border border-slate-200 dark:border-[#3A3A3D] bg-white dark:bg-[#262629] px-5 py-4 flex items-center gap-4 max-w-md">
          <span className="text-xs font-medium text-slate-600 dark:text-[#9A9AA3] whitespace-nowrap">JPG Quality</span>
          <input
            type="range"
            min={0.6}
            max={1}
            step={0.02}
            value={settings.screenshotQuality}
            onChange={(e) => onUpdateSettings({ screenshotQuality: Number(e.target.value) })}
            className="w-full accent-[#2563EB]"
          />
          <span className="text-xs font-mono tabular-nums text-slate-900 dark:text-[#F5F5F7]">
            {Math.round(settings.screenshotQuality * 100)}%
          </span>
        </div>
      )}

      {shots.length === 0 ? (
        <div className="rounded-2xl border border-dashed border-slate-300 dark:border-white/15 bg-white dark:bg-[#262629] py-16 px-6 text-center">
          <ImageIcon className="w-9 h-9 mx-auto text-slate-400 dark:text-[#9A9AA3]" />
          <p className="mt-3 text-sm font-semibold text-slate-900 dark:text-[#F5F5F7]">No screenshots yet</p>
          <p className="mt-1 text-xs text-slate-500 dark:text-[#9A9AA3]">
            Click Capture Screenshot above or press {settings.hotkeys.screenshot} while in the studio.
          </p>
        </div>
      ) : (
        <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-3 gap-5">
          {shots.map((shot) => (
            <div
              key={shot.id}
              className="rounded-2xl border border-slate-200 dark:border-[#3A3A3D] bg-white dark:bg-[#262629] overflow-hidden flex flex-col"
            >
              <button
                type="button"
                onClick={() => onOpenRecord(shot)}
                className="aspect-video bg-slate-900 overflow-hidden cursor-pointer"
              >
                {shot.thumbnailDataUrl ? (
                  <img src={shot.thumbnailDataUrl} alt={shot.name} className="w-full h-full object-cover hover:scale-[1.02] transition-transform" />
                ) : (
                  <div className="w-full h-full flex items-center justify-center text-[#9A9AA3]">
                    <ImageIcon className="w-8 h-8" />
                  </div>
                )}
              </button>
              <div className="p-4 flex items-center justify-between gap-3">
                <div className="min-w-0">
                  <div className="text-sm font-medium text-slate-900 dark:text-[#F5F5F7] truncate">{shot.name}</div>
                  <div className="text-xs text-slate-500 dark:text-[#9A9AA3] tabular-nums">
                    {shot.width}×{shot.height} · {shot.extension.toUpperCase()} · {formatBytes(shot.size)}
                  </div>
                  <div className="text-[11px] text-slate-400 dark:text-[#9A9AA3]/70 mt-0.5">{formatDate(shot.createdAt)}</div>
                </div>
                <div className="flex items-center gap-1 shrink-0">
                  {onAnnotateRecord && (
                    <button
                      type="button"
                      onClick={() => onAnnotateRecord(shot)}
                      aria-label="Annotate screenshot"
                      title="Annotate & Blur"
                      className="p-2 rounded-lg text-slate-600 dark:text-[#9A9AA3] hover:text-[#0EA5E9] hover:bg-sky-500/10 cursor-pointer"
                    >
                      <Pencil className="w-4 h-4" />
                    </button>
                  )}
                  <button
                    type="button"
                    onClick={() => onCopyRecord(shot)}
                    aria-label="Copy screenshot to clipboard"
                    title="Copy to clipboard"
                    className="p-2 rounded-lg text-slate-600 dark:text-[#9A9AA3] hover:bg-slate-100 dark:hover:bg-[#323236] cursor-pointer"
                  >
                    <Copy className="w-4 h-4" />
                  </button>
                  <button
                    type="button"
                    onClick={() => onDownloadRecord(shot)}
                    aria-label="Download screenshot"
                    title="Download"
                    className="p-2 rounded-lg text-slate-600 dark:text-[#9A9AA3] hover:bg-slate-100 dark:hover:bg-[#323236] cursor-pointer"
                  >
                    <Download className="w-4 h-4" />
                  </button>
                  <button
                    type="button"
                    onClick={() => onDeleteRecord(shot)}
                    aria-label="Delete screenshot"
                    className="p-2 rounded-lg text-slate-600 dark:text-[#9A9AA3] hover:text-[#E1364A] hover:bg-red-500/10 cursor-pointer"
                  >
                    <Trash2 className="w-4 h-4" />
                  </button>
                </div>
              </div>
            </div>
          ))}
        </div>
      )}
    </div>
  );
}
