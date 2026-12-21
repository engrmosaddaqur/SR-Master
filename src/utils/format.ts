import type { CodecCapability, AppSettings } from '../types';

export function formatBytes(bytes: number): string {
  if (!Number.isFinite(bytes) || bytes <= 0) return '0 B';
  const units = ['B', 'KB', 'MB', 'GB', 'TB'];
  const idx = Math.min(Math.floor(Math.log(bytes) / Math.log(1024)), units.length - 1);
  const value = bytes / Math.pow(1024, idx);
  return `${value >= 100 || idx === 0 ? value.toFixed(0) : value.toFixed(value >= 10 ? 1 : 2)} ${units[idx]}`;
}

export function formatDuration(seconds: number): string {
  if (!Number.isFinite(seconds) || seconds < 0) return '00:00';
  const total = Math.floor(seconds);
  const hrs = Math.floor(total / 3600);
  const mins = Math.floor((total % 3600) / 60);
  const secs = total % 60;
  const pad = (n: number) => String(n).padStart(2, '0');
  return hrs > 0 ? `${pad(hrs)}:${pad(mins)}:${pad(secs)}` : `${pad(mins)}:${pad(secs)}`;
}

export function formatDate(timestamp: number): string {
  try {
    return new Intl.DateTimeFormat(undefined, {
      month: 'short',
      day: 'numeric',
      year: 'numeric',
      hour: '2-digit',
      minute: '2-digit',
    }).format(new Date(timestamp));
  } catch {
    return new Date(timestamp).toLocaleString();
  }
}

export function sanitizeFileName(name: string): string {
  return name.replace(/[<>:"/\\|?*\x00-\x1F]/g, '_').trim().slice(0, 100) || 'SR_Master_Recording';
}

export function buildDefaultFileName(prefix: string, kind: 'video' | 'audio' | 'screenshot'): string {
  const now = new Date();
  const pad = (n: number) => String(n).padStart(2, '0');
  const stamp = `${now.getFullYear()}-${pad(now.getMonth() + 1)}-${pad(now.getDate())}_${pad(now.getHours())}-${pad(now.getMinutes())}-${pad(now.getSeconds())}`;
  const tag = kind === 'screenshot' ? 'Shot' : kind === 'audio' ? 'Audio' : 'Rec';
  return `${sanitizeFileName(prefix || 'SR_Master')}_${tag}_${stamp}`;
}

export function triggerDownload(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = fileName;
  a.style.display = 'none';
  document.body.appendChild(a);
  a.click();
  setTimeout(() => {
    document.body.removeChild(a);
    URL.revokeObjectURL(url);
  }, 1500);
}

const VIDEO_CANDIDATES: CodecCapability[] = [
  { mimeType: 'video/webm;codecs=av01.0.08M.08,opus', label: 'WebM (AV1 / Opus)', extension: 'webm', kind: 'video' },
  { mimeType: 'video/webm;codecs=av01.0.04M.08,opus', label: 'WebM (AV1 / Opus)', extension: 'webm', kind: 'video' },
  { mimeType: 'video/webm;codecs=av1,opus', label: 'WebM (AV1 / Opus)', extension: 'webm', kind: 'video' },
  { mimeType: 'video/mp4;codecs=av01.0.08M.08,mp4a.40.2', label: 'MP4 (AV1 / AAC)', extension: 'mp4', kind: 'video' },
  { mimeType: 'video/mp4;codecs=hvc1,mp4a.40.2', label: 'MP4 (HEVC / AAC)', extension: 'mp4', kind: 'video' },
  { mimeType: 'video/webm;codecs=vp9,opus', label: 'WebM (VP9 / Opus)', extension: 'webm', kind: 'video' },
  { mimeType: 'video/mp4;codecs=avc1.42E01E,mp4a.40.2', label: 'MP4 (H.264 / AAC)', extension: 'mp4', kind: 'video' },
  { mimeType: 'video/mp4;codecs=avc1', label: 'MP4 (H.264)', extension: 'mp4', kind: 'video' },
  { mimeType: 'video/mp4', label: 'MP4', extension: 'mp4', kind: 'video' },
  { mimeType: 'video/webm;codecs=h264,opus', label: 'WebM (H.264 / Opus)', extension: 'webm', kind: 'video' },
  { mimeType: 'video/webm;codecs=vp8,opus', label: 'WebM (VP8 / Opus)', extension: 'webm', kind: 'video' },
  { mimeType: 'video/webm', label: 'WebM', extension: 'webm', kind: 'video' },
];

const AUDIO_CANDIDATES: CodecCapability[] = [
  { mimeType: 'audio/webm;codecs=opus', label: 'WebM (Opus)', extension: 'webm', kind: 'audio' },
  { mimeType: 'audio/ogg;codecs=opus', label: 'OGG (Opus)', extension: 'ogg', kind: 'audio' },
  { mimeType: 'audio/mp4;codecs=mp4a.40.2', label: 'M4A (AAC)', extension: 'm4a', kind: 'audio' },
  { mimeType: 'audio/webm', label: 'WebM Audio', extension: 'webm', kind: 'audio' },
];

export function getSupportedCodecs(): { video: CodecCapability[]; audio: CodecCapability[] } {
  if (typeof MediaRecorder === 'undefined' || typeof MediaRecorder.isTypeSupported !== 'function') {
    return { video: [], audio: [] };
  }
  return {
    video: VIDEO_CANDIDATES.filter((c) => {
      try {
        return MediaRecorder.isTypeSupported(c.mimeType);
      } catch {
        return false;
      }
    }),
    audio: AUDIO_CANDIDATES.filter((c) => {
      try {
        return MediaRecorder.isTypeSupported(c.mimeType);
      } catch {
        return false;
      }
    }),
  };
}

export function selectVideoCodec(preferredFormat: AppSettings['preferredFormat']): CodecCapability {
  const { video } = getSupportedCodecs();
  if (video.length === 0) {
    return { mimeType: '', label: 'Browser Default', extension: 'webm', kind: 'video' };
  }
  if (preferredFormat === 'mp4') {
    const mp4 = video.find((v) => v.extension === 'mp4');
    if (mp4) return mp4;
  }
  if (preferredFormat === 'webm') {
    const webm = video.find((v) => v.extension === 'webm');
    if (webm) return webm;
  }
  // Prefer AV1 → VP9 → HEVC → H.264 for smallest file size at high visual sharpness
  return (
    video.find((v) => v.mimeType.includes('av01') || v.mimeType.includes('av1')) ||
    video.find((v) => v.mimeType === 'video/webm;codecs=vp9,opus') ||
    video.find((v) => v.mimeType.includes('hvc1')) ||
    video[0]
  );
}

/**
 * Computes a high-efficiency video bitrate tuned for crisp screen recordings
 * with the smallest practical file size based on codec, resolution, and frame rate.
 */
export function computeOptimalVideoBitrate(
  baseBps: number,
  mimeType: string,
  width: number,
  height: number,
  fps: number,
): number {
  const mime = mimeType.toLowerCase();
  const codecFactor =
    mime.includes('av01') || mime.includes('av1') ? 0.62 :
    mime.includes('vp9') || mime.includes('hvc1') || mime.includes('hev1') ? 0.78 :
    1.0;

  const pixels = Math.max(1, width * height);
  const fullHdPixels = 1920 * 1080;
  // Scale sub-linearly so 4K stays crisp yet compact, and 720p/480p drop dramatically
  const resFactor = Math.min(2.4, Math.max(0.42, Math.pow(pixels / fullHdPixels, 0.75)));
  const fpsFactor =
    fps <= 15 ? 0.65 :
    fps <= 24 ? 0.85 :
    fps <= 30 ? 1.0 :
    1.45;

  return Math.max(600_000, Math.round(baseBps * codecFactor * resFactor * fpsFactor));
}

export function selectAudioCodec(preferredFormat: AppSettings['preferredFormat']): CodecCapability {
  const { audio } = getSupportedCodecs();
  if (audio.length === 0) {
    return { mimeType: '', label: 'Browser Default', extension: 'webm', kind: 'audio' };
  }
  if (preferredFormat === 'mp4') {
    const m4a = audio.find((a) => a.extension === 'm4a');
    if (m4a) return m4a;
  }
  return audio.find((a) => a.mimeType === 'audio/webm;codecs=opus') || audio[0];
}

export function matchesHotkey(e: KeyboardEvent, combo: string): boolean {
  if (!combo) return false;
  const parts = combo.split('+').map((p) => p.trim().toLowerCase());
  const wantCtrl = parts.includes('ctrl') || parts.includes('cmd') || parts.includes('control');
  const wantShift = parts.includes('shift');
  const wantAlt = parts.includes('alt');
  const key = parts[parts.length - 1];
  const pressedCtrl = e.ctrlKey || e.metaKey;
  return (
    pressedCtrl === wantCtrl &&
    e.shiftKey === wantShift &&
    e.altKey === wantAlt &&
    e.key.toLowerCase() === key
  );
}

export function loadSettings(): AppSettings | null {
  try {
    const raw = localStorage.getItem('sr_master_settings_v1');
    if (!raw) return null;
    return JSON.parse(raw) as AppSettings;
  } catch {
    return null;
  }
}

export function persistSettings(settings: AppSettings): void {
  try {
    localStorage.setItem('sr_master_settings_v1', JSON.stringify(settings));
  } catch {
    // ignore storage quota failures for preferences
  }
}
