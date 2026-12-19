import {
  Camera,
  FolderOpen,
  HardDrive,
  Mic,
  Monitor,
  Play,
  Scissors,
  SlidersHorizontal,
  Video,
  Code2,
} from 'lucide-react';
import type { AppSettings, AppView, MediaRecordMeta, StorageSummary } from '../types';
import { formatBytes, formatDate, formatDuration, selectVideoCodec } from '../utils/format';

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
  const recent = records.slice(0, 4);
  const codec = selectVideoCodec(settings.preferredFormat);
  const usedPct = storage.quotaBytes > 0 ? Math.min(100, Math.round((storage.usedBytes / storage.quotaBytes) * 100)) : 0;

  return (
    <div className="space-y-8">
      {/* Hero Workspace Banner */}
      <section className="rounded-2xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#191D24] p-6 sm:p-8 flex flex-col lg:flex-row lg:items-center lg:justify-between gap-6">
        <div className="flex items-start gap-5 min-w-0">
          <div className="w-16 h-16 sm:w-20 sm:h-20 rounded-2xl overflow-hidden shrink-0 border border-slate-200 dark:border-white/10 bg-[#191D24]">
            <img
              src={APP_ICON_SRC}
              alt="SR Master studio icon"
              referrerPolicy="no-referrer"
              className="w-full h-full object-cover"
            />
          </div>
          <div className="min-w-0">
            <h1 className="text-2xl sm:text-3xl font-bold tracking-tight text-slate-900 dark:text-[#F4F5F7]">
              SR Master Studio
            </h1>
            <p className="mt-1.5 text-sm sm:text-base text-slate-600 dark:text-[#A3AAB5] max-w-xl">
              Capture crisp screens, application windows, webcam overlays, and mixed audio directly to local storage.
            </p>
            <div className="mt-3 flex flex-wrap items-center gap-x-2 gap-y-1 text-xs text-slate-500 dark:text-[#A3AAB5]">
              <span className="tabular-nums">{settings.resolution.toUpperCase()} · {settings.frameRate} FPS</span>
              <span aria-hidden="true">/</span>
              <span>{codec.label}</span>
              <span aria-hidden="true">/</span>
              <span>Developed by Mosaddaq</span>
            </div>
          </div>
        </div>

        <div className="flex flex-wrap items-center gap-3 shrink-0">
          <button
            type="button"
            onClick={onQuickRecord}
            className="inline-flex items-center justify-center gap-2 px-5 py-3 rounded-xl bg-[#6C63FF] hover:bg-[#5B52EE] text-white text-sm font-semibold transition-colors whitespace-nowrap shrink-0 cursor-pointer"
          >
            <Video className="w-4 h-4" />
            Quick Record
          </button>
          <button
            type="button"
            onClick={onQuickScreenshot}
            className="inline-flex items-center justify-center gap-2 px-4 py-3 rounded-xl bg-slate-100 hover:bg-slate-200 dark:bg-[#222833] dark:hover:bg-[#2A3240] text-slate-900 dark:text-[#F4F5F7] text-sm font-medium transition-colors whitespace-nowrap shrink-0 cursor-pointer"
          >
            <Camera className="w-4 h-4" />
            Screenshot
          </button>
        </div>
      </section>

      {/* Compact Metrics Row */}
      <section className="grid grid-cols-2 lg:grid-cols-4 gap-4">
        <div className="rounded-xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#191D24] p-5">
          <div className="text-xs font-medium text-slate-500 dark:text-[#A3AAB5]">Saved Videos</div>
          <div className="mt-2 text-2xl font-bold tabular-nums text-slate-900 dark:text-[#F4F5F7]">
            {storage.videoCount}
          </div>
          <div className="mt-1 text-xs text-slate-500 dark:text-[#A3AAB5] tabular-nums">
            {storage.audioCount} audio · {storage.screenshotCount} screenshots
          </div>
        </div>

        <div className="rounded-xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#191D24] p-5">
          <div className="flex items-center justify-between text-xs font-medium text-slate-500 dark:text-[#A3AAB5]">
            <span>Library Storage</span>
            <HardDrive className="w-3.5 h-3.5" />
          </div>
          <div className="mt-2 text-2xl font-bold tabular-nums text-slate-900 dark:text-[#F4F5F7]">
            {formatBytes(storage.libraryBytes)}
          </div>
          <div className="mt-2 h-1.5 w-full rounded-full bg-slate-100 dark:bg-white/10 overflow-hidden">
            <div className="h-full rounded-full bg-[#00C9A7]" style={{ width: `${Math.max(storage.libraryBytes > 0 ? 4 : 0, usedPct)}%` }} />
          </div>
          <div className="mt-1 text-xs text-slate-500 dark:text-[#A3AAB5] tabular-nums">
            {storage.quotaBytes > 0 ? `of ${formatBytes(storage.quotaBytes)} browser quota` : 'Stored locally on device'}
          </div>
        </div>

        <div className="rounded-xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#191D24] p-5">
          <div className="text-xs font-medium text-slate-500 dark:text-[#A3AAB5]">Recording Profile</div>
          <div className="mt-2 text-2xl font-bold tabular-nums text-slate-900 dark:text-[#F4F5F7]">
            {settings.resolution.toUpperCase()}
          </div>
          <div className="mt-1 text-xs text-slate-500 dark:text-[#A3AAB5] tabular-nums">
            {settings.frameRate} FPS · {settings.videoQuality} quality
          </div>
        </div>

        <div className="rounded-xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#191D24] p-5">
          <div className="text-xs font-medium text-slate-500 dark:text-[#A3AAB5]">Audio Capture</div>
          <div className="mt-2 text-2xl font-bold text-slate-900 dark:text-[#F4F5F7]">
            {settings.micEnabled && settings.systemAudioEnabled
              ? 'Mic + Sys'
              : settings.micEnabled
                ? 'Mic Only'
                : settings.systemAudioEnabled
                  ? 'Sys Only'
                  : 'Silent'}
          </div>
          <div className="mt-1 text-xs text-slate-500 dark:text-[#A3AAB5] tabular-nums">
            {settings.audioSampleRate / 1000} kHz · {settings.audioBitrateKbps} kbps
          </div>
        </div>
      </section>

      {/* Main Two-Column Section */}
      <section className="grid grid-cols-1 xl:grid-cols-3 gap-6">
        {/* Last Recording Spotlight */}
        <div className="xl:col-span-2 rounded-2xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#191D24] p-6">
          <div className="flex items-center justify-between gap-4 mb-5">
            <h2 className="text-lg font-semibold text-slate-900 dark:text-[#F4F5F7]">
              Last Recording
            </h2>
            <button
              type="button"
              onClick={() => onNavigate('library')}
              className="text-xs font-medium text-[#6C63FF] hover:underline whitespace-nowrap cursor-pointer"
            >
              View Library
            </button>
          </div>

          {lastRecording ? (
            <div className="grid grid-cols-1 md:grid-cols-5 gap-5 items-center">
              <button
                type="button"
                onClick={() => onOpenRecord(lastRecording)}
                className="md:col-span-3 relative aspect-video rounded-xl overflow-hidden bg-slate-900 group cursor-pointer text-left border border-slate-200 dark:border-white/10"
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
                  <div className="w-12 h-12 rounded-full bg-white/90 text-slate-900 flex items-center justify-center">
                    <Play className="w-5 h-5 ml-0.5" />
                  </div>
                </div>
                <span className="sr-only">Play {lastRecording.name}</span>
              </button>

              <div className="md:col-span-2 space-y-3 min-w-0">
                <h3 className="text-base font-semibold text-slate-900 dark:text-[#F4F5F7] truncate">
                  {lastRecording.name}
                </h3>
                <div className="space-y-1.5 text-xs text-slate-600 dark:text-[#A3AAB5] tabular-nums">
                  <div className="flex justify-between">
                    <span>Duration</span>
                    <span className="font-mono text-slate-900 dark:text-[#F4F5F7]">
                      {formatDuration(lastRecording.duration)}
                    </span>
                  </div>
                  <div className="flex justify-between">
                    <span>File Size</span>
                    <span className="font-mono text-slate-900 dark:text-[#F4F5F7]">
                      {formatBytes(lastRecording.size)}
                    </span>
                  </div>
                  <div className="flex justify-between">
                    <span>Format</span>
                    <span className="font-mono uppercase text-slate-900 dark:text-[#F4F5F7]">
                      {lastRecording.extension}
                    </span>
                  </div>
                  <div className="flex justify-between">
                    <span>Recorded</span>
                    <span className="text-slate-900 dark:text-[#F4F5F7]">{formatDate(lastRecording.createdAt)}</span>
                  </div>
                </div>
                <div className="pt-2 flex flex-wrap gap-2">
                  <button
                    type="button"
                    onClick={() => onOpenRecord(lastRecording)}
                    className="px-4 py-2 rounded-lg bg-[#6C63FF] hover:bg-[#5B52EE] text-white text-xs font-medium transition-colors cursor-pointer"
                  >
                    Play Recording
                  </button>
                  <button
                    type="button"
                    onClick={() => onNavigate('tools')}
                    className="px-4 py-2 rounded-lg bg-slate-100 hover:bg-slate-200 dark:bg-[#222833] dark:hover:bg-[#2A3240] text-slate-800 dark:text-[#F4F5F7] text-xs font-medium transition-colors cursor-pointer"
                  >
                    Edit in Tools
                  </button>
                </div>
              </div>
            </div>
          ) : (
            <div className="rounded-xl bg-slate-50 dark:bg-[#222833]/60 border border-dashed border-slate-300 dark:border-white/15 py-12 px-6 text-center">
              <Monitor className="w-8 h-8 mx-auto text-slate-400 dark:text-[#A3AAB5]" />
              <p className="mt-3 text-sm font-medium text-slate-800 dark:text-[#F4F5F7]">
                No recordings saved yet
              </p>
              <p className="mt-1 text-xs text-slate-500 dark:text-[#A3AAB5] max-w-sm mx-auto">
                Start your first screen capture or audio session. Everything stays locally in your browser library.
              </p>
              <button
                type="button"
                onClick={onQuickRecord}
                className="mt-5 inline-flex items-center gap-2 px-4 py-2.5 rounded-lg bg-[#6C63FF] hover:bg-[#5B52EE] text-white text-xs font-semibold transition-colors cursor-pointer"
              >
                <Video className="w-3.5 h-3.5" />
                Start Recording
              </button>
            </div>
          )}
        </div>

        {/* Studio Shortcuts */}
        <div className="rounded-2xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#191D24] p-6">
          <h2 className="text-lg font-semibold text-slate-900 dark:text-[#F4F5F7] mb-4">
            Studio Shortcuts
          </h2>
          <div className="space-y-2.5">
            {[
              { icon: Monitor, label: 'Screen Recorder', desc: 'Display, window, tab & webcam', view: 'recorder' as AppView },
              { icon: Mic, label: 'Audio Recorder', desc: 'Live waveform microphone capture', view: 'audio' as AppView },
              { icon: Scissors, label: 'Video Tools', desc: 'Trim, compress & extract WAV audio', view: 'tools' as AppView },
              { icon: FolderOpen, label: 'Video Library', desc: 'Search, rename, play & export', view: 'library' as AppView },
              { icon: SlidersHorizontal, label: 'Recording Settings', desc: 'Quality, audio mixer & hotkeys', view: 'settings' as AppView },
              { icon: Code2, label: 'Android & Windows Builds', desc: 'Kotlin, C# & GitHub Actions ZIP', view: 'blueprints' as AppView },
            ].map((item) => {
              const Icon = item.icon;
              return (
                <button
                  key={item.view}
                  type="button"
                  onClick={() => onNavigate(item.view)}
                  className="w-full flex items-center gap-3.5 p-3 rounded-xl hover:bg-slate-100 dark:hover:bg-[#222833] transition-colors text-left cursor-pointer"
                >
                  <div className="w-9 h-9 rounded-lg bg-slate-100 dark:bg-[#222833] text-[#6C63FF] flex items-center justify-center shrink-0">
                    <Icon className="w-4 h-4" />
                  </div>
                  <div className="min-w-0">
                    <div className="text-sm font-medium text-slate-900 dark:text-[#F4F5F7] truncate">
                      {item.label}
                    </div>
                    <div className="text-xs text-slate-500 dark:text-[#A3AAB5] truncate">
                      {item.desc}
                    </div>
                  </div>
                </button>
              );
            })}
          </div>
        </div>
      </section>

      {/* Recent Captures Table */}
      {recent.length > 0 && (
        <section className="rounded-2xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#191D24] overflow-hidden">
          <div className="px-6 py-4 border-b border-slate-200 dark:border-white/10 flex items-center justify-between">
            <h2 className="text-base font-semibold text-slate-900 dark:text-[#F4F5F7]">Recent Captures</h2>
            <button
              type="button"
              onClick={() => onNavigate('library')}
              className="text-xs font-medium text-[#6C63FF] hover:underline cursor-pointer"
            >
              Manage all
            </button>
          </div>
          <div className="divide-y divide-slate-100 dark:divide-white/5">
            {recent.map((item) => (
              <button
                key={item.id}
                type="button"
                onClick={() => onOpenRecord(item)}
                className="w-full px-6 py-3 flex items-center justify-between gap-4 hover:bg-slate-50 dark:hover:bg-[#222833]/70 transition-colors text-left cursor-pointer"
              >
                <div className="min-w-0">
                  <div className="text-sm font-medium text-slate-900 dark:text-[#F4F5F7] truncate">
                    {item.name}
                  </div>
                  <div className="text-xs text-slate-500 dark:text-[#A3AAB5]">
                    {item.kind === 'video' ? 'Video' : item.kind === 'audio' ? 'Audio' : 'Screenshot'} · {item.extension.toUpperCase()} · {formatDate(item.createdAt)}
                  </div>
                </div>
                <div className="text-right shrink-0 font-mono text-xs tabular-nums text-slate-600 dark:text-[#A3AAB5]">
                  <div>{item.kind === 'screenshot' ? `${item.width}×${item.height}` : formatDuration(item.duration)}</div>
                  <div>{formatBytes(item.size)}</div>
                </div>
              </button>
            ))}
          </div>
        </section>
      )}
    </div>
  );
}
