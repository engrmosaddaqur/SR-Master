import {
  Camera,
  Code2,
  FolderOpen,
  HardDrive,
  Mic,
  Monitor,
  Play,
  Scissors,
  SlidersHorizontal,
  Video,
} from 'lucide-react';
import type { AppSettings, AppView, MediaRecordMeta, StorageSummary } from '../types';
import { formatBytes, formatDuration, selectVideoCodec } from '../utils/format';

interface HomeViewProps {
  settings: AppSettings;
  records: MediaRecordMeta[];
  storage: StorageSummary;
  onNavigate: (view: AppView) => void;
  onQuickRecord: () => void;
  onQuickScreenshot: () => void;
  onOpenRecord: (record: MediaRecordMeta) => void;
}

const APP_ICON_SRC = '/src/assets/images/sr_master_app_icon_1797699405074.jpg';

export function HomeView({
  settings,
  records,
  storage,
  onNavigate,
  onQuickRecord,
  onQuickScreenshot,
  onOpenRecord,
}: HomeViewProps) {
  const lastRecording = records.find((r) => r.kind === 'video' || r.kind === 'audio') || null;
  const codec = selectVideoCodec(settings.preferredFormat);
  const usedPct = storage.quotaBytes > 0 ? Math.min(100, Math.round((storage.usedBytes / storage.quotaBytes) * 100)) : 0;

  const audioMode =
    settings.micEnabled && settings.systemAudioEnabled
      ? 'Mic+Sys'
      : settings.micEnabled
        ? 'Mic'
        : settings.systemAudioEnabled
          ? 'Sys'
          : 'Mute';

  const quickTiles: {
    icon: typeof Monitor;
    label: string;
    sub: string;
    view: AppView;
    accent: string;
  }[] = [
    { icon: Monitor, label: 'Screen', sub: 'Display & tab', view: 'recorder', accent: 'text-[#6C63FF] bg-[#6C63FF]/12' },
    { icon: Mic, label: 'Audio', sub: 'Mic capture', view: 'audio', accent: 'text-[#009E82] dark:text-[#00C9A7] bg-[#00C9A7]/12' },
    { icon: Camera, label: 'Shots', sub: 'PNG / JPG', view: 'screenshot', accent: 'text-amber-600 dark:text-amber-400 bg-amber-500/12' },
    { icon: FolderOpen, label: 'Library', sub: `${records.length} items`, view: 'library', accent: 'text-sky-600 dark:text-sky-400 bg-sky-500/12' },
    { icon: Scissors, label: 'Tools', sub: 'Trim & WAV', view: 'tools', accent: 'text-rose-600 dark:text-rose-400 bg-rose-500/12' },
    { icon: Code2, label: 'Builds', sub: 'APK & EXE', view: 'blueprints', accent: 'text-indigo-600 dark:text-indigo-400 bg-indigo-500/12' },
  ];

  return (
    <div className="h-full min-h-0 flex flex-col gap-3 lg:gap-4 overflow-hidden select-none">
      {/* Compact Hero Bar (Fit-to-Screen) */}
      <section className="shrink-0 rounded-2xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#191D24] p-3.5 sm:p-5 flex flex-col sm:flex-row sm:items-center sm:justify-between gap-3">
        <div className="flex items-center gap-3.5 min-w-0">
          <div className="w-12 h-12 sm:w-14 sm:h-14 rounded-xl overflow-hidden shrink-0 border border-slate-200 dark:border-white/10 bg-[#191D24]">
            <img
              src={APP_ICON_SRC}
              alt="SR Master studio icon"
              referrerPolicy="no-referrer"
              className="w-full h-full object-cover"
            />
          </div>
          <div className="min-w-0">
            <h1 className="text-lg sm:text-2xl font-bold tracking-tight text-slate-900 dark:text-[#F4F5F7] truncate">
              SR Master Studio
            </h1>
            <div className="mt-0.5 flex items-center gap-1.5 text-[11px] sm:text-xs font-mono text-slate-500 dark:text-[#A3AAB5] truncate tabular-nums">
              <span>{settings.resolution.toUpperCase()}</span>
              <span aria-hidden="true">·</span>
              <span>{settings.frameRate} FPS</span>
              <span aria-hidden="true">·</span>
              <span className="truncate">{codec.label.split(' ')[0]}</span>
            </div>
          </div>
        </div>

        <div className="grid grid-cols-2 sm:flex items-center gap-2 shrink-0">
          <button
            type="button"
            onClick={onQuickRecord}
            className="inline-flex items-center justify-center gap-2 px-4 py-2.5 rounded-xl bg-[#6C63FF] hover:bg-[#5B52EE] text-white text-xs sm:text-sm font-semibold transition-colors whitespace-nowrap cursor-pointer"
          >
            <Video className="w-4 h-4 shrink-0" />
            Record
          </button>
          <button
            type="button"
            onClick={onQuickScreenshot}
            className="inline-flex items-center justify-center gap-2 px-4 py-2.5 rounded-xl bg-slate-100 hover:bg-slate-200 dark:bg-[#222833] dark:hover:bg-[#2A3240] text-slate-900 dark:text-[#F4F5F7] text-xs sm:text-sm font-medium transition-colors whitespace-nowrap cursor-pointer"
          >
            <Camera className="w-4 h-4 shrink-0" />
            Screenshot
          </button>
        </div>
      </section>

      {/* Compact 4-Stat Icon Strip */}
      <section className="shrink-0 grid grid-cols-4 gap-2 sm:gap-3">
        <button
          type="button"
          onClick={() => onNavigate('library')}
          className="rounded-xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#191D24] hover:border-[#6C63FF]/50 p-2.5 sm:p-4 text-left transition-colors cursor-pointer min-w-0"
        >
          <Video className="w-4 h-4 text-[#6C63FF]" />
          <div className="mt-1.5 text-base sm:text-2xl font-bold tabular-nums text-slate-900 dark:text-[#F4F5F7] leading-none">
            {storage.videoCount}
          </div>
          <div className="mt-1 text-[10px] sm:text-xs text-slate-500 dark:text-[#A3AAB5] truncate">
            Videos
          </div>
        </button>

        <button
          type="button"
          onClick={() => onNavigate('library')}
          className="rounded-xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#191D24] hover:border-[#00C9A7]/50 p-2.5 sm:p-4 text-left transition-colors cursor-pointer min-w-0"
        >
          <HardDrive className="w-4 h-4 text-[#009E82] dark:text-[#00C9A7]" />
          <div className="mt-1.5 text-sm sm:text-2xl font-bold tabular-nums text-slate-900 dark:text-[#F4F5F7] leading-none truncate">
            {formatBytes(storage.libraryBytes)}
          </div>
          <div className="mt-1.5 h-1 w-full rounded-full bg-slate-100 dark:bg-white/10 overflow-hidden">
            <div
              className="h-full rounded-full bg-[#00C9A7]"
              style={{ width: `${Math.max(storage.libraryBytes > 0 ? 6 : 0, usedPct)}%` }}
            />
          </div>
        </button>

        <button
          type="button"
          onClick={() => onNavigate('settings')}
          className="rounded-xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#191D24] hover:border-[#6C63FF]/50 p-2.5 sm:p-4 text-left transition-colors cursor-pointer min-w-0"
        >
          <SlidersHorizontal className="w-4 h-4 text-sky-500" />
          <div className="mt-1.5 text-sm sm:text-2xl font-bold tabular-nums text-slate-900 dark:text-[#F4F5F7] leading-none truncate">
            {settings.resolution.toUpperCase()}
          </div>
          <div className="mt-1 text-[10px] sm:text-xs text-slate-500 dark:text-[#A3AAB5] tabular-nums truncate">
            {settings.frameRate} FPS
          </div>
        </button>

        <button
          type="button"
          onClick={() => onNavigate('audio')}
          className="rounded-xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#191D24] hover:border-[#00C9A7]/50 p-2.5 sm:p-4 text-left transition-colors cursor-pointer min-w-0"
        >
          <Mic className="w-4 h-4 text-rose-500" />
          <div className="mt-1.5 text-sm sm:text-2xl font-bold text-slate-900 dark:text-[#F4F5F7] leading-none truncate">
            {audioMode}
          </div>
          <div className="mt-1 text-[10px] sm:text-xs text-slate-500 dark:text-[#A3AAB5] tabular-nums truncate">
            {settings.audioSampleRate / 1000} kHz
          </div>
        </button>
      </section>

      {/* Main Fit-to-Screen Icon Grid + Last Capture */}
      <section className="flex-1 min-h-0 grid grid-cols-1 lg:grid-cols-3 gap-3 lg:gap-4 overflow-hidden">
        {/* 6 Icon-First Studio Tiles (fills screen cleanly, zero scroll) */}
        <div className="lg:col-span-2 grid grid-cols-3 grid-rows-2 gap-2 sm:gap-3 min-h-0">
          {quickTiles.map((tile) => {
            const Icon = tile.icon;
            return (
              <button
                key={tile.view}
                type="button"
                onClick={() => onNavigate(tile.view)}
                className="rounded-2xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#191D24] hover:border-[#6C63FF]/60 hover:bg-slate-50 dark:hover:bg-[#222833] p-2.5 sm:p-4 flex flex-col items-center justify-center text-center gap-2 transition-colors cursor-pointer min-h-0 overflow-hidden"
              >
                <div className={`w-11 h-11 sm:w-14 sm:h-14 rounded-2xl flex items-center justify-center shrink-0 ${tile.accent}`}>
                  <Icon className="w-5 h-5 sm:w-6 sm:h-6" />
                </div>
                <div className="min-w-0 max-w-full">
                  <div className="text-xs sm:text-sm font-semibold text-slate-900 dark:text-[#F4F5F7] truncate">
                    {tile.label}
                  </div>
                  <div className="hidden sm:block text-[11px] text-slate-500 dark:text-[#A3AAB5] truncate mt-0.5">
                    {tile.sub}
                  </div>
                </div>
              </button>
            );
          })}
        </div>

        {/* Desktop Last Recording Card (Fit-to-Screen) */}
        <div className="hidden lg:flex flex-col rounded-2xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#191D24] p-5 min-h-0 overflow-hidden">
          <div className="flex items-center justify-between mb-3 shrink-0">
            <h2 className="text-sm font-semibold text-slate-900 dark:text-[#F4F5F7]">Last Capture</h2>
            <button
              type="button"
              onClick={() => onNavigate('library')}
              className="text-xs font-medium text-[#6C63FF] hover:underline cursor-pointer"
            >
              View All
            </button>
          </div>

          {lastRecording ? (
            <div className="flex-1 min-h-0 flex flex-col gap-3">
              <button
                type="button"
                onClick={() => onOpenRecord(lastRecording)}
                className="relative flex-1 min-h-0 w-full rounded-xl overflow-hidden bg-slate-900 group cursor-pointer border border-slate-200 dark:border-white/10"
              >
                {lastRecording.thumbnailDataUrl ? (
                  <img
                    src={lastRecording.thumbnailDataUrl}
                    alt={lastRecording.name}
                    className="w-full h-full object-cover"
                  />
                ) : (
                  <div className="w-full h-full flex items-center justify-center bg-[#222833] text-[#A3AAB5]">
                    <Video className="w-10 h-10" />
                  </div>
                )}
                <div className="absolute inset-0 bg-black/30 group-hover:bg-black/45 transition-colors flex items-center justify-center">
                  <div className="w-11 h-11 rounded-full bg-white/90 text-slate-900 flex items-center justify-center">
                    <Play className="w-5 h-5 ml-0.5" />
                  </div>
                </div>
              </button>
              <div className="shrink-0 flex items-center justify-between gap-2 text-xs">
                <span className="font-medium text-slate-900 dark:text-[#F4F5F7] truncate">
                  {lastRecording.name}
                </span>
                <span className="font-mono tabular-nums text-slate-500 dark:text-[#A3AAB5] shrink-0">
                  {formatDuration(lastRecording.duration)}
                </span>
              </div>
            </div>
          ) : (
            <div className="flex-1 min-h-0 rounded-xl bg-slate-50 dark:bg-[#222833]/60 border border-dashed border-slate-300 dark:border-white/15 flex flex-col items-center justify-center p-4 text-center">
              <Monitor className="w-8 h-8 text-slate-400 dark:text-[#A3AAB5]" />
              <p className="mt-2.5 text-sm font-medium text-slate-800 dark:text-[#F4F5F7]">No captures yet</p>
              <button
                type="button"
                onClick={onQuickRecord}
                className="mt-3 inline-flex items-center gap-1.5 px-4 py-2 rounded-xl bg-[#6C63FF] hover:bg-[#5B52EE] text-white text-xs font-semibold cursor-pointer"
              >
                <Video className="w-3.5 h-3.5" />
                Start
              </button>
            </div>
          )}
        </div>
      </section>

      {/* Mobile Compact Last Capture Strip (No Scroll) */}
      <button
        type="button"
        onClick={() => (lastRecording ? onOpenRecord(lastRecording) : onQuickRecord())}
        className="lg:hidden shrink-0 rounded-xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#191D24] px-3.5 py-2.5 flex items-center gap-3 text-left cursor-pointer"
      >
        <div className="w-9 h-9 rounded-lg bg-[#6C63FF]/15 text-[#6C63FF] flex items-center justify-center shrink-0">
          {lastRecording ? <Play className="w-4 h-4 ml-0.5" /> : <Video className="w-4 h-4" />}
        </div>
        <div className="min-w-0 flex-1">
          <div className="text-xs font-semibold text-slate-900 dark:text-[#F4F5F7] truncate">
            {lastRecording ? lastRecording.name : 'No recordings yet'}
          </div>
          <div className="text-[10.5px] font-mono tabular-nums text-slate-500 dark:text-[#A3AAB5] truncate">
            {lastRecording
              ? `${formatDuration(lastRecording.duration)} · ${formatBytes(lastRecording.size)}`
              : 'Tap to start your first capture'}
          </div>
        </div>
      </button>
    </div>
  );
}
