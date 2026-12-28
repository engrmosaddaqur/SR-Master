export type AppView =
  | 'home'
  | 'recorder'
  | 'audio'
  | 'screenshot'
  | 'library'
  | 'tools'
  | 'blueprints'
  | 'settings'
  | 'about';

export type ResolutionPreset = '480p' | '720p' | '1080p' | '1440p' | '4k';
export type FrameRatePreset = 15 | 24 | 30 | 60;
export type VideoQualityPreset = 'low' | 'medium' | 'high' | 'ultra';
export type CountdownOption = 0 | 3 | 5 | 10;
export type OrientationPreset = 'auto' | 'landscape' | 'portrait';
export type WebcamShape = 'circle' | 'rectangle';
export type CaptureMode = 'screen' | 'window' | 'tab' | 'region' | 'audio';
export type ScreenshotFormat = 'png' | 'jpg';
export type ThemeMode = 'dark' | 'light';
export type SortField = 'date' | 'name' | 'size' | 'duration';
export type SortOrder = 'desc' | 'asc';

export interface CropRegion {
  enabled: boolean;
  x: number; // 0..1 normalized left
  y: number; // 0..1 normalized top
  w: number; // 0.1..1 normalized width
  h: number; // 0.1..1 normalized height
}

export type AnnotationTool =
  | 'pointer'
  | 'zoom'
  | 'laser'
  | 'pen'
  | 'pencil'
  | 'highlighter'
  | 'line'
  | 'arrow'
  | 'box'
  | 'circle'
  | 'triangle'
  | 'text'
  | 'eraser';

export interface AnnotationPoint {
  x: number; // 0..1 normalized
  y: number;
}

export interface AnnotationStroke {
  id: string;
  tool: Exclude<AnnotationTool, 'pointer' | 'eraser' | 'laser' | 'zoom'>;
  color: string;
  size: number; // 1 = thin, 2 = medium, 3 = thick, 4 = extra thick
  filled?: boolean;
  text?: string;
  points: AnnotationPoint[];
}

export interface LaserPoint {
  x: number; // 0..1 normalized
  y: number;
  createdAt: number;
}

export interface ZoomState {
  level: number; // 1.0 to 4.0
  centerX: number; // 0..1 normalized viewport center
  centerY: number; // 0..1 normalized viewport center
}

export interface WebcamOverlayConfig {
  enabled: boolean;
  deviceId: string;
  shape: WebcamShape;
  sizePercent: number; // 12 to 32 of preview width
  xPercent: number; // 0 to 1 normalized center/left anchor
  yPercent: number; // 0 to 1
  mirror: boolean;
}

export interface HotkeyConfig {
  startStop: string;
  pauseResume: string;
  screenshot: string;
  muteMic: string;
}

export interface AppSettings {
  theme: ThemeMode;
  language: string;
  resolution: ResolutionPreset;
  frameRate: FrameRatePreset;
  videoQuality: VideoQualityPreset;
  preferredFormat: 'auto' | 'webm' | 'mp4';
  orientation: OrientationPreset;
  countdown: CountdownOption;
  showCursor: boolean;
  clickEffects: boolean;
  micEnabled: boolean;
  micDeviceId: string;
  micVolume: number; // 0 to 150
  micMuted: boolean;
  systemAudioEnabled: boolean;
  audioSampleRate: 44100 | 48000;
  audioBitrateKbps: 96 | 128 | 192 | 256;
  autoSave: boolean;
  autoDownload: boolean;
  fileNamePrefix: string;
  autoStopMinutes: number; // 0 = off
  autoCleanupDays: number; // 0 = off
  noiseSuppression: boolean;
  watermarkText: string;
  defaultScreenshotFormat: ScreenshotFormat;
  screenshotQuality: number; // 0.6 to 1.0
  webcam: WebcamOverlayConfig;
  crop: CropRegion;
  hotkeys: HotkeyConfig;
}

export interface MediaRecordMeta {
  id: string;
  kind: 'video' | 'audio' | 'screenshot';
  name: string;
  mimeType: string;
  extension: string;
  size: number;
  duration: number; // seconds (0 for screenshots)
  width: number;
  height: number;
  fps?: number;
  hasAudio?: boolean;
  createdAt: number;
  thumbnailDataUrl: string;
  sourceLabel?: string;
}

export interface MediaRecordFull extends MediaRecordMeta {
  blob: Blob;
}

export interface StorageSummary {
  usedBytes: number;
  quotaBytes: number;
  libraryBytes: number;
  videoCount: number;
  audioCount: number;
  screenshotCount: number;
}

export interface CodecCapability {
  mimeType: string;
  label: string;
  extension: string;
  kind: 'video' | 'audio';
}

export interface BlueprintFile {
  path: string;
  platform: 'android' | 'windows' | 'shared' | 'github' | 'docs';
  language: string;
  description: string;
  content: string;
}

export type RecorderStatus = 'idle' | 'countdown' | 'recording' | 'paused' | 'saving';

export interface ActiveCaptureInfo {
  width: number;
  height: number;
  fps: number;
  label: string;
  hasSystemAudio: boolean;
  hasMicAudio: boolean;
  hasWebcam: boolean;
  mimeType: string;
}

export const DEFAULT_SETTINGS: AppSettings = {
  theme: 'dark',
  language: 'English (US)',
  resolution: '1080p',
  frameRate: 30,
  videoQuality: 'high',
  preferredFormat: 'auto',
  orientation: 'auto',
  countdown: 3,
  showCursor: true,
  clickEffects: false,
  micEnabled: true,
  micDeviceId: '',
  micVolume: 100,
  micMuted: false,
  systemAudioEnabled: true,
  audioSampleRate: 48000,
  audioBitrateKbps: 96,
  autoSave: true,
  autoDownload: false,
  fileNamePrefix: 'SR_Master',
  autoStopMinutes: 0,
  autoCleanupDays: 0,
  noiseSuppression: true,
  watermarkText: '',
  defaultScreenshotFormat: 'png',
  screenshotQuality: 0.92,
  webcam: {
    enabled: false,
    deviceId: '',
    shape: 'circle',
    sizePercent: 18,
    xPercent: 0.8,
    yPercent: 0.72,
    mirror: true,
  },
  crop: {
    enabled: false,
    x: 0.1,
    y: 0.1,
    w: 0.8,
    h: 0.8,
  },
  hotkeys: {
    startStop: 'Ctrl+Shift+R',
    pauseResume: 'Ctrl+Shift+P',
    screenshot: 'Ctrl+Shift+S',
    muteMic: 'Ctrl+Shift+M',
  },
};

export const RESOLUTION_MAP: Record<ResolutionPreset, { width: number; height: number; label: string }> = {
  '480p': { width: 854, height: 480, label: '854 × 480 (SD)' },
  '720p': { width: 1280, height: 720, label: '1280 × 720 (HD)' },
  '1080p': { width: 1920, height: 1080, label: '1920 × 1080 (Full HD)' },
  '1440p': { width: 2560, height: 1440, label: '2560 × 1440 (QHD)' },
  '4k': { width: 3840, height: 2160, label: '3840 × 2160 (4K UHD)' },
};

export const VIDEO_BITRATE_MAP: Record<VideoQualityPreset, { bps: number; label: string; hint: string }> = {
  low: { bps: 1_200_000, label: 'Small', hint: '~1.2 Mbps · Tiny files' },
  medium: { bps: 2_500_000, label: 'Balanced', hint: '~2.5 Mbps · Sharp & small' },
  high: { bps: 4_000_000, label: 'High', hint: '~4 Mbps · Crisp studio' },
  ultra: { bps: 7_500_000, label: 'Ultra', hint: '~7.5 Mbps · Max detail' },
};
