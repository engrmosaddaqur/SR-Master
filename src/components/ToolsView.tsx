import { useEffect, useRef, useState } from 'react';
import { ArrowDown, ArrowUp, AudioLines, Camera, Download, Film, Layers, Play, Scissors, Sliders, Upload } from 'lucide-react';
import {
  VIDEO_BITRATE_MAP,
  type AppSettings,
  type MediaRecordFull,
  type MediaRecordMeta,
  type ResolutionPreset,
  type VideoQualityPreset,
} from '../types';
import { extractAudioToWav } from '../utils/audioMixer';
import { getMediaRecord } from '../utils/db';
import { formatBytes, formatDate, formatDuration, triggerDownload } from '../utils/format';
import {
  captureFrameFromElement,
  copyImageBlobToClipboard,
  generateAudioThumbnail,
  generateVideoThumbnail,
  mergeVideoBlobs,
  processVideoExport,
} from '../utils/mediaTools';

interface ToolsViewProps {
  settings: AppSettings;
  records: MediaRecordMeta[];
  initialRecordId?: string | null;
  onMediaSaved: (record: MediaRecordFull) => Promise<void>;
  onImportFiles: (files: FileList) => Promise<void>;
  onError: (msg: string) => void;
  onNotice: (msg: string) => void;
}

export function ToolsView({
  settings,
  records,
  initialRecordId,
  onMediaSaved,
  onImportFiles,
  onError,
  onNotice,
}: ToolsViewProps) {
  const videoRecords = records.filter((r) => r.kind === 'video');
  const [selectedId, setSelectedId] = useState<string>(initialRecordId || videoRecords[0]?.id || '');
  const [activeRecord, setActiveRecord] = useState<MediaRecordFull | null>(null);
  const [videoUrl, setVideoUrl] = useState<string>('');
  const [duration, setDuration] = useState<number>(0);
  const [startSec, setStartSec] = useState<number>(0);
  const [endSec, setEndSec] = useState<number>(0);
  const [targetRes, setTargetRes] = useState<ResolutionPreset | 'original'>('original');
  const [targetQuality, setTargetQuality] = useState<VideoQualityPreset>('medium');
  const [playbackRate, setPlaybackRate] = useState<number>(1);
  const [processing, setProcessing] = useState<boolean>(false);
  const [previewingCut, setPreviewingCut] = useState<boolean>(false);
  const [progress, setProgress] = useState<number>(0);
  const [taskLabel, setTaskLabel] = useState<string>('');
  const [mergeQueue, setMergeQueue] = useState<string[]>([]);

  const videoRef = useRef<HTMLVideoElement | null>(null);
  const abortRef = useRef<AbortController | null>(null);
  const fileInputRef = useRef<HTMLInputElement | null>(null);

  useEffect(() => {
    if (initialRecordId) {
      setSelectedId(initialRecordId);
    }
  }, [initialRecordId]);

  useEffect(() => {
    if (videoRecords.length === 0) {
      if (selectedId) setSelectedId('');
    } else if (!selectedId || !videoRecords.some((r) => r.id === selectedId)) {
      setSelectedId(videoRecords[0].id);
    }
  }, [selectedId, videoRecords]);

  useEffect(() => {
    let active = true;
    let url = '';
    if (!selectedId) {
      setActiveRecord(null);
      setVideoUrl('');
      return undefined;
    }
    void getMediaRecord(selectedId).then((rec) => {
      if (!active) return;
      setActiveRecord(rec);
      if (rec) {
        url = URL.createObjectURL(rec.blob);
        setVideoUrl(url);
        const dur = Math.max(0.5, rec.duration || 0);
        setDuration(dur);
        setStartSec(0);
        setEndSec(dur);
      } else {
        setVideoUrl('');
      }
    });
    return () => {
      active = false;
      if (url) URL.revokeObjectURL(url);
    };
  }, [selectedId]);

  const handlePreviewCut = () => {
    const vid = videoRef.current;
    if (!vid) return;
    if (previewingCut) {
      vid.pause();
      setPreviewingCut(false);
      return;
    }
    vid.currentTime = startSec;
    setPreviewingCut(true);
    void vid.play().catch(() => setPreviewingCut(false));
  };

  const handleExportVideo = async () => {
    if (!activeRecord) return;
    setProcessing(true);
    setProgress(0);
    setTaskLabel('Re-encoding trimmed video…');
    const controller = new AbortController();
    abortRef.current = controller;

    try {
      const result = await processVideoExport({
        sourceBlob: activeRecord.blob,
        startSec,
        endSec,
        targetResolution: targetRes,
        targetQuality,
        playbackRate,
        preferredFormat: settings.preferredFormat,
        onProgress: setProgress,
        signal: controller.signal,
      });

      const thumb = await generateVideoThumbnail(result.blob, result.width, result.height);
      const speedTag = playbackRate !== 1 ? `_${playbackRate}x` : '';
      const outName = `${activeRecord.name}_Export${speedTag}_${Math.round(result.duration)}s`;
      const saved: MediaRecordFull = {
        id: `${Date.now()}_${Math.random().toString(36).slice(2, 8)}`,
        kind: 'video',
        name: outName,
        mimeType: result.mimeType,
        extension: result.extension,
        size: result.blob.size,
        duration: result.duration,
        width: result.width,
        height: result.height,
        fps: 30,
        hasAudio: true,
        createdAt: Date.now(),
        thumbnailDataUrl: thumb.thumbnail,
        sourceLabel: `Exported from ${activeRecord.name}`,
        blob: result.blob,
      };
      await onMediaSaved(saved);
      onNotice(`Exported "${outName}.${result.extension}" (${formatBytes(result.blob.size)}) to library.`);
    } catch (err) {
      if (err instanceof Error && err.message === 'Export cancelled.') {
        onNotice('Video export cancelled.');
      } else {
        onError(err instanceof Error ? err.message : 'Video export failed.');
      }
    } finally {
      setProcessing(false);
      setProgress(0);
      setTaskLabel('');
      abortRef.current = null;
    }
  };

  const handleExtractAudio = async () => {
    if (!activeRecord) return;
    setProcessing(true);
    setTaskLabel('Decoding & extracting WAV audio…');
    setProgress(40);
    try {
      const { wavBlob, duration: audioDur, sampleRate, channels } = await extractAudioToWav(activeRecord.blob);
      const name = `${activeRecord.name}_Audio`;
      const saved: MediaRecordFull = {
        id: `${Date.now()}_${Math.random().toString(36).slice(2, 8)}`,
        kind: 'audio',
        name,
        mimeType: 'audio/wav',
        extension: 'wav',
        size: wavBlob.size,
        duration: audioDur,
        width: 0,
        height: 0,
        hasAudio: true,
        createdAt: Date.now(),
        thumbnailDataUrl: generateAudioThumbnail(name),
        sourceLabel: `${sampleRate / 1000} kHz · ${channels}ch WAV`,
        blob: wavBlob,
      };
      await onMediaSaved(saved);
      triggerDownload(wavBlob, `${name}.wav`);
      onNotice(`Extracted audio track "${name}.wav" (${formatBytes(wavBlob.size)}).`);
    } catch {
      onError('Could not extract audio. Make sure the selected recording includes an audio track.');
    } finally {
      setProcessing(false);
      setTaskLabel('');
      setProgress(0);
    }
  };

  const handleGrabFrame = async () => {
    const vid = videoRef.current;
    if (!vid || !activeRecord) return;
    try {
      const fmt = settings.defaultScreenshotFormat;
      const frame = captureFrameFromElement(vid, fmt, settings.screenshotQuality);
      const blob = await frame.blob;
      const name = `${activeRecord.name}_Frame_${Math.round(vid.currentTime)}s`;
      await onMediaSaved({
        id: `${Date.now()}_${Math.random().toString(36).slice(2, 8)}`,
        kind: 'screenshot',
        name,
        mimeType: fmt === 'jpg' ? 'image/jpeg' : 'image/png',
        extension: fmt,
        size: blob.size,
        duration: 0,
        width: frame.width,
        height: frame.height,
        createdAt: Date.now(),
        thumbnailDataUrl: frame.thumbnailDataUrl,
        sourceLabel: `Frame from ${activeRecord.name}`,
        blob,
      });
      const copied = await copyImageBlobToClipboard(blob);
      onNotice(
        copied
          ? `Copied to clipboard & saved "${name}.${fmt}".`
          : `Saved frame screenshot "${name}.${fmt}".`
      );
    } catch {
      onError('Could not capture frame from video.');
    }
  };

  const toggleMergeClip = (id: string) => {
    setMergeQueue((prev) => (prev.includes(id) ? prev.filter((item) => item !== id) : [...prev, id]));
  };

  const moveMergeClip = (index: number, delta: number) => {
    setMergeQueue((prev) => {
      const next = [...prev];
      const target = index + delta;
      if (target < 0 || target >= next.length) return prev;
      [next[index], next[target]] = [next[target], next[index]];
      return next;
    });
  };

  const handleMergeClips = async () => {
    const validIds = mergeQueue.filter((id) => videoRecords.some((v) => v.id === id));
    if (validIds.length < 2) {
      onError('Select at least 2 videos to merge.');
      return;
    }
    setProcessing(true);
    setProgress(0);
    setTaskLabel(`Merging ${validIds.length} clips…`);
    const controller = new AbortController();
    abortRef.current = controller;
    try {
      const blobs: Blob[] = [];
      for (const id of validIds) {
        const rec = await getMediaRecord(id);
        if (!rec) throw new Error('One of the selected clips could not be loaded.');
        blobs.push(rec.blob);
      }
      const result = await mergeVideoBlobs({
        clips: blobs,
        targetQuality,
        preferredFormat: settings.preferredFormat,
        onProgress: (pct, idx, total) => {
          setProgress(pct);
          setTaskLabel(`Merging clip ${idx} of ${total}…`);
        },
        signal: controller.signal,
      });
      const thumb = await generateVideoThumbnail(result.blob, result.width, result.height);
      const outName = `${settings.fileNamePrefix}_Merged_${validIds.length}clips`;
      await onMediaSaved({
        id: `${Date.now()}_${Math.random().toString(36).slice(2, 8)}`,
        kind: 'video',
        name: outName,
        mimeType: result.mimeType,
        extension: result.extension,
        size: result.blob.size,
        duration: result.duration,
        width: result.width,
        height: result.height,
        fps: 30,
        hasAudio: true,
        createdAt: Date.now(),
        thumbnailDataUrl: thumb.thumbnail,
        sourceLabel: `Merged ${validIds.length} clips`,
        blob: result.blob,
      });
      setMergeQueue([]);
      onNotice(`Merged ${validIds.length} clips into "${outName}.${result.extension}".`);
    } catch (err) {
      if (err instanceof Error && err.message === 'Merge cancelled.') {
        onNotice('Video merge cancelled.');
      } else {
        onError(err instanceof Error ? err.message : 'Failed to merge selected videos.');
      }
    } finally {
      abortRef.current = null;
      setProcessing(false);
      setTaskLabel('');
      setProgress(0);
    }
  };

  const clipLen = Math.max(0, endSec - startSec) / playbackRate;
  const estBytes = Math.round(((VIDEO_BITRATE_MAP[targetQuality].bps + 128_000) / 8) * clipLen);
  const validMergeIds = mergeQueue.filter((id) => videoRecords.some((v) => v.id === id));

  return (
    <>
      <input
        ref={fileInputRef}
        type="file"
        accept="video/*"
        className="hidden"
        onChange={(e) => {
          if (e.target.files && e.target.files.length > 0) {
            void onImportFiles(e.target.files);
          }
          e.target.value = '';
        }}
      />

      {videoRecords.length === 0 ? (
        <div className="rounded-2xl border border-dashed border-slate-300 dark:border-white/15 bg-white dark:bg-[#262629] py-16 px-6 text-center">
          <Scissors className="w-9 h-9 mx-auto text-slate-400 dark:text-[#9A9AA3]" />
          <h2 className="mt-3 text-base font-semibold text-slate-900 dark:text-[#F5F5F7]">No videos ready for editing</h2>
          <p className="mt-1 text-xs text-slate-500 dark:text-[#9A9AA3] max-w-sm mx-auto">
            Record a screen video or import an existing MP4/WebM file to trim, compress, inspect metadata, and extract WAV audio.
          </p>
          <button
            type="button"
            onClick={() => fileInputRef.current?.click()}
            className="mt-5 inline-flex items-center gap-2 px-5 py-2.5 rounded-xl bg-[#2563EB] hover:bg-[#1D4ED8] text-white text-xs font-semibold cursor-pointer"
          >
            <Upload className="w-3.5 h-3.5" />
            Import Video File
          </button>
        </div>
      ) : (
        <div className="grid grid-cols-1 xl:grid-cols-12 gap-6 items-start">
          <div className="xl:col-span-8 space-y-5">
            {/* Source Picker */}
            <div className="rounded-2xl border border-slate-200 dark:border-[#3A3A3D] bg-white dark:bg-[#262629] p-4 flex flex-col sm:flex-row sm:items-center gap-3">
              <span className="text-xs font-semibold text-slate-700 dark:text-[#9A9AA3] whitespace-nowrap">Source Video</span>
              <select
                value={selectedId}
                disabled={processing}
                onChange={(e) => setSelectedId(e.target.value)}
                className="flex-1 min-w-0 rounded-xl border border-slate-200 dark:border-[#3A3A3D] bg-slate-50 dark:bg-[#323236] px-3 py-2 text-xs text-slate-900 dark:text-[#F5F5F7]"
              >
                {videoRecords.map((r) => (
                  <option key={r.id} value={r.id}>
                    {r.name} ({formatDuration(r.duration)} · {formatBytes(r.size)})
                  </option>
                ))}
              </select>
              <button
                type="button"
                disabled={processing}
                onClick={() => fileInputRef.current?.click()}
                className="inline-flex items-center justify-center gap-1.5 px-3 py-2 rounded-xl bg-slate-100 hover:bg-slate-200 dark:bg-[#323236] text-xs font-medium text-slate-800 dark:text-[#F5F5F7] whitespace-nowrap cursor-pointer shrink-0"
              >
                <Upload className="w-3.5 h-3.5" />
                Import
              </button>
            </div>

            {/* Video Preview */}
            <div className="rounded-2xl overflow-hidden border border-slate-200 dark:border-[#3A3A3D] bg-black aspect-video flex items-center justify-center">
              {videoUrl ? (
                <video
                  ref={videoRef}
                  src={videoUrl}
                  controls
                  onLoadedMetadata={(e) => {
                    const d = e.currentTarget.duration;
                    if (Number.isFinite(d) && d > 0) {
                      setDuration(d);
                      setEndSec(d);
                    }
                  }}
                  onTimeUpdate={(e) => {
                    if (previewingCut && e.currentTarget.currentTime >= endSec) {
                      e.currentTarget.pause();
                      setPreviewingCut(false);
                    }
                  }}
                  onPause={() => setPreviewingCut(false)}
                  className="w-full h-full object-contain"
                />
              ) : (
                <Film className="w-10 h-10 text-white/30" />
              )}
            </div>

            {/* Trim Range Controls */}
            <div className="rounded-2xl border border-slate-200 dark:border-[#3A3A3D] bg-white dark:bg-[#262629] p-5 space-y-4">
              <div className="flex flex-wrap items-center justify-between gap-2">
                <h3 className="text-sm font-semibold text-slate-900 dark:text-[#F5F5F7]">Trim Range</h3>
                <div className="flex items-center gap-3">
                  <span className="font-mono text-xs tabular-nums text-[#00A88B] dark:text-[#0EA5E9]">
                    Clip: {formatDuration(clipLen)}
                  </span>
                  <button
                    type="button"
                    disabled={processing}
                    onClick={handlePreviewCut}
                    className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg bg-slate-100 hover:bg-slate-200 dark:bg-[#323236] text-xs font-medium text-slate-800 dark:text-[#F5F5F7] cursor-pointer"
                  >
                    <Play className="w-3 h-3" />
                    {previewingCut ? 'Stop Preview' : 'Preview Cut'}
                  </button>
                </div>
              </div>

              <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
                <label className="space-y-1.5">
                  <div className="flex justify-between text-xs text-slate-500 dark:text-[#9A9AA3]">
                    <span>Start Point</span>
                    <span className="font-mono tabular-nums">{formatDuration(startSec)}</span>
                  </div>
                  <input
                    type="range"
                    min={0}
                    max={Math.max(0.5, duration - 0.25)}
                    step={0.1}
                    value={startSec}
                    disabled={processing}
                    onChange={(e) => {
                      const v = Number(e.target.value);
                      setStartSec(v);
                      if (v >= endSec - 0.25) setEndSec(Math.min(duration, v + 0.25));
                      if (videoRef.current) videoRef.current.currentTime = v;
                    }}
                    className="w-full accent-[#2563EB]"
                  />
                </label>

                <label className="space-y-1.5">
                  <div className="flex justify-between text-xs text-slate-500 dark:text-[#9A9AA3]">
                    <span>End Point</span>
                    <span className="font-mono tabular-nums">{formatDuration(endSec)}</span>
                  </div>
                  <input
                    type="range"
                    min={Math.min(duration, startSec + 0.25)}
                    max={Math.max(0.5, duration)}
                    step={0.1}
                    value={endSec}
                    disabled={processing}
                    onChange={(e) => {
                      const v = Number(e.target.value);
                      setEndSec(v);
                      if (videoRef.current) videoRef.current.currentTime = v;
                    }}
                    className="w-full accent-[#0EA5E9]"
                  />
                </label>
              </div>

              {processing && (
                <div className="space-y-2 pt-2">
                  <div className="flex items-center justify-between text-xs text-slate-600 dark:text-[#9A9AA3]">
                    <span>{taskLabel}</span>
                    <span className="font-mono tabular-nums">{progress}%</span>
                  </div>
                  <div className="h-2 w-full rounded-full bg-slate-100 dark:bg-white/10 overflow-hidden">
                    <div
                      className="h-full bg-[#2563EB] rounded-full transition-[width] duration-150"
                      style={{ width: `${progress}%` }}
                    />
                  </div>
                </div>
              )}
            </div>
          </div>

          {/* Export / Compression / Metadata Inspector */}
          <aside className="xl:col-span-4 space-y-5">
            <div className="rounded-2xl border border-slate-200 dark:border-[#3A3A3D] bg-white dark:bg-[#262629] p-5 space-y-4">
              <div className="flex items-center gap-2 text-sm font-semibold text-slate-900 dark:text-[#F5F5F7]">
                <Sliders className="w-4 h-4 text-[#2563EB]" />
                Export & Compress
              </div>

              <label className="block space-y-1.5">
                <span className="text-xs text-slate-500 dark:text-[#9A9AA3]">Target Resolution</span>
                <select
                  value={targetRes}
                  disabled={processing}
                  onChange={(e) => setTargetRes(e.target.value as ResolutionPreset | 'original')}
                  className="w-full rounded-lg border border-slate-200 dark:border-[#3A3A3D] bg-slate-50 dark:bg-[#323236] px-3 py-2 text-xs text-slate-900 dark:text-[#F5F5F7]"
                >
                  <option value="original">Keep Original</option>
                  <option value="1080p">1080p Full HD</option>
                  <option value="720p">720p HD</option>
                  <option value="480p">480p Compact</option>
                </select>
              </label>

              <label className="block space-y-1.5">
                <span className="text-xs text-slate-500 dark:text-[#9A9AA3]">Compression Quality</span>
                <select
                  value={targetQuality}
                  disabled={processing}
                  onChange={(e) => setTargetQuality(e.target.value as VideoQualityPreset)}
                  className="w-full rounded-lg border border-slate-200 dark:border-[#3A3A3D] bg-slate-50 dark:bg-[#323236] px-3 py-2 text-xs text-slate-900 dark:text-[#F5F5F7]"
                >
                  {(Object.keys(VIDEO_BITRATE_MAP) as VideoQualityPreset[]).map((q) => (
                    <option key={q} value={q}>
                      {VIDEO_BITRATE_MAP[q].label} ({VIDEO_BITRATE_MAP[q].hint.split(' · ')[0]})
                    </option>
                  ))}
                </select>
              </label>

              <label className="block space-y-1.5">
                <span className="text-xs text-slate-500 dark:text-[#9A9AA3]">Playback Speed</span>
                <select
                  value={playbackRate}
                  disabled={processing}
                  onChange={(e) => setPlaybackRate(Number(e.target.value))}
                  className="w-full rounded-lg border border-slate-200 dark:border-[#3A3A3D] bg-slate-50 dark:bg-[#323236] px-3 py-2 text-xs text-slate-900 dark:text-[#F5F5F7]"
                >
                  <option value={0.5}>0.5× (Slow Motion)</option>
                  <option value={0.75}>0.75×</option>
                  <option value={1}>1× (Normal)</option>
                  <option value={1.25}>1.25×</option>
                  <option value={1.5}>1.5×</option>
                  <option value={2}>2× (Timelapse)</option>
                </select>
              </label>

              <div className="rounded-xl bg-slate-50 dark:bg-[#323236] px-3.5 py-2.5 flex items-center justify-between text-xs">
                <span className="text-slate-500 dark:text-[#9A9AA3]">Est. Max Output</span>
                <span className="font-mono font-semibold tabular-nums text-slate-900 dark:text-[#F5F5F7]">
                  ~{formatBytes(estBytes)}
                </span>
              </div>

              <div className="space-y-2 pt-1">
                {processing ? (
                  <button
                    type="button"
                    onClick={() => abortRef.current?.abort()}
                    className="w-full py-2.5 rounded-xl bg-[#E1364A] text-white text-xs font-semibold cursor-pointer"
                  >
                    Cancel Export
                  </button>
                ) : (
                  <button
                    type="button"
                    onClick={handleExportVideo}
                    className="w-full inline-flex items-center justify-center gap-2 py-2.5 rounded-xl bg-[#2563EB] hover:bg-[#1D4ED8] text-white text-xs font-semibold cursor-pointer"
                  >
                    <Download className="w-3.5 h-3.5" />
                    Export Trimmed Video
                  </button>
                )}

                <div className="grid grid-cols-2 gap-2">
                  <button
                    type="button"
                    disabled={processing}
                    onClick={handleExtractAudio}
                    className="inline-flex items-center justify-center gap-1.5 py-2.5 rounded-xl bg-slate-100 hover:bg-slate-200 dark:bg-[#323236] dark:hover:bg-[#3B3B40] text-slate-900 dark:text-[#F5F5F7] text-xs font-medium cursor-pointer disabled:opacity-50"
                  >
                    <AudioLines className="w-3.5 h-3.5" />
                    Extract WAV
                  </button>
                  <button
                    type="button"
                    disabled={processing}
                    onClick={() => void handleGrabFrame()}
                    className="inline-flex items-center justify-center gap-1.5 py-2.5 rounded-xl bg-slate-100 hover:bg-slate-200 dark:bg-[#323236] dark:hover:bg-[#3B3B40] text-slate-900 dark:text-[#F5F5F7] text-xs font-medium cursor-pointer disabled:opacity-50"
                  >
                    <Camera className="w-3.5 h-3.5" />
                    Save Frame
                  </button>
                </div>
              </div>
            </div>

            {activeRecord && (
              <div className="rounded-2xl border border-slate-200 dark:border-[#3A3A3D] bg-white dark:bg-[#262629] p-5 space-y-2.5">
                <h3 className="text-xs font-semibold text-slate-900 dark:text-[#F5F5F7] mb-3">Video Metadata</h3>
                <div className="space-y-2 text-xs tabular-nums">
                  <div className="flex justify-between gap-2">
                    <span className="text-slate-500 dark:text-[#9A9AA3]">Dimensions</span>
                    <span className="font-mono text-slate-900 dark:text-[#F5F5F7]">
                      {activeRecord.width}×{activeRecord.height}
                    </span>
                  </div>
                  <div className="flex justify-between gap-2">
                    <span className="text-slate-500 dark:text-[#9A9AA3]">Duration</span>
                    <span className="font-mono text-slate-900 dark:text-[#F5F5F7]">
                      {formatDuration(activeRecord.duration)}
                    </span>
                  </div>
                  <div className="flex justify-between gap-2">
                    <span className="text-slate-500 dark:text-[#9A9AA3]">File Size</span>
                    <span className="font-mono text-slate-900 dark:text-[#F5F5F7]">
                      {formatBytes(activeRecord.size)}
                    </span>
                  </div>
                  <div className="flex justify-between gap-2">
                    <span className="text-slate-500 dark:text-[#9A9AA3]">MIME Type</span>
                    <span className="font-mono text-slate-900 dark:text-[#F5F5F7] truncate max-w-[170px]">
                      {activeRecord.mimeType}
                    </span>
                  </div>
                  <div className="flex justify-between gap-2">
                    <span className="text-slate-500 dark:text-[#9A9AA3]">Created</span>
                    <span className="text-slate-900 dark:text-[#F5F5F7]">{formatDate(activeRecord.createdAt)}</span>
                  </div>
                </div>
              </div>
            )}
          </aside>
        </div>
      )}

      {/* Multi-Clip Video Merger */}
      {videoRecords.length >= 2 && (
        <section className="mt-6 rounded-2xl border border-slate-200 dark:border-[#3A3A3D] bg-white dark:bg-[#262629] p-6 space-y-4">
          <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-3">
            <div>
              <h2 className="text-base font-semibold text-slate-900 dark:text-[#F5F5F7] inline-flex items-center gap-2">
                <Layers className="w-4 h-4 text-[#00A88F]" />
                Multi-Clip Video Merger
              </h2>
              <p className="text-xs text-slate-500 dark:text-[#9A9AA3] mt-0.5">
                Pick 2 or more clips in order to stitch them into one continuous recording in your library.
              </p>
            </div>
            <button
              type="button"
              disabled={processing || validMergeIds.length < 2}
              onClick={() => void handleMergeClips()}
              className="inline-flex items-center justify-center gap-2 px-4 py-2.5 rounded-xl bg-[#00A88F] hover:bg-[#008F7A] text-white text-xs font-semibold cursor-pointer disabled:opacity-50 whitespace-nowrap"
            >
              <Layers className="w-3.5 h-3.5" />
              {processing && taskLabel.startsWith('Merging')
                ? `${taskLabel} (${progress}%)`
                : `Merge Selected (${validMergeIds.length})`}
            </button>
          </div>

          <div className="grid grid-cols-1 md:grid-cols-2 gap-2.5">
            {videoRecords.map((rec) => {
              const orderIdx = validMergeIds.indexOf(rec.id);
              const selected = orderIdx >= 0;
              return (
                <div
                  key={rec.id}
                  className={`flex items-center gap-3 p-3 rounded-xl border transition-colors ${
                    selected
                      ? 'border-[#00A88F] bg-[#00A88F]/10'
                      : 'border-slate-200 dark:border-[#3A3A3D] bg-slate-50 dark:bg-[#323236]'
                  }`}
                >
                  <input
                    type="checkbox"
                    checked={selected}
                    onChange={() => toggleMergeClip(rec.id)}
                    aria-label={`Select ${rec.name} for merging`}
                    className="w-4 h-4 accent-[#00A88F] shrink-0 cursor-pointer"
                  />
                  <div className="min-w-0 flex-1">
                    <div className="text-xs font-medium text-slate-900 dark:text-[#F5F5F7] truncate">
                      {selected ? `${orderIdx + 1}. ` : ''}
                      {rec.name}
                    </div>
                    <div className="text-[11px] text-slate-500 dark:text-[#9A9AA3] tabular-nums">
                      {formatDuration(rec.duration)} · {formatBytes(rec.size)}
                    </div>
                  </div>
                  {selected && (
                    <div className="flex items-center gap-1 shrink-0">
                      <button
                        type="button"
                        aria-label="Move clip up"
                        disabled={orderIdx === 0}
                        onClick={() => moveMergeClip(orderIdx, -1)}
                        className="p-1 rounded-md bg-white/70 dark:bg-[#262629] text-slate-700 dark:text-[#F5F5F7] disabled:opacity-30 cursor-pointer"
                      >
                        <ArrowUp className="w-3.5 h-3.5" />
                      </button>
                      <button
                        type="button"
                        aria-label="Move clip down"
                        disabled={orderIdx === validMergeIds.length - 1}
                        onClick={() => moveMergeClip(orderIdx, 1)}
                        className="p-1 rounded-md bg-white/70 dark:bg-[#262629] text-slate-700 dark:text-[#F5F5F7] disabled:opacity-30 cursor-pointer"
                      >
                        <ArrowDown className="w-3.5 h-3.5" />
                      </button>
                    </div>
                  )}
                </div>
              );
            })}
          </div>
        </section>
      )}
    </>
  );
}
