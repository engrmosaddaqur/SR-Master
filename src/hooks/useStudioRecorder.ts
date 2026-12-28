import { useCallback, useEffect, useRef, useState } from 'react';
import {
  RESOLUTION_MAP,
  VIDEO_BITRATE_MAP,
  type ActiveCaptureInfo,
  type AnnotationStroke,
  type AnnotationTool,
  type AppSettings,
  type CaptureMode,
  type LaserPoint,
  type MediaRecordFull,
  type RecorderStatus,
  type ZoomState,
} from '../types';
import {
  clampZoomCenter,
  clampZoomLevel,
  hitTestAnnotation,
  renderAnnotationStroke,
  renderLaserTrail,
  stageToWorldPoint,
} from '../utils/annotations';
import { StudioAudioMixer, type AudioMeterLevels } from '../utils/audioMixer';
import {
  buildDefaultFileName,
  computeOptimalVideoBitrate,
  selectAudioCodec,
  selectVideoCodec,
  triggerDownload,
} from '../utils/format';
import {
  generateAudioThumbnail,
  generateVideoThumbnail,
  captureFrameFromElement,
  copyImageBlobToClipboard,
} from '../utils/mediaTools';

interface ClickRipple {
  x: number;
  y: number;
  createdAt: number;
}

interface UseStudioRecorderParams {
  settings: AppSettings;
  onMediaSaved: (record: MediaRecordFull) => Promise<void>;
  onError: (msg: string) => void;
  onNotice: (msg: string) => void;
}

type WakeLockSentinelLike = { release: () => Promise<void> };

export function useStudioRecorder({ settings, onMediaSaved, onError, onNotice }: UseStudioRecorderParams) {
  const [status, setStatus] = useState<RecorderStatus>('idle');
  const [countdownRemaining, setCountdownRemaining] = useState(0);
  const [elapsedSeconds, setElapsedSeconds] = useState(0);
  const [recordedBytes, setRecordedBytes] = useState(0);
  const [levels, setLevels] = useState<AudioMeterLevels>({ mic: 0, system: 0, mixed: 0 });
  const [activeInfo, setActiveInfo] = useState<ActiveCaptureInfo | null>(null);
  const [audioDevices, setAudioDevices] = useState<MediaDeviceInfo[]>([]);
  const [videoDevices, setVideoDevices] = useState<MediaDeviceInfo[]>([]);
  const [webcamPreviewStream, setWebcamPreviewStream] = useState<MediaStream | null>(null);
  const [isTestingMic, setIsTestingMic] = useState(false);

  // Live online class annotation state (shared between idle preview & live recorded canvas)
  const [annotationTool, setAnnotationTool] = useState<AnnotationTool>('pointer');
  const [annotationColor, setAnnotationColor] = useState<string>('#E1364A');
  const [annotationSize, setAnnotationSize] = useState<number>(2);
  const [annotationFilled, setAnnotationFilled] = useState<boolean>(false);
  const [annotations, setAnnotations] = useState<AnnotationStroke[]>([]);
  const [canRedo, setCanRedo] = useState(false);

  // Smooth zoom & pan state (rendered straight into compositor video & idle preview)
  const [zoom, setZoomState] = useState<ZoomState>({ level: 1, centerX: 0.5, centerY: 0.5 });
  const targetZoomRef = useRef<ZoomState>({ level: 1, centerX: 0.5, centerY: 0.5 });
  const renderZoomRef = useRef<ZoomState>({ level: 1, centerX: 0.5, centerY: 0.5 });

  const previewCanvasRef = useRef<HTMLCanvasElement | null>(null);
  const hiddenScreenVideoRef = useRef<HTMLVideoElement | null>(null);
  const hiddenCamVideoRef = useRef<HTMLVideoElement | null>(null);

  const screenStreamRef = useRef<MediaStream | null>(null);
  const micStreamRef = useRef<MediaStream | null>(null);
  const testMicStreamRef = useRef<MediaStream | null>(null);
  const camStreamRef = useRef<MediaStream | null>(null);
  const canvasStreamRef = useRef<MediaStream | null>(null);
  const recorderRef = useRef<MediaRecorder | null>(null);
  const chunksRef = useRef<Blob[]>([]);
  const mixerRef = useRef<StudioAudioMixer>(new StudioAudioMixer());
  const testMixerRef = useRef<StudioAudioMixer>(new StudioAudioMixer());
  const settingsRef = useRef<AppSettings>(settings);
  const timerStartRef = useRef<number>(0);
  const accumulatedMsRef = useRef<number>(0);
  const drawRafRef = useRef<number>(0);
  const meterRafRef = useRef<number>(0);
  const testMeterRafRef = useRef<number>(0);
  const timerIntervalRef = useRef<number | null>(null);
  const countdownIntervalRef = useRef<number | null>(null);
  const currentModeRef = useRef<CaptureMode>('screen');
  const stoppingRef = useRef<boolean>(false);
  const ripplesRef = useRef<ClickRipple[]>([]);
  const annotationsRef = useRef<AnnotationStroke[]>([]);
  const redoStackRef = useRef<AnnotationStroke[][]>([]);
  const laserPointsRef = useRef<LaserPoint[]>([]);
  const laserColorRef = useRef<string>('#E1364A');
  const wakeLockRef = useRef<WakeLockSentinelLike | null>(null);
  const stopRecordingRef = useRef<() => void>(() => {});

  useEffect(() => {
    settingsRef.current = settings;
    mixerRef.current.setMicVolume(settings.micVolume);
    mixerRef.current.setMicMuted(settings.micMuted || !settings.micEnabled);
    testMixerRef.current.setMicVolume(settings.micVolume);
    testMixerRef.current.setMicMuted(settings.micMuted);
  }, [settings]);

  useEffect(() => {
    laserColorRef.current = annotationColor === '#1E1E1F' ? '#E1364A' : annotationColor;
  }, [annotationColor]);

  // Warn before accidentally closing/refreshing tab during live recording
  useEffect(() => {
    if (status !== 'recording' && status !== 'paused' && status !== 'saving') return undefined;
    const onBeforeUnload = (e: BeforeUnloadEvent) => {
      e.preventDefault();
      e.returnValue = '';
    };
    window.addEventListener('beforeunload', onBeforeUnload);
    return () => window.removeEventListener('beforeunload', onBeforeUnload);
  }, [status]);

  const requestWakeLock = useCallback(async () => {
    try {
      const nav = navigator as Navigator & {
        wakeLock?: { request: (type: 'screen') => Promise<WakeLockSentinelLike> };
      };
      if (nav.wakeLock && typeof nav.wakeLock.request === 'function') {
        wakeLockRef.current = await nav.wakeLock.request('screen');
      }
    } catch {
      // Wake lock optional
    }
  }, []);

  const releaseWakeLock = useCallback(() => {
    if (wakeLockRef.current) {
      void wakeLockRef.current.release().catch(() => {});
      wakeLockRef.current = null;
    }
  }, []);

  const syncAnnotations = useCallback((next: AnnotationStroke[]) => {
    annotationsRef.current = next;
    setAnnotations(next);
  }, []);

  const pushAnnotation = useCallback(
    (stroke: AnnotationStroke) => {
      redoStackRef.current = [];
      setCanRedo(false);
      syncAnnotations([...annotationsRef.current, stroke]);
    },
    [syncAnnotations]
  );

  const updateLastAnnotation = useCallback(
    (stroke: AnnotationStroke) => {
      const arr = annotationsRef.current;
      if (arr.length === 0) return;
      const next = [...arr];
      next[next.length - 1] = stroke;
      syncAnnotations(next);
    },
    [syncAnnotations]
  );

  const eraseAtPoint = useCallback(
    (normX: number, normY: number): boolean => {
      const current = annotationsRef.current;
      if (current.length === 0) return false;
      const hitIdx = [...current]
        .reverse()
        .findIndex((s) => hitTestAnnotation(s, normX, normY, 0.028));
      if (hitIdx === -1) return false;
      const targetIdx = current.length - 1 - hitIdx;
      redoStackRef.current = [];
      setCanRedo(false);
      const next = current.filter((_, i) => i !== targetIdx);
      syncAnnotations(next);
      return true;
    },
    [syncAnnotations]
  );

  const undoAnnotation = useCallback(() => {
    const current = annotationsRef.current;
    if (current.length === 0) return;
    redoStackRef.current = [...redoStackRef.current, current];
    setCanRedo(true);
    syncAnnotations(current.slice(0, -1));
  }, [syncAnnotations]);

  const redoAnnotation = useCallback(() => {
    const stack = redoStackRef.current;
    if (stack.length === 0) return;
    const restored = stack[stack.length - 1];
    redoStackRef.current = stack.slice(0, -1);
    setCanRedo(redoStackRef.current.length > 0);
    syncAnnotations(restored);
  }, [syncAnnotations]);

  const clearAnnotations = useCallback(() => {
    if (annotationsRef.current.length === 0) return;
    redoStackRef.current = [...redoStackRef.current, annotationsRef.current];
    setCanRedo(true);
    syncAnnotations([]);
  }, [syncAnnotations]);

  const pushLaserPoint = useCallback((normX: number, normY: number) => {
    const now = performance.now();
    laserPointsRef.current = [
      ...laserPointsRef.current.filter((p) => now - p.createdAt < 950),
      { x: normX, y: normY, createdAt: now },
    ];
  }, []);

  const applyZoom = useCallback((nextLevel: number, cx: number, cy: number) => {
    const level = clampZoomLevel(nextLevel);
    const clamped = clampZoomCenter(cx, cy, level);
    const next: ZoomState = { level, centerX: clamped.x, centerY: clamped.y };
    targetZoomRef.current = next;
    setZoomState(next);
  }, []);

  const setZoom = useCallback(
    (level: number, center?: { x: number; y: number }) => {
      const cur = targetZoomRef.current;
      applyZoom(level, center ? center.x : cur.centerX, center ? center.y : cur.centerY);
    },
    [applyZoom]
  );

  const zoomInAt = useCallback(
    (stageX = 0.5, stageY = 0.5, step = 0.5) => {
      const cur = targetZoomRef.current;
      const worldPt = stageToWorldPoint(stageX, stageY, cur.level, cur.centerX, cur.centerY);
      const nextLevel = clampZoomLevel(cur.level + step);
      // Keep the clicked/hovered world point anchored at the same stage position while zooming
      const nextCx = worldPt.x - (stageX - 0.5) / nextLevel;
      const nextCy = worldPt.y - (stageY - 0.5) / nextLevel;
      applyZoom(nextLevel, nextCx, nextCy);
    },
    [applyZoom]
  );

  const zoomOutAt = useCallback(
    (stageX = 0.5, stageY = 0.5, step = 0.5) => {
      const cur = targetZoomRef.current;
      const worldPt = stageToWorldPoint(stageX, stageY, cur.level, cur.centerX, cur.centerY);
      const nextLevel = clampZoomLevel(cur.level - step);
      const nextCx = nextLevel <= 1 ? 0.5 : worldPt.x - (stageX - 0.5) / nextLevel;
      const nextCy = nextLevel <= 1 ? 0.5 : worldPt.y - (stageY - 0.5) / nextLevel;
      applyZoom(nextLevel, nextCx, nextCy);
    },
    [applyZoom]
  );

  const panZoomBy = useCallback(
    (deltaStageX: number, deltaStageY: number) => {
      const cur = targetZoomRef.current;
      if (cur.level <= 1) return;
      applyZoom(cur.level, cur.centerX - deltaStageX / cur.level, cur.centerY - deltaStageY / cur.level);
    },
    [applyZoom]
  );

  const resetZoom = useCallback(() => {
    applyZoom(1, 0.5, 0.5);
  }, [applyZoom]);

  const refreshDevices = useCallback(async () => {
    if (!navigator.mediaDevices || typeof navigator.mediaDevices.enumerateDevices !== 'function') return;
    try {
      const devices = await navigator.mediaDevices.enumerateDevices();
      setAudioDevices(devices.filter((d) => d.kind === 'audioinput'));
      setVideoDevices(devices.filter((d) => d.kind === 'videoinput'));
    } catch {
      // Permission not yet granted
    }
  }, []);

  useEffect(() => {
    void refreshDevices();
    const md = navigator.mediaDevices;
    if (md && typeof md.addEventListener === 'function') {
      md.addEventListener('devicechange', refreshDevices);
      return () => md.removeEventListener('devicechange', refreshDevices);
    }
    return undefined;
  }, [refreshDevices]);

  const stopMicTest = useCallback(() => {
    if (testMeterRafRef.current) {
      cancelAnimationFrame(testMeterRafRef.current);
      testMeterRafRef.current = 0;
    }
    testMixerRef.current.dispose();
    if (testMicStreamRef.current) {
      testMicStreamRef.current.getTracks().forEach((t) => t.stop());
      testMicStreamRef.current = null;
    }
    setIsTestingMic(false);
    setLevels((prev) => ({ ...prev, mic: 0 }));
  }, []);

  const toggleMicTest = useCallback(async () => {
    if (isTestingMic) {
      stopMicTest();
      return;
    }
    if (status !== 'idle') return;
    if (!navigator.mediaDevices || typeof navigator.mediaDevices.getUserMedia !== 'function') {
      onError('Microphone testing is not supported in this browser.');
      return;
    }
    try {
      const s = settingsRef.current;
      const stream = await navigator.mediaDevices.getUserMedia({
        audio: {
          deviceId: s.micDeviceId ? { exact: s.micDeviceId } : undefined,
          echoCancellation: s.noiseSuppression,
          noiseSuppression: s.noiseSuppression,
          autoGainControl: s.noiseSuppression,
        },
        video: false,
      });
      testMicStreamRef.current = stream;
      testMixerRef.current.init({
        micStream: stream,
        micVolumePercent: s.micVolume,
        micMuted: s.micMuted,
        sampleRate: s.audioSampleRate,
      });
      setIsTestingMic(true);
      void refreshDevices();

      const loop = () => {
        const l = testMixerRef.current.readLevels();
        setLevels({ mic: l.mic, system: 0, mixed: l.mic });
        testMeterRafRef.current = requestAnimationFrame(loop);
      };
      testMeterRafRef.current = requestAnimationFrame(loop);
    } catch (err) {
      stopMicTest();
      onError(
        err instanceof Error && err.name === 'NotAllowedError'
          ? 'Microphone permission denied. Allow mic access to test input levels.'
          : 'Microphone unavailable or in use by another app.'
      );
    }
  }, [isTestingMic, onError, refreshDevices, status, stopMicTest]);

  // Keep webcam live preview running when user enables webcam in settings
  useEffect(() => {
    let cancelled = false;
    const stopCam = () => {
      if (camStreamRef.current) {
        camStreamRef.current.getTracks().forEach((t) => t.stop());
        camStreamRef.current = null;
      }
      setWebcamPreviewStream(null);
      if (hiddenCamVideoRef.current) {
        hiddenCamVideoRef.current.srcObject = null;
      }
    };

    if (!settings.webcam.enabled) {
      stopCam();
      return undefined;
    }

    const startCam = async () => {
      if (!navigator.mediaDevices || typeof navigator.mediaDevices.getUserMedia !== 'function') {
        onError('Camera access is not supported in this browser.');
        return;
      }
      try {
        const constraints: MediaStreamConstraints = {
          video: settings.webcam.deviceId
            ? { deviceId: { exact: settings.webcam.deviceId }, width: { ideal: 640 }, height: { ideal: 480 } }
            : { width: { ideal: 640 }, height: { ideal: 480 }, facingMode: 'user' },
          audio: false,
        };
        const stream = await navigator.mediaDevices.getUserMedia(constraints);
        if (cancelled) {
          stream.getTracks().forEach((t) => t.stop());
          return;
        }
        stopCam();
        camStreamRef.current = stream;
        setWebcamPreviewStream(stream);
        if (!hiddenCamVideoRef.current) {
          const v = document.createElement('video');
          v.muted = true;
          v.playsInline = true;
          hiddenCamVideoRef.current = v;
        }
        hiddenCamVideoRef.current.srcObject = stream;
        await hiddenCamVideoRef.current.play().catch(() => {});
        void refreshDevices();
      } catch (err) {
        if (!cancelled) {
          onError(
            err instanceof Error && err.name === 'NotAllowedError'
              ? 'Camera permission was denied. Allow camera access to enable the webcam overlay.'
              : 'Camera unavailable or already in use by another app.'
          );
        }
      }
    };

    void startCam();
    return () => {
      cancelled = true;
    };
  }, [settings.webcam.enabled, settings.webcam.deviceId, onError, refreshDevices]);

  const registerCanvasClick = useCallback((normX: number, normY: number) => {
    if (!settingsRef.current.clickEffects) return;
    ripplesRef.current.push({ x: normX, y: normY, createdAt: performance.now() });
  }, []);

  const stopMeterLoop = useCallback(() => {
    if (meterRafRef.current) {
      cancelAnimationFrame(meterRafRef.current);
      meterRafRef.current = 0;
    }
    setLevels({ mic: 0, system: 0, mixed: 0 });
  }, []);

  const startMeterLoop = useCallback(() => {
    if (meterRafRef.current) cancelAnimationFrame(meterRafRef.current);
    const tick = () => {
      setLevels(mixerRef.current.readLevels());
      meterRafRef.current = requestAnimationFrame(tick);
    };
    meterRafRef.current = requestAnimationFrame(tick);
  }, []);

  const clearTimers = useCallback(() => {
    if (timerIntervalRef.current !== null) {
      window.clearInterval(timerIntervalRef.current);
      timerIntervalRef.current = null;
    }
    if (countdownIntervalRef.current !== null) {
      window.clearInterval(countdownIntervalRef.current);
      countdownIntervalRef.current = null;
    }
  }, []);

  const cleanupStreams = useCallback(() => {
    cancelAnimationFrame(drawRafRef.current);
    drawRafRef.current = 0;
    stopMeterLoop();
    clearTimers();
    releaseWakeLock();
    mixerRef.current.dispose();

    if (screenStreamRef.current) {
      screenStreamRef.current.getTracks().forEach((t) => t.stop());
      screenStreamRef.current = null;
    }
    if (micStreamRef.current) {
      micStreamRef.current.getTracks().forEach((t) => t.stop());
      micStreamRef.current = null;
    }
    if (canvasStreamRef.current) {
      canvasStreamRef.current.getTracks().forEach((t) => t.stop());
      canvasStreamRef.current = null;
    }
    if (hiddenScreenVideoRef.current) {
      hiddenScreenVideoRef.current.srcObject = null;
    }
    ripplesRef.current = [];
    laserPointsRef.current = [];
    targetZoomRef.current = { level: 1, centerX: 0.5, centerY: 0.5 };
    renderZoomRef.current = { level: 1, centerX: 0.5, centerY: 0.5 };
    setZoomState({ level: 1, centerX: 0.5, centerY: 0.5 });
    setRecordedBytes(0);
    setActiveInfo(null);
  }, [clearTimers, releaseWakeLock, stopMeterLoop]);

  useEffect(() => {
    return () => {
      stopMicTest();
      cleanupStreams();
      if (camStreamRef.current) {
        camStreamRef.current.getTracks().forEach((t) => t.stop());
        camStreamRef.current = null;
      }
    };
  }, [cleanupStreams, stopMicTest]);

  const startCompositorLoop = useCallback((width: number, height: number, useCrop: boolean) => {
    cancelAnimationFrame(drawRafRef.current);
    const canvas = previewCanvasRef.current;
    if (!canvas) return;
    canvas.width = width;
    canvas.height = height;
    const ctx = canvas.getContext('2d');
    if (!ctx) return;

    const renderFrame = () => {
      const s = settingsRef.current;
      const now = performance.now();
      const screenVid = hiddenScreenVideoRef.current;
      ctx.fillStyle = '#1E1E1F';
      ctx.fillRect(0, 0, canvas.width, canvas.height);

      // Smooth exponential interpolation toward target zoom/pan viewport
      const targetZ = targetZoomRef.current;
      const curZ = renderZoomRef.current;
      const lerp = 0.22;
      const nextLevel =
        Math.abs(targetZ.level - curZ.level) < 0.003 ? targetZ.level : curZ.level + (targetZ.level - curZ.level) * lerp;
      const nextCx =
        Math.abs(targetZ.centerX - curZ.centerX) < 0.0005
          ? targetZ.centerX
          : curZ.centerX + (targetZ.centerX - curZ.centerX) * lerp;
      const nextCy =
        Math.abs(targetZ.centerY - curZ.centerY) < 0.0005
          ? targetZ.centerY
          : curZ.centerY + (targetZ.centerY - curZ.centerY) * lerp;
      const clampedCenter = clampZoomCenter(nextCx, nextCy, nextLevel);
      renderZoomRef.current = { level: nextLevel, centerX: clampedCenter.x, centerY: clampedCenter.y };

      // World-space transform zooms screen + annotations + laser + click ripples smoothly together
      ctx.save();
      if (nextLevel > 1.001) {
        ctx.translate(canvas.width / 2, canvas.height / 2);
        ctx.scale(nextLevel, nextLevel);
        ctx.translate(-clampedCenter.x * canvas.width, -clampedCenter.y * canvas.height);
      }

      if (screenVid && screenVid.readyState >= 2) {
        const vw = screenVid.videoWidth || canvas.width;
        const vh = screenVid.videoHeight || canvas.height;
        if (useCrop && s.crop.enabled) {
          const sx = Math.max(0, Math.round(s.crop.x * vw));
          const sy = Math.max(0, Math.round(s.crop.y * vh));
          const sw = Math.max(2, Math.min(vw - sx, Math.round(s.crop.w * vw)));
          const sh = Math.max(2, Math.min(vh - sy, Math.round(s.crop.h * vh)));
          ctx.drawImage(screenVid, sx, sy, sw, sh, 0, 0, canvas.width, canvas.height);
        } else {
          ctx.drawImage(screenVid, 0, 0, canvas.width, canvas.height);
        }
      }

      // Live online class annotations burned straight into output video
      for (const stroke of annotationsRef.current) {
        renderAnnotationStroke(ctx, stroke, canvas.width, canvas.height);
      }

      // Fading live laser pointer trail
      if (laserPointsRef.current.length > 0) {
        laserPointsRef.current = laserPointsRef.current.filter((p) => now - p.createdAt < 950);
        renderLaserTrail(ctx, laserPointsRef.current, canvas.width, canvas.height, now, laserColorRef.current);
      }

      // Click ripple feedback when enabled
      if (s.clickEffects && ripplesRef.current.length > 0) {
        ripplesRef.current = ripplesRef.current.filter((r) => now - r.createdAt < 550);
        for (const r of ripplesRef.current) {
          const progress = (now - r.createdAt) / 550;
          const radius = 10 + progress * Math.min(canvas.width, canvas.height) * 0.05;
          ctx.save();
          ctx.beginPath();
          ctx.arc(r.x * canvas.width, r.y * canvas.height, radius, 0, Math.PI * 2);
          ctx.strokeStyle = `rgba(108, 99, 255, ${(1 - progress) * 0.9})`;
          ctx.lineWidth = Math.max(2, Math.round(canvas.width / 320));
          ctx.stroke();
          ctx.restore();
        }
      }

      // Restore before webcam overlay so teacher camera stays crisp and un-zoomed
      ctx.restore();

      // Webcam overlay
      const camVid = hiddenCamVideoRef.current;
      if (s.webcam.enabled && camVid && camVid.readyState >= 2) {
        const overlayW = Math.round((canvas.width * s.webcam.sizePercent) / 100);
        const aspect = camVid.videoWidth > 0 ? camVid.videoHeight / camVid.videoWidth : 0.75;
        const overlayH = s.webcam.shape === 'circle' ? overlayW : Math.round(overlayW * aspect);
        const cx = Math.max(
          overlayW / 2 + 12,
          Math.min(canvas.width - overlayW / 2 - 12, s.webcam.xPercent * canvas.width)
        );
        const cy = Math.max(
          overlayH / 2 + 12,
          Math.min(canvas.height - overlayH / 2 - 12, s.webcam.yPercent * canvas.height)
        );
        const x = cx - overlayW / 2;
        const y = cy - overlayH / 2;

        ctx.save();
        ctx.beginPath();
        if (s.webcam.shape === 'circle') {
          ctx.arc(cx, cy, overlayW / 2, 0, Math.PI * 2);
        } else {
          ctx.roundRect(x, y, overlayW, overlayH, 16);
        }
        ctx.clip();

        if (s.webcam.mirror) {
          ctx.translate(cx * 2, 0);
          ctx.scale(-1, 1);
        }

        const vw = camVid.videoWidth || 640;
        const vh = camVid.videoHeight || 480;
        const scale = Math.max(overlayW / vw, overlayH / vh);
        const dw = vw * scale;
        const dh = vh * scale;
        ctx.drawImage(camVid, cx - dw / 2, cy - dh / 2, dw, dh);
        ctx.restore();

        ctx.save();
        ctx.beginPath();
        if (s.webcam.shape === 'circle') {
          ctx.arc(cx, cy, overlayW / 2, 0, Math.PI * 2);
        } else {
          ctx.roundRect(x, y, overlayW, overlayH, 16);
        }
        ctx.lineWidth = Math.max(2, Math.round(canvas.width / 400));
        ctx.strokeStyle = 'rgba(255,255,255,0.75)';
        ctx.stroke();
        ctx.restore();
      }

      // Optional custom corner watermark badge burned into recorded output
      const wm = s.watermarkText.trim();
      if (wm) {
        ctx.save();
        const fontSize = Math.max(13, Math.round(canvas.height * 0.024));
        ctx.font = `600 ${fontSize}px system-ui, -apple-system, sans-serif`;
        const metrics = ctx.measureText(wm);
        const padX = Math.round(fontSize * 0.7);
        const padY = Math.round(fontSize * 0.42);
        const boxW = Math.ceil(metrics.width + padX * 2);
        const boxH = Math.ceil(fontSize + padY * 2);
        const margin = Math.max(14, Math.round(canvas.height * 0.025));
        const bx = canvas.width - boxW - margin;
        const by = canvas.height - boxH - margin;
        ctx.fillStyle = 'rgba(17, 19, 24, 0.72)';
        ctx.beginPath();
        ctx.roundRect(bx, by, boxW, boxH, Math.round(fontSize * 0.45));
        ctx.fill();
        ctx.fillStyle = 'rgba(255, 255, 255, 0.92)';
        ctx.textBaseline = 'middle';
        ctx.fillText(wm, bx + padX, by + boxH / 2 + 0.5);
        ctx.restore();
      }

      drawRafRef.current = requestAnimationFrame(renderFrame);
    };

    drawRafRef.current = requestAnimationFrame(renderFrame);
  }, []);

  const finalizeRecording = useCallback(
    async (
      mode: CaptureMode,
      mimeType: string,
      width: number,
      height: number,
      fps: number,
      hasAudio: boolean,
      sourceLabel: string,
      durationSec: number
    ) => {
      setStatus('saving');
      const chunks = chunksRef.current;
      chunksRef.current = [];
      if (chunks.length === 0) {
        cleanupStreams();
        setStatus('idle');
        setElapsedSeconds(0);
        onError('Recording produced no data. Please try again.');
        return;
      }

      const isAudio = mode === 'audio';
      const fallbackMime = isAudio ? 'audio/webm' : 'video/webm';
      const finalMime = mimeType || fallbackMime;
      const blob = new Blob(chunks, { type: finalMime });
      const ext = finalMime.includes('mp4') ? (isAudio ? 'm4a' : 'mp4') : finalMime.includes('ogg') ? 'ogg' : 'webm';
      const name = buildDefaultFileName(settingsRef.current.fileNamePrefix, isAudio ? 'audio' : 'video');

      try {
        let thumbnailDataUrl = '';
        let realW = width;
        let realH = height;
        let realDuration = durationSec;

        if (isAudio) {
          thumbnailDataUrl = generateAudioThumbnail(name);
        } else {
          const thumb = await generateVideoThumbnail(blob, width || 1280, height || 720);
          thumbnailDataUrl = thumb.thumbnail;
          if (thumb.width) realW = thumb.width;
          if (thumb.height) realH = thumb.height;
          if (Number.isFinite(thumb.duration) && thumb.duration > 0.2) {
            realDuration = Math.max(durationSec, thumb.duration);
          }
        }

        const record: MediaRecordFull = {
          id: `${Date.now()}_${Math.random().toString(36).slice(2, 8)}`,
          kind: isAudio ? 'audio' : 'video',
          name,
          mimeType: finalMime,
          extension: ext,
          size: blob.size,
          duration: Math.max(0.1, realDuration),
          width: isAudio ? 0 : realW,
          height: isAudio ? 0 : realH,
          fps: isAudio ? undefined : fps,
          hasAudio,
          createdAt: Date.now(),
          thumbnailDataUrl,
          sourceLabel,
          blob,
        };

        if (settingsRef.current.autoSave) {
          await onMediaSaved(record);
        }
        if (settingsRef.current.autoDownload) {
          triggerDownload(blob, `${name}.${ext}`);
        }
        onNotice(`Saved "${name}.${ext}" to your library.`);
      } catch (err) {
        onError(err instanceof Error ? err.message : 'Failed to save recording.');
      } finally {
        cleanupStreams();
        setStatus('idle');
        setElapsedSeconds(0);
        stoppingRef.current = false;
      }
    },
    [cleanupStreams, onError, onMediaSaved, onNotice]
  );

  const stopRecording = useCallback(() => {
    if (status === 'countdown') {
      clearTimers();
      cleanupStreams();
      setCountdownRemaining(0);
      setStatus('idle');
      return;
    }
    const rec = recorderRef.current;
    if (rec && rec.state !== 'inactive' && !stoppingRef.current) {
      stoppingRef.current = true;
      clearTimers();
      if (status === 'recording') {
        accumulatedMsRef.current += Date.now() - timerStartRef.current;
      }
      try {
        rec.requestData();
      } catch {
        // ignore
      }
      rec.stop();
    } else if (status !== 'idle' && status !== 'saving') {
      cleanupStreams();
      setStatus('idle');
    }
  }, [cleanupStreams, clearTimers, status]);

  useEffect(() => {
    stopRecordingRef.current = stopRecording;
  }, [stopRecording]);

  const pauseRecording = useCallback(() => {
    const rec = recorderRef.current;
    if (!rec || rec.state !== 'recording') return;
    try {
      rec.pause();
      accumulatedMsRef.current += Date.now() - timerStartRef.current;
      clearTimers();
      setStatus('paused');
    } catch {
      onError('Pause is not supported with the current browser encoder.');
    }
  }, [clearTimers, onError]);

  const resumeRecording = useCallback(() => {
    const rec = recorderRef.current;
    if (!rec || rec.state !== 'paused') return;
    try {
      rec.resume();
      timerStartRef.current = Date.now();
      timerIntervalRef.current = window.setInterval(() => {
        const secs = (accumulatedMsRef.current + (Date.now() - timerStartRef.current)) / 1000;
        setElapsedSeconds(secs);
        const maxMin = settingsRef.current.autoStopMinutes;
        if (maxMin > 0 && secs >= maxMin * 60) {
          onNotice(`Auto-stop reached (${maxMin} min) — saving recording.`);
          stopRecordingRef.current();
        }
      }, 200);
      setStatus('recording');
    } catch {
      onError('Unable to resume recording.');
    }
  }, [onError, onNotice]);

  const startRecording = useCallback(
    async (mode: CaptureMode) => {
      if (status !== 'idle') return;
      stopMicTest();
      stoppingRef.current = false;
      currentModeRef.current = mode;
      setRecordedBytes(0);
      const s = settingsRef.current;

      if (mode === 'audio') {
        if (!navigator.mediaDevices || typeof navigator.mediaDevices.getUserMedia !== 'function') {
          onError('Microphone capture is not supported in this browser.');
          return;
        }
        try {
          const micStream = await navigator.mediaDevices.getUserMedia({
            audio: {
              deviceId: s.micDeviceId ? { exact: s.micDeviceId } : undefined,
              echoCancellation: s.noiseSuppression,
              noiseSuppression: s.noiseSuppression,
              autoGainControl: s.noiseSuppression,
              sampleRate: s.audioSampleRate,
            },
            video: false,
          });
          micStreamRef.current = micStream;
          void refreshDevices();

          const mixed = mixerRef.current.init({
            micStream,
            micVolumePercent: s.micVolume,
            micMuted: s.micMuted,
            sampleRate: s.audioSampleRate,
          });
          if (!mixed) {
            cleanupStreams();
            onError('Could not initialize audio capture stream.');
            return;
          }
          startMeterLoop();

          const codec = selectAudioCodec(s.preferredFormat);
          const begin = () => {
            const opts: MediaRecorderOptions = { audioBitsPerSecond: s.audioBitrateKbps * 1000 };
            if (codec.mimeType) opts.mimeType = codec.mimeType;
            let rec: MediaRecorder;
            try {
              rec = new MediaRecorder(mixed, opts);
            } catch {
              rec = new MediaRecorder(mixed);
            }
            recorderRef.current = rec;
            chunksRef.current = [];
            let bytes = 0;
            rec.ondataavailable = (ev) => {
              if (ev.data && ev.data.size > 0) {
                chunksRef.current.push(ev.data);
                bytes += ev.data.size;
                setRecordedBytes(bytes);
              }
            };
            rec.onstop = () => {
              const durationSec = accumulatedMsRef.current / 1000;
              void finalizeRecording(
                'audio',
                rec.mimeType || codec.mimeType || 'audio/webm',
                0,
                0,
                0,
                true,
                micStream.getAudioTracks()[0]?.label || 'Microphone',
                durationSec
              );
            };
            rec.onerror = () => {
              onError('Audio encoder error occurred.');
              stopRecording();
            };

            accumulatedMsRef.current = 0;
            timerStartRef.current = Date.now();
            setElapsedSeconds(0);
            setActiveInfo({
              width: 0,
              height: 0,
              fps: 0,
              label: micStream.getAudioTracks()[0]?.label || 'Microphone',
              hasSystemAudio: false,
              hasMicAudio: true,
              hasWebcam: false,
              mimeType: rec.mimeType || codec.mimeType || 'audio/webm',
            });
            void requestWakeLock();
            rec.start(500);
            setStatus('recording');
            timerIntervalRef.current = window.setInterval(() => {
              const secs = (accumulatedMsRef.current + (Date.now() - timerStartRef.current)) / 1000;
              setElapsedSeconds(secs);
              const maxMin = settingsRef.current.autoStopMinutes;
              if (maxMin > 0 && secs >= maxMin * 60) {
                onNotice(`Auto-stop reached (${maxMin} min) — saving recording.`);
                stopRecordingRef.current();
              }
            }, 200);
          };

          if (s.countdown > 0) {
            setStatus('countdown');
            let left = s.countdown;
            setCountdownRemaining(left);
            countdownIntervalRef.current = window.setInterval(() => {
              left -= 1;
              if (left <= 0) {
                clearTimers();
                setCountdownRemaining(0);
                begin();
              } else {
                setCountdownRemaining(left);
              }
            }, 1000);
          } else {
            begin();
          }
        } catch (err) {
          cleanupStreams();
          onError(
            err instanceof Error && err.name === 'NotAllowedError'
              ? 'Microphone permission denied. Please grant access to record audio.'
              : 'Audio device unavailable or failed to initialize.'
          );
        }
        return;
      }

      // Video / Screen / Region Recording Mode
      if (!navigator.mediaDevices || typeof navigator.mediaDevices.getDisplayMedia !== 'function') {
        onError(
          'Screen recording requires a desktop browser with getDisplayMedia support (Chrome, Edge, or Firefox). On Android, build the native SR Master APK from the Builds & CI tab.'
        );
        return;
      }

      const preset = RESOLUTION_MAP[s.resolution];
      const videoConstraint: MediaTrackConstraints & { displaySurface?: string; cursor?: string } = {
        width: { ideal: s.orientation === 'portrait' ? preset.height : preset.width },
        height: { ideal: s.orientation === 'portrait' ? preset.width : preset.height },
        frameRate: { ideal: s.frameRate, max: 60 },
        cursor: s.showCursor ? 'always' : 'never',
      };
      if (mode === 'window') videoConstraint.displaySurface = 'window';
      else if (mode === 'tab') videoConstraint.displaySurface = 'browser';
      else videoConstraint.displaySurface = 'monitor';

      let displayStream: MediaStream;
      try {
        // Request the browser picker to exclude SR Master's own tab so recording controls stay out of the video
        const displayMediaOpts = {
          video: videoConstraint,
          audio: s.systemAudioEnabled,
          selfBrowserSurface: 'exclude',
          preferCurrentTab: false,
          surfaceSwitching: 'include',
          monitorTypeSurfaces: 'include',
        } as DisplayMediaStreamOptions;
        displayStream = await navigator.mediaDevices.getDisplayMedia(displayMediaOpts);
      } catch (err) {
        if (err instanceof Error && err.name === 'NotAllowedError') {
          onError('Screen capture permission was cancelled or denied.');
        } else {
          onError('Unable to start screen capture. Make sure a display or window is available.');
        }
        return;
      }

      const capturedSurface = (displayStream.getVideoTracks()[0]?.getSettings() as MediaTrackSettings & { displaySurface?: string })?.displaySurface;
      if (capturedSurface === 'monitor') {
        onNotice('Recording entire display — switch apps, press G to hide controls, or open Mini Bar.');
      }

      screenStreamRef.current = displayStream;

      let micStream: MediaStream | null = null;
      if (s.micEnabled) {
        try {
          micStream = await navigator.mediaDevices.getUserMedia({
            audio: {
              deviceId: s.micDeviceId ? { exact: s.micDeviceId } : undefined,
              echoCancellation: s.noiseSuppression,
              noiseSuppression: s.noiseSuppression,
              autoGainControl: s.noiseSuppression,
              sampleRate: s.audioSampleRate,
            },
            video: false,
          });
          micStreamRef.current = micStream;
          void refreshDevices();
        } catch {
          onNotice('Microphone unavailable — continuing with display capture only.');
        }
      }

      const videoTrack = displayStream.getVideoTracks()[0];
      const trackSettings = videoTrack.getSettings();
      const rawW = Math.max(2, Math.round((trackSettings.width || preset.width) / 2) * 2);
      const rawH = Math.max(2, Math.round((trackSettings.height || preset.height) / 2) * 2);
      const useCrop = mode === 'region' || s.crop.enabled;
      const capW = useCrop ? Math.max(2, Math.round((rawW * s.crop.w) / 2) * 2) : rawW;
      const capH = useCrop ? Math.max(2, Math.round((rawH * s.crop.h) / 2) * 2) : rawH;
      const capFps = Math.round(trackSettings.frameRate || s.frameRate);
      const sourceLabel = videoTrack.label || 'Display Capture';

      if (!hiddenScreenVideoRef.current) {
        const v = document.createElement('video');
        v.muted = true;
        v.playsInline = true;
        hiddenScreenVideoRef.current = v;
      }
      hiddenScreenVideoRef.current.srcObject = displayStream;
      await hiddenScreenVideoRef.current.play().catch(() => {});

      startCompositorLoop(capW, capH, useCrop);

      const mixedAudioStream = mixerRef.current.init({
        micStream,
        systemStream: s.systemAudioEnabled ? displayStream : null,
        micVolumePercent: s.micVolume,
        micMuted: s.micMuted || !s.micEnabled,
        sampleRate: s.audioSampleRate,
      });
      if (mixedAudioStream) {
        startMeterLoop();
      }

      const hasSysAudio = displayStream.getAudioTracks().length > 0;
      const hasMicAudio = Boolean(micStream && micStream.getAudioTracks().length > 0);
      const codec = selectVideoCodec(s.preferredFormat);

      const beginActualRecording = () => {
        if (!screenStreamRef.current) return;
        let vidTracks: MediaStreamTrack[];
        if (previewCanvasRef.current) {
          const cs = previewCanvasRef.current.captureStream(capFps);
          canvasStreamRef.current = cs;
          vidTracks = cs.getVideoTracks();
        } else {
          vidTracks = [videoTrack];
        }
        const audioTracks = mixedAudioStream ? mixedAudioStream.getAudioTracks() : [];
        const combined = new MediaStream([...vidTracks, ...audioTracks]);

        const optimalVideoBps = computeOptimalVideoBitrate(
          VIDEO_BITRATE_MAP[settingsRef.current.videoQuality].bps,
          codec.mimeType,
          capW,
          capH,
          capFps,
        );
        const opts: MediaRecorderOptions = {
          videoBitsPerSecond: optimalVideoBps,
          audioBitsPerSecond: settingsRef.current.audioBitrateKbps * 1000,
        };
        if (codec.mimeType) opts.mimeType = codec.mimeType;

        let rec: MediaRecorder;
        try {
          rec = new MediaRecorder(combined, opts);
        } catch {
          rec = new MediaRecorder(combined);
        }

        recorderRef.current = rec;
        chunksRef.current = [];
        let bytes = 0;
        rec.ondataavailable = (ev) => {
          if (ev.data && ev.data.size > 0) {
            chunksRef.current.push(ev.data);
            bytes += ev.data.size;
            setRecordedBytes(bytes);
          }
        };
        rec.onstop = () => {
          const durationSec = accumulatedMsRef.current / 1000;
          void finalizeRecording(
            currentModeRef.current,
            rec.mimeType || codec.mimeType || 'video/webm',
            capW,
            capH,
            capFps,
            audioTracks.length > 0,
            useCrop ? `${sourceLabel} (Region)` : sourceLabel,
            durationSec
          );
        };
        rec.onerror = () => {
          onError('Video encoder error occurred. Stopping safely.');
          stopRecording();
        };

        videoTrack.addEventListener(
          'ended',
          () => {
            if (recorderRef.current && recorderRef.current.state !== 'inactive') {
              stopRecording();
            } else {
              cleanupStreams();
              setStatus('idle');
            }
          },
          { once: true }
        );

        accumulatedMsRef.current = 0;
        timerStartRef.current = Date.now();
        setElapsedSeconds(0);
        setActiveInfo({
          width: capW,
          height: capH,
          fps: capFps,
          label: useCrop ? `${sourceLabel} (Region)` : sourceLabel,
          hasSystemAudio: hasSysAudio,
          hasMicAudio,
          hasWebcam: settingsRef.current.webcam.enabled,
          mimeType: rec.mimeType || codec.mimeType || 'video/webm',
        });

        void requestWakeLock();
        rec.start(500);
        setStatus('recording');
        timerIntervalRef.current = window.setInterval(() => {
          const secs = (accumulatedMsRef.current + (Date.now() - timerStartRef.current)) / 1000;
          setElapsedSeconds(secs);
          const maxMin = settingsRef.current.autoStopMinutes;
          if (maxMin > 0 && secs >= maxMin * 60) {
            onNotice(`Auto-stop reached (${maxMin} min) — saving recording.`);
            stopRecordingRef.current();
          }
        }, 200);
      };

      if (s.countdown > 0) {
        setStatus('countdown');
        let left = s.countdown;
        setCountdownRemaining(left);
        countdownIntervalRef.current = window.setInterval(() => {
          left -= 1;
          if (left <= 0) {
            clearTimers();
            setCountdownRemaining(0);
            beginActualRecording();
          } else {
            setCountdownRemaining(left);
          }
        }, 1000);
      } else {
        beginActualRecording();
      }
    },
    [
      cleanupStreams,
      clearTimers,
      finalizeRecording,
      onError,
      onNotice,
      refreshDevices,
      requestWakeLock,
      startCompositorLoop,
      startMeterLoop,
      status,
      stopMicTest,
      stopRecording,
    ]
  );

  const captureSnapshotFromActive = useCallback(async () => {
    const target = previewCanvasRef.current || hiddenScreenVideoRef.current;
    if (!target || !screenStreamRef.current) return false;
    try {
      const s = settingsRef.current;
      const frame = captureFrameFromElement(target, s.defaultScreenshotFormat, s.screenshotQuality);
      const blob = await frame.blob;
      const name = buildDefaultFileName(s.fileNamePrefix, 'screenshot');
      await onMediaSaved({
        id: `${Date.now()}_${Math.random().toString(36).slice(2, 8)}`,
        kind: 'screenshot',
        name,
        mimeType: s.defaultScreenshotFormat === 'jpg' ? 'image/jpeg' : 'image/png',
        extension: s.defaultScreenshotFormat,
        size: blob.size,
        duration: 0,
        width: frame.width,
        height: frame.height,
        createdAt: Date.now(),
        thumbnailDataUrl: frame.thumbnailDataUrl,
        sourceLabel: activeInfo?.label || 'Live Recording Frame',
        blob,
      });
      const copied = await copyImageBlobToClipboard(blob);
      onNotice(
        copied
          ? `Copied to clipboard & saved "${name}.${s.defaultScreenshotFormat}".`
          : `Captured screenshot "${name}.${s.defaultScreenshotFormat}".`
      );
      return true;
    } catch {
      onError('Could not capture snapshot from current stream.');
      return false;
    }
  }, [activeInfo?.label, onError, onMediaSaved, onNotice]);

  return {
    status,
    countdownRemaining,
    elapsedSeconds,
    recordedBytes,
    levels,
    activeInfo,
    audioDevices,
    videoDevices,
    webcamPreviewStream,
    isTestingMic,
    toggleMicTest,
    stopMicTest,
    previewCanvasRef,
    annotationTool,
    setAnnotationTool,
    annotationColor,
    setAnnotationColor,
    annotationSize,
    setAnnotationSize,
    annotationFilled,
    setAnnotationFilled,
    annotations,
    canRedo,
    pushAnnotation,
    updateLastAnnotation,
    eraseAtPoint,
    undoAnnotation,
    redoAnnotation,
    clearAnnotations,
    pushLaserPoint,
    laserPointsRef,
    zoom,
    setZoom,
    zoomInAt,
    zoomOutAt,
    panZoomBy,
    resetZoom,
    registerCanvasClick,
    startRecording,
    pauseRecording,
    resumeRecording,
    stopRecording,
    captureSnapshotFromActive,
    refreshDevices,
  };
}
