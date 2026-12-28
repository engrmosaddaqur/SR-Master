import { useEffect, useRef, useState } from 'react';
import { Camera, Download, Pencil, Scissors, Share2, Trash2, X } from 'lucide-react';
import type { MediaRecordFull, MediaRecordMeta } from '../types';
import { formatBytes, formatDate, formatDuration } from '../utils/format';

interface MediaPreviewModalProps {
  record: MediaRecordFull | null;
  onClose: () => void;
  onDownload: (record: MediaRecordMeta) => void;
  onShare: (record: MediaRecordMeta) => void;
  onRename: (id: string, newName: string) => Promise<void>;
  onDelete: (record: MediaRecordMeta) => void;
  onCaptureFrame?: (videoEl: HTMLVideoElement, sourceRecord: MediaRecordFull) => Promise<void>;
  onEditInTools?: (record: MediaRecordMeta) => void;
  onAnnotateScreenshot?: (record: MediaRecordFull) => void;
}

export function MediaPreviewModal({
  record,
  onClose,
  onDownload,
  onShare,
  onRename,
  onDelete,
  onCaptureFrame,
  onEditInTools,
  onAnnotateScreenshot,
}: MediaPreviewModalProps) {
  const [objectUrl, setObjectUrl] = useState<string>('');
  const [editing, setEditing] = useState(false);
  const [draftName, setDraftName] = useState('');
  const videoRef = useRef<HTMLVideoElement | null>(null);

  useEffect(() => {
    if (!record) {
      setObjectUrl('');
      return;
    }
    const url = URL.createObjectURL(record.blob);
    setObjectUrl(url);
    setDraftName(record.name);
    setEditing(false);
    return () => {
      URL.revokeObjectURL(url);
    };
  }, [record]);

  if (!record) return null;

  const submitRename = async () => {
    const clean = draftName.trim();
    if (clean && clean !== record.name) {
      await onRename(record.id, clean);
    }
    setEditing(false);
  };

  return (
    <div
      className="fixed inset-0 z-50 bg-black/75 backdrop-blur-sm flex items-center justify-center p-4"
      onClick={onClose}
    >
      <div
        className="w-full max-w-4xl rounded-2xl border border-slate-200 dark:border-[#3A3A3D] bg-white dark:bg-[#262629] overflow-hidden shadow-2xl"
        onClick={(e) => e.stopPropagation()}
      >
        <div className="px-5 py-4 border-b border-slate-200 dark:border-[#3A3A3D] flex items-center justify-between gap-4">
          {editing ? (
            <form
              className="flex items-center gap-2 flex-1 min-w-0"
              onSubmit={(e) => {
                e.preventDefault();
                void submitRename();
              }}
            >
              <input
                type="text"
                autoFocus
                value={draftName}
                onChange={(e) => setDraftName(e.target.value)}
                className="flex-1 min-w-0 rounded-lg border border-[#2563EB] bg-slate-50 dark:bg-[#323236] px-3 py-1.5 text-sm text-slate-900 dark:text-[#F5F5F7] focus:outline-none"
              />
              <button
                type="submit"
                className="px-3 py-1.5 rounded-lg bg-[#2563EB] text-white text-xs font-medium cursor-pointer"
              >
                Save
              </button>
              <button
                type="button"
                onClick={() => setEditing(false)}
                className="px-3 py-1.5 rounded-lg bg-slate-100 dark:bg-[#323236] text-xs text-slate-600 dark:text-[#9A9AA3] cursor-pointer"
              >
                Cancel
              </button>
            </form>
          ) : (
            <div className="flex items-center gap-2 min-w-0">
              <h3 className="text-base font-semibold text-slate-900 dark:text-[#F5F5F7] truncate">
                {record.name}
              </h3>
              <button
                type="button"
                onClick={() => setEditing(true)}
                aria-label="Rename"
                className="p-1.5 rounded-lg text-slate-500 hover:bg-slate-100 dark:hover:bg-[#323236] cursor-pointer shrink-0"
              >
                <Pencil className="w-3.5 h-3.5" />
              </button>
            </div>
          )}

          <button
            type="button"
            onClick={onClose}
            aria-label="Close preview"
            className="p-2 rounded-lg text-slate-500 dark:text-[#9A9AA3] hover:bg-slate-100 dark:hover:bg-[#323236] cursor-pointer shrink-0"
          >
            <X className="w-4 h-4" />
          </button>
        </div>

        <div className="bg-black flex items-center justify-center max-h-[60vh] overflow-hidden">
          {objectUrl && record.kind === 'video' && (
            <video ref={videoRef} src={objectUrl} controls autoPlay className="w-full max-h-[60vh] object-contain" />
          )}
          {objectUrl && record.kind === 'screenshot' && (
            <img src={objectUrl} alt={record.name} className="max-w-full max-h-[60vh] object-contain" />
          )}
          {objectUrl && record.kind === 'audio' && (
            <div className="w-full p-10 flex flex-col items-center justify-center gap-6 bg-[#1E1E1F]">
              {record.thumbnailDataUrl && (
                <img
                  src={record.thumbnailDataUrl}
                  alt={record.name}
                  className="w-full max-w-md rounded-xl border border-white/10"
                />
              )}
              <audio src={objectUrl} controls autoPlay className="w-full max-w-md" />
            </div>
          )}
        </div>

        <div className="px-5 py-4 flex flex-col sm:flex-row sm:items-center sm:justify-between gap-4 border-t border-slate-200 dark:border-[#3A3A3D]">
          <div className="flex flex-wrap items-center gap-x-3 gap-y-1 text-xs text-slate-500 dark:text-[#9A9AA3] tabular-nums">
            <span>{record.extension.toUpperCase()}</span>
            <span aria-hidden="true">·</span>
            <span>{formatBytes(record.size)}</span>
            {record.kind !== 'screenshot' && (
              <>
                <span aria-hidden="true">·</span>
                <span className="font-mono">{formatDuration(record.duration)}</span>
              </>
            )}
            {record.width > 0 && record.height > 0 && (
              <>
                <span aria-hidden="true">·</span>
                <span className="font-mono">
                  {record.width}×{record.height}
                </span>
              </>
            )}
            <span aria-hidden="true">·</span>
            <span>{formatDate(record.createdAt)}</span>
          </div>

          <div className="flex flex-wrap items-center gap-2 shrink-0">
            {record.kind === 'video' && onCaptureFrame && (
              <button
                type="button"
                onClick={() => {
                  if (videoRef.current) {
                    void onCaptureFrame(videoRef.current, record);
                  }
                }}
                className="inline-flex items-center gap-1.5 px-3.5 py-2 rounded-lg bg-slate-100 hover:bg-slate-200 dark:bg-[#323236] dark:hover:bg-[#3B3B40] text-slate-800 dark:text-[#F5F5F7] text-xs font-medium cursor-pointer"
              >
                <Camera className="w-3.5 h-3.5" />
                Save Frame
              </button>
            )}
            {record.kind === 'video' && onEditInTools && (
              <button
                type="button"
                onClick={() => {
                  onClose();
                  onEditInTools(record);
                }}
                className="inline-flex items-center gap-1.5 px-3.5 py-2 rounded-lg bg-slate-100 hover:bg-slate-200 dark:bg-[#323236] dark:hover:bg-[#3B3B40] text-slate-800 dark:text-[#F5F5F7] text-xs font-medium cursor-pointer"
              >
                <Scissors className="w-3.5 h-3.5" />
                Video Tools
              </button>
            )}
            {record.kind === 'screenshot' && onAnnotateScreenshot && (
              <button
                type="button"
                onClick={() => {
                  onClose();
                  onAnnotateScreenshot(record);
                }}
                className="inline-flex items-center gap-1.5 px-3.5 py-2 rounded-lg bg-slate-100 hover:bg-slate-200 dark:bg-[#323236] dark:hover:bg-[#3B3B40] text-slate-800 dark:text-[#F5F5F7] text-xs font-medium cursor-pointer"
              >
                <Pencil className="w-3.5 h-3.5" />
                Annotate
              </button>
            )}
            <button
              type="button"
              onClick={() => onShare(record)}
              className="inline-flex items-center gap-1.5 px-3.5 py-2 rounded-lg bg-slate-100 hover:bg-slate-200 dark:bg-[#323236] dark:hover:bg-[#3B3B40] text-slate-800 dark:text-[#F5F5F7] text-xs font-medium cursor-pointer"
            >
              <Share2 className="w-3.5 h-3.5" />
              Share
            </button>
            <button
              type="button"
              onClick={() => onDownload(record)}
              className="inline-flex items-center gap-1.5 px-3.5 py-2 rounded-lg bg-[#2563EB] hover:bg-[#1D4ED8] text-white text-xs font-semibold cursor-pointer"
            >
              <Download className="w-3.5 h-3.5" />
              Download
            </button>
            <button
              type="button"
              onClick={() => {
                onClose();
                onDelete(record);
              }}
              className="inline-flex items-center gap-1.5 px-3.5 py-2 rounded-lg text-[#E1364A] hover:bg-red-500/10 text-xs font-medium cursor-pointer"
            >
              <Trash2 className="w-3.5 h-3.5" />
              Delete
            </button>
          </div>
        </div>
      </div>
    </div>
  );
}
