import { useEffect, useRef, useState } from 'react';
import {
  Activity,
  AppWindow,
  Camera,
  Circle,
  Crop,
  Globe,
  Mic,
  MicOff,
  Monitor,
  Pause,
  Play,
  Square,
  Video,
  Volume2,
  VolumeX,
} from 'lucide-react';
import {
  RESOLUTION_MAP,
  VIDEO_BITRATE_MAP,
  type ActiveCaptureInfo,
  type AppSettings,
  type CaptureMode,
  type CountdownOption,
  type FrameRatePreset,
  type RecorderStatus,
  type ResolutionPreset,
  type VideoQualityPreset,
} from '../types';
import type { AudioMeterLevels } from '../utils/audioMixer';
import { formatDuration, selectVideoCodec } from '../utils/format';
import { AudioMeter } from './AudioMeter';

interface RecorderViewProps {
  settings: AppSettings;
  onUpdateSettings: (patch: Partial<AppSettings>) => void;
  onUpdateWebcam: (patch: Partial<AppSettings['webcam']>) => void;
  onUpdateCrop: (patch: Partial<AppSettings['crop']>) => void;
  status: RecorderStatus;
  countdownRemaining: number;
  elapsedSeconds: number;
  levels: AudioMeterLevels;
  activeInfo: ActiveCaptureInfo | null;
  audioDevices: MediaDeviceInfo[];
  videoDevices: MediaDeviceInfo[];
  webcamPreviewStream: MediaStream | null;
  isTestingMic: boolean;
  onToggleMicTest: () => void;
  previewCanvasRef: React.RefObject<HTMLCanvasElement | null>;
  onCanvasClick: (normX: number, normY: number) => void;
  onStartRecording: (mode: CaptureMode) => void;
  onPauseRecording: () => void;
  onResumeRecording: () => void;
  onStopRecording: () => void;
  onSnapshotActive: () => void;
}

const STUDIO_PRESETS: {
  label: string;
  resolution: ResolutionPreset;
  frameRate: FrameRatePreset;
  videoQuality: VideoQualityPreset;
}[] = [
  { label: 'Tutorial 1080p', resolution: '1080p', frameRate: 30, videoQuality: 'high' },
  { label: 'Lightweight 720p', resolution: '720p', frameRate: 24, videoQuality: 'medium' },
  { label: 'Smooth 60 FPS', resolution: '1080p', frameRate: 60, videoQuality: 'ultra' },
  { label: '4K Crisp', resolution: '4k', frameRate: 30, videoQuality: 'ultra' },
];

const CROP_PRESETS = [
  { label: 'Full', x: 0, y: 0, w: 1, h: 1 },
  { label: 'Center 80%', x: 0.1, y: 0.1, w: 0.8, h: 0.8 },
  { label: 'Left Half', x: 0, y: 0, w: 0.5, h: 1 },
  { label: 'Right Half', x: 0.5, y: 0, w: 0.5, h: 1 },
  { label: 'Center Box', x: 0.25, y: 0.2, w: 0.5, h: 0.6 },
];

export function RecorderView({
  settings,
  onUpdateSettings,
  onUpdateWebcam,
  onUpdateCrop,
  status,
  countdownRemaining,
  elapsedSeconds,
  levels,
  activeInfo,
  audioDevices,
  videoDevices,
  webcamPreviewStream,
  isTestingMic,
  onToggleMicTest,
  previewCanvasRef,
  onCanvasClick,
  onStartRecording,
  onPauseRecording,
  onResumeRecording,
  onStopRecording,
  onSnapshotActive,
}: RecorderViewProps) {
  const [captureMode, setCaptureMode] = useState<CaptureMode>(settings.crop.enabled ? 'region' : 'screen');
  const [isDraggingCam, setIsDraggingCam] = useState(false);
  const stageRef = useRef<HTMLDivElement | null>(null);
  const webcamVideoRef = useRef<HTMLVideoElement | null>(null);

  const isActive = status === 'recording' || status === 'paused' || status === 'countdown' || status === 'saving';
  const codec = selectVideoCodec(settings.preferredFormat);

  useEffect(() => {
    const vid = webcamVideoRef.current;
    if (!vid) return;
    if (webcamPreviewStream) {
      vid.srcObject = webcamPreviewStream;
      void vid.play().catch(() => {});
    } else {
      vid.srcObject = null;
    }
  }, [webcamPreviewStream]);

  // Drag webcam overlay position smoothly inside preview frame (works both idle and active!)
  useEffect(() => {
    if (!isDraggingCam) return;
    const onMove = (e: PointerEvent) => {
      const stage = stageRef.current;
      if (!stage) return;
      const rect = stage.getBoundingClientRect();
      const x = Math.max(0.1, Math.min(0.9, (e.clientX - rect.left) / Math.max(rect.width, 1)));
      const y = Math.max(0.12, Math.min(0.88, (e.clientY - rect.top) / Math.max(rect.height, 1)));
      onUpdateWebcam({ xPercent: x, yPercent: y });
    };
    const onUp = () => setIsDraggingCam(false);
    window.addEventListener('pointermove', onMove);
    window.addEventListener('pointerup', onUp);
    return () => {
      window.removeEventListener('pointermove', onMove);
      window.removeEventListener('pointerup', onUp);
    };
  }, [isDraggingCam, onUpdateWebcam]);

  const handleSelectMode = (mode: CaptureMode) => {
    setCaptureMode(mode);
    onUpdateCrop({ enabled: mode === 'region' });
  };

  const modes: { id: CaptureMode; label: string; icon: typeof Monitor }[] = [
    { id: 'screen', label: 'Full Display', icon: Monitor },
    { id: 'window', label: 'App Window', icon: AppWindow },
    { id: 'tab', label: 'Browser Tab', icon: Globe },
    { id: 'region', label: 'Custom Area', icon: Crop },
  ];

  const handleStageClick = (e: React.MouseEvent<HTMLDivElement>) => {
    if (!settings.clickEffects || !isActive || !stageRef.current) return;
    const rect = stageRef.current.getBoundingClientRect();
    onCanvasClick(
      (e.clientX - rect.left) / Math.max(rect.width, 1),
      (e.clientY - rect.top) / Math.max(rect.height, 1)
    );
  };

  return (
    <div className="grid grid-cols-1 xl:grid-cols-12 gap-6 items-start">
      {/* Main Studio Preview & Controls */}
      <div className="xl:col-span-8 space-y-5">
        {/* Capture Mode Switcher */}
        <div className="flex flex-wrap items-center justify-between gap-3">
          <div className="flex flex-wrap items-center gap-1 p-1 rounded-xl bg-slate-200/70 dark:bg-[#191D24] border border-slate-200 dark:border-white/10">
            {modes.map((m) => {
              const Icon = m.icon;
              const selected = captureMode === m.id;
              return (
                <button
                  key={m.id}
                  type="button"
                  disabled={isActive}
                  onClick={() => handleSelectMode(m.id)}
                  className={`inline-flex items-center gap-1.5 px-3 py-2 rounded-lg text-xs font-medium transition-colors whitespace-nowrap shrink-0 cursor-pointer disabled:opacity-50 ${
                    selected
                      ? 'bg-white dark:bg-[#222833] text-slate-900 dark:text-[#F4F5F7] shadow-sm'
                      : 'text-slate-600 dark:text-[#A3AAB5] hover:text-slate-900 dark:hover:text-[#F4F5F7]'
                  }`}
                >
                  <Icon className="w-3.5 h-3.5" />
                  {m.label}
                </button>
              );
            })}
          </div>

          <div className="text-xs text-slate-500 dark:text-[#A3AAB5] font-mono tabular-nums">
            {activeInfo
              ? `${activeInfo.width}×${activeInfo.height} · ${activeInfo.fps} FPS`
              : captureMode === 'region'
                ? `${Math.round(settings.crop.w * 100)}% × ${Math.round(settings.crop.h * 100)}% crop`
                : `${RESOLUTION_MAP[settings.resolution].width}×${RESOLUTION_MAP[settings.resolution].height} · ${settings.frameRate} FPS`}
          </div>
        </div>

        {/* One-Click Studio Presets */}
        {!isActive && (
          <div className="flex flex-wrap items-center gap-2">
            <span className="text-xs text-slate-500 dark:text-[#A3AAB5] mr-1">Presets:</span>
            {STUDIO_PRESETS.map((p) => {
              const matched =
                settings.resolution === p.resolution &&
                settings.frameRate === p.frameRate &&
                settings.videoQuality === p.videoQuality;
              return (
                <button
                  key={p.label}
                  type="button"
                  onClick={() =>
                    onUpdateSettings({
                      resolution: p.resolution,
                      frameRate: p.frameRate,
                      videoQuality: p.videoQuality,
                    })
                  }
                  className={`px-3 py-1.5 rounded-lg text-xs font-medium transition-colors cursor-pointer ${
                    matched
                      ? 'bg-[#6C63FF] text-white'
                      : 'bg-white dark:bg-[#191D24] border border-slate-200 dark:border-white/10 text-slate-700 dark:text-[#A3AAB5] hover:text-slate-900 dark:hover:text-[#F4F5F7]'
                  }`}
                >
                  {p.label}
                </button>
              );
            })}
          </div>
        )}

        {/* Live Preview Stage */}
        <div
          ref={stageRef}
          onClick={handleStageClick}
          className="relative aspect-video w-full rounded-2xl overflow-hidden border border-slate-200 dark:border-white/10 bg-[#0D0F14] select-none"
        >
          <canvas
            ref={previewCanvasRef}
            className={`w-full h-full object-contain ${isActive ? 'block' : 'hidden'}`}
          />

          {/* Idle preview placeholder */}
          {!isActive && captureMode !== 'region' && (
            <div className="absolute inset-0 flex flex-col items-center justify-center p-6 text-center">
              <div className="w-16 h-16 rounded-2xl bg-[#191D24] border border-white/10 flex items-center justify-center text-[#6C63FF] mb-4">
                {captureMode === 'window' ? (
                  <AppWindow className="w-7 h-7" />
                ) : captureMode === 'tab' ? (
                  <Globe className="w-7 h-7" />
                ) : (
                  <Monitor className="w-7 h-7" />
                )}
              </div>
              <h2 className="text-lg font-semibold text-[#F4F5F7]">
                Ready to capture {captureMode === 'window' ? 'a window' : captureMode === 'tab' ? 'a browser tab' : 'your screen'}
              </h2>
              <p className="mt-1.5 text-sm text-[#A3AAB5] max-w-md">
                Click Start Recording to select a screen or window. Enable audio sharing in the browser prompt to record internal sound with your mic.
              </p>
              <div className="mt-4 text-xs text-[#A3AAB5] font-mono tabular-nums">
                Shortcut: {settings.hotkeys.startStop}
              </div>
            </div>
          )}

          {/* Custom Region Visual Framing Preview */}
          {!isActive && captureMode === 'region' && (
            <div className="absolute inset-0 bg-[#111318]">
              <div className="absolute inset-0 opacity-20 bg-[radial-gradient(#6C63FF_1px,transparent_1px)] [background-size:20px_20px]" />
              <div
                style={{
                  left: `${settings.crop.x * 100}%`,
                  top: `${settings.crop.y * 100}%`,
                  width: `${settings.crop.w * 100}%`,
                  height: `${settings.crop.h * 100}%`,
                }}
                className="absolute border-2 border-[#00C9A7] bg-[#00C9A7]/10 rounded-lg flex flex-col items-center justify-center text-center p-4"
              >
                <Crop className="w-6 h-6 text-[#00C9A7] mb-1.5" />
                <div className="text-xs font-semibold text-white">Active Capture Area</div>
                <div className="text-[11px] font-mono text-[#00C9A7] tabular-nums mt-0.5">
                  {Math.round(settings.crop.w * 100)}% × {Math.round(settings.crop.h * 100)}%
                </div>
              </div>
            </div>
          )}

          {/* Webcam Draggable Bubble (works idle) */}
          {!isActive && settings.webcam.enabled && webcamPreviewStream && (
            <div
              onPointerDown={(e) => {
                e.stopPropagation();
                setIsDraggingCam(true);
              }}
              title="Drag to position webcam overlay"
              style={{
                width: `${settings.webcam.sizePercent}%`,
                left: `${settings.webcam.xPercent * 100}%`,
                top: `${settings.webcam.yPercent * 100}%`,
                transform: 'translate(-50%, -50%)',
                aspectRatio: settings.webcam.shape === 'circle' ? '1 / 1' : '4 / 3',
              }}
              className={`absolute overflow-hidden border-2 border-white/80 bg-black shadow-lg cursor-grab active:cursor-grabbing ${
                settings.webcam.shape === 'circle' ? 'rounded-full' : 'rounded-xl'
              }`}
            >
              <video
                ref={webcamVideoRef}
                muted
                playsInline
                className={`w-full h-full object-cover ${settings.webcam.mirror ? 'scale-x-[-1]' : ''}`}
              />
            </div>
          )}

          {/* Invisible drag handle for webcam while live recording so users can reposition live */}
          {isActive && settings.webcam.enabled && (
            <div
              onPointerDown={(e) => {
                e.stopPropagation();
                setIsDraggingCam(true);
              }}
              title="Drag to reposition webcam live"
              style={{
                width: `${settings.webcam.sizePercent}%`,
                left: `${settings.webcam.xPercent * 100}%`,
                top: `${settings.webcam.yPercent * 100}%`,
                transform: 'translate(-50%, -50%)',
                aspectRatio: settings.webcam.shape === 'circle' ? '1 / 1' : '4 / 3',
              }}
              className={`absolute cursor-grab active:cursor-grabbing ${
                settings.webcam.shape === 'circle' ? 'rounded-full' : 'rounded-xl'
              }`}
            />
          )}

          {/* Live Recording / Paused Overlay Indicator */}
          {(status === 'recording' || status === 'paused') && (
            <div className="absolute top-4 left-4 flex items-center gap-2.5 px-3.5 py-1.5 rounded-full bg-black/70 backdrop-blur-sm text-white text-xs font-medium pointer-events-none">
              <span
                className={`w-2.5 h-2.5 rounded-full ${
                  status === 'recording' ? 'bg-[#FF4545] animate-pulse' : 'bg-amber-400'
                }`}
              />
              <span>{status === 'recording' ? 'Recording' : 'Paused'}</span>
              <span className="font-mono tabular-nums">{formatDuration(elapsedSeconds)}</span>
            </div>
          )}

          {/* Countdown Overlay */}
          {status === 'countdown' && (
            <div className="absolute inset-0 bg-black/70 backdrop-blur-sm flex flex-col items-center justify-center">
              <div className="text-7xl font-bold font-mono tabular-nums text-white">{countdownRemaining}</div>
              <p className="mt-3 text-sm text-[#A3AAB5]">Starting capture…</p>
              <button
                type="button"
                onClick={onStopRecording}
                className="mt-5 px-4 py-2 rounded-lg bg-white/15 hover:bg-white/25 text-white text-xs font-medium cursor-pointer"
              >
                Cancel
              </button>
            </div>
          )}

          {/* Saving Overlay */}
          {status === 'saving' && (
            <div className="absolute inset-0 bg-black/75 backdrop-blur-sm flex flex-col items-center justify-center">
              <div className="w-8 h-8 border-2 border-[#6C63FF] border-t-transparent rounded-full animate-spin" />
              <p className="mt-3 text-sm font-medium text-white">Finalizing and saving recording…</p>
            </div>
          )}
        </div>

        {/* Custom Area Crop Controls */}
        {!isActive && captureMode === 'region' && (
          <div className="rounded-2xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#191D24] p-5 space-y-4">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <span className="text-xs font-semibold text-slate-900 dark:text-[#F4F5F7]">Crop Area Presets</span>
              <div className="flex flex-wrap gap-1.5">
                {CROP_PRESETS.map((cp) => (
                  <button
                    key={cp.label}
                    type="button"
                    onClick={() => onUpdateCrop({ enabled: true, x: cp.x, y: cp.y, w: cp.w, h: cp.h })}
                    className="px-2.5 py-1 rounded-lg bg-slate-100 hover:bg-slate-200 dark:bg-[#222833] dark:hover:bg-[#2A3240] text-[11px] font-medium text-slate-700 dark:text-[#F4F5F7] cursor-pointer"
                  >
                    {cp.label}
                  </button>
                ))}
              </div>
            </div>

            <div className="grid grid-cols-2 sm:grid-cols-4 gap-3 text-xs">
              <label className="space-y-1">
                <div className="flex justify-between text-slate-500 dark:text-[#A3AAB5]">
                  <span>Left</span>
                  <span className="font-mono tabular-nums">{Math.round(settings.crop.x * 100)}%</span>
                </div>
                <input
                  type="range"
                  min={0}
                  max={Math.max(0, 1 - settings.crop.w)}
                  step={0.02}
                  value={settings.crop.x}
                  onChange={(e) => onUpdateCrop({ x: Number(e.target.value) })}
                  className="w-full accent-[#00C9A7]"
                />
              </label>

              <label className="space-y-1">
                <div className="flex justify-between text-slate-500 dark:text-[#A3AAB5]">
                  <span>Top</span>
                  <span className="font-mono tabular-nums">{Math.round(settings.crop.y * 100)}%</span>
                </div>
                <input
                  type="range"
                  min={0}
                  max={Math.max(0, 1 - settings.crop.h)}
                  step={0.02}
                  value={settings.crop.y}
                  onChange={(e) => onUpdateCrop({ y: Number(e.target.value) })}
                  className="w-full accent-[#00C9A7]"
                />
              </label>

              <label className="space-y-1">
                <div className="flex justify-between text-slate-500 dark:text-[#A3AAB5]">
                  <span>Width</span>
                  <span className="font-mono tabular-nums">{Math.round(settings.crop.w * 100)}%</span>
                </div>
                <input
                  type="range"
                  min={0.2}
                  max={1}
                  step={0.02}
                  value={settings.crop.w}
                  onChange={(e) => {
                    const w = Number(e.target.value);
                    onUpdateCrop({ w, x: Math.min(settings.crop.x, 1 - w) });
                  }}
                  className="w-full accent-[#6C63FF]"
                />
              </label>

              <label className="space-y-1">
                <div className="flex justify-between text-slate-500 dark:text-[#A3AAB5]">
                  <span>Height</span>
                  <span className="font-mono tabular-nums">{Math.round(settings.crop.h * 100)}%</span>
                </div>
                <input
                  type="range"
                  min={0.2}
                  max={1}
                  step={0.02}
                  value={settings.crop.h}
                  onChange={(e) => {
                    const h = Number(e.target.value);
                    onUpdateCrop({ h, y: Math.min(settings.crop.y, 1 - h) });
                  }}
                  className="w-full accent-[#6C63FF]"
                />
              </label>
            </div>
          </div>
        )}

        {/* Transport Control Bar */}
        <div className="rounded-2xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#191D24] p-4 flex flex-wrap items-center justify-between gap-4">
          <div className="flex items-center gap-3">
            {status === 'idle' ? (
              <button
                type="button"
                onClick={() => onStartRecording(captureMode)}
                className="inline-flex items-center gap-2.5 px-6 py-3 rounded-xl bg-[#FF4545] hover:bg-[#E03636] text-white text-sm font-semibold transition-colors whitespace-nowrap cursor-pointer"
              >
                <Circle className="w-3.5 h-3.5 fill-current" />
                Start Recording
              </button>
            ) : (
              <>
                {status === 'recording' ? (
                  <button
                    type="button"
                    onClick={onPauseRecording}
                    className="inline-flex items-center gap-2 px-4 py-2.5 rounded-xl bg-slate-100 hover:bg-slate-200 dark:bg-[#222833] dark:hover:bg-[#2A3240] text-slate-900 dark:text-[#F4F5F7] text-sm font-medium transition-colors cursor-pointer"
                  >
                    <Pause className="w-4 h-4" />
                    Pause
                  </button>
                ) : status === 'paused' ? (
                  <button
                    type="button"
                    onClick={onResumeRecording}
                    className="inline-flex items-center gap-2 px-4 py-2.5 rounded-xl bg-[#00C9A7] hover:bg-[#00B395] text-[#111318] text-sm font-semibold transition-colors cursor-pointer"
                  >
                    <Play className="w-4 h-4" />
                    Resume
                  </button>
                ) : null}

                <button
                  type="button"
                  onClick={onStopRecording}
                  disabled={status === 'saving'}
                  className="inline-flex items-center gap-2 px-5 py-2.5 rounded-xl bg-[#FF4545] hover:bg-[#E03636] text-white text-sm font-semibold transition-colors cursor-pointer disabled:opacity-50"
                >
                  <Square className="w-3.5 h-3.5 fill-current" />
                  Stop & Save
                </button>

                {(status === 'recording' || status === 'paused') && (
                  <button
                    type="button"
                    onClick={onSnapshotActive}
                    title="Capture screenshot from current frame"
                    className="inline-flex items-center gap-2 px-3.5 py-2.5 rounded-xl bg-slate-100 hover:bg-slate-200 dark:bg-[#222833] dark:hover:bg-[#2A3240] text-slate-800 dark:text-[#F4F5F7] text-sm font-medium transition-colors cursor-pointer"
                  >
                    <Camera className="w-4 h-4" />
                    Snap
                  </button>
                )}
              </>
            )}
          </div>

          <div className="flex items-center gap-3">
            {status === 'idle' && (
              <button
                type="button"
                onClick={onToggleMicTest}
                className={`inline-flex items-center gap-1.5 px-3 py-2 rounded-lg text-xs font-medium transition-colors cursor-pointer ${
                  isTestingMic
                    ? 'bg-[#00C9A7] text-[#111318]'
                    : 'bg-slate-100 dark:bg-[#222833] text-slate-700 dark:text-[#F4F5F7] hover:bg-slate-200 dark:hover:bg-[#2A3240]'
                }`}
              >
                <Activity className="w-3.5 h-3.5" />
                {isTestingMic ? 'Stop Mic Test' : 'Test Mic'}
              </button>
            )}

            <button
              type="button"
              onClick={() => onUpdateSettings({ micMuted: !settings.micMuted })}
              className={`inline-flex items-center gap-1.5 px-3 py-2 rounded-lg text-xs font-medium transition-colors cursor-pointer ${
                settings.micMuted || !settings.micEnabled
                  ? 'bg-slate-100 dark:bg-[#222833] text-slate-500 dark:text-[#A3AAB5]'
                  : 'bg-[#00C9A7]/15 text-[#008C74] dark:text-[#00C9A7]'
              }`}
            >
              {settings.micMuted || !settings.micEnabled ? <MicOff className="w-3.5 h-3.5" /> : <Mic className="w-3.5 h-3.5" />}
              {settings.micMuted || !settings.micEnabled ? 'Muted' : 'Mic On'}
            </button>

            <div className="font-mono text-xl font-semibold tabular-nums text-slate-900 dark:text-[#F4F5F7] min-w-[68px] text-right">
              {formatDuration(elapsedSeconds)}
            </div>
          </div>
        </div>

        {/* Live Audio Mixer Meters */}
        <div className="rounded-2xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#191D24] p-5 grid grid-cols-1 sm:grid-cols-2 gap-5">
          <AudioMeter
            label={isTestingMic ? 'Microphone Input (Live Test)' : 'Microphone Input'}
            level={levels.mic}
            muted={!isTestingMic && (!settings.micEnabled || settings.micMuted)}
            accent="teal"
          />
          <AudioMeter
            label="System / Tab Audio"
            level={levels.system}
            muted={!settings.systemAudioEnabled}
            accent="indigo"
          />
        </div>
      </div>

      {/* Right Inspector Settings Panel */}
      <aside className="xl:col-span-4 rounded-2xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#191D24] p-5 space-y-6">
        <div className="flex items-center justify-between border-b border-slate-200 dark:border-white/10 pb-3">
          <h2 className="text-sm font-semibold text-slate-900 dark:text-[#F4F5F7]">Recording Settings</h2>
          <span className="text-xs font-mono text-slate-500 dark:text-[#A3AAB5]">{codec.extension.toUpperCase()}</span>
        </div>

        <div className="space-y-4">
          <div className="grid grid-cols-2 gap-3">
            <label className="block space-y-1.5">
              <span className="text-xs font-medium text-slate-600 dark:text-[#A3AAB5]">Resolution</span>
              <select
                value={settings.resolution}
                disabled={isActive}
                onChange={(e) => onUpdateSettings({ resolution: e.target.value as ResolutionPreset })}
                className="w-full rounded-lg border border-slate-200 dark:border-white/10 bg-slate-50 dark:bg-[#222833] px-3 py-2 text-xs text-slate-900 dark:text-[#F4F5F7] focus:outline-none focus:ring-2 focus:ring-[#6C63FF]"
              >
                <option value="480p">480p SD</option>
                <option value="720p">720p HD</option>
                <option value="1080p">1080p FHD</option>
                <option value="1440p">1440p QHD</option>
                <option value="4k">4K UHD</option>
              </select>
            </label>

            <label className="block space-y-1.5">
              <span className="text-xs font-medium text-slate-600 dark:text-[#A3AAB5]">Frame Rate</span>
              <select
                value={settings.frameRate}
                disabled={isActive}
                onChange={(e) => onUpdateSettings({ frameRate: Number(e.target.value) as FrameRatePreset })}
                className="w-full rounded-lg border border-slate-200 dark:border-white/10 bg-slate-50 dark:bg-[#222833] px-3 py-2 text-xs text-slate-900 dark:text-[#F4F5F7] focus:outline-none focus:ring-2 focus:ring-[#6C63FF]"
              >
                <option value={15}>15 FPS</option>
                <option value={24}>24 FPS</option>
                <option value={30}>30 FPS</option>
                <option value={60}>60 FPS</option>
              </select>
            </label>
          </div>

          <div className="grid grid-cols-2 gap-3">
            <label className="block space-y-1.5">
              <span className="text-xs font-medium text-slate-600 dark:text-[#A3AAB5]">Quality</span>
              <select
                value={settings.videoQuality}
                disabled={isActive}
                onChange={(e) => onUpdateSettings({ videoQuality: e.target.value as VideoQualityPreset })}
                className="w-full rounded-lg border border-slate-200 dark:border-white/10 bg-slate-50 dark:bg-[#222833] px-3 py-2 text-xs text-slate-900 dark:text-[#F4F5F7] focus:outline-none focus:ring-2 focus:ring-[#6C63FF]"
              >
                {(Object.keys(VIDEO_BITRATE_MAP) as VideoQualityPreset[]).map((q) => (
                  <option key={q} value={q}>
                    {VIDEO_BITRATE_MAP[q].label}
                  </option>
                ))}
              </select>
            </label>

            <label className="block space-y-1.5">
              <span className="text-xs font-medium text-slate-600 dark:text-[#A3AAB5]">Countdown</span>
              <select
                value={settings.countdown}
                disabled={isActive}
                onChange={(e) => onUpdateSettings({ countdown: Number(e.target.value) as CountdownOption })}
                className="w-full rounded-lg border border-slate-200 dark:border-white/10 bg-slate-50 dark:bg-[#222833] px-3 py-2 text-xs text-slate-900 dark:text-[#F4F5F7] focus:outline-none focus:ring-2 focus:ring-[#6C63FF]"
              >
                <option value={0}>Off</option>
                <option value={3}>3 seconds</option>
                <option value={5}>5 seconds</option>
                <option value={10}>10 seconds</option>
              </select>
            </label>
          </div>

          <div className="flex items-center justify-between pt-1">
            <span className="text-xs text-slate-600 dark:text-[#A3AAB5]">Preview Click Effects</span>
            <button
              type="button"
              role="switch"
              aria-checked={settings.clickEffects}
              onClick={() => onUpdateSettings({ clickEffects: !settings.clickEffects })}
              className={`w-10 h-5 rounded-full transition-colors p-0.5 cursor-pointer ${
                settings.clickEffects ? 'bg-[#6C63FF]' : 'bg-slate-300 dark:bg-white/15'
              }`}
            >
              <span
                className={`block w-4 h-4 rounded-full bg-white transition-transform ${
                  settings.clickEffects ? 'translate-x-5' : 'translate-x-0'
                }`}
              />
            </button>
          </div>
        </div>

        {/* Audio Sources */}
        <div className="space-y-3 border-t border-slate-200 dark:border-white/10 pt-5">
          <div className="text-xs font-semibold text-slate-900 dark:text-[#F4F5F7]">Audio Sources</div>

          <div className="flex items-center justify-between">
            <span className="text-xs text-slate-600 dark:text-[#A3AAB5] inline-flex items-center gap-2">
              {settings.micEnabled ? <Mic className="w-3.5 h-3.5" /> : <MicOff className="w-3.5 h-3.5" />}
              Microphone
            </span>
            <button
              type="button"
              role="switch"
              aria-checked={settings.micEnabled}
              disabled={isActive}
              onClick={() => onUpdateSettings({ micEnabled: !settings.micEnabled })}
              className={`w-10 h-5 rounded-full transition-colors p-0.5 cursor-pointer disabled:opacity-50 ${
                settings.micEnabled ? 'bg-[#6C63FF]' : 'bg-slate-300 dark:bg-white/15'
              }`}
            >
              <span
                className={`block w-4 h-4 rounded-full bg-white transition-transform ${
                  settings.micEnabled ? 'translate-x-5' : 'translate-x-0'
                }`}
              />
            </button>
          </div>

          <div className="flex items-center justify-between">
            <span className="text-xs text-slate-600 dark:text-[#A3AAB5] inline-flex items-center gap-2">
              {settings.systemAudioEnabled ? <Volume2 className="w-3.5 h-3.5" /> : <VolumeX className="w-3.5 h-3.5" />}
              System / Tab Audio
            </span>
            <button
              type="button"
              role="switch"
              aria-checked={settings.systemAudioEnabled}
              disabled={isActive}
              onClick={() => onUpdateSettings({ systemAudioEnabled: !settings.systemAudioEnabled })}
              className={`w-10 h-5 rounded-full transition-colors p-0.5 cursor-pointer disabled:opacity-50 ${
                settings.systemAudioEnabled ? 'bg-[#6C63FF]' : 'bg-slate-300 dark:bg-white/15'
              }`}
            >
              <span
                className={`block w-4 h-4 rounded-full bg-white transition-transform ${
                  settings.systemAudioEnabled ? 'translate-x-5' : 'translate-x-0'
                }`}
              />
            </button>
          </div>

          {audioDevices.length > 0 && settings.micEnabled && (
            <label className="block space-y-1.5">
              <span className="text-xs text-slate-500 dark:text-[#A3AAB5]">Mic Device</span>
              <select
                value={settings.micDeviceId}
                disabled={isActive}
                onChange={(e) => onUpdateSettings({ micDeviceId: e.target.value })}
                className="w-full rounded-lg border border-slate-200 dark:border-white/10 bg-slate-50 dark:bg-[#222833] px-3 py-2 text-xs text-slate-900 dark:text-[#F4F5F7]"
              >
                <option value="">System Default Microphone</option>
                {audioDevices.map((d, i) => (
                  <option key={d.deviceId || i} value={d.deviceId}>
                    {d.label || `Microphone ${i + 1}`}
                  </option>
                ))}
              </select>
            </label>
          )}

          {settings.micEnabled && (
            <label className="block space-y-1.5">
              <div className="flex justify-between text-xs text-slate-500 dark:text-[#A3AAB5]">
                <span>Mic Gain</span>
                <span className="font-mono tabular-nums">{settings.micVolume}%</span>
              </div>
              <input
                type="range"
                min={0}
                max={150}
                value={settings.micVolume}
                onChange={(e) => onUpdateSettings({ micVolume: Number(e.target.value) })}
                className="w-full accent-[#00C9A7]"
              />
            </label>
          )}
        </div>

        {/* Webcam Overlay */}
        <div className="space-y-3 border-t border-slate-200 dark:border-white/10 pt-5">
          <div className="flex items-center justify-between">
            <span className="text-xs font-semibold text-slate-900 dark:text-[#F4F5F7] inline-flex items-center gap-2">
              <Video className="w-3.5 h-3.5" />
              Webcam Overlay
            </span>
            <button
              type="button"
              role="switch"
              aria-checked={settings.webcam.enabled}
              onClick={() => onUpdateWebcam({ enabled: !settings.webcam.enabled })}
              className={`w-10 h-5 rounded-full transition-colors p-0.5 cursor-pointer ${
                settings.webcam.enabled ? 'bg-[#00C9A7]' : 'bg-slate-300 dark:bg-white/15'
              }`}
            >
              <span
                className={`block w-4 h-4 rounded-full bg-white transition-transform ${
                  settings.webcam.enabled ? 'translate-x-5' : 'translate-x-0'
                }`}
              />
            </button>
          </div>

          {settings.webcam.enabled && (
            <div className="space-y-3">
              {videoDevices.length > 0 && (
                <select
                  value={settings.webcam.deviceId}
                  onChange={(e) => onUpdateWebcam({ deviceId: e.target.value })}
                  className="w-full rounded-lg border border-slate-200 dark:border-white/10 bg-slate-50 dark:bg-[#222833] px-3 py-2 text-xs text-slate-900 dark:text-[#F4F5F7]"
                >
                  <option value="">Default Camera</option>
                  {videoDevices.map((d, i) => (
                    <option key={d.deviceId || i} value={d.deviceId}>
                      {d.label || `Camera ${i + 1}`}
                    </option>
                  ))}
                </select>
              )}

              <div className="grid grid-cols-2 gap-2">
                {(['circle', 'rectangle'] as const).map((shape) => (
                  <button
                    key={shape}
                    type="button"
                    onClick={() => onUpdateWebcam({ shape })}
                    className={`py-1.5 rounded-lg text-xs font-medium capitalize transition-colors cursor-pointer ${
                      settings.webcam.shape === shape
                        ? 'bg-[#6C63FF] text-white'
                        : 'bg-slate-100 dark:bg-[#222833] text-slate-600 dark:text-[#A3AAB5]'
                    }`}
                  >
                    {shape}
                  </button>
                ))}
              </div>

              <div className="flex items-center justify-between">
                <span className="text-xs text-slate-500 dark:text-[#A3AAB5]">Mirror Camera</span>
                <button
                  type="button"
                  role="switch"
                  aria-checked={settings.webcam.mirror}
                  onClick={() => onUpdateWebcam({ mirror: !settings.webcam.mirror })}
                  className={`w-9 h-5 rounded-full transition-colors p-0.5 cursor-pointer ${
                    settings.webcam.mirror ? 'bg-[#6C63FF]' : 'bg-slate-300 dark:bg-white/15'
                  }`}
                >
                  <span
                    className={`block w-4 h-4 rounded-full bg-white transition-transform ${
                      settings.webcam.mirror ? 'translate-x-4' : 'translate-x-0'
                    }`}
                  />
                </button>
              </div>

              <label className="block space-y-1">
                <div className="flex justify-between text-xs text-slate-500 dark:text-[#A3AAB5]">
                  <span>Overlay Size</span>
                  <span className="font-mono tabular-nums">{settings.webcam.sizePercent}%</span>
                </div>
                <input
                  type="range"
                  min={12}
                  max={32}
                  value={settings.webcam.sizePercent}
                  onChange={(e) => onUpdateWebcam({ sizePercent: Number(e.target.value) })}
                  className="w-full accent-[#6C63FF]"
                />
              </label>

              <p className="text-xs text-slate-500 dark:text-[#A3AAB5]">
                Drag the webcam bubble in the preview before or during recording to reposition it live.
              </p>
            </div>
          )}
        </div>
      </aside>
    </div>
  );
}
