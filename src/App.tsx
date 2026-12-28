import { useCallback, useEffect, useState } from 'react';
import JSZip from 'jszip';
import {
  ArrowLeft,
  Camera,
  FolderOpen,
  Home,
  Info,
  List,
  Mic,
  Monitor,
  Moon,
  Scissors,
  Settings,
  Square,
  Sun,
  X,
} from 'lucide-react';
import {
  DEFAULT_SETTINGS,
  type AppSettings,
  type AppView,
  type MediaRecordFull,
  type MediaRecordMeta,
  type ScreenshotFormat,
  type StorageSummary,
} from './types';
import { useStudioRecorder } from './hooks/useStudioRecorder';
import {
  cleanupOldMedia,
  deleteMediaRecord,
  getMediaRecord,
  getStorageSummary,
  listMediaMeta,
  renameMediaRecord,
  saveMediaRecord,
} from './utils/db';
import {
  buildDefaultFileName,
  formatBytes,
  formatDuration,
  loadSettings,
  matchesHotkey,
  persistSettings,
  selectVideoCodec,
  triggerDownload,
} from './utils/format';
import {
  captureFrameFromElement,
  captureOneShotScreenshot,
  copyImageBlobToClipboard,
  generateAudioThumbnail,
  generateVideoThumbnail,
} from './utils/mediaTools';
import { HomeView } from './components/HomeView';
import { RecorderView } from './components/RecorderView';
import { AudioRecorderView } from './components/AudioRecorderView';
import { ScreenshotView } from './components/ScreenshotView';
import { LibraryView } from './components/LibraryView';
import { ToolsView } from './components/ToolsView';
import { BlueprintsView } from './components/BlueprintsView';
import { SettingsView } from './components/SettingsView';
import { AboutView } from './components/AboutView';
import { MediaPreviewModal } from './components/MediaPreviewModal';
import { RegionCropModal } from './components/RegionCropModal';
import { ScreenshotAnnotatorModal } from './components/ScreenshotAnnotatorModal';

const APP_ICON_SRC = '/sr-master-icon.png';

const NAV_ITEMS: { id: AppView; label: string; icon: typeof Home }[] = [
  { id: 'home', label: 'Home', icon: Home },
  { id: 'recorder', label: 'Screen Recorder', icon: Monitor },
  { id: 'audio', label: 'Audio Recorder', icon: Mic },
  { id: 'screenshot', label: 'Screenshot', icon: Camera },
  { id: 'library', label: 'Video Library', icon: FolderOpen },
  { id: 'tools', label: 'Video Tools', icon: Scissors },
  { id: 'settings', label: 'Settings', icon: Settings },
  { id: 'about', label: 'About', icon: Info },
];

const MOBILE_TABS: { id: AppView; label: string; icon: typeof Home }[] = [
  { id: 'home', label: 'Home', icon: Home },
  { id: 'recorder', label: 'Record', icon: Monitor },
  { id: 'library', label: 'Videos', icon: FolderOpen },
  { id: 'tools', label: 'Tools', icon: Scissors },
  { id: 'settings', label: 'Settings', icon: Settings },
];

interface ToastMessage {
  id: number;
  kind: 'error' | 'notice';
  text: string;
}

export default function App() {
  const [settings, setSettings] = useState<AppSettings>(() => {
    const saved = loadSettings();
    if (!saved) return DEFAULT_SETTINGS;
    return {
      ...DEFAULT_SETTINGS,
      ...saved,
      webcam: { ...DEFAULT_SETTINGS.webcam, ...(saved.webcam || {}) },
      crop: { ...DEFAULT_SETTINGS.crop, ...(saved.crop || {}) },
      hotkeys: { ...DEFAULT_SETTINGS.hotkeys, ...(saved.hotkeys || {}) },
    };
  });

  const [view, setView] = useState<AppView>('home');
  const [records, setRecords] = useState<MediaRecordMeta[]>([]);
  const [storage, setStorage] = useState<StorageSummary>({
    usedBytes: 0,
    quotaBytes: 0,
    libraryBytes: 0,
    videoCount: 0,
    audioCount: 0,
    screenshotCount: 0,
  });
  const [previewRecord, setPreviewRecord] = useState<MediaRecordFull | null>(null);
  const [annotatingRecord, setAnnotatingRecord] = useState<MediaRecordFull | null>(null);
  const [pendingRegionShot, setPendingRegionShot] = useState<{
    blob: Blob;
    format: ScreenshotFormat;
    sourceLabel: string;
  } | null>(null);
  const [deleteTarget, setDeleteTarget] = useState<MediaRecordMeta | null>(null);
  const [toolsRecordId, setToolsRecordId] = useState<string | null>(null);
  const [stealthMode, setStealthMode] = useState(false);
  const [toasts, setToasts] = useState<ToastMessage[]>([]);

  // Apply Tailwind v4 `.dark` class cleanly to document root
  useEffect(() => {
    const root = document.documentElement;
    if (settings.theme === 'dark') {
      root.classList.add('dark');
    } else {
      root.classList.remove('dark');
    }
    persistSettings(settings);
  }, [settings]);

  const pushToast = useCallback((kind: 'error' | 'notice', text: string) => {
    const id = Date.now() + Math.random();
    setToasts((prev) => [...prev.slice(-2), { id, kind, text }]);
    window.setTimeout(() => {
      setToasts((prev) => prev.filter((t) => t.id !== id));
    }, kind === 'error' ? 5200 : 3400);
  }, []);

  const onError = useCallback((msg: string) => pushToast('error', msg), [pushToast]);
  const onNotice = useCallback((msg: string) => pushToast('notice', msg), [pushToast]);

  const refreshLibrary = useCallback(async () => {
    try {
      const items = await listMediaMeta();
      setRecords(items);
      const summary = await getStorageSummary(items);
      setStorage(summary);
    } catch {
      // IndexedDB unavailable in restricted mode
    }
  }, []);

  useEffect(() => {
    const runInit = async () => {
      if (settings.autoCleanupDays > 0) {
        try {
          const removed = await cleanupOldMedia(settings.autoCleanupDays);
          if (removed > 0) {
            onNotice(`Auto-cleanup removed ${removed} capture${removed === 1 ? '' : 's'} older than ${settings.autoCleanupDays} days.`);
          }
        } catch {
          // ignore
        }
      }
      await refreshLibrary();
    };
    void runInit();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const handleMediaSaved = useCallback(
    async (record: MediaRecordFull) => {
      await saveMediaRecord(record);
      await refreshLibrary();
    },
    [refreshLibrary]
  );

  const recorder = useStudioRecorder({
    settings,
    onMediaSaved: handleMediaSaved,
    onError,
    onNotice,
  });

  const updateSettings = useCallback((patch: Partial<AppSettings>) => {
    setSettings((prev) => ({ ...prev, ...patch }));
  }, []);

  const updateWebcam = useCallback((patch: Partial<AppSettings['webcam']>) => {
    setSettings((prev) => ({ ...prev, webcam: { ...prev.webcam, ...patch } }));
  }, []);

  const updateCrop = useCallback((patch: Partial<AppSettings['crop']>) => {
    setSettings((prev) => ({ ...prev, crop: { ...prev.crop, ...patch } }));
  }, []);

  const updateHotkeys = useCallback((patch: Partial<AppSettings['hotkeys']>) => {
    setSettings((prev) => ({ ...prev, hotkeys: { ...prev.hotkeys, ...patch } }));
  }, []);

  const resetDefaults = useCallback(() => {
    setSettings(DEFAULT_SETTINGS);
    onNotice('Settings reset to SR Master defaults.');
  }, [onNotice]);

  const handleTakeScreenshot = useCallback(
    async (format: ScreenshotFormat) => {
      try {
        const result = await captureOneShotScreenshot(format, settings.screenshotQuality);
        const name = buildDefaultFileName(settings.fileNamePrefix, 'screenshot');
        await handleMediaSaved({
          id: `${Date.now()}_${Math.random().toString(36).slice(2, 8)}`,
          kind: 'screenshot',
          name,
          mimeType: format === 'jpg' ? 'image/jpeg' : 'image/png',
          extension: format,
          size: result.blob.size,
          duration: 0,
          width: result.width,
          height: result.height,
          createdAt: Date.now(),
          thumbnailDataUrl: result.thumbnailDataUrl,
          sourceLabel: result.sourceLabel,
          blob: result.blob,
        });
        const copied = await copyImageBlobToClipboard(result.blob);
        onNotice(
          copied
            ? `Copied to clipboard & saved "${name}.${format}".`
            : `Saved screenshot "${name}.${format}".`
        );
      } catch (err) {
        if (err instanceof Error && err.name === 'NotAllowedError') {
          onError('Screenshot permission was cancelled.');
        } else {
          onError(err instanceof Error ? err.message : 'Screenshot capture failed.');
        }
      }
    },
    [handleMediaSaved, onError, onNotice, settings.fileNamePrefix, settings.screenshotQuality]
  );

  const handleTakeRegionScreenshot = useCallback(
    async (format: ScreenshotFormat) => {
      try {
        const result = await captureOneShotScreenshot('png', 1);
        setPendingRegionShot({
          blob: result.blob,
          format,
          sourceLabel: result.sourceLabel,
        });
      } catch (err) {
        if (err instanceof Error && err.name === 'NotAllowedError') {
          onError('Screenshot permission was cancelled.');
        } else {
          onError(err instanceof Error ? err.message : 'Screenshot capture failed.');
        }
      }
    },
    [onError]
  );

  const handleConfirmRegionCrop = useCallback(
    async (result: {
      blob: Blob;
      thumbnailDataUrl: string;
      width: number;
      height: number;
      sourceLabel: string;
    }) => {
      if (!pendingRegionShot) return;
      const format = pendingRegionShot.format;
      setPendingRegionShot(null);
      try {
        const name = buildDefaultFileName(settings.fileNamePrefix, 'screenshot');
        await handleMediaSaved({
          id: `${Date.now()}_${Math.random().toString(36).slice(2, 8)}`,
          kind: 'screenshot',
          name,
          mimeType: format === 'jpg' ? 'image/jpeg' : 'image/png',
          extension: format,
          size: result.blob.size,
          duration: 0,
          width: result.width,
          height: result.height,
          createdAt: Date.now(),
          thumbnailDataUrl: result.thumbnailDataUrl,
          sourceLabel: result.sourceLabel,
          blob: result.blob,
        });
        const copied = await copyImageBlobToClipboard(result.blob);
        onNotice(
          copied
            ? `Copied region to clipboard & saved "${name}.${format}".`
            : `Saved region screenshot "${name}.${format}".`
        );
      } catch {
        onError('Failed to save cropped screenshot.');
      }
    },
    [handleMediaSaved, onError, onNotice, pendingRegionShot, settings.fileNamePrefix]
  );

  // Focused studio hotkeys
  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      const target = e.target as HTMLElement | null;
      if (target && (target.tagName === 'INPUT' || target.tagName === 'TEXTAREA' || target.tagName === 'SELECT')) {
        return;
      }
      if (matchesHotkey(e, settings.hotkeys.startStop)) {
        e.preventDefault();
        if (recorder.status === 'idle') {
          setView('recorder');
          void recorder.startRecording('screen');
        } else {
          recorder.stopRecording();
        }
      } else if (matchesHotkey(e, settings.hotkeys.pauseResume)) {
        e.preventDefault();
        if (recorder.status === 'recording') recorder.pauseRecording();
        else if (recorder.status === 'paused') recorder.resumeRecording();
      } else if (matchesHotkey(e, settings.hotkeys.screenshot)) {
        e.preventDefault();
        if (recorder.status === 'recording' || recorder.status === 'paused') {
          void recorder.captureSnapshotFromActive();
        } else {
          void handleTakeScreenshot(settings.defaultScreenshotFormat);
        }
      } else if (matchesHotkey(e, settings.hotkeys.muteMic)) {
        e.preventDefault();
        updateSettings({ micMuted: !settings.micMuted });
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [
    handleTakeScreenshot,
    recorder,
    settings.defaultScreenshotFormat,
    settings.hotkeys,
    settings.micMuted,
    updateSettings,
  ]);

  const handleOpenRecord = useCallback(
    async (meta: MediaRecordMeta) => {
      try {
        const full = await getMediaRecord(meta.id);
        if (!full) {
          onError('Media file could not be loaded from local storage.');
          return;
        }
        setPreviewRecord(full);
      } catch {
        onError('Failed to open media file.');
      }
    },
    [onError]
  );

  const handleOpenAnnotator = useCallback(
    async (meta: MediaRecordMeta) => {
      try {
        const full = await getMediaRecord(meta.id);
        if (!full) {
          onError('Screenshot could not be loaded for editing.');
          return;
        }
        setAnnotatingRecord(full);
      } catch {
        onError('Failed to open screenshot editor.');
      }
    },
    [onError]
  );

  const handleDownloadRecord = useCallback(
    async (meta: MediaRecordMeta) => {
      try {
        const full = await getMediaRecord(meta.id);
        if (!full) {
          onError('Media file not found.');
          return;
        }
        triggerDownload(full.blob, `${full.name}.${full.extension}`);
      } catch {
        onError('Failed to export file.');
      }
    },
    [onError]
  );

  const handleCopyRecord = useCallback(
    async (meta: MediaRecordMeta) => {
      try {
        const full = await getMediaRecord(meta.id);
        if (!full) {
          onError('Media file not found.');
          return;
        }
        const copied = await copyImageBlobToClipboard(full.blob);
        if (copied) {
          onNotice(`Copied "${full.name}" to clipboard.`);
        } else {
          onError('Clipboard image copy is blocked by this browser context.');
        }
      } catch {
        onError('Failed to copy image to clipboard.');
      }
    },
    [onError, onNotice]
  );

  const handleRenameRecord = useCallback(
    async (id: string, newName: string) => {
      try {
        await renameMediaRecord(id, newName);
        await refreshLibrary();
        setPreviewRecord((prev) => (prev && prev.id === id ? { ...prev, name: newName } : prev));
        onNotice(`Renamed to "${newName}".`);
      } catch {
        onError('Failed to rename file.');
      }
    },
    [onError, onNotice, refreshLibrary]
  );

  const confirmDelete = useCallback(async () => {
    if (!deleteTarget) return;
    const { id, name } = deleteTarget;
    try {
      await deleteMediaRecord(id);
      setDeleteTarget(null);
      setPreviewRecord((prev) => (prev && prev.id === id ? null : prev));
      setToolsRecordId((prev) => (prev === id ? null : prev));
      await refreshLibrary();
      onNotice(`Deleted "${name}".`);
    } catch {
      onError('Failed to delete file.');
    }
  }, [deleteTarget, onError, onNotice, refreshLibrary]);

  const handleEditInTools = useCallback((meta: MediaRecordMeta) => {
    setToolsRecordId(meta.id);
    setView('tools');
  }, []);

  const handleCaptureFrameFromModal = useCallback(
    async (videoEl: HTMLVideoElement, sourceRecord: MediaRecordFull) => {
      try {
        const fmt = settings.defaultScreenshotFormat;
        const frame = captureFrameFromElement(videoEl, fmt, settings.screenshotQuality);
        const blob = await frame.blob;
        const name = `${sourceRecord.name}_Frame_${Math.round(videoEl.currentTime || 0)}s`;
        await handleMediaSaved({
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
          sourceLabel: `Frame from ${sourceRecord.name}`,
          blob,
        });
        const copied = await copyImageBlobToClipboard(blob);
        onNotice(
          copied
            ? `Copied to clipboard & saved "${name}.${fmt}".`
            : `Saved screenshot "${name}.${fmt}".`
        );
      } catch {
        onError('Failed to capture frame from video.');
      }
    },
    [handleMediaSaved, onError, onNotice, settings.defaultScreenshotFormat, settings.screenshotQuality]
  );

  const handleBatchDelete = useCallback(
    async (ids: string[]) => {
      try {
        const idSet = new Set(ids);
        for (const id of ids) {
          await deleteMediaRecord(id);
        }
        setPreviewRecord((prev) => (prev && idSet.has(prev.id) ? null : prev));
        setToolsRecordId((prev) => (prev && idSet.has(prev) ? null : prev));
        await refreshLibrary();
        onNotice(`Deleted ${ids.length} item${ids.length === 1 ? '' : 's'} from your library.`);
      } catch {
        onError('Failed to delete selected items.');
      }
    },
    [onError, onNotice, refreshLibrary]
  );

  const handleBatchExportZip = useCallback(
    async (ids: string[]) => {
      try {
        const zip = new JSZip();
        let added = 0;
        for (const id of ids) {
          const rec = await getMediaRecord(id);
          if (rec) {
            zip.file(`${rec.name}.${rec.extension}`, rec.blob);
            added += 1;
          }
        }
        if (added === 0) {
          onError('No files found to export.');
          return;
        }
        const blob = await zip.generateAsync({ type: 'blob' });
        triggerDownload(blob, `SR-Master-Backup-${new Date().toISOString().slice(0, 10)}.zip`);
        onNotice(`Exported ${added} file${added === 1 ? '' : 's'} into ZIP archive.`);
      } catch {
        onError('Failed to create backup ZIP archive.');
      }
    },
    [onError, onNotice]
  );

  const handleShareRecord = useCallback(
    async (meta: MediaRecordMeta) => {
      try {
        const full = await getMediaRecord(meta.id);
        if (!full) {
          onError('Media file not found.');
          return;
        }
        const file = new File([full.blob], `${full.name}.${full.extension}`, {
          type: full.mimeType || 'application/octet-stream',
        });
        const navWithShare = navigator as Navigator & {
          canShare?: (data: ShareData) => boolean;
          share?: (data: ShareData) => Promise<void>;
        };
        if (navWithShare.share && navWithShare.canShare?.({ files: [file] })) {
          await navWithShare.share({ title: full.name, files: [file] });
        } else {
          triggerDownload(full.blob, `${full.name}.${full.extension}`);
          onNotice('Direct file sharing is unavailable here — downloaded file instead.');
        }
      } catch (err) {
        if (err instanceof Error && err.name === 'AbortError') return;
        onError('Could not share media file.');
      }
    },
    [onError, onNotice]
  );

  const handleImportFiles = useCallback(
    async (files: FileList) => {
      let imported = 0;
      for (const file of Array.from(files)) {
        try {
          const dotIdx = file.name.lastIndexOf('.');
          const baseName = dotIdx > 0 ? file.name.slice(0, dotIdx) : file.name;
          const rawExt = dotIdx > 0 ? file.name.slice(dotIdx + 1).toLowerCase() : '';
          const isVideo =
            file.type.startsWith('video/') ||
            (!file.type && ['mp4', 'webm', 'mkv', 'avi', 'mov', 'm4v', 'ogv'].includes(rawExt));
          const isAudio =
            file.type.startsWith('audio/') ||
            (!file.type && ['mp3', 'wav', 'm4a', 'ogg', 'flac', 'aac', 'opus'].includes(rawExt));
          const isImage =
            file.type.startsWith('image/') ||
            (!file.type && ['png', 'jpg', 'jpeg', 'webp', 'gif', 'bmp'].includes(rawExt));
          if (!isVideo && !isAudio && !isImage) {
            onError(`Skipped unsupported file "${file.name}".`);
            continue;
          }
          const ext = rawExt || (isVideo ? 'mp4' : isAudio ? 'mp3' : 'png');

          let thumb = '';
          let width = 0;
          let height = 0;
          let duration = 0;

          if (isVideo) {
            const meta = await generateVideoThumbnail(file);
            thumb = meta.thumbnail;
            width = meta.width;
            height = meta.height;
            duration = meta.duration;
          } else if (isAudio) {
            thumb = generateAudioThumbnail(baseName);
            duration = await new Promise<number>((resolve) => {
              const a = document.createElement('audio');
              const u = URL.createObjectURL(file);
              a.preload = 'metadata';
              a.onloadedmetadata = () => {
                URL.revokeObjectURL(u);
                resolve(Number.isFinite(a.duration) ? a.duration : 0);
              };
              a.onerror = () => {
                URL.revokeObjectURL(u);
                resolve(0);
              };
              a.src = u;
            });
          } else {
            const imgMeta = await new Promise<{ thumb: string; w: number; h: number }>((resolve) => {
              const img = new Image();
              const u = URL.createObjectURL(file);
              img.onload = () => {
                const canvas = document.createElement('canvas');
                const scale = Math.min(1, 480 / Math.max(img.width, 1));
                canvas.width = Math.max(1, Math.round(img.width * scale));
                canvas.height = Math.max(1, Math.round(img.height * scale));
                canvas.getContext('2d')?.drawImage(img, 0, 0, canvas.width, canvas.height);
                URL.revokeObjectURL(u);
                resolve({ thumb: canvas.toDataURL('image/jpeg', 0.82), w: img.width, h: img.height });
              };
              img.onerror = () => {
                URL.revokeObjectURL(u);
                resolve({ thumb: '', w: 0, h: 0 });
              };
              img.src = u;
            });
            thumb = imgMeta.thumb;
            width = imgMeta.w;
            height = imgMeta.h;
          }

          await saveMediaRecord({
            id: `${Date.now()}_${Math.random().toString(36).slice(2, 8)}`,
            kind: isVideo ? 'video' : isAudio ? 'audio' : 'screenshot',
            name: baseName,
            mimeType: file.type || 'application/octet-stream',
            extension: ext,
            size: file.size,
            duration,
            width,
            height,
            hasAudio: isVideo || isAudio,
            createdAt: Date.now(),
            thumbnailDataUrl: thumb,
            sourceLabel: 'Imported File',
            blob: file,
          });
          imported += 1;
        } catch {
          onError(`Failed to import "${file.name}".`);
        }
      }
      if (imported > 0) {
        await refreshLibrary();
        onNotice(`Imported ${imported} file${imported === 1 ? '' : 's'} into your library.`);
      }
    },
    [onError, onNotice, refreshLibrary]
  );

  const currentNav = NAV_ITEMS.find((n) => n.id === view) || NAV_ITEMS[0];
  const activeCodec = selectVideoCodec(settings.preferredFormat);

  const hideShell = stealthMode && view === 'recorder';

  const lockViewport = view === 'home' && !hideShell;

  return (
    <div className={`${lockViewport ? 'h-[100dvh] overflow-hidden' : 'min-h-screen'} flex bg-[#F4F6F9] dark:bg-[#1E1E1F] text-slate-900 dark:text-[#F5F5F7] transition-colors`}>
      {/* Desktop Left Sidebar */}
      {!hideShell && (
      <aside className="hidden lg:flex lg:w-60 lg:flex-col lg:fixed lg:inset-y-0 border-r border-slate-200 dark:border-[#2C2C2E] bg-white dark:bg-[#19191B] z-20">
        <div className="h-16 px-5 flex items-center gap-3 border-b border-slate-200 dark:border-[#2C2C2E]">
          <img
            src={APP_ICON_SRC}
            alt="SR Master logo"
            referrerPolicy="no-referrer"
            className="w-8 h-8 rounded-lg object-cover shrink-0"
          />
          <span className="font-bold tracking-tight text-base whitespace-nowrap">SR Master</span>
        </div>

        <nav className="flex-1 p-3 space-y-1 overflow-y-auto">
          {NAV_ITEMS.map((item) => {
            const Icon = item.icon;
            const active = view === item.id;
            return (
              <button
                key={item.id}
                type="button"
                onClick={() => setView(item.id)}
                className={`w-full flex items-center gap-3 px-3.5 py-2.5 rounded-xl text-sm font-medium transition-colors whitespace-nowrap cursor-pointer border ${
                  active
                    ? 'bg-blue-50 border-[#2563EB]/70 text-[#1D4ED8] dark:bg-[#1D2E3B] dark:border-[#2563EB]/80 dark:text-[#F5F5F7]'
                    : 'border-transparent text-slate-600 dark:text-[#9A9AA3] hover:bg-slate-100 dark:hover:bg-[#2A2A2C] hover:text-slate-900 dark:hover:text-[#F5F5F7]'
                }`}
              >
                <Icon className={`w-4 h-4 shrink-0 ${active ? 'text-[#2563EB] dark:text-[#0EA5E9]' : ''}`} />
                <span>{item.label}</span>
              </button>
            );
          })}
        </nav>

        <div className="p-4 border-t border-slate-200 dark:border-[#2C2C2E] text-xs text-slate-500 dark:text-[#9A9AA3]">
          <div className="font-medium text-slate-700 dark:text-[#F5F5F7]">SR Master v1.0.0</div>
          <div className="mt-0.5">by Mosaddaq</div>
        </div>
      </aside>
      )}

      {/* Main Content Shell */}
      <div className={`flex-1 flex flex-col min-w-0 min-h-0 ${hideShell ? '' : 'lg:pl-60'}`}>
        {/* Top Header */}
        {!hideShell && (
        <header className="sticky top-0 z-10 h-16 px-4 sm:px-6 lg:px-8 border-b border-slate-200 dark:border-[#2C2C2E] bg-white/90 dark:bg-[#19191B]/95 backdrop-blur-md flex items-center justify-between gap-4">
          <div className="flex items-center gap-2.5 min-w-0">
            {view !== 'home' && (
              <button
                type="button"
                aria-label="Back to Home"
                onClick={() => setView('home')}
                className="lg:hidden p-1.5 -ml-1.5 rounded-lg text-slate-600 dark:text-[#9A9AA3] hover:bg-slate-100 dark:hover:bg-[#2A2A2C] cursor-pointer shrink-0"
              >
                <ArrowLeft className="w-4 h-4" />
              </button>
            )}
            <img
              src={APP_ICON_SRC}
              alt="SR Master"
              referrerPolicy="no-referrer"
              className="w-7 h-7 rounded-lg lg:hidden shrink-0"
            />
            <h1 className="text-base sm:text-lg font-bold tracking-tight whitespace-nowrap shrink-0">
              {view === 'home' ? 'SR Master' : currentNav.label}
            </h1>
          </div>

          <div className="flex items-center gap-2.5 shrink-0">
            {(recorder.status === 'recording' || recorder.status === 'paused') && (
              <div className="flex items-center gap-2 pl-3 pr-1.5 py-1 rounded-full bg-[#E1364A]/15 text-[#E1364A] text-xs font-semibold">
                <span className={`w-2 h-2 rounded-full ${recorder.status === 'recording' ? 'bg-[#E1364A] animate-pulse' : 'bg-amber-400'}`} />
                <span className="font-mono tabular-nums">{formatDuration(recorder.elapsedSeconds)}</span>
                <button
                  type="button"
                  onClick={recorder.stopRecording}
                  aria-label="Stop recording"
                  className="p-1.5 rounded-full bg-[#E1364A] text-white hover:bg-[#CC2B3E] cursor-pointer"
                >
                  <Square className="w-3 h-3 fill-current" />
                </button>
              </div>
            )}

            <button
              type="button"
              onClick={() => updateSettings({ theme: settings.theme === 'dark' ? 'light' : 'dark' })}
              aria-label="Toggle color theme"
              className="p-2 rounded-xl border border-slate-200 dark:border-white/10 bg-slate-50 dark:bg-[#2A2A2C] text-slate-600 dark:text-[#9A9AA3] hover:text-slate-900 dark:hover:text-[#F5F5F7] cursor-pointer"
            >
              {settings.theme === 'dark' ? <Sun className="w-4 h-4" /> : <Moon className="w-4 h-4" />}
            </button>
          </div>
        </header>
        )}

        {/* Active View Workspace */}
        <main className={`flex-1 w-full mx-auto min-h-0 ${hideShell ? 'p-3 max-w-none flex flex-col justify-center' : lockViewport ? 'overflow-hidden px-3 sm:px-6 lg:px-8 py-3 pb-[4.75rem] lg:py-5 lg:pb-5 max-w-[1400px] flex flex-col' : 'px-4 sm:px-6 lg:px-8 py-6 pb-24 lg:pb-12 max-w-[1400px]'}`}>
          {view === 'home' && (
            <HomeView
              settings={settings}
              recorderStatus={recorder.status}
              elapsedSeconds={recorder.elapsedSeconds}
              countdownRemaining={recorder.countdownRemaining}
              onUpdateSettings={updateSettings}
              onNavigate={setView}
              onStartRecord={() => void recorder.startRecording('screen')}
              onPauseRecord={recorder.pauseRecording}
              onResumeRecord={recorder.resumeRecording}
              onStopRecord={recorder.stopRecording}
              onOpenDrawTools={() => {
                recorder.setAnnotationTool('pen');
                setView('recorder');
              }}
              onQuickScreenshot={handleTakeScreenshot}
              onQuickRegionScreenshot={handleTakeRegionScreenshot}
            />
          )}

          {view === 'recorder' && (
            <RecorderView
              settings={settings}
              onUpdateSettings={updateSettings}
              onUpdateWebcam={updateWebcam}
              onUpdateCrop={updateCrop}
              status={recorder.status}
              countdownRemaining={recorder.countdownRemaining}
              elapsedSeconds={recorder.elapsedSeconds}
              recordedBytes={recorder.recordedBytes}
              levels={recorder.levels}
              activeInfo={recorder.activeInfo}
              audioDevices={recorder.audioDevices}
              videoDevices={recorder.videoDevices}
              webcamPreviewStream={recorder.webcamPreviewStream}
              isTestingMic={recorder.isTestingMic}
              onToggleMicTest={() => void recorder.toggleMicTest()}
              previewCanvasRef={recorder.previewCanvasRef}
              annotationTool={recorder.annotationTool}
              onChangeAnnotationTool={recorder.setAnnotationTool}
              annotationColor={recorder.annotationColor}
              onChangeAnnotationColor={recorder.setAnnotationColor}
              annotationSize={recorder.annotationSize}
              onChangeAnnotationSize={recorder.setAnnotationSize}
              annotationFilled={recorder.annotationFilled}
              onChangeAnnotationFilled={recorder.setAnnotationFilled}
              annotations={recorder.annotations}
              canRedo={recorder.canRedo}
              onPushAnnotation={recorder.pushAnnotation}
              onUpdateLastAnnotation={recorder.updateLastAnnotation}
              onEraseAtPoint={recorder.eraseAtPoint}
              onUndoAnnotation={recorder.undoAnnotation}
              onRedoAnnotation={recorder.redoAnnotation}
              onClearAnnotations={recorder.clearAnnotations}
              onPushLaserPoint={recorder.pushLaserPoint}
              laserPointsRef={recorder.laserPointsRef}
              zoom={recorder.zoom}
              onSetZoom={recorder.setZoom}
              onZoomInAt={recorder.zoomInAt}
              onZoomOutAt={recorder.zoomOutAt}
              onPanZoomBy={recorder.panZoomBy}
              onResetZoom={recorder.resetZoom}
              stealthMode={stealthMode}
              onToggleStealthMode={() => setStealthMode((prev) => !prev)}
              onNotice={onNotice}
              onCanvasClick={recorder.registerCanvasClick}
              onStartRecording={(mode) => void recorder.startRecording(mode)}
              onPauseRecording={recorder.pauseRecording}
              onResumeRecording={recorder.resumeRecording}
              onStopRecording={recorder.stopRecording}
              onSnapshotActive={() => void recorder.captureSnapshotFromActive()}
            />
          )}

          {view === 'audio' && (
            <AudioRecorderView
              settings={settings}
              onUpdateSettings={updateSettings}
              status={recorder.status}
              countdownRemaining={recorder.countdownRemaining}
              elapsedSeconds={recorder.elapsedSeconds}
              levels={recorder.levels}
              audioDevices={recorder.audioDevices}
              records={records}
              isTestingMic={recorder.isTestingMic}
              onToggleMicTest={() => void recorder.toggleMicTest()}
              onStartRecording={(mode) => void recorder.startRecording(mode)}
              onPauseRecording={recorder.pauseRecording}
              onResumeRecording={recorder.resumeRecording}
              onStopRecording={recorder.stopRecording}
              onOpenRecord={(r) => void handleOpenRecord(r)}
            />
          )}

          {view === 'screenshot' && (
            <ScreenshotView
              settings={settings}
              onUpdateSettings={updateSettings}
              records={records}
              onTakeScreenshot={handleTakeScreenshot}
              onTakeRegionScreenshot={handleTakeRegionScreenshot}
              onOpenRecord={(r) => void handleOpenRecord(r)}
              onAnnotateRecord={(r) => void handleOpenAnnotator(r)}
              onCopyRecord={(r) => void handleCopyRecord(r)}
              onDownloadRecord={(r) => void handleDownloadRecord(r)}
              onDeleteRecord={(r) => setDeleteTarget(r)}
            />
          )}

          {view === 'library' && (
            <LibraryView
              records={records}
              onOpenRecord={(r) => void handleOpenRecord(r)}
              onDownloadRecord={(r) => void handleDownloadRecord(r)}
              onShareRecord={(r) => void handleShareRecord(r)}
              onRenameRecord={handleRenameRecord}
              onDeleteRecord={(r) => setDeleteTarget(r)}
              onBatchDelete={handleBatchDelete}
              onBatchExportZip={handleBatchExportZip}
              onEditInTools={handleEditInTools}
              onImportFiles={handleImportFiles}
              onGoRecord={() => setView('recorder')}
            />
          )}

          {view === 'tools' && (
            <ToolsView
              settings={settings}
              records={records}
              initialRecordId={toolsRecordId}
              onMediaSaved={handleMediaSaved}
              onImportFiles={handleImportFiles}
              onError={onError}
              onNotice={onNotice}
            />
          )}

          {view === 'blueprints' && <BlueprintsView onNotice={onNotice} onError={onError} />}

          {view === 'settings' && (
            <SettingsView
              settings={settings}
              onUpdateSettings={updateSettings}
              onUpdateHotkeys={updateHotkeys}
              onResetDefaults={resetDefaults}
            />
          )}

          {view === 'about' && <AboutView />}
        </main>

        {/* Desktop Compact Bottom Bar (Real State Only) */}
        {!hideShell && view !== 'home' && (
        <footer className="hidden lg:flex h-9 px-8 border-t border-slate-200 dark:border-white/10 bg-white dark:bg-[#19191B] items-center justify-between text-[11px] text-slate-500 dark:text-[#9A9AA3]">
          <div className="flex items-center gap-3 tabular-nums">
            <span>
              {recorder.status === 'recording'
                ? 'Recording active'
                : recorder.status === 'paused'
                  ? 'Recording paused'
                  : recorder.status === 'countdown'
                    ? 'Starting countdown'
                    : recorder.status === 'saving'
                      ? 'Saving file'
                      : 'Ready'}
            </span>
            <span aria-hidden="true">·</span>
            <span className="font-mono">{formatBytes(storage.libraryBytes)} saved locally</span>
          </div>
          <div className="flex items-center gap-3 font-mono tabular-nums">
            <span>{settings.resolution.toUpperCase()} / {settings.frameRate} FPS</span>
            <span aria-hidden="true">·</span>
            <span>{activeCodec.label}</span>
          </div>
        </footer>
        )}
      </div>

      {/* Android-Style Mobile Bottom Navigation */}
      {!hideShell && view === 'home' && (
        <nav className="lg:hidden fixed bottom-0 inset-x-0 z-20 h-[58px] border-t border-slate-200 dark:border-white/10 bg-white/95 dark:bg-[#19191B]/95 backdrop-blur-md grid grid-cols-2">
          <button
            type="button"
            onClick={() => setView('library')}
            className="flex items-center justify-center gap-2 text-sm font-semibold text-slate-800 dark:text-[#F5F5F7] hover:bg-slate-100 dark:hover:bg-white/5 cursor-pointer"
          >
            <List className="w-[18px] h-[18px]" />
            <span>Videos</span>
          </button>
          <button
            type="button"
            onClick={() => setView('settings')}
            className="flex items-center justify-center gap-2 text-sm font-semibold text-slate-800 dark:text-[#F5F5F7] hover:bg-slate-100 dark:hover:bg-white/5 cursor-pointer"
          >
            <Settings className="w-[18px] h-[18px]" />
            <span>Settings</span>
          </button>
        </nav>
      )}
      {!hideShell && view !== 'home' && (
        <nav className="lg:hidden fixed bottom-0 inset-x-0 z-20 h-16 border-t border-slate-200 dark:border-white/10 bg-white/95 dark:bg-[#19191B]/95 backdrop-blur-md grid grid-cols-5">
          {MOBILE_TABS.map((tab) => {
            const Icon = tab.icon;
            const active = view === tab.id;
            return (
              <button
                key={tab.id}
                type="button"
                onClick={() => setView(tab.id)}
                className={`flex flex-col items-center justify-center gap-1 text-[11px] font-medium cursor-pointer ${
                  active ? 'text-[#2563EB]' : 'text-slate-500 dark:text-[#9A9AA3]'
                }`}
              >
                <Icon className="w-4 h-4" />
                <span>{tab.label}</span>
              </button>
            );
          })}
        </nav>
      )}

      {/* Media Playback / Inspection Modal */}
      <MediaPreviewModal
        record={previewRecord}
        onClose={() => setPreviewRecord(null)}
        onDownload={(r) => void handleDownloadRecord(r)}
        onShare={(r) => void handleShareRecord(r)}
        onRename={handleRenameRecord}
        onDelete={(r) => setDeleteTarget(r)}
        onCaptureFrame={handleCaptureFrameFromModal}
        onEditInTools={handleEditInTools}
        onAnnotateScreenshot={(r) => setAnnotatingRecord(r)}
      />

      {/* Screenshot Annotator Modal (Pen, Arrow, Rect, Text, Blur Redaction) */}
      <ScreenshotAnnotatorModal
        record={annotatingRecord}
        format={settings.defaultScreenshotFormat}
        quality={settings.screenshotQuality}
        onClose={() => setAnnotatingRecord(null)}
        onSaveCopy={handleMediaSaved}
        onNotice={onNotice}
        onError={onError}
      />

      {/* Region Selection Cropper Modal */}
      {pendingRegionShot && (
        <RegionCropModal
          imageBlob={pendingRegionShot.blob}
          format={pendingRegionShot.format}
          quality={settings.screenshotQuality}
          sourceLabel={pendingRegionShot.sourceLabel}
          onConfirm={(res) => void handleConfirmRegionCrop(res)}
          onCancel={() => setPendingRegionShot(null)}
        />
      )}

      {/* Delete Confirmation Dialog */}
      {deleteTarget && (
        <div
          className="fixed inset-0 z-50 bg-black/70 backdrop-blur-sm flex items-center justify-center p-4"
          onClick={() => setDeleteTarget(null)}
        >
          <div
            className="w-full max-w-md rounded-2xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#19191B] p-6 space-y-4 shadow-2xl"
            onClick={(e) => e.stopPropagation()}
          >
            <h3 className="text-base font-semibold text-slate-900 dark:text-[#F5F5F7]">Delete Recording?</h3>
            <p className="text-sm text-slate-600 dark:text-[#9A9AA3]">
              Are you sure you want to permanently remove <strong className="text-slate-900 dark:text-[#F5F5F7]">{deleteTarget.name}</strong> from your local library?
            </p>
            <div className="flex justify-end gap-2.5 pt-2">
              <button
                type="button"
                onClick={() => setDeleteTarget(null)}
                className="px-4 py-2 rounded-xl bg-slate-100 dark:bg-[#2A2A2C] text-xs font-medium text-slate-800 dark:text-[#F5F5F7] cursor-pointer"
              >
                Cancel
              </button>
              <button
                type="button"
                onClick={() => void confirmDelete()}
                className="px-4 py-2 rounded-xl bg-[#E1364A] hover:bg-[#CC2B3E] text-white text-xs font-semibold cursor-pointer"
              >
                Delete Permanently
              </button>
            </div>
          </div>
        </div>
      )}

      {/* Toast Notifications (suppressed in stealth mode so they never clutter clean capture) */}
      {!hideShell && toasts.length > 0 && (
        <div className="fixed bottom-20 lg:bottom-12 right-4 z-50 flex flex-col gap-2 max-w-sm w-[calc(100%-2rem)]">
          {toasts.map((t) => (
            <div
              key={t.id}
              className={`rounded-xl border px-4 py-3 text-xs font-medium shadow-lg flex items-start justify-between gap-3 ${
                t.kind === 'error'
                  ? 'bg-red-950/95 border-red-500/40 text-red-100'
                  : 'bg-[#19191B] border-white/15 text-[#F5F5F7]'
              }`}
            >
              <span>{t.text}</span>
              <button
                type="button"
                aria-label="Dismiss"
                onClick={() => setToasts((prev) => prev.filter((item) => item.id !== t.id))}
                className="opacity-70 hover:opacity-100 shrink-0 cursor-pointer"
              >
                <X className="w-3.5 h-3.5" />
              </button>
            </div>
          ))}
        </div>
      )}
    </div>
  );
}
