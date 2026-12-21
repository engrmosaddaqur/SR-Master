import { useState } from 'react';
import {
  Camera,
  Crop,
  Mic,
  MicOff,
  Monitor,
  Pause,
  Pencil,
  Play,
  X,
} from 'lucide-react';
import type { AppSettings, AppView, FrameRatePreset, RecorderStatus, ResolutionPreset, ScreenshotFormat } from '../types';
import { formatDuration } from '../utils/format';

interface HomeViewProps {
  settings: AppSettings;
  recorderStatus: RecorderStatus;
  elapsedSeconds: number;
  countdownRemaining: number;
  onUpdateSettings: (patch: Partial<AppSettings>) => void;
  onNavigate: (view: AppView) => void;
  onStartRecord: () => void;
  onPauseRecord: () => void;
  onResumeRecord: () => void;
  onStopRecord: () => void;
  onOpenDrawTools: () => void;
  onQuickScreenshot: (format: ScreenshotFormat) => Promise<void>;
  onQuickRegionScreenshot: (format: ScreenshotFormat) => Promise<void>;
}

const RESOLUTIONS: { value: ResolutionPreset; label: string }[] = [
  { value: '720p', label: '720p HD' },
  { value: '1080p', label: '1080p Full HD' },
  { value: '1440p', label: '1440p QHD' },
  { value: '4k', label: '4K UHD' },
];

const FPS_OPTIONS: FrameRatePreset[] = [24, 30, 60];

export function HomeView({
  settings,
  recorderStatus,
  elapsedSeconds,
  countdownRemaining,
  onUpdateSettings,
  onNavigate,
  onStartRecord,
  onPauseRecord,
  onResumeRecord,
  onStopRecord,
  onOpenDrawTools,
  onQuickScreenshot,
  onQuickRegionScreenshot,
}: HomeViewProps) {
  const [regionModalOpen, setRegionModalOpen] = useState(false);
  const [shotModalOpen, setShotModalOpen] = useState(false);

  const isRecording = recorderStatus === 'recording';
  const isPaused = recorderStatus === 'paused';
  const isCounting = recorderStatus === 'countdown';
  const isActive = isRecording || isPaused;

  const handleRecClick = () => {
    if (isActive || isCounting) {
      onStopRecord();
    } else {
      onStartRecord();
    }
  };

  return (
    <div className="h-full min-h-0 flex flex-col items-center justify-center gap-6 sm:gap-8 px-2 sm:px-6 select-none overflow-hidden">
      {/* Subtle Live Timer / Countdown when Active */}
      <div className="h-8 flex items-center justify-center">
        {isActive && (
          <div className="font-mono text-2xl sm:text-3xl font-semibold tabular-nums tracking-tight text-slate-900 dark:text-[#F5F5F7]">
            {formatDuration(elapsedSeconds)}
          </div>
        )}
        {isCounting && (
          <div className="font-mono text-xl sm:text-2xl font-semibold tabular-nums text-[#0EA5E9]">
            Starting in {countdownRemaining}…
          </div>
        )}
      </div>

      {/* 2 × 2 Android-Style Tactile Action Cards */}
      <div className="w-full max-w-[440px] lg:max-w-[560px] grid grid-cols-2 gap-3.5 sm:gap-4">
        {/* Card 1: Full Screen / Quality */}
        <button
          type="button"
          onClick={() => setRegionModalOpen(true)}
          className="min-h-[126px] sm:min-h-[144px] rounded-2xl border border-[#2563EB]/85 bg-blue-50/80 dark:bg-[#1A2636] hover:bg-blue-100/80 dark:hover:bg-[#1F2F42] px-4 py-5 flex flex-col items-center justify-center gap-2 transition-colors cursor-pointer active:scale-[0.98]"
        >
          <Monitor className="w-7 h-7 sm:w-8 sm:h-8 text-slate-900 dark:text-[#F5F5F7]" strokeWidth={1.75} />
          <div className="text-sm sm:text-base font-semibold text-slate-900 dark:text-[#F5F5F7] whitespace-nowrap">
            Full Screen
          </div>
          <div className="text-xs font-mono tabular-nums text-slate-600 dark:text-[#9A9AA3] whitespace-nowrap">
            {settings.resolution.toUpperCase()} · {settings.frameRate} FPS
          </div>
        </button>

        {/* Card 2: Microphone Toggle */}
        <button
          type="button"
          onClick={() => onUpdateSettings({ micEnabled: !settings.micEnabled })}
          className={`min-h-[126px] sm:min-h-[144px] rounded-2xl border px-4 py-5 flex flex-col items-center justify-center gap-2 transition-colors cursor-pointer active:scale-[0.98] ${
            settings.micEnabled
              ? 'border-[#0EA5E9]/85 bg-sky-50/80 dark:bg-[#182B36] hover:bg-sky-100/80 dark:hover:bg-[#1D3542]'
              : 'border-slate-200 dark:border-white/10 bg-white dark:bg-[#2A2A2C] hover:bg-slate-50 dark:hover:bg-[#323236]'
          }`}
        >
          {settings.micEnabled ? (
            <Mic className="w-7 h-7 sm:w-8 sm:h-8 text-slate-900 dark:text-[#F5F5F7]" strokeWidth={1.75} />
          ) : (
            <MicOff className="w-7 h-7 sm:w-8 sm:h-8 text-slate-400 dark:text-[#8E8E95]" strokeWidth={1.75} />
          )}
          <div className="text-sm sm:text-base font-semibold text-slate-900 dark:text-[#F5F5F7] whitespace-nowrap">
            Microphone
          </div>
          <div
            className={`text-xs font-semibold tracking-wide whitespace-nowrap ${
              settings.micEnabled ? 'text-[#0284C7] dark:text-[#0EA5E9]' : 'text-slate-500 dark:text-[#9A9AA3]'
            }`}
          >
            {settings.micEnabled ? 'ON' : 'OFF'}
          </div>
        </button>

        {/* Card 3: Draw Tools */}
        <button
          type="button"
          onClick={onOpenDrawTools}
          className="min-h-[126px] sm:min-h-[144px] rounded-2xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#2A2A2C] hover:bg-slate-50 dark:hover:bg-[#323236] px-4 py-5 flex flex-col items-center justify-center gap-2 transition-colors cursor-pointer active:scale-[0.98]"
        >
          <Pencil className="w-7 h-7 sm:w-8 sm:h-8 text-slate-900 dark:text-[#F5F5F7]" strokeWidth={1.75} />
          <div className="text-sm sm:text-base font-semibold text-slate-900 dark:text-[#F5F5F7] whitespace-nowrap">
            Draw Tools
          </div>
          <div className="text-xs text-slate-500 dark:text-[#9A9AA3] whitespace-nowrap">
            Toolbar
          </div>
        </button>

        {/* Card 4: Screenshot (Full / Region) */}
        <button
          type="button"
          onClick={() => setShotModalOpen(true)}
          className="min-h-[126px] sm:min-h-[144px] rounded-2xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#2A2A2C] hover:bg-slate-50 dark:hover:bg-[#323236] px-4 py-5 flex flex-col items-center justify-center gap-2 transition-colors cursor-pointer active:scale-[0.98]"
        >
          <Camera className="w-7 h-7 sm:w-8 sm:h-8 text-slate-900 dark:text-[#F5F5F7]" strokeWidth={1.75} />
          <div className="text-sm sm:text-base font-semibold text-slate-900 dark:text-[#F5F5F7] whitespace-nowrap">
            Screenshot
          </div>
          <div className="text-xs text-slate-500 dark:text-[#9A9AA3] whitespace-nowrap">
            Full / Region
          </div>
        </button>
      </div>

      {/* Dominant Centered Digital REC / STOP Circle */}
      <div className="flex flex-col items-center gap-4 pt-1">
        <button
          type="button"
          onClick={handleRecClick}
          aria-label={isActive ? 'Stop recording' : isCounting ? 'Cancel countdown' : 'Start recording'}
          className={`w-[128px] h-[128px] sm:w-[140px] sm:h-[140px] rounded-full flex items-center justify-center transition-transform active:scale-95 cursor-pointer ${
            isPaused
              ? 'bg-[#F59E0B]/25'
              : isCounting
                ? 'bg-[#0EA5E9]/25'
                : 'bg-[#E1364A]/25'
          }`}
        >
          <span
            className={`w-[96px] h-[96px] sm:w-[106px] sm:h-[106px] rounded-full flex items-center justify-center text-white text-2xl sm:text-[26px] font-bold tracking-wide shadow-lg transition-colors ${
              isPaused
                ? 'bg-[#F59E0B] hover:bg-[#D97706]'
                : isCounting
                  ? 'bg-[#0EA5E9] hover:bg-[#0284C7]'
                  : 'bg-[#E1364A] hover:bg-[#CC2B3E]'
            }`}
          >
            {isActive ? 'STOP' : isCounting ? 'STOP' : 'REC'}
          </span>
        </button>

        {isActive && (
          <button
            type="button"
            onClick={isPaused ? onResumeRecord : onPauseRecord}
            className="inline-flex items-center gap-2 px-5 py-2.5 rounded-xl border border-slate-200 dark:border-white/12 bg-white dark:bg-[#2A2A2C] hover:bg-slate-50 dark:hover:bg-[#343438] text-xs font-semibold text-slate-900 dark:text-[#F5F5F7] cursor-pointer transition-colors"
          >
            {isPaused ? <Play className="w-3.5 h-3.5 fill-current text-[#F59E0B]" /> : <Pause className="w-3.5 h-3.5 fill-current" />}
            {isPaused ? 'Resume' : 'Pause'}
          </button>
        )}
      </div>

      {/* Resolution & FPS Picker Modal */}
      {regionModalOpen && (
        <div
          className="fixed inset-0 z-50 bg-black/65 backdrop-blur-sm flex items-center justify-center p-4"
          onClick={() => setRegionModalOpen(false)}
        >
          <div
            className="w-full max-w-sm rounded-2xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#19191B] p-5 space-y-5 shadow-2xl"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="flex items-center justify-between">
              <h3 className="text-base font-bold text-slate-900 dark:text-[#F5F5F7]">Capture Quality</h3>
              <button
                type="button"
                aria-label="Close"
                onClick={() => setRegionModalOpen(false)}
                className="p-1.5 rounded-lg text-slate-500 dark:text-[#9A9AA3] hover:bg-slate-100 dark:hover:bg-white/10 cursor-pointer"
              >
                <X className="w-4 h-4" />
              </button>
            </div>

            <div className="space-y-2">
              <div className="text-xs font-medium text-slate-500 dark:text-[#9A9AA3]">Resolution</div>
              <div className="grid grid-cols-2 gap-2">
                {RESOLUTIONS.map((res) => (
                  <button
                    key={res.value}
                    type="button"
                    onClick={() => onUpdateSettings({ resolution: res.value })}
                    className={`px-3 py-2.5 rounded-xl text-xs font-semibold transition-colors cursor-pointer whitespace-nowrap ${
                      settings.resolution === res.value
                        ? 'bg-[#2563EB] text-white'
                        : 'bg-slate-100 dark:bg-[#2A2A2C] text-slate-800 dark:text-[#F5F5F7] hover:bg-slate-200 dark:hover:bg-[#343438]'
                    }`}
                  >
                    {res.label}
                  </button>
                ))}
              </div>
            </div>

            <div className="space-y-2">
              <div className="text-xs font-medium text-slate-500 dark:text-[#9A9AA3]">Frame Rate</div>
              <div className="grid grid-cols-3 gap-2">
                {FPS_OPTIONS.map((fps) => (
                  <button
                    key={fps}
                    type="button"
                    onClick={() => onUpdateSettings({ frameRate: fps })}
                    className={`px-3 py-2.5 rounded-xl text-xs font-semibold font-mono tabular-nums transition-colors cursor-pointer ${
                      settings.frameRate === fps
                        ? 'bg-[#2563EB] text-white'
                        : 'bg-slate-100 dark:bg-[#2A2A2C] text-slate-800 dark:text-[#F5F5F7] hover:bg-slate-200 dark:hover:bg-[#343438]'
                    }`}
                  >
                    {fps} FPS
                  </button>
                ))}
              </div>
            </div>

            <div className="flex items-center justify-between gap-2 pt-1">
              <button
                type="button"
                onClick={() => {
                  setRegionModalOpen(false);
                  onNavigate('recorder');
                }}
                className="text-xs font-medium text-[#2563EB] dark:text-[#38BDF8] hover:underline cursor-pointer"
              >
                Open Full Studio
              </button>
              <button
                type="button"
                onClick={() => setRegionModalOpen(false)}
                className="px-5 py-2 rounded-xl bg-[#2563EB] hover:bg-[#1D4ED8] text-white text-xs font-semibold cursor-pointer"
              >
                Done
              </button>
            </div>
          </div>
        </div>
      )}

      {/* Screenshot Mode Picker Modal */}
      {shotModalOpen && (
        <div
          className="fixed inset-0 z-50 bg-black/65 backdrop-blur-sm flex items-center justify-center p-4"
          onClick={() => setShotModalOpen(false)}
        >
          <div
            className="w-full max-w-xs rounded-2xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#19191B] p-5 space-y-3 shadow-2xl"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="flex items-center justify-between pb-1">
              <h3 className="text-base font-bold text-slate-900 dark:text-[#F5F5F7]">Screenshot Mode</h3>
              <button
                type="button"
                aria-label="Close"
                onClick={() => setShotModalOpen(false)}
                className="p-1.5 rounded-lg text-slate-500 dark:text-[#9A9AA3] hover:bg-slate-100 dark:hover:bg-white/10 cursor-pointer"
              >
                <X className="w-4 h-4" />
              </button>
            </div>

            <button
              type="button"
              onClick={() => {
                setShotModalOpen(false);
                void onQuickScreenshot(settings.defaultScreenshotFormat);
              }}
              className="w-full flex items-center gap-3 px-4 py-3.5 rounded-xl bg-slate-100 hover:bg-slate-200 dark:bg-[#2A2A2C] dark:hover:bg-[#343438] text-sm font-semibold text-slate-900 dark:text-[#F5F5F7] transition-colors cursor-pointer"
            >
              <Camera className="w-4 h-4 shrink-0" />
              Full Screen &amp; Copy
            </button>

            <button
              type="button"
              onClick={() => {
                setShotModalOpen(false);
                void onQuickRegionScreenshot(settings.defaultScreenshotFormat);
              }}
              className="w-full flex items-center gap-3 px-4 py-3.5 rounded-xl bg-[#2563EB] hover:bg-[#1D4ED8] text-sm font-semibold text-white transition-colors cursor-pointer"
            >
              <Crop className="w-4 h-4 shrink-0" />
              Select Region &amp; Copy
            </button>
          </div>
        </div>
      )}
    </div>
  );
}
