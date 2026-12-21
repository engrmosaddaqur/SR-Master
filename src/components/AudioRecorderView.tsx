import { Mic, MicOff, Pause, Play, Square, Volume2 } from 'lucide-react';
import type { AppSettings, CaptureMode, MediaRecordMeta, RecorderStatus } from '../types';
import type { AudioMeterLevels } from '../utils/audioMixer';
import { formatBytes, formatDate, formatDuration } from '../utils/format';
import { AudioMeter } from './AudioMeter';

interface AudioRecorderViewProps {
  settings: AppSettings;
  onUpdateSettings: (patch: Partial<AppSettings>) => void;
  status: RecorderStatus;
  countdownRemaining: number;
  elapsedSeconds: number;
  levels: AudioMeterLevels;
  audioDevices: MediaDeviceInfo[];
  records: MediaRecordMeta[];
  isTestingMic: boolean;
  onToggleMicTest: () => void;
  onStartRecording: (mode: CaptureMode) => void;
  onPauseRecording: () => void;
  onResumeRecording: () => void;
  onStopRecording: () => void;
  onOpenRecord: (record: MediaRecordMeta) => void;
}

export function AudioRecorderView({
  settings,
  onUpdateSettings,
  status,
  countdownRemaining,
  elapsedSeconds,
  levels,
  audioDevices,
  records,
  isTestingMic,
  onToggleMicTest,
  onStartRecording,
  onPauseRecording,
  onResumeRecording,
  onStopRecording,
  onOpenRecord,
}: AudioRecorderViewProps) {
  const audioClips = records.filter((r) => r.kind === 'audio').slice(0, 6);
  const isBusy = status !== 'idle';
  const showWave = status === 'recording' || isTestingMic;
  const bars = Array.from({ length: 28 }, (_, i) => {
    const wave = Math.sin((i / 27) * Math.PI);
    const activeHeight = showWave
      ? Math.max(10, Math.round((levels.mic * 0.9 + 0.12) * wave * (0.6 + ((i * 37) % 10) / 18) * 100))
      : 12;
    return activeHeight;
  });

  return (
    <div className="grid grid-cols-1 lg:grid-cols-12 gap-6 items-start">
      <div className="lg:col-span-8 rounded-2xl border border-slate-200 dark:border-[#3A3A3D] bg-white dark:bg-[#262629] p-6 sm:p-8 space-y-8">
        <div className="flex items-start justify-between gap-4">
          <div>
            <h2 className="text-xl font-bold text-slate-900 dark:text-[#F5F5F7]">Audio Studio Recorder</h2>
            <p className="mt-1 text-sm text-slate-600 dark:text-[#9A9AA3]">
              Record clean voiceovers, podcasts, or commentary directly to your local library.
            </p>
          </div>
          <div className="font-mono text-2xl sm:text-3xl font-bold tabular-nums text-slate-900 dark:text-[#F5F5F7]">
            {status === 'countdown' ? `-${countdownRemaining}s` : formatDuration(elapsedSeconds)}
          </div>
        </div>

        {/* Live Waveform Visualization */}
        <div className="h-44 rounded-2xl bg-slate-900 dark:bg-[#1E1E1F] border border-slate-200 dark:border-[#3A3A3D] px-6 flex items-center justify-center gap-1.5">
          {bars.map((h, i) => (
            <div
              key={i}
              className={`w-2 rounded-full transition-[height] duration-75 ${
                showWave
                  ? i % 3 === 0
                    ? 'bg-[#0EA5E9]'
                    : 'bg-[#2563EB]'
                  : 'bg-white/15'
              }`}
              style={{ height: `${Math.min(100, h)}%` }}
            />
          ))}
        </div>

        <AudioMeter
          label={isTestingMic ? 'Live Microphone Level (Testing)' : 'Live Microphone Level'}
          level={levels.mic}
          muted={settings.micMuted}
          accent="teal"
        />

        {/* Transport Controls */}
        <div className="flex flex-wrap items-center gap-3">
          {!isBusy ? (
            <>
              <button
                type="button"
                onClick={() => onStartRecording('audio')}
                className="inline-flex items-center gap-2 px-6 py-3 rounded-xl bg-[#E1364A] hover:bg-[#CC2B3E] text-white text-sm font-semibold transition-colors cursor-pointer"
              >
                <Mic className="w-4 h-4" />
                Start Audio Recording
              </button>
              <button
                type="button"
                onClick={onToggleMicTest}
                className={`inline-flex items-center gap-2 px-4 py-3 rounded-xl text-sm font-medium transition-colors cursor-pointer ${
                  isTestingMic
                    ? 'bg-[#0EA5E9] text-[#1E1E1F]'
                    : 'bg-slate-100 hover:bg-slate-200 dark:bg-[#323236] dark:hover:bg-[#3B3B40] text-slate-800 dark:text-[#F5F5F7]'
                }`}
              >
                {isTestingMic ? 'Stop Test' : 'Test Mic'}
              </button>
            </>
          ) : (
            <>
              {status === 'recording' ? (
                <button
                  type="button"
                  onClick={onPauseRecording}
                  className="inline-flex items-center gap-2 px-4 py-2.5 rounded-xl bg-slate-100 hover:bg-slate-200 dark:bg-[#323236] text-slate-900 dark:text-[#F5F5F7] text-sm font-medium cursor-pointer"
                >
                  <Pause className="w-4 h-4" />
                  Pause
                </button>
              ) : status === 'paused' ? (
                <button
                  type="button"
                  onClick={onResumeRecording}
                  className="inline-flex items-center gap-2 px-4 py-2.5 rounded-xl bg-[#0EA5E9] text-[#1E1E1F] text-sm font-semibold cursor-pointer"
                >
                  <Play className="w-4 h-4" />
                  Resume
                </button>
              ) : null}
              <button
                type="button"
                onClick={onStopRecording}
                className="inline-flex items-center gap-2 px-5 py-2.5 rounded-xl bg-[#E1364A] hover:bg-[#CC2B3E] text-white text-sm font-semibold cursor-pointer"
              >
                <Square className="w-3.5 h-3.5 fill-current" />
                Stop & Save
              </button>
            </>
          )}

          <button
            type="button"
            onClick={() => onUpdateSettings({ micMuted: !settings.micMuted })}
            className="inline-flex items-center gap-2 px-4 py-2.5 rounded-xl bg-slate-100 hover:bg-slate-200 dark:bg-[#323236] dark:hover:bg-[#3B3B40] text-slate-800 dark:text-[#F5F5F7] text-sm font-medium cursor-pointer"
          >
            {settings.micMuted ? <MicOff className="w-4 h-4" /> : <Volume2 className="w-4 h-4" />}
            {settings.micMuted ? 'Unmute Mic' : 'Mute Mic'}
          </button>
        </div>

        {/* Device & Quality Controls */}
        <div className="grid grid-cols-1 sm:grid-cols-3 gap-4 border-t border-slate-200 dark:border-[#3A3A3D] pt-5">
          <label className="block space-y-1.5">
            <span className="text-xs font-medium text-slate-600 dark:text-[#9A9AA3]">Microphone</span>
            <select
              value={settings.micDeviceId}
              disabled={isBusy}
              onChange={(e) => onUpdateSettings({ micDeviceId: e.target.value })}
              className="w-full rounded-lg border border-slate-200 dark:border-[#3A3A3D] bg-slate-50 dark:bg-[#323236] px-3 py-2 text-xs text-slate-900 dark:text-[#F5F5F7]"
            >
              <option value="">System Default</option>
              {audioDevices.map((d, i) => (
                <option key={d.deviceId || i} value={d.deviceId}>
                  {d.label || `Microphone ${i + 1}`}
                </option>
              ))}
            </select>
          </label>

          <label className="block space-y-1.5">
            <span className="text-xs font-medium text-slate-600 dark:text-[#9A9AA3]">Sample Rate</span>
            <select
              value={settings.audioSampleRate}
              disabled={isBusy}
              onChange={(e) => onUpdateSettings({ audioSampleRate: Number(e.target.value) as 44100 | 48000 })}
              className="w-full rounded-lg border border-slate-200 dark:border-[#3A3A3D] bg-slate-50 dark:bg-[#323236] px-3 py-2 text-xs text-slate-900 dark:text-[#F5F5F7]"
            >
              <option value={44100}>44.1 kHz</option>
              <option value={48000}>48 kHz (Studio)</option>
            </select>
          </label>

          <label className="block space-y-1.5">
            <span className="text-xs font-medium text-slate-600 dark:text-[#9A9AA3]">Bitrate</span>
            <select
              value={settings.audioBitrateKbps}
              disabled={isBusy}
              onChange={(e) => onUpdateSettings({ audioBitrateKbps: Number(e.target.value) as 96 | 128 | 192 | 256 })}
              className="w-full rounded-lg border border-slate-200 dark:border-[#3A3A3D] bg-slate-50 dark:bg-[#323236] px-3 py-2 text-xs text-slate-900 dark:text-[#F5F5F7]"
            >
              <option value={96}>96 kbps</option>
              <option value={128}>128 kbps</option>
              <option value={192}>192 kbps</option>
              <option value={256}>256 kbps</option>
            </select>
          </label>
        </div>
      </div>

      {/* Recent Audio Clips */}
      <div className="lg:col-span-4 rounded-2xl border border-slate-200 dark:border-[#3A3A3D] bg-white dark:bg-[#262629] p-5 space-y-4">
        <h3 className="text-sm font-semibold text-slate-900 dark:text-[#F5F5F7]">Recent Audio Clips</h3>
        {audioClips.length === 0 ? (
          <p className="text-xs text-slate-500 dark:text-[#9A9AA3] py-8 text-center">
            No audio clips recorded yet.
          </p>
        ) : (
          <div className="divide-y divide-slate-100 dark:divide-white/5">
            {audioClips.map((clip) => (
              <button
                key={clip.id}
                type="button"
                onClick={() => onOpenRecord(clip)}
                className="w-full py-3 flex items-center justify-between gap-3 hover:opacity-80 transition-opacity text-left cursor-pointer"
              >
                <div className="min-w-0">
                  <div className="text-sm font-medium text-slate-900 dark:text-[#F5F5F7] truncate">{clip.name}</div>
                  <div className="text-xs text-slate-500 dark:text-[#9A9AA3]">{formatDate(clip.createdAt)}</div>
                </div>
                <div className="text-right font-mono text-xs tabular-nums text-slate-600 dark:text-[#9A9AA3] shrink-0">
                  <div>{formatDuration(clip.duration)}</div>
                  <div>{formatBytes(clip.size)}</div>
                </div>
              </button>
            ))}
          </div>
        )}
      </div>
    </div>
  );
}
