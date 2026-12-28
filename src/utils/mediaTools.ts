import { VIDEO_BITRATE_MAP, type ResolutionPreset, type VideoQualityPreset, RESOLUTION_MAP, type ScreenshotFormat } from '../types';
import { selectVideoCodec } from './format';

/**
 * Generates a real JPEG thumbnail data URL from a video Blob by seeking to a preview frame.
 */
export async function generateVideoThumbnail(
  videoBlob: Blob,
  fallbackWidth = 480,
  fallbackHeight = 270
): Promise<{ thumbnail: string; width: number; height: number; duration: number }> {
  return new Promise((resolve) => {
    const video = document.createElement('video');
    const url = URL.createObjectURL(videoBlob);
    video.muted = true;
    video.playsInline = true;
    video.preload = 'auto';

    let settled = false;
    const finish = (thumbnail: string, width: number, height: number, duration: number) => {
      if (settled) return;
      settled = true;
      URL.revokeObjectURL(url);
      video.removeAttribute('src');
      video.load();
      resolve({ thumbnail, width, height, duration });
    };

    const timer = window.setTimeout(() => {
      finish('', fallbackWidth, fallbackHeight, Number.isFinite(video.duration) ? video.duration : 0);
    }, 4500);

    video.onerror = () => {
      clearTimeout(timer);
      finish('', fallbackWidth, fallbackHeight, 0);
    };

    video.onloadedmetadata = () => {
      const targetTime =
        Number.isFinite(video.duration) && video.duration > 0.6 ? Math.min(0.8, video.duration * 0.25) : 0;
      if (video.duration === Infinity) {
        video.currentTime = 1e6;
      } else {
        video.currentTime = targetTime;
      }
    };

    video.onseeked = () => {
      try {
        const w = video.videoWidth || fallbackWidth;
        const h = video.videoHeight || fallbackHeight;
        const scale = Math.min(1, 480 / Math.max(w, 1));
        const cw = Math.max(1, Math.round(w * scale));
        const ch = Math.max(1, Math.round(h * scale));
        const canvas = document.createElement('canvas');
        canvas.width = cw;
        canvas.height = ch;
        const ctx = canvas.getContext('2d');
        let dataUrl = '';
        if (ctx) {
          ctx.drawImage(video, 0, 0, cw, ch);
          dataUrl = canvas.toDataURL('image/jpeg', 0.8);
        }
        clearTimeout(timer);
        finish(dataUrl, w, h, Number.isFinite(video.duration) ? video.duration : 0);
      } catch {
        clearTimeout(timer);
        finish('', fallbackWidth, fallbackHeight, 0);
      }
    };

    video.src = url;
  });
}

/**
 * Generates a crisp waveform thumbnail for audio-only recordings.
 */
export function generateAudioThumbnail(label = 'Audio Recording'): string {
  const canvas = document.createElement('canvas');
  canvas.width = 480;
  canvas.height = 270;
  const ctx = canvas.getContext('2d');
  if (!ctx) return '';
  ctx.fillStyle = '#19191B';
  ctx.fillRect(0, 0, 480, 270);

  const barCount = 34;
  const barWidth = 6;
  const gap = 6;
  const totalW = barCount * (barWidth + gap) - gap;
  const startX = (480 - totalW) / 2;

  for (let i = 0; i < barCount; i++) {
    const t = i / (barCount - 1);
    const env = Math.sin(t * Math.PI);
    const wave = Math.abs(Math.sin(i * 0.72 + 0.4)) * 0.7 + 0.3;
    const h = Math.max(12, Math.round(env * wave * 120));
    const y = (270 - h) / 2 - 10;
    ctx.fillStyle = i % 3 === 0 ? '#0EA5E9' : '#2563EB';
    ctx.beginPath();
    ctx.roundRect(startX + i * (barWidth + gap), y, barWidth, h, 3);
    ctx.fill();
  }

  ctx.fillStyle = '#9A9AA3';
  ctx.font = '500 14px sans-serif';
  ctx.textAlign = 'center';
  ctx.fillText(label.slice(0, 32), 240, 232);
  return canvas.toDataURL('image/jpeg', 0.85);
}

/**
 * Captures a single full-frame screenshot from a video or canvas element.
 */
export function captureFrameFromElement(
  source: HTMLVideoElement | HTMLCanvasElement,
  format: ScreenshotFormat,
  quality = 0.92
): { blob: Promise<Blob>; thumbnailDataUrl: string; width: number; height: number } {
  const width = source instanceof HTMLVideoElement ? source.videoWidth || 1280 : source.width || 1280;
  const height = source instanceof HTMLVideoElement ? source.videoHeight || 720 : source.height || 720;
  const canvas = document.createElement('canvas');
  canvas.width = width;
  canvas.height = height;
  const ctx = canvas.getContext('2d');
  if (!ctx) throw new Error('Unable to initialize canvas for screenshot capture.');
  ctx.drawImage(source, 0, 0, width, height);

  const mime = format === 'jpg' ? 'image/jpeg' : 'image/png';
  const thumbCanvas = document.createElement('canvas');
  const scale = Math.min(1, 480 / Math.max(width, 1));
  thumbCanvas.width = Math.max(1, Math.round(width * scale));
  thumbCanvas.height = Math.max(1, Math.round(height * scale));
  const tctx = thumbCanvas.getContext('2d');
  tctx?.drawImage(canvas, 0, 0, thumbCanvas.width, thumbCanvas.height);
  const thumbnailDataUrl = thumbCanvas.toDataURL('image/jpeg', 0.82);

  const blob = new Promise<Blob>((resolve, reject) => {
    canvas.toBlob(
      (b) => {
        if (b) resolve(b);
        else reject(new Error('Failed to encode screenshot image.'));
      },
      mime,
      format === 'jpg' ? quality : undefined
    );
  });

  return { blob, thumbnailDataUrl, width, height };
}

/**
 * Real one-shot screen capture screenshot using getDisplayMedia.
 */
export async function captureOneShotScreenshot(
  format: ScreenshotFormat,
  quality = 0.92
): Promise<{ blob: Blob; thumbnailDataUrl: string; width: number; height: number; sourceLabel: string }> {
  if (!navigator.mediaDevices || typeof navigator.mediaDevices.getDisplayMedia !== 'function') {
    throw new Error('Screen capture is not supported in this browser. Try Chrome, Edge, or Firefox on desktop.');
  }

  const stream = await navigator.mediaDevices.getDisplayMedia({
    video: { frameRate: { ideal: 10 } },
    audio: false,
  });

  const track = stream.getVideoTracks()[0];
  const sourceLabel = track?.label || 'Display Capture';

  const video = document.createElement('video');
  video.muted = true;
  video.playsInline = true;
  video.srcObject = stream;

  try {
    await new Promise<void>((resolve) => {
      if (video.readyState >= 2) {
        resolve();
        return;
      }
      const timer = window.setTimeout(() => resolve(), 1500);
      video.onloadeddata = () => {
        clearTimeout(timer);
        resolve();
      };
    });
    await video.play().catch(() => {});
    await new Promise((r) => setTimeout(r, 120));
    const frame = captureFrameFromElement(video, format, quality);
    const blob = await frame.blob;
    return {
      blob,
      thumbnailDataUrl: frame.thumbnailDataUrl,
      width: frame.width,
      height: frame.height,
      sourceLabel,
    };
  } finally {
    stream.getTracks().forEach((t) => t.stop());
    video.srcObject = null;
  }
}

/**
 * Copies an image blob to the system clipboard as image/png so it can be pasted
 * directly into Paint, Photoshop, chat apps, or browsers.
 */
export async function copyImageBlobToClipboard(blob: Blob): Promise<boolean> {
  if (!navigator.clipboard || typeof navigator.clipboard.write !== 'function' || typeof ClipboardItem === 'undefined') {
    return false;
  }
  try {
    let pngBlob = blob;
    if (blob.type !== 'image/png') {
      const bitmap = await createImageBitmap(blob);
      try {
        const canvas = document.createElement('canvas');
        canvas.width = bitmap.width;
        canvas.height = bitmap.height;
        const ctx = canvas.getContext('2d');
        if (!ctx) return false;
        ctx.drawImage(bitmap, 0, 0);
        pngBlob = await new Promise<Blob>((resolve, reject) => {
          canvas.toBlob((b) => (b ? resolve(b) : reject(new Error('PNG encode failed'))), 'image/png');
        });
      } finally {
        bitmap.close();
      }
    }
    await navigator.clipboard.write([new ClipboardItem({ 'image/png': pngBlob })]);
    return true;
  } catch {
    return false;
  }
}

/**
 * Real video trimming and/or compression using HTMLVideoElement + Canvas + MediaRecorder.
 */
export async function processVideoExport(options: {
  sourceBlob: Blob;
  startSec: number;
  endSec: number;
  targetResolution: ResolutionPreset | 'original';
  targetQuality: VideoQualityPreset;
  targetFps?: number;
  playbackRate?: number;
  preferredFormat: 'auto' | 'webm' | 'mp4';
  onProgress?: (pct: number) => void;
  signal?: AbortSignal;
}): Promise<{ blob: Blob; mimeType: string; extension: string; width: number; height: number; duration: number }> {
  const { sourceBlob, startSec, endSec, targetResolution, targetQuality, preferredFormat, onProgress, signal } = options;
  const fps = options.targetFps || 30;
  const playbackRate = Math.max(0.5, Math.min(2.0, options.playbackRate || 1));
  const codec = selectVideoCodec(preferredFormat);

  const video = document.createElement('video');
  const url = URL.createObjectURL(sourceBlob);
  video.playsInline = true;
  video.muted = false;
  video.volume = 0;
  video.playbackRate = playbackRate;
  video.preload = 'auto';
  video.src = url;

  const cleanup = () => {
    video.pause();
    video.removeAttribute('src');
    video.load();
    URL.revokeObjectURL(url);
  };

  try {
    await new Promise<void>((resolve, reject) => {
      video.onloadedmetadata = () => resolve();
      video.onerror = () => reject(new Error('Could not decode the selected video file.'));
    });
  } catch (err) {
    cleanup();
    throw err;
  }

  const srcW = video.videoWidth || 1280;
  const srcH = video.videoHeight || 720;
  let outW = srcW;
  let outH = srcH;

  if (targetResolution !== 'original') {
    const preset = RESOLUTION_MAP[targetResolution];
    const scale = Math.min(preset.width / srcW, preset.height / srcH, 1);
    outW = Math.max(2, Math.round((srcW * scale) / 2) * 2);
    outH = Math.max(2, Math.round((srcH * scale) / 2) * 2);
  }

  const canvas = document.createElement('canvas');
  canvas.width = outW;
  canvas.height = outH;
  const ctx = canvas.getContext('2d');
  if (!ctx) {
    cleanup();
    throw new Error('Failed to initialize video export canvas.');
  }

  const safeStart = Math.max(0, startSec);
  const safeEnd = Math.min(
    Number.isFinite(video.duration) && video.duration > 0 ? video.duration : endSec,
    Math.max(safeStart + 0.25, endSec)
  );
  const clipDuration = safeEnd - safeStart;
  const outputDuration = clipDuration / playbackRate;

  video.currentTime = safeStart;
  await new Promise<void>((resolve) => {
    const timer = window.setTimeout(() => resolve(), 2500);
    video.onseeked = () => {
      clearTimeout(timer);
      resolve();
    };
  });

  ctx.drawImage(video, 0, 0, outW, outH);
  const canvasStream = canvas.captureStream(fps);
  const outputTracks: MediaStreamTrack[] = [...canvasStream.getVideoTracks()];

  let audioCtx: AudioContext | null = null;
  try {
    const vidWithCapture = video as HTMLVideoElement & {
      captureStream?: () => MediaStream;
      mozCaptureStream?: () => MediaStream;
    };
    const captured = vidWithCapture.captureStream?.() || vidWithCapture.mozCaptureStream?.();
    if (captured && captured.getAudioTracks().length > 0) {
      captured.getAudioTracks().forEach((t) => outputTracks.push(t));
    } else {
      const AudioCtx =
        window.AudioContext || (window as unknown as { webkitAudioContext: typeof AudioContext }).webkitAudioContext;
      audioCtx = new AudioCtx();
      const src = audioCtx.createMediaElementSource(video);
      const dest = audioCtx.createMediaStreamDestination();
      src.connect(dest);
      dest.stream.getAudioTracks().forEach((t) => outputTracks.push(t));
      video.volume = 1;
    }
  } catch {
    // Proceed video-only if audio track capture is blocked
  }

  const outStream = new MediaStream(outputTracks);
  const recorderOptions: MediaRecorderOptions = {
    videoBitsPerSecond: VIDEO_BITRATE_MAP[targetQuality].bps,
    audioBitsPerSecond: 128_000,
  };
  if (codec.mimeType) recorderOptions.mimeType = codec.mimeType;

  let recorder: MediaRecorder;
  try {
    recorder = new MediaRecorder(outStream, recorderOptions);
  } catch {
    recorder = new MediaRecorder(outStream);
  }

  const chunks: Blob[] = [];
  recorder.ondataavailable = (ev) => {
    if (ev.data && ev.data.size > 0) chunks.push(ev.data);
  };

  return new Promise((resolve, reject) => {
    let rafId = 0;
    let stopped = false;
    let aborted = false;

    const releaseResources = () => {
      canvasStream.getTracks().forEach((t) => t.stop());
      cleanup();
      if (audioCtx) {
        void audioCtx.close().catch(() => {});
        audioCtx = null;
      }
    };

    const finishStop = () => {
      if (stopped) return;
      stopped = true;
      cancelAnimationFrame(rafId);
      if (recorder.state !== 'inactive') {
        recorder.stop();
      }
      video.pause();
    };

    const onAbort = () => {
      if (aborted) return;
      aborted = true;
      recorder.onstop = null;
      recorder.onerror = null;
      finishStop();
      releaseResources();
      reject(new Error('Export cancelled.'));
    };

    signal?.addEventListener('abort', onAbort, { once: true });

    recorder.onstop = () => {
      if (aborted) return;
      signal?.removeEventListener('abort', onAbort);
      releaseResources();
      const finalMime = recorder.mimeType || codec.mimeType || 'video/webm';
      const blob = new Blob(chunks, { type: finalMime });
      const ext = finalMime.includes('mp4') ? 'mp4' : 'webm';
      onProgress?.(100);
      resolve({ blob, mimeType: finalMime, extension: ext, width: outW, height: outH, duration: outputDuration });
    };

    recorder.onerror = () => {
      if (aborted) return;
      aborted = true;
      signal?.removeEventListener('abort', onAbort);
      finishStop();
      releaseResources();
      reject(new Error('Encoder error during video export.'));
    };

    const drawLoop = () => {
      if (stopped) return;
      ctx.drawImage(video, 0, 0, outW, outH);
      const elapsed = Math.max(0, video.currentTime - safeStart);
      const pct = Math.min(99, Math.round((elapsed / Math.max(clipDuration, 0.1)) * 100));
      onProgress?.(pct);
      if (video.currentTime >= safeEnd || video.ended) {
        finishStop();
        return;
      }
      rafId = requestAnimationFrame(drawLoop);
    };

    recorder.start(250);
    video
      .play()
      .then(() => {
        rafId = requestAnimationFrame(drawLoop);
      })
      .catch((err) => {
        finishStop();
        cleanup();
        if (audioCtx) void audioCtx.close().catch(() => {});
        reject(err instanceof Error ? err : new Error('Unable to start playback for export.'));
      });
  });
}

export interface MergeVideosOptions {
  clips: Blob[];
  targetQuality: VideoQualityPreset;
  preferredFormat: 'auto' | 'webm' | 'mp4';
  onProgress?: (percent: number, clipIndex: number, totalClips: number) => void;
  signal?: AbortSignal;
}

/**
 * Merges 2+ video Blobs sequentially into a single WebM/MP4 Blob via offscreen canvas + Web Audio.
 */
export async function mergeVideoBlobs({
  clips,
  targetQuality,
  preferredFormat,
  onProgress,
  signal,
}: MergeVideosOptions): Promise<{
  blob: Blob;
  mimeType: string;
  extension: string;
  width: number;
  height: number;
  duration: number;
}> {
  if (clips.length < 2) {
    throw new Error('Select at least 2 videos to merge.');
  }

  const probe = async (blob: Blob): Promise<{ w: number; h: number; d: number }> =>
    new Promise((resolve) => {
      const v = document.createElement('video');
      const u = URL.createObjectURL(blob);
      v.muted = true;
      v.preload = 'metadata';
      const done = (w: number, h: number, d: number) => {
        URL.revokeObjectURL(u);
        v.removeAttribute('src');
        v.load();
        resolve({ w, h, d });
      };
      v.onloadedmetadata = () =>
        done(v.videoWidth || 1280, v.videoHeight || 720, Number.isFinite(v.duration) && v.duration > 0 ? v.duration : 1);
      v.onerror = () => done(1280, 720, 1);
      v.src = u;
    });

  const firstMeta = await probe(clips[0]);
  const outW = Math.max(2, Math.round(firstMeta.w / 2) * 2);
  const outH = Math.max(2, Math.round(firstMeta.h / 2) * 2);

  const canvas = document.createElement('canvas');
  canvas.width = outW;
  canvas.height = outH;
  const ctx = canvas.getContext('2d');
  if (!ctx) throw new Error('Canvas 2D context unavailable.');
  ctx.fillStyle = '#000000';
  ctx.fillRect(0, 0, outW, outH);

  const canvasStream = canvas.captureStream(30);
  const AudioCtxCtor = window.AudioContext || (window as unknown as { webkitAudioContext: typeof AudioContext }).webkitAudioContext;
  let audioCtx: AudioContext | null = null;
  let dest: MediaStreamAudioDestinationNode | null = null;
  if (AudioCtxCtor) {
    try {
      audioCtx = new AudioCtxCtor();
      dest = audioCtx.createMediaStreamDestination();
    } catch {
      audioCtx = null;
      dest = null;
    }
  }

  const tracks = [...canvasStream.getVideoTracks()];
  if (dest) tracks.push(...dest.stream.getAudioTracks());
  const outStream = new MediaStream(tracks);
  const codec = selectVideoCodec(preferredFormat);
  const opts: MediaRecorderOptions = {
    videoBitsPerSecond: VIDEO_BITRATE_MAP[targetQuality].bps,
    audioBitsPerSecond: 128_000,
  };
  if (codec.mimeType) opts.mimeType = codec.mimeType;

  let recorder: MediaRecorder;
  try {
    recorder = new MediaRecorder(outStream, opts);
  } catch {
    recorder = new MediaRecorder(outStream);
  }

  const chunks: Blob[] = [];
  recorder.ondataavailable = (ev) => {
    if (ev.data && ev.data.size > 0) chunks.push(ev.data);
  };

  let aborted = false;
  const onAbort = () => {
    aborted = true;
    try {
      if (recorder.state !== 'inactive') recorder.stop();
    } catch {
      // ignore
    }
  };
  signal?.addEventListener('abort', onAbort, { once: true });

  const stopPromise = new Promise<Blob>((resolve, reject) => {
    recorder.onstop = () => {
      if (aborted) reject(new Error('Merge cancelled.'));
      else resolve(new Blob(chunks, { type: recorder.mimeType || codec.mimeType || 'video/webm' }));
    };
    recorder.onerror = () => reject(new Error('Encoder error during video merge.'));
  });

  recorder.start(250);
  let totalDuration = 0;

  try {
    for (let i = 0; i < clips.length; i += 1) {
      if (aborted) throw new Error('Merge cancelled.');
      onProgress?.(Math.round((i / clips.length) * 100), i + 1, clips.length);

      await new Promise<void>((resolve, reject) => {
        const video = document.createElement('video');
        const url = URL.createObjectURL(clips[i]);
        video.playsInline = true;
        video.preload = 'auto';
        video.muted = false;
        video.volume = 1;
        let rafId = 0;
        let sourceNode: MediaElementAudioSourceNode | null = null;

        const clean = () => {
          cancelAnimationFrame(rafId);
          try {
            sourceNode?.disconnect();
          } catch {
            // ignore
          }
          video.pause();
          video.removeAttribute('src');
          video.load();
          URL.revokeObjectURL(url);
        };

        const checkAbort = () => {
          if (aborted) {
            clean();
            reject(new Error('Merge cancelled.'));
            return true;
          }
          return false;
        };

        video.onended = () => {
          totalDuration += Number.isFinite(video.duration) && video.duration > 0 ? video.duration : 0;
          clean();
          resolve();
        };
        video.onerror = () => {
          clean();
          reject(new Error(`Could not decode clip #${i + 1}.`));
        };

        const render = () => {
          if (checkAbort()) return;
          ctx.fillStyle = '#000000';
          ctx.fillRect(0, 0, outW, outH);
          const vw = video.videoWidth || outW;
          const vh = video.videoHeight || outH;
          const scale = Math.min(outW / vw, outH / vh);
          const dw = vw * scale;
          const dh = vh * scale;
          ctx.drawImage(video, (outW - dw) / 2, (outH - dh) / 2, dw, dh);
          if (Number.isFinite(video.duration) && video.duration > 0) {
            const clipPct = Math.min(1, video.currentTime / video.duration);
            const overall = Math.round(((i + clipPct) / clips.length) * 98);
            onProgress?.(overall, i + 1, clips.length);
          }
          if (!video.ended && !video.paused) {
            rafId = requestAnimationFrame(render);
          }
        };

        video.src = url;
        video.oncanplay = () => {
          video.oncanplay = null;
          if (checkAbort()) return;
          if (audioCtx && dest) {
            try {
              if (audioCtx.state === 'suspended') void audioCtx.resume();
              sourceNode = audioCtx.createMediaElementSource(video);
              sourceNode.connect(dest);
            } catch {
              video.muted = true;
            }
          } else {
            video.muted = true;
          }
          video
            .play()
            .then(() => {
              rafId = requestAnimationFrame(render);
            })
            .catch(() => {
              video.muted = true;
              video
                .play()
                .then(() => {
                  rafId = requestAnimationFrame(render);
                })
                .catch((err) => {
                  clean();
                  reject(err instanceof Error ? err : new Error(`Could not play clip #${i + 1}.`));
                });
            });
        };
      });
    }

    if (recorder.state !== 'inactive') {
      recorder.stop();
    }
    const blob = await stopPromise;
    const finalMime = recorder.mimeType || codec.mimeType || 'video/webm';
    const ext = finalMime.includes('mp4') ? 'mp4' : 'webm';
    onProgress?.(100, clips.length, clips.length);
    return {
      blob,
      mimeType: finalMime,
      extension: ext,
      width: outW,
      height: outH,
      duration: Math.max(0.5, totalDuration),
    };
  } finally {
    signal?.removeEventListener('abort', onAbort);
    canvasStream.getTracks().forEach((t) => t.stop());
    if (audioCtx) void audioCtx.close().catch(() => {});
  }
}
