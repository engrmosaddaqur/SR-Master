import { useCallback, useEffect, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import {
  Activity,
  AppWindow,
  Camera,
  Circle,
  Crop,
  Eraser,
  Eye,
  EyeOff,
  Globe,
  Highlighter,
  Mic,
  MicOff,
  Minus,
  Monitor,
  MousePointer,
  MoveUpRight,
  Pause,
  PenLine,
  Pencil,
  PictureInPicture2,
  Play,
  Redo2,
  RotateCcw,
  Sparkles,
  Square,
  Square as BoxIcon,
  Trash2,
  Triangle,
  Type,
  Undo2,
  Video,
  Volume2,
  VolumeX,
  ZoomIn,
  ZoomOut,
} from 'lucide-react';
import {
  RESOLUTION_MAP,
  VIDEO_BITRATE_MAP,
  type ActiveCaptureInfo,
  type AnnotationStroke,
  type AnnotationTool,
  type AppSettings,
  type CaptureMode,
  type CountdownOption,
  type FrameRatePreset,
  type LaserPoint,
  type RecorderStatus,
  type ResolutionPreset,
  type VideoQualityPreset,
  type ZoomState,
} from '../types';
import { useFloatingPip } from '../hooks/useFloatingPip';
import {
  clampZoomCenter,
  renderAnnotationStroke,
  renderLaserTrail,
  stageToWorldPoint,
  worldToStagePoint,
} from '../utils/annotations';
import type { AudioMeterLevels } from '../utils/audioMixer';
import { formatBytes, formatDuration, selectVideoCodec } from '../utils/format';
import { AudioMeter } from './AudioMeter';

interface RecorderViewProps {
  settings: AppSettings;
  onUpdateSettings: (patch: Partial<AppSettings>) => void;
  onUpdateWebcam: (patch: Partial<AppSettings['webcam']>) => void;
  onUpdateCrop: (patch: Partial<AppSettings['crop']>) => void;
  status: RecorderStatus;
  countdownRemaining: number;
  elapsedSeconds: number;
  recordedBytes: number;
  levels: AudioMeterLevels;
  activeInfo: ActiveCaptureInfo | null;
  audioDevices: MediaDeviceInfo[];
  videoDevices: MediaDeviceInfo[];
  webcamPreviewStream: MediaStream | null;
  isTestingMic: boolean;
  onToggleMicTest: () => void;
  previewCanvasRef: React.RefObject<HTMLCanvasElement | null>;
  annotationTool: AnnotationTool;
  onChangeAnnotationTool: (tool: AnnotationTool) => void;
  annotationColor: string;
  onChangeAnnotationColor: (color: string) => void;
  annotationSize: number;
  onChangeAnnotationSize: (size: number) => void;
  annotationFilled: boolean;
  onChangeAnnotationFilled: (filled: boolean) => void;
  annotations: AnnotationStroke[];
  canRedo: boolean;
  onPushAnnotation: (stroke: AnnotationStroke) => void;
  onUpdateLastAnnotation: (stroke: AnnotationStroke) => void;
  onEraseAtPoint: (normX: number, normY: number) => boolean;
  onUndoAnnotation: () => void;
  onRedoAnnotation: () => void;
  onClearAnnotations: () => void;
  onPushLaserPoint: (normX: number, normY: number) => void;
  laserPointsRef: React.RefObject<LaserPoint[]>;
  zoom: ZoomState;
  onSetZoom: (level: number, center?: { x: number; y: number }) => void;
  onZoomInAt: (stageX?: number, stageY?: number, step?: number) => void;
  onZoomOutAt: (stageX?: number, stageY?: number, step?: number) => void;
  onPanZoomBy: (deltaStageX: number, deltaStageY: number) => void;
  onResetZoom: () => void;
  stealthMode: boolean;
  onToggleStealthMode: () => void;
  onNotice: (msg: string) => void;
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

const ANNOTATION_COLORS = [
  { hex: '#E1364A', label: 'Red' },
  { hex: '#0EA5E9', label: 'Teal' },
  { hex: '#2563EB', label: 'Indigo' },
  { hex: '#FACC15', label: 'Yellow' },
  { hex: '#38BDF8', label: 'Sky Blue' },
  { hex: '#F97316', label: 'Orange' },
  { hex: '#FFFFFF', label: 'White' },
  { hex: '#1E1E1F', label: 'Black' },
];

const STROKE_SIZES = [
  { value: 1, label: 'S' },
  { value: 2, label: 'M' },
  { value: 3, label: 'L' },
  { value: 4, label: 'XL' },
];

const TOOL_HOTKEYS: Record<string, AnnotationTool> = {
  v: 'pointer',
  z: 'zoom',
  k: 'laser',
  p: 'pen',
  n: 'pencil',
  h: 'highlighter',
  l: 'line',
  a: 'arrow',
  r: 'box',
  c: 'circle',
  t: 'triangle',
  x: 'text',
  e: 'eraser',
};

const ZOOM_PRESETS = [1, 1.5, 2, 3];

export function RecorderView({
  settings,
  onUpdateSettings,
  onUpdateWebcam,
  onUpdateCrop,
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
  onToggleMicTest,
  previewCanvasRef,
  annotationTool,
  onChangeAnnotationTool,
  annotationColor,
  onChangeAnnotationColor,
  annotationSize,
  onChangeAnnotationSize,
  annotationFilled,
  onChangeAnnotationFilled,
  annotations,
  canRedo,
  onPushAnnotation,
  onUpdateLastAnnotation,
  onEraseAtPoint,
  onUndoAnnotation,
  onRedoAnnotation,
  onClearAnnotations,
  onPushLaserPoint,
  laserPointsRef,
  zoom,
  onSetZoom,
  onZoomInAt,
  onZoomOutAt,
  onPanZoomBy,
  onResetZoom,
  stealthMode,
  onToggleStealthMode,
  onNotice,
  onCanvasClick,
  onStartRecording,
  onPauseRecording,
  onResumeRecording,
  onStopRecording,
  onSnapshotActive,
}: RecorderViewProps) {
  const [captureMode, setCaptureMode] = useState<CaptureMode>(settings.crop.enabled ? 'region' : 'screen');
  const [isDraggingCam, setIsDraggingCam] = useState(false);
  const [showIdleAnnotate, setShowIdleAnnotate] = useState(false);
  const [textDraft, setTextDraft] = useState<{ x: number; y: number; value: string } | null>(null);
  const stageRef = useRef<HTMLDivElement | null>(null);
  const idleOverlayCanvasRef = useRef<HTMLCanvasElement | null>(null);
  const webcamVideoRef = useRef<HTMLVideoElement | null>(null);
  const drawingStrokeRef = useRef<AnnotationStroke | null>(null);
  const isErasingRef = useRef(false);
  const idleLaserRafRef = useRef<number>(0);
  const textDraftRef = useRef<{ x: number; y: number; value: string } | null>(null);
  const textCommittedRef = useRef(false);
  const lastPointerStageRef = useRef<{ x: number; y: number }>({ x: 0.5, y: 0.5 });
  const spaceDownRef = useRef(false);
  const panStateRef = useRef<{ active: boolean; lastX: number; lastY: number; startX: number; startY: number; moved: boolean; zoomClick: boolean }>({
    active: false,
    lastX: 0,
    lastY: 0,
    startX: 0,
    startY: 0,
    moved: false,
    zoomClick: false,
  });

  const pip = useFloatingPip();

  const isActive = status === 'recording' || status === 'paused' || status === 'countdown' || status === 'saving';
  const isLiveSession = status === 'recording' || status === 'paused';
  const showAnnotationDock = (isLiveSession || showIdleAnnotate) && !stealthMode;
  const isDrawingEnabled =
    status !== 'countdown' && status !== 'saving' && annotationTool !== 'pointer';
  const codec = selectVideoCodec(settings.preferredFormat);
  const effectiveLaserColor = annotationColor === '#1E1E1F' ? '#E1364A' : annotationColor;
  const supportsFill = annotationTool === 'box' || annotationTool === 'circle' || annotationTool === 'triangle';
  const isZoomed = zoom.level > 1.01;
  const clampedZoomCenter = clampZoomCenter(zoom.centerX, zoom.centerY, zoom.level);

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

  // Paint idle overlay canvas so teachers can prepare/rehearse markings before recording
  const paintIdleOverlay = useCallback(() => {
    const canvas = idleOverlayCanvasRef.current;
    const stage = stageRef.current;
    if (!canvas || !stage) return;
    const rect = stage.getBoundingClientRect();
    const dpr = Math.min(window.devicePixelRatio || 1, 2);
    const targetW = Math.max(1, Math.round(rect.width * dpr));
    const targetH = Math.max(1, Math.round(rect.height * dpr));
    if (canvas.width !== targetW || canvas.height !== targetH) {
      canvas.width = targetW;
      canvas.height = targetH;
    }
    const ctx = canvas.getContext('2d');
    if (!ctx) return;
    ctx.clearRect(0, 0, targetW, targetH);
    ctx.save();
    if (zoom.level > 1.001) {
      const c = clampZoomCenter(zoom.centerX, zoom.centerY, zoom.level);
      ctx.translate(targetW / 2, targetH / 2);
      ctx.scale(zoom.level, zoom.level);
      ctx.translate(-c.x * targetW, -c.y * targetH);
    }
    for (const s of annotations) {
      renderAnnotationStroke(ctx, s, targetW, targetH);
    }
    const now = performance.now();
    const liveLaser = laserPointsRef.current.filter((p) => now - p.createdAt < 950);
    laserPointsRef.current = liveLaser;
    if (liveLaser.length > 0) {
      renderLaserTrail(ctx, liveLaser, targetW, targetH, now, effectiveLaserColor);
    }
    ctx.restore();
  }, [annotations, effectiveLaserColor, laserPointsRef, zoom.centerX, zoom.centerY, zoom.level]);

  useEffect(() => {
    if (isActive) return;
    paintIdleOverlay();
    const stage = stageRef.current;
    if (!stage || typeof ResizeObserver === 'undefined') return;
    const ro = new ResizeObserver(() => paintIdleOverlay());
    ro.observe(stage);
    return () => ro.disconnect();
  }, [isActive, paintIdleOverlay]);

  useEffect(() => {
    return () => {
      if (idleLaserRafRef.current) cancelAnimationFrame(idleLaserRafRef.current);
    };
  }, []);

  const ensureIdleLaserLoop = useCallback(() => {
    if (isActive || idleLaserRafRef.current) return;
    const tick = () => {
      paintIdleOverlay();
      if (laserPointsRef.current.length > 0) {
        idleLaserRafRef.current = requestAnimationFrame(tick);
      } else {
        idleLaserRafRef.current = 0;
      }
    };
    idleLaserRafRef.current = requestAnimationFrame(tick);
  }, [isActive, laserPointsRef, paintIdleOverlay]);

  // Classroom annotation, zoom & stealth keyboard shortcuts (active while in RecorderView)
  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      const target = e.target as HTMLElement | null;
      if (
        target &&
        (target.tagName === 'INPUT' || target.tagName === 'TEXTAREA' || target.tagName === 'SELECT')
      ) {
        return;
      }
      if (status === 'countdown' || status === 'saving') return;

      if (e.code === 'Space' && !e.repeat && !e.ctrlKey && !e.metaKey && !e.altKey) {
        spaceDownRef.current = true;
      }

      const key = e.key.toLowerCase();
      if ((e.ctrlKey || e.metaKey) && !e.altKey) {
        if (key === 'z') {
          e.preventDefault();
          if (e.shiftKey) onRedoAnnotation();
          else onUndoAnnotation();
        } else if (key === 'y') {
          e.preventDefault();
          onRedoAnnotation();
        } else if (key === '=' || key === '+') {
          e.preventDefault();
          onZoomInAt(lastPointerStageRef.current.x, lastPointerStageRef.current.y, 0.5);
        } else if (key === '-') {
          e.preventDefault();
          onZoomOutAt(lastPointerStageRef.current.x, lastPointerStageRef.current.y, 0.5);
        } else if (key === '0') {
          e.preventDefault();
          onResetZoom();
        }
        return;
      }

      if (e.altKey || e.ctrlKey || e.metaKey) return;

      if (key === 'g') {
        e.preventDefault();
        onToggleStealthMode();
        return;
      }
      if (key === '=' || key === '+') {
        e.preventDefault();
        onZoomInAt(lastPointerStageRef.current.x, lastPointerStageRef.current.y, 0.5);
        return;
      }
      if (key === '-') {
        e.preventDefault();
        onZoomOutAt(lastPointerStageRef.current.x, lastPointerStageRef.current.y, 0.5);
        return;
      }
      if (key === '0') {
        e.preventDefault();
        onResetZoom();
        return;
      }

      const mapped = TOOL_HOTKEYS[key];
      if (mapped) {
        e.preventDefault();
        setTextDraft(null);
        textDraftRef.current = null;
        onChangeAnnotationTool(mapped);
        if (mapped !== 'pointer' && !isLiveSession) {
          setShowIdleAnnotate(true);
        }
      }
    };
    const onKeyUp = (e: KeyboardEvent) => {
      if (e.code === 'Space') spaceDownRef.current = false;
    };
    window.addEventListener('keydown', onKeyDown);
    window.addEventListener('keyup', onKeyUp);
    return () => {
      window.removeEventListener('keydown', onKeyDown);
      window.removeEventListener('keyup', onKeyUp);
    };
  }, [
    isLiveSession,
    onChangeAnnotationTool,
    onRedoAnnotation,
    onResetZoom,
    onToggleStealthMode,
    onUndoAnnotation,
    onZoomInAt,
    onZoomOutAt,
    status,
  ]);

  // Non-passive wheel listener for smooth zoom anywhere under the cursor
  useEffect(() => {
    const stage = stageRef.current;
    if (!stage) return;
    const onWheel = (e: WheelEvent) => {
      if (status === 'countdown' || status === 'saving') return;
      const shouldZoom = annotationTool === 'zoom' || e.ctrlKey || e.metaKey || e.altKey;
      if (!shouldZoom) return;
      e.preventDefault();
      const rect = stage.getBoundingClientRect();
      const sx = Math.max(0, Math.min(1, (e.clientX - rect.left) / Math.max(rect.width, 1)));
      const sy = Math.max(0, Math.min(1, (e.clientY - rect.top) / Math.max(rect.height, 1)));
      lastPointerStageRef.current = { x: sx, y: sy };
      if (e.deltaY < 0) onZoomInAt(sx, sy, 0.35);
      else if (e.deltaY > 0) onZoomOutAt(sx, sy, 0.35);
    };
    stage.addEventListener('wheel', onWheel, { passive: false });
    return () => stage.removeEventListener('wheel', onWheel);
  }, [annotationTool, onZoomInAt, onZoomOutAt, status]);

  useEffect(() => {
    textDraftRef.current = textDraft;
    if (textDraft) textCommittedRef.current = false;
  }, [textDraft]);

  const commitTextDraft = useCallback(() => {
    if (textCommittedRef.current) return;
    const draft = textDraftRef.current;
    if (!draft) return;
    textCommittedRef.current = true;
    const cleaned = draft.value.trim();
    textDraftRef.current = null;
    setTextDraft(null);
    if (cleaned) {
      onPushAnnotation({
        id: `${Date.now()}_${Math.random().toString(36).slice(2, 6)}`,
        tool: 'text',
        color: annotationColor,
        size: annotationSize,
        text: cleaned,
        points: [{ x: draft.x, y: draft.y }],
      });
    }
  }, [annotationColor, annotationSize, onPushAnnotation]);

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

  const getNormPoint = (clientX: number, clientY: number) => {
    const stage = stageRef.current;
    if (!stage) return { x: 0.5, y: 0.5 };
    const rect = stage.getBoundingClientRect();
    return {
      x: Math.max(0, Math.min(1, (clientX - rect.left) / Math.max(rect.width, 1))),
      y: Math.max(0, Math.min(1, (clientY - rect.top) / Math.max(rect.height, 1))),
    };
  };

  const toWorldPoint = (stageX: number, stageY: number) =>
    stageToWorldPoint(stageX, stageY, zoom.level, zoom.centerX, zoom.centerY);

  const handleTogglePip = async () => {
    if (pip.isOpen) {
      pip.closePip();
      return;
    }
    const opened = await pip.openPip();
    if (!opened) {
      onNotice('Floating Mini Bar requires Chrome or Edge desktop. Press G to hide controls during recording.');
    }
  };

  const handleStagePointerDown = (e: React.PointerEvent<HTMLDivElement>) => {
    if (status === 'countdown' || status === 'saving') return;
    const stagePt = getNormPoint(e.clientX, e.clientY);
    lastPointerStageRef.current = stagePt;

    // Middle mouse button or Space+drag pans anytime when zoomed in
    if ((e.button === 1 || spaceDownRef.current) && isZoomed) {
      e.preventDefault();
      e.currentTarget.setPointerCapture(e.pointerId);
      panStateRef.current = {
        active: true,
        lastX: stagePt.x,
        lastY: stagePt.y,
        startX: stagePt.x,
        startY: stagePt.y,
        moved: false,
        zoomClick: false,
      };
      return;
    }

    if (annotationTool === 'pointer') return;

    if (annotationTool === 'zoom') {
      if (e.button === 2) {
        e.preventDefault();
        onZoomOutAt(stagePt.x, stagePt.y, 0.5);
        return;
      }
      if (e.shiftKey) {
        e.preventDefault();
        onZoomOutAt(stagePt.x, stagePt.y, 0.5);
        return;
      }
      e.currentTarget.setPointerCapture(e.pointerId);
      panStateRef.current = {
        active: true,
        lastX: stagePt.x,
        lastY: stagePt.y,
        startX: stagePt.x,
        startY: stagePt.y,
        moved: false,
        zoomClick: true,
      };
      return;
    }

    const p = toWorldPoint(stagePt.x, stagePt.y);

    if (annotationTool === 'text') {
      e.preventDefault();
      if (textDraftRef.current) commitTextDraft();
      const draft = { x: p.x, y: p.y, value: '' };
      textDraftRef.current = draft;
      textCommittedRef.current = false;
      setTextDraft(draft);
      return;
    }

    e.currentTarget.setPointerCapture(e.pointerId);

    if (annotationTool === 'eraser') {
      isErasingRef.current = true;
      onEraseAtPoint(p.x, p.y);
      return;
    }

    if (annotationTool === 'laser') {
      onPushLaserPoint(p.x, p.y);
      ensureIdleLaserLoop();
      return;
    }

    const isShape =
      annotationTool === 'line' ||
      annotationTool === 'arrow' ||
      annotationTool === 'box' ||
      annotationTool === 'circle' ||
      annotationTool === 'triangle';

    const stroke: AnnotationStroke = {
      id: `${Date.now()}_${Math.random().toString(36).slice(2, 6)}`,
      tool: annotationTool,
      color: annotationColor,
      size: annotationSize,
      filled: isShape ? annotationFilled : undefined,
      points: isShape ? [p, p] : [p],
    };
    drawingStrokeRef.current = stroke;
    onPushAnnotation(stroke);
  };

  const handleStagePointerMove = (e: React.PointerEvent<HTMLDivElement>) => {
    if (status === 'countdown' || status === 'saving') return;
    const stagePt = getNormPoint(e.clientX, e.clientY);
    lastPointerStageRef.current = stagePt;

    if (panStateRef.current.active) {
      const dx = stagePt.x - panStateRef.current.lastX;
      const dy = stagePt.y - panStateRef.current.lastY;
      panStateRef.current.lastX = stagePt.x;
      panStateRef.current.lastY = stagePt.y;
      if (Math.hypot(stagePt.x - panStateRef.current.startX, stagePt.y - panStateRef.current.startY) > 0.008) {
        panStateRef.current.moved = true;
      }
      if (isZoomed) {
        onPanZoomBy(dx, dy);
      }
      return;
    }

    if (annotationTool === 'laser') {
      const p = toWorldPoint(stagePt.x, stagePt.y);
      onPushLaserPoint(p.x, p.y);
      ensureIdleLaserLoop();
      return;
    }

    if (annotationTool === 'eraser' && isErasingRef.current) {
      const p = toWorldPoint(stagePt.x, stagePt.y);
      onEraseAtPoint(p.x, p.y);
      return;
    }

    const current = drawingStrokeRef.current;
    if (!current) return;
    const p = toWorldPoint(stagePt.x, stagePt.y);
    const isShape =
      current.tool === 'line' ||
      current.tool === 'arrow' ||
      current.tool === 'box' ||
      current.tool === 'circle' ||
      current.tool === 'triangle';
    const next: AnnotationStroke = isShape
      ? { ...current, points: [current.points[0], p] }
      : { ...current, points: [...current.points, p] };
    drawingStrokeRef.current = next;
    onUpdateLastAnnotation(next);
  };

  const handleStagePointerUp = (e: React.PointerEvent<HTMLDivElement>) => {
    if (panStateRef.current.active) {
      const { moved, zoomClick } = panStateRef.current;
      panStateRef.current.active = false;
      panStateRef.current.zoomClick = false;
      if (zoomClick && !moved) {
        const stagePt = getNormPoint(e.clientX, e.clientY);
        onZoomInAt(stagePt.x, stagePt.y, 0.5);
      }
    }
    drawingStrokeRef.current = null;
    isErasingRef.current = false;
  };

  const handleStageDoubleClick = (e: React.MouseEvent<HTMLDivElement>) => {
    if (annotationTool !== 'zoom' || status === 'countdown' || status === 'saving') return;
    const stagePt = getNormPoint(e.clientX, e.clientY);
    if (isZoomed) onResetZoom();
    else onZoomInAt(stagePt.x, stagePt.y, 1);
  };

  const handleStageContextMenu = (e: React.MouseEvent<HTMLDivElement>) => {
    if (annotationTool === 'zoom') {
      e.preventDefault();
    }
  };

  const handleStageClick = (e: React.MouseEvent<HTMLDivElement>) => {
    if (isDrawingEnabled || !settings.clickEffects || !isActive) return;
    const stagePt = getNormPoint(e.clientX, e.clientY);
    const p = toWorldPoint(stagePt.x, stagePt.y);
    onCanvasClick(p.x, p.y);
  };

  const annotationTools: { id: AnnotationTool; label: string; hotkey: string; icon: typeof MousePointer }[] = [
    { id: 'pointer', label: 'Pointer', hotkey: 'V', icon: MousePointer },
    { id: 'zoom', label: 'Zoom', hotkey: 'Z', icon: ZoomIn },
    { id: 'laser', label: 'Laser', hotkey: 'K', icon: Sparkles },
    { id: 'pen', label: 'Pen', hotkey: 'P', icon: PenLine },
    { id: 'pencil', label: 'Pencil', hotkey: 'N', icon: Pencil },
    { id: 'highlighter', label: 'Highlight', hotkey: 'H', icon: Highlighter },
    { id: 'line', label: 'Line', hotkey: 'L', icon: Minus },
    { id: 'arrow', label: 'Arrow', hotkey: 'A', icon: MoveUpRight },
    { id: 'box', label: 'Rect', hotkey: 'R', icon: BoxIcon },
    { id: 'circle', label: 'Circle', hotkey: 'C', icon: Circle },
    { id: 'triangle', label: 'Triangle', hotkey: 'T', icon: Triangle },
    { id: 'text', label: 'Text', hotkey: 'X', icon: Type },
    { id: 'eraser', label: 'Eraser', hotkey: 'E', icon: Eraser },
  ];

  const stageCursorClass =
    annotationTool === 'zoom'
      ? isZoomed
        ? 'cursor-grab active:cursor-grabbing'
        : 'cursor-zoom-in'
      : annotationTool === 'text'
        ? 'cursor-text'
        : annotationTool === 'eraser'
          ? 'cursor-cell'
          : isDrawingEnabled
            ? 'cursor-crosshair'
            : '';

  const textDraftStagePos = textDraft
    ? worldToStagePoint(textDraft.x, textDraft.y, zoom.level, zoom.centerX, zoom.centerY)
    : null;

  const pipContent = (
    <div className="h-screen w-screen bg-[#1E1E1F] text-[#F5F5F7] p-3 flex flex-col justify-between gap-2.5 select-none">
      <div className="flex items-center justify-between gap-2">
        <div className="flex items-center gap-2">
          <span
            className={`w-2.5 h-2.5 rounded-full ${
              status === 'recording' ? 'bg-[#E1364A] animate-pulse' : status === 'paused' ? 'bg-amber-400' : 'bg-slate-500'
            }`}
          />
          <span className="text-xs font-semibold">
            {status === 'recording' ? 'Recording' : status === 'paused' ? 'Paused' : 'Ready'}
          </span>
          <span className="font-mono text-xs tabular-nums text-[#9A9AA3]">{formatDuration(elapsedSeconds)}</span>
        </div>

        <div className="flex items-center gap-1.5">
          {status === 'idle' ? (
            <button
              type="button"
              onClick={() => onStartRecording(captureMode)}
              className="inline-flex items-center gap-1 px-2.5 py-1 rounded-lg bg-[#E1364A] text-white text-[11px] font-semibold cursor-pointer"
            >
              <Circle className="w-2.5 h-2.5 fill-current" />
              Rec
            </button>
          ) : (
            <>
              {status === 'recording' ? (
                <button
                  type="button"
                  onClick={onPauseRecording}
                  title="Pause"
                  className="p-1.5 rounded-lg bg-[#2A2A2C] text-white cursor-pointer"
                >
                  <Pause className="w-3.5 h-3.5" />
                </button>
              ) : status === 'paused' ? (
                <button
                  type="button"
                  onClick={onResumeRecording}
                  title="Resume"
                  className="p-1.5 rounded-lg bg-[#0EA5E9] text-[#1E1E1F] cursor-pointer"
                >
                  <Play className="w-3.5 h-3.5" />
                </button>
              ) : null}
              <button
                type="button"
                onClick={onSnapshotActive}
                title="Snap screenshot"
                className="p-1.5 rounded-lg bg-[#2A2A2C] text-white cursor-pointer"
              >
                <Camera className="w-3.5 h-3.5" />
              </button>
              <button
                type="button"
                onClick={onStopRecording}
                title="Stop & Save"
                className="p-1.5 rounded-lg bg-[#E1364A] text-white cursor-pointer"
              >
                <Square className="w-3.5 h-3.5 fill-current" />
              </button>
            </>
          )}
        </div>
      </div>

      <div className="flex items-center justify-between gap-2 border-t border-white/10 pt-2">
        <div className="flex items-center gap-1">
          <button
            type="button"
            disabled={zoom.level <= 1}
            onClick={() => onZoomOutAt(0.5, 0.5, 0.5)}
            className="p-1.5 rounded-lg bg-[#2A2A2C] text-white disabled:opacity-35 cursor-pointer"
            title="Zoom Out"
          >
            <ZoomOut className="w-3.5 h-3.5" />
          </button>
          <button
            type="button"
            onClick={onResetZoom}
            className="px-2 py-1 rounded-lg bg-[#19191B] border border-white/10 font-mono text-[11px] tabular-nums cursor-pointer"
            title="Reset Zoom"
          >
            {zoom.level.toFixed(1)}×
          </button>
          <button
            type="button"
            disabled={zoom.level >= 4}
            onClick={() => onZoomInAt(0.5, 0.5, 0.5)}
            className="p-1.5 rounded-lg bg-[#2A2A2C] text-white disabled:opacity-35 cursor-pointer"
            title="Zoom In"
          >
            <ZoomIn className="w-3.5 h-3.5" />
          </button>
        </div>

        <div className="flex items-center gap-1">
          {(
            [
              { id: 'pointer', icon: MousePointer, label: 'Pointer' },
              { id: 'zoom', icon: ZoomIn, label: 'Zoom' },
              { id: 'laser', icon: Sparkles, label: 'Laser' },
              { id: 'pen', icon: PenLine, label: 'Pen' },
              { id: 'highlighter', icon: Highlighter, label: 'Highlight' },
              { id: 'arrow', icon: MoveUpRight, label: 'Arrow' },
              { id: 'box', icon: BoxIcon, label: 'Rect' },
              { id: 'circle', icon: Circle, label: 'Circle' },
              { id: 'eraser', icon: Eraser, label: 'Eraser' },
            ] as const
          ).map((item) => {
            const Icon = item.icon;
            const active = annotationTool === item.id;
            return (
              <button
                key={item.id}
                type="button"
                title={item.label}
                onClick={() => onChangeAnnotationTool(item.id)}
                className={`p-1.5 rounded-lg cursor-pointer ${
                  active ? (item.id === 'eraser' ? 'bg-[#E1364A] text-white' : 'bg-[#2563EB] text-white') : 'bg-[#2A2A2C] text-[#9A9AA3]'
                }`}
              >
                <Icon className="w-3.5 h-3.5" />
              </button>
            );
          })}
          <button
            type="button"
            disabled={annotations.length === 0}
            onClick={onClearAnnotations}
            title="Clear markings"
            className="p-1.5 rounded-lg bg-[#2A2A2C] text-[#9A9AA3] hover:text-[#E1364A] disabled:opacity-35 cursor-pointer"
          >
            <Trash2 className="w-3.5 h-3.5" />
          </button>
        </div>
      </div>
    </div>
  );

  return (
    <div className={stealthMode ? 'max-w-6xl mx-auto' : 'grid grid-cols-1 xl:grid-cols-12 gap-6 items-start'}>
      {pip.pipContainer && createPortal(pipContent, pip.pipContainer)}
      {/* Main Studio Preview & Controls */}
      <div className={stealthMode ? 'space-y-4' : 'xl:col-span-8 space-y-5'}>
        {/* Capture Mode Switcher + Zoom & Clean View Controls */}
        {!stealthMode && (
          <div className="flex flex-wrap items-center justify-between gap-3">
            <div className="flex flex-wrap items-center gap-1 p-1 rounded-xl bg-slate-200/70 dark:bg-[#262629] border border-slate-200 dark:border-[#3A3A3D]">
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
                        ? 'bg-white dark:bg-[#323236] text-slate-900 dark:text-[#F5F5F7] shadow-sm'
                        : 'text-slate-600 dark:text-[#9A9AA3] hover:text-slate-900 dark:hover:text-[#F5F5F7]'
                    }`}
                  >
                    <Icon className="w-3.5 h-3.5" />
                    {m.label}
                  </button>
                );
              })}
            </div>

            <div className="flex flex-wrap items-center gap-2">
              {/* Always-reachable compact Zoom bar */}
              <div className="inline-flex items-center rounded-lg border border-slate-200 dark:border-[#3A3A3D] bg-white dark:bg-[#262629] p-0.5">
                <button
                  type="button"
                  disabled={zoom.level <= 1}
                  onClick={() => onZoomOutAt(0.5, 0.5, 0.5)}
                  title="Zoom Out (-)"
                  className="p-1.5 rounded-md text-slate-600 dark:text-[#9A9AA3] hover:bg-slate-100 dark:hover:bg-[#323236] disabled:opacity-35 cursor-pointer"
                >
                  <ZoomOut className="w-3.5 h-3.5" />
                </button>
                <button
                  type="button"
                  onClick={onResetZoom}
                  title="Reset Zoom to 1× (0)"
                  className="px-2 py-1 text-[11px] font-mono font-semibold tabular-nums text-slate-800 dark:text-[#F5F5F7] cursor-pointer"
                >
                  {zoom.level.toFixed(1)}×
                </button>
                <button
                  type="button"
                  disabled={zoom.level >= 4}
                  onClick={() => onZoomInAt(0.5, 0.5, 0.5)}
                  title="Zoom In (+)"
                  className="p-1.5 rounded-md text-slate-600 dark:text-[#9A9AA3] hover:bg-slate-100 dark:hover:bg-[#323236] disabled:opacity-35 cursor-pointer"
                >
                  <ZoomIn className="w-3.5 h-3.5" />
                </button>
              </div>

              {!isActive && (
                <button
                  type="button"
                  onClick={() => {
                    setShowIdleAnnotate((prev) => {
                      const next = !prev;
                      if (!next) {
                        setTextDraft(null);
                        textDraftRef.current = null;
                        onChangeAnnotationTool('pointer');
                      }
                      return next;
                    });
                  }}
                  className={`inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg text-xs font-medium transition-colors whitespace-nowrap cursor-pointer ${
                    showIdleAnnotate
                      ? 'bg-[#2563EB] text-white'
                      : 'bg-white dark:bg-[#262629] border border-slate-200 dark:border-[#3A3A3D] text-slate-700 dark:text-[#9A9AA3] hover:text-slate-900 dark:hover:text-[#F5F5F7]'
                  }`}
                >
                  <PenLine className="w-3.5 h-3.5" />
                  Annotate{annotations.length > 0 ? ` (${annotations.length})` : ''}
                </button>
              )}

              {pip.isSupported && (
                <button
                  type="button"
                  onClick={() => void handleTogglePip()}
                  title="Open always-on-top Mini Control Bar outside the recording"
                  className={`inline-flex items-center gap-1.5 px-2.5 py-1.5 rounded-lg text-xs font-medium transition-colors whitespace-nowrap cursor-pointer ${
                    pip.isOpen
                      ? 'bg-[#0EA5E9] text-[#1E1E1F]'
                      : 'bg-white dark:bg-[#262629] border border-slate-200 dark:border-[#3A3A3D] text-slate-700 dark:text-[#9A9AA3] hover:text-slate-900 dark:hover:text-[#F5F5F7]'
                  }`}
                >
                  <PictureInPicture2 className="w-3.5 h-3.5" />
                  Mini Bar
                </button>
              )}

              <button
                type="button"
                onClick={onToggleStealthMode}
                title="Hide controls for a clean screen (G)"
                className="inline-flex items-center gap-1.5 px-2.5 py-1.5 rounded-lg text-xs font-medium bg-white dark:bg-[#262629] border border-slate-200 dark:border-[#3A3A3D] text-slate-700 dark:text-[#9A9AA3] hover:text-slate-900 dark:hover:text-[#F5F5F7] transition-colors whitespace-nowrap cursor-pointer"
              >
                <EyeOff className="w-3.5 h-3.5" />
                Hide UI
              </button>
            </div>
          </div>
        )}

        {/* One-Click Studio Presets */}
        {!isActive && !stealthMode && (
          <div className="flex flex-wrap items-center gap-2">
            <span className="text-xs text-slate-500 dark:text-[#9A9AA3] mr-1">Presets:</span>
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
                      ? 'bg-[#2563EB] text-white'
                      : 'bg-white dark:bg-[#262629] border border-slate-200 dark:border-[#3A3A3D] text-slate-700 dark:text-[#9A9AA3] hover:text-slate-900 dark:hover:text-[#F5F5F7]'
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
          onDoubleClick={handleStageDoubleClick}
          onContextMenu={handleStageContextMenu}
          onPointerDown={handleStagePointerDown}
          onPointerMove={handleStagePointerMove}
          onPointerUp={handleStagePointerUp}
          onPointerCancel={handleStagePointerUp}
          className={`relative aspect-video w-full rounded-2xl overflow-hidden border border-slate-200 dark:border-[#3A3A3D] bg-[#0D0F14] select-none touch-none ${stageCursorClass}`}
        >
          <canvas
            ref={previewCanvasRef}
            className={`w-full h-full object-contain ${isActive ? 'block' : 'hidden'}`}
          />

          {/* Idle preview placeholder (scaled by zoom so teachers can preview zoom before recording) */}
          {!isActive && captureMode !== 'region' && (
            <div
              style={{
                transformOrigin: `${clampedZoomCenter.x * 100}% ${clampedZoomCenter.y * 100}%`,
                transform: isZoomed ? `scale(${zoom.level})` : undefined,
              }}
              className="absolute inset-0 flex flex-col items-center justify-center p-6 text-center transition-transform duration-150 ease-out"
            >
              <div className="w-16 h-16 rounded-2xl bg-[#19191B] border border-white/10 flex items-center justify-center text-[#2563EB] mb-4">
                {captureMode === 'window' ? (
                  <AppWindow className="w-7 h-7" />
                ) : captureMode === 'tab' ? (
                  <Globe className="w-7 h-7" />
                ) : (
                  <Monitor className="w-7 h-7" />
                )}
              </div>
              <h2 className="text-lg font-semibold text-[#F5F5F7]">
                Ready to capture {captureMode === 'window' ? 'a window' : captureMode === 'tab' ? 'a browser tab' : 'your screen'}
              </h2>
              <p className="mt-1.5 text-sm text-[#9A9AA3] max-w-md">
                Controls stay excluded from recordings. Use Zoom (Z or +/−) anywhere, draw annotations, or pop out the Mini Bar.
              </p>
              <div className="mt-4 text-xs text-[#9A9AA3] font-mono tabular-nums">
                {RESOLUTION_MAP[settings.resolution].width}×{RESOLUTION_MAP[settings.resolution].height} · {settings.frameRate} FPS · {settings.hotkeys.startStop}
              </div>
            </div>
          )}

          {/* Custom Region Visual Framing Preview */}
          {!isActive && captureMode === 'region' && (
            <div
              style={{
                transformOrigin: `${clampedZoomCenter.x * 100}% ${clampedZoomCenter.y * 100}%`,
                transform: isZoomed ? `scale(${zoom.level})` : undefined,
              }}
              className="absolute inset-0 bg-[#1E1E1F] transition-transform duration-150 ease-out"
            >
              <div className="absolute inset-0 opacity-20 bg-[radial-gradient(#2563EB_1px,transparent_1px)] [background-size:20px_20px]" />
              <div
                style={{
                  left: `${settings.crop.x * 100}%`,
                  top: `${settings.crop.y * 100}%`,
                  width: `${settings.crop.w * 100}%`,
                  height: `${settings.crop.h * 100}%`,
                }}
                className="absolute border-2 border-[#0EA5E9] bg-[#0EA5E9]/10 rounded-lg flex flex-col items-center justify-center text-center p-4"
              >
                <Crop className="w-6 h-6 text-[#0EA5E9] mb-1.5" />
                <div className="text-xs font-semibold text-white">Active Capture Area</div>
                <div className="text-[11px] font-mono text-[#0EA5E9] tabular-nums mt-0.5">
                  {Math.round(settings.crop.w * 100)}% × {Math.round(settings.crop.h * 100)}%
                </div>
              </div>
            </div>
          )}

          {/* Webcam Draggable Bubble (idle) */}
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

          {/* Live webcam drag handle when not drawing */}
          {isActive && settings.webcam.enabled && annotationTool === 'pointer' && (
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

          {/* Idle preview annotation overlay canvas (marks persist straight into recording!) */}
          {!isActive && (
            <canvas
              ref={idleOverlayCanvasRef}
              className="absolute inset-0 w-full h-full pointer-events-none z-10"
            />
          )}

          {/* Inline Floating Text Annotation Input (world-aligned while zoomed) */}
          {textDraft && textDraftStagePos && (
            <input
              type="text"
              autoFocus
              value={textDraft.value}
              placeholder="Type note, Enter…"
              onChange={(e) => {
                const next = { ...textDraft, value: e.target.value };
                textDraftRef.current = next;
                setTextDraft(next);
              }}
              onPointerDown={(e) => e.stopPropagation()}
              onKeyDown={(e) => {
                e.stopPropagation();
                if (e.key === 'Enter') {
                  e.preventDefault();
                  commitTextDraft();
                } else if (e.key === 'Escape') {
                  e.preventDefault();
                  textDraftRef.current = null;
                  setTextDraft(null);
                }
              }}
              onBlur={commitTextDraft}
              style={{
                left: `${Math.min(72, Math.max(2, textDraftStagePos.x * 100))}%`,
                top: `${Math.min(84, Math.max(2, textDraftStagePos.y * 100))}%`,
                color: annotationColor,
              }}
              className={`absolute z-20 px-2.5 py-1 rounded-lg text-sm font-bold border border-white/30 shadow-lg focus:outline-none focus:ring-2 focus:ring-[#2563EB] min-w-[160px] max-w-[260px] ${
                annotationColor.toLowerCase() === '#1E1E1F' ? 'bg-white/95' : 'bg-[#1E1E1F]/90'
              }`}
            />
          )}

          {/* DOM-only Live Recording / Paused Badge (never burned into recorded canvas) */}
          {!stealthMode && (status === 'recording' || status === 'paused') && (
            <div className="absolute top-4 left-4 flex items-center gap-2.5 px-3.5 py-1.5 rounded-full bg-black/75 backdrop-blur-sm text-white text-xs font-medium pointer-events-none">
              <span
                className={`w-2.5 h-2.5 rounded-full ${
                  status === 'recording' ? 'bg-[#E1364A] animate-pulse' : 'bg-amber-400'
                }`}
              />
              <span>{status === 'recording' ? 'Recording' : 'Paused'}</span>
              <span className="font-mono tabular-nums">{formatDuration(elapsedSeconds)}</span>
              {recordedBytes > 0 && (
                <>
                  <span className="opacity-40" aria-hidden="true">·</span>
                  <span className="font-mono tabular-nums text-[#0EA5E9]">{formatBytes(recordedBytes)}</span>
                </>
              )}
            </div>
          )}

          {/* DOM-only Zoom Readout Pill (clickable to reset to 1×, never burned into recorded video) */}
          {!stealthMode && isZoomed && (
            <button
              type="button"
              onClick={(e) => {
                e.stopPropagation();
                onResetZoom();
              }}
              onPointerDown={(e) => e.stopPropagation()}
              title="Click to reset zoom (0)"
              className="absolute top-4 right-4 z-20 inline-flex items-center gap-1.5 px-3 py-1.5 rounded-full bg-black/75 hover:bg-black/90 backdrop-blur-sm text-white text-xs font-mono font-semibold tabular-nums cursor-pointer"
            >
              <ZoomIn className="w-3.5 h-3.5 text-[#0EA5E9]" />
              {zoom.level.toFixed(1)}×
              <RotateCcw className="w-3 h-3 opacity-75" />
            </button>
          )}

          {/* Countdown Overlay */}
          {status === 'countdown' && (
            <div className="absolute inset-0 bg-black/70 backdrop-blur-sm flex flex-col items-center justify-center">
              <div className="text-7xl font-bold font-mono tabular-nums text-white">{countdownRemaining}</div>
              <p className="mt-3 text-sm text-[#9A9AA3]">Starting capture…</p>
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
              <div className="w-8 h-8 border-2 border-[#2563EB] border-t-transparent rounded-full animate-spin" />
              <p className="mt-3 text-sm font-medium text-white">Finalizing and saving recording…</p>
            </div>
          )}
        </div>

        {/* Live Online Class Annotation Dock (usable both before & during recording) */}
        {showAnnotationDock && (
          <div className="rounded-2xl border border-slate-200 dark:border-[#3A3A3D] bg-white dark:bg-[#262629] p-3.5 space-y-3">
            {/* Row 1: Drawing, Shape, Text, Laser & Eraser Tools */}
            <div className="flex flex-wrap items-center gap-1">
              {annotationTools.map((t) => {
                const Icon = t.icon;
                const active = annotationTool === t.id;
                return (
                  <button
                    key={t.id}
                    type="button"
                    title={`${t.label} (${t.hotkey})`}
                    onClick={() => {
                      if (textDraft) commitTextDraft();
                      onChangeAnnotationTool(t.id);
                    }}
                    className={`inline-flex items-center gap-1.5 px-2.5 py-1.5 rounded-lg text-xs font-medium transition-colors whitespace-nowrap shrink-0 cursor-pointer ${
                      active
                        ? t.id === 'eraser'
                          ? 'bg-[#E1364A] text-white'
                          : 'bg-[#2563EB] text-white'
                        : 'text-slate-600 dark:text-[#9A9AA3] hover:bg-slate-100 dark:hover:bg-[#323236] hover:text-slate-900 dark:hover:text-[#F5F5F7]'
                    }`}
                  >
                    <Icon className="w-3.5 h-3.5" />
                    {t.label}
                  </button>
                );
              })}
            </div>

            {/* Row 2: Color Swatches, Stroke Thickness, Shape Fill & History Controls */}
            <div className="flex flex-wrap items-center justify-between gap-3 pt-2.5 border-t border-slate-200/70 dark:border-[#3A3A3D]">
              <div className="flex flex-wrap items-center gap-3">
                <div className="flex items-center gap-1.5">
                  {ANNOTATION_COLORS.map((c) => {
                    const selected = annotationColor.toLowerCase() === c.hex.toLowerCase();
                    return (
                      <button
                        key={c.hex}
                        type="button"
                        aria-label={`Select color ${c.label}`}
                        title={c.label}
                        onClick={() => onChangeAnnotationColor(c.hex)}
                        style={{ backgroundColor: c.hex }}
                        className={`w-5 h-5 rounded-full cursor-pointer transition-transform border ${
                          c.hex === '#FFFFFF'
                            ? 'border-slate-300 dark:border-white/40'
                            : c.hex === '#1E1E1F'
                              ? 'border-slate-500/60 dark:border-white/30'
                              : 'border-transparent'
                        } ${
                          selected
                            ? 'ring-2 ring-offset-2 ring-[#2563EB] dark:ring-offset-[#19191B] scale-110'
                            : 'opacity-85 hover:opacity-100'
                        }`}
                      />
                    );
                  })}
                </div>

                <div className="flex items-center gap-0.5 p-0.5 rounded-lg bg-slate-100 dark:bg-[#323236]">
                  {STROKE_SIZES.map((sz) => (
                    <button
                      key={sz.value}
                      type="button"
                      title={`Stroke thickness ${sz.label}`}
                      onClick={() => onChangeAnnotationSize(sz.value)}
                      className={`px-2 py-1 rounded-md text-[11px] font-semibold transition-colors cursor-pointer ${
                        annotationSize === sz.value
                          ? 'bg-white dark:bg-[#1E1E1F] text-slate-900 dark:text-[#F5F5F7] shadow-sm'
                          : 'text-slate-500 dark:text-[#9A9AA3] hover:text-slate-900 dark:hover:text-[#F5F5F7]'
                      }`}
                    >
                      {sz.label}
                    </button>
                  ))}
                </div>

                <button
                  type="button"
                  onClick={() => onChangeAnnotationFilled(!annotationFilled)}
                  title="Fill rectangle, circle, and triangle shapes"
                  className={`px-2.5 py-1 rounded-lg text-[11px] font-semibold transition-colors cursor-pointer ${
                    annotationFilled
                      ? 'bg-[#0EA5E9]/20 text-[#008C74] dark:text-[#0EA5E9] ring-1 ring-[#0EA5E9]/50'
                      : supportsFill
                        ? 'bg-slate-100 dark:bg-[#323236] text-slate-700 dark:text-[#F5F5F7]'
                        : 'bg-slate-100/70 dark:bg-[#323236]/70 text-slate-500 dark:text-[#9A9AA3]'
                  }`}
                >
                  {annotationFilled ? 'Fill On' : 'Fill Off'}
                </button>

                <div className="flex items-center gap-0.5 p-0.5 rounded-lg bg-slate-100 dark:bg-[#323236]">
                  {ZOOM_PRESETS.map((z) => {
                    const activeZ = Math.abs(zoom.level - z) < 0.08;
                    return (
                      <button
                        key={z}
                        type="button"
                        onClick={() => (z === 1 ? onResetZoom() : onSetZoom(z))}
                        title={`Zoom to ${z}×`}
                        className={`px-2 py-1 rounded-md text-[11px] font-mono font-semibold tabular-nums transition-colors cursor-pointer ${
                          activeZ
                            ? 'bg-white dark:bg-[#1E1E1F] text-slate-900 dark:text-[#F5F5F7] shadow-sm'
                            : 'text-slate-500 dark:text-[#9A9AA3] hover:text-slate-900 dark:hover:text-[#F5F5F7]'
                        }`}
                      >
                        {z}×
                      </button>
                    );
                  })}
                </div>
              </div>

              <div className="flex items-center gap-1.5">
                {annotations.length > 0 && (
                  <span className="text-[11px] font-mono tabular-nums text-slate-500 dark:text-[#9A9AA3] mr-1">
                    {annotations.length} mark{annotations.length === 1 ? '' : 's'}
                  </span>
                )}
                <button
                  type="button"
                  disabled={annotations.length === 0}
                  onClick={onUndoAnnotation}
                  title="Undo (Ctrl+Z)"
                  className="inline-flex items-center gap-1 px-2 py-1.5 rounded-lg text-xs font-medium text-slate-600 dark:text-[#9A9AA3] hover:bg-slate-100 dark:hover:bg-[#323236] disabled:opacity-35 cursor-pointer"
                >
                  <Undo2 className="w-3.5 h-3.5" />
                  <span className="hidden sm:inline">Undo</span>
                </button>
                <button
                  type="button"
                  disabled={!canRedo}
                  onClick={onRedoAnnotation}
                  title="Redo (Ctrl+Y)"
                  className="inline-flex items-center gap-1 px-2 py-1.5 rounded-lg text-xs font-medium text-slate-600 dark:text-[#9A9AA3] hover:bg-slate-100 dark:hover:bg-[#323236] disabled:opacity-35 cursor-pointer"
                >
                  <Redo2 className="w-3.5 h-3.5" />
                  <span className="hidden sm:inline">Redo</span>
                </button>
                <button
                  type="button"
                  disabled={annotations.length === 0}
                  onClick={onClearAnnotations}
                  title="Clear all markings"
                  className="inline-flex items-center gap-1 px-2 py-1.5 rounded-lg text-xs font-medium text-slate-600 dark:text-[#9A9AA3] hover:text-[#E1364A] hover:bg-red-500/10 disabled:opacity-35 cursor-pointer"
                >
                  <Trash2 className="w-3.5 h-3.5" />
                  <span className="hidden sm:inline">Clear</span>
                </button>
              </div>
            </div>
          </div>
        )}

        {/* Custom Area Crop Controls */}
        {!isActive && !stealthMode && captureMode === 'region' && (
          <div className="rounded-2xl border border-slate-200 dark:border-[#3A3A3D] bg-white dark:bg-[#262629] p-5 space-y-4">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <span className="text-xs font-semibold text-slate-900 dark:text-[#F5F5F7]">Crop Area Presets</span>
              <div className="flex flex-wrap gap-1.5">
                {CROP_PRESETS.map((cp) => (
                  <button
                    key={cp.label}
                    type="button"
                    onClick={() => onUpdateCrop({ enabled: true, x: cp.x, y: cp.y, w: cp.w, h: cp.h })}
                    className="px-2.5 py-1 rounded-lg bg-slate-100 hover:bg-slate-200 dark:bg-[#323236] dark:hover:bg-[#3B3B40] text-[11px] font-medium text-slate-700 dark:text-[#F5F5F7] cursor-pointer"
                  >
                    {cp.label}
                  </button>
                ))}
              </div>
            </div>

            <div className="grid grid-cols-2 sm:grid-cols-4 gap-3 text-xs">
              <label className="space-y-1">
                <div className="flex justify-between text-slate-500 dark:text-[#9A9AA3]">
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
                  className="w-full accent-[#0EA5E9]"
                />
              </label>

              <label className="space-y-1">
                <div className="flex justify-between text-slate-500 dark:text-[#9A9AA3]">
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
                  className="w-full accent-[#0EA5E9]"
                />
              </label>

              <label className="space-y-1">
                <div className="flex justify-between text-slate-500 dark:text-[#9A9AA3]">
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
                  className="w-full accent-[#2563EB]"
                />
              </label>

              <label className="space-y-1">
                <div className="flex justify-between text-slate-500 dark:text-[#9A9AA3]">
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
                  className="w-full accent-[#2563EB]"
                />
              </label>
            </div>
          </div>
        )}

        {/* Transport Control Bar */}
        {!stealthMode && (
        <div className="rounded-2xl border border-slate-200 dark:border-[#3A3A3D] bg-white dark:bg-[#262629] p-4 flex flex-wrap items-center justify-between gap-4">
          <div className="flex items-center gap-3">
            {status === 'idle' ? (
              <button
                type="button"
                onClick={() => onStartRecording(captureMode)}
                className="inline-flex items-center gap-2.5 px-6 py-3 rounded-xl bg-[#E1364A] hover:bg-[#CC2B3E] text-white text-sm font-semibold transition-colors whitespace-nowrap cursor-pointer"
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
                    className="inline-flex items-center gap-2 px-4 py-2.5 rounded-xl bg-slate-100 hover:bg-slate-200 dark:bg-[#323236] dark:hover:bg-[#3B3B40] text-slate-900 dark:text-[#F5F5F7] text-sm font-medium transition-colors cursor-pointer"
                  >
                    <Pause className="w-4 h-4" />
                    Pause
                  </button>
                ) : status === 'paused' ? (
                  <button
                    type="button"
                    onClick={onResumeRecording}
                    className="inline-flex items-center gap-2 px-4 py-2.5 rounded-xl bg-[#0EA5E9] hover:bg-[#0284C7] text-[#1E1E1F] text-sm font-semibold transition-colors cursor-pointer"
                  >
                    <Play className="w-4 h-4" />
                    Resume
                  </button>
                ) : null}

                <button
                  type="button"
                  onClick={onStopRecording}
                  disabled={status === 'saving'}
                  className="inline-flex items-center gap-2 px-5 py-2.5 rounded-xl bg-[#E1364A] hover:bg-[#CC2B3E] text-white text-sm font-semibold transition-colors cursor-pointer disabled:opacity-50"
                >
                  <Square className="w-3.5 h-3.5 fill-current" />
                  Stop & Save
                </button>

                {(status === 'recording' || status === 'paused') && (
                  <button
                    type="button"
                    onClick={onSnapshotActive}
                    title="Capture screenshot from current frame"
                    className="inline-flex items-center gap-2 px-3.5 py-2.5 rounded-xl bg-slate-100 hover:bg-slate-200 dark:bg-[#323236] dark:hover:bg-[#3B3B40] text-slate-800 dark:text-[#F5F5F7] text-sm font-medium transition-colors cursor-pointer"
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
                    ? 'bg-[#0EA5E9] text-[#1E1E1F]'
                    : 'bg-slate-100 dark:bg-[#323236] text-slate-700 dark:text-[#F5F5F7] hover:bg-slate-200 dark:hover:bg-[#3B3B40]'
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
                  ? 'bg-slate-100 dark:bg-[#323236] text-slate-500 dark:text-[#9A9AA3]'
                  : 'bg-[#0EA5E9]/15 text-[#008C74] dark:text-[#0EA5E9]'
              }`}
            >
              {settings.micMuted || !settings.micEnabled ? <MicOff className="w-3.5 h-3.5" /> : <Mic className="w-3.5 h-3.5" />}
              {settings.micMuted || !settings.micEnabled ? 'Muted' : 'Mic On'}
            </button>

            <div className="font-mono text-xl font-semibold tabular-nums text-slate-900 dark:text-[#F5F5F7] min-w-[68px] text-right">
              {formatDuration(elapsedSeconds)}
            </div>
          </div>
        </div>
        )}

        {/* Live Audio Mixer Meters */}
        {!stealthMode && (
          <div className="rounded-2xl border border-slate-200 dark:border-[#3A3A3D] bg-white dark:bg-[#262629] p-5 grid grid-cols-1 sm:grid-cols-2 gap-5">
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
        )}
      </div>

      {/* Subtle restore button in Stealth / Clean View mode */}
      {stealthMode && (
        <button
          type="button"
          onClick={onToggleStealthMode}
          title="Restore recording controls (G)"
          className="fixed bottom-4 right-4 z-50 inline-flex items-center gap-1.5 px-3 py-1.5 rounded-full bg-black/75 hover:bg-black/90 text-white text-xs font-medium shadow-lg cursor-pointer"
        >
          <Eye className="w-3.5 h-3.5" />
          Show UI (G)
        </button>
      )}

      {/* Right Inspector Settings Panel */}
      {!stealthMode && (
      <aside className="xl:col-span-4 rounded-2xl border border-slate-200 dark:border-[#3A3A3D] bg-white dark:bg-[#262629] p-5 space-y-6">
        <div className="flex items-center justify-between border-b border-slate-200 dark:border-[#3A3A3D] pb-3">
          <h2 className="text-sm font-semibold text-slate-900 dark:text-[#F5F5F7]">Recording Settings</h2>
          <span className="text-xs font-mono text-slate-500 dark:text-[#9A9AA3]">{codec.extension.toUpperCase()}</span>
        </div>

        <div className="space-y-4">
          <div className="grid grid-cols-2 gap-3">
            <label className="block space-y-1.5">
              <span className="text-xs font-medium text-slate-600 dark:text-[#9A9AA3]">Resolution</span>
              <select
                value={settings.resolution}
                disabled={isActive}
                onChange={(e) => onUpdateSettings({ resolution: e.target.value as ResolutionPreset })}
                className="w-full rounded-lg border border-slate-200 dark:border-[#3A3A3D] bg-slate-50 dark:bg-[#323236] px-3 py-2 text-xs text-slate-900 dark:text-[#F5F5F7] focus:outline-none focus:ring-2 focus:ring-[#2563EB]"
              >
                <option value="480p">480p SD</option>
                <option value="720p">720p HD</option>
                <option value="1080p">1080p FHD</option>
                <option value="1440p">1440p QHD</option>
                <option value="4k">4K UHD</option>
              </select>
            </label>

            <label className="block space-y-1.5">
              <span className="text-xs font-medium text-slate-600 dark:text-[#9A9AA3]">Frame Rate</span>
              <select
                value={settings.frameRate}
                disabled={isActive}
                onChange={(e) => onUpdateSettings({ frameRate: Number(e.target.value) as FrameRatePreset })}
                className="w-full rounded-lg border border-slate-200 dark:border-[#3A3A3D] bg-slate-50 dark:bg-[#323236] px-3 py-2 text-xs text-slate-900 dark:text-[#F5F5F7] focus:outline-none focus:ring-2 focus:ring-[#2563EB]"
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
              <span className="text-xs font-medium text-slate-600 dark:text-[#9A9AA3]">Quality</span>
              <select
                value={settings.videoQuality}
                disabled={isActive}
                onChange={(e) => onUpdateSettings({ videoQuality: e.target.value as VideoQualityPreset })}
                className="w-full rounded-lg border border-slate-200 dark:border-[#3A3A3D] bg-slate-50 dark:bg-[#323236] px-3 py-2 text-xs text-slate-900 dark:text-[#F5F5F7] focus:outline-none focus:ring-2 focus:ring-[#2563EB]"
              >
                {(Object.keys(VIDEO_BITRATE_MAP) as VideoQualityPreset[]).map((q) => (
                  <option key={q} value={q}>
                    {VIDEO_BITRATE_MAP[q].label}
                  </option>
                ))}
              </select>
            </label>

            <label className="block space-y-1.5">
              <span className="text-xs font-medium text-slate-600 dark:text-[#9A9AA3]">Countdown</span>
              <select
                value={settings.countdown}
                disabled={isActive}
                onChange={(e) => onUpdateSettings({ countdown: Number(e.target.value) as CountdownOption })}
                className="w-full rounded-lg border border-slate-200 dark:border-[#3A3A3D] bg-slate-50 dark:bg-[#323236] px-3 py-2 text-xs text-slate-900 dark:text-[#F5F5F7] focus:outline-none focus:ring-2 focus:ring-[#2563EB]"
              >
                <option value={0}>Off</option>
                <option value={3}>3 seconds</option>
                <option value={5}>5 seconds</option>
                <option value={10}>10 seconds</option>
              </select>
            </label>
          </div>

          <div className="flex items-center justify-between pt-1">
            <span className="text-xs text-slate-600 dark:text-[#9A9AA3]">Preview Click Effects</span>
            <button
              type="button"
              role="switch"
              aria-checked={settings.clickEffects}
              onClick={() => onUpdateSettings({ clickEffects: !settings.clickEffects })}
              className={`w-10 h-5 rounded-full transition-colors p-0.5 cursor-pointer ${
                settings.clickEffects ? 'bg-[#2563EB]' : 'bg-slate-300 dark:bg-white/15'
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
        <div className="space-y-3 border-t border-slate-200 dark:border-[#3A3A3D] pt-5">
          <div className="text-xs font-semibold text-slate-900 dark:text-[#F5F5F7]">Audio Sources</div>

          <div className="flex items-center justify-between">
            <span className="text-xs text-slate-600 dark:text-[#9A9AA3] inline-flex items-center gap-2">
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
                settings.micEnabled ? 'bg-[#2563EB]' : 'bg-slate-300 dark:bg-white/15'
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
            <span className="text-xs text-slate-600 dark:text-[#9A9AA3] inline-flex items-center gap-2">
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
                settings.systemAudioEnabled ? 'bg-[#2563EB]' : 'bg-slate-300 dark:bg-white/15'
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
              <span className="text-xs text-slate-500 dark:text-[#9A9AA3]">Mic Device</span>
              <select
                value={settings.micDeviceId}
                disabled={isActive}
                onChange={(e) => onUpdateSettings({ micDeviceId: e.target.value })}
                className="w-full rounded-lg border border-slate-200 dark:border-[#3A3A3D] bg-slate-50 dark:bg-[#323236] px-3 py-2 text-xs text-slate-900 dark:text-[#F5F5F7]"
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
              <div className="flex justify-between text-xs text-slate-500 dark:text-[#9A9AA3]">
                <span>Mic Gain</span>
                <span className="font-mono tabular-nums">{settings.micVolume}%</span>
              </div>
              <input
                type="range"
                min={0}
                max={150}
                value={settings.micVolume}
                onChange={(e) => onUpdateSettings({ micVolume: Number(e.target.value) })}
                className="w-full accent-[#0EA5E9]"
              />
            </label>
          )}
        </div>

        {/* Webcam Overlay */}
        <div className="space-y-3 border-t border-slate-200 dark:border-[#3A3A3D] pt-5">
          <div className="flex items-center justify-between">
            <span className="text-xs font-semibold text-slate-900 dark:text-[#F5F5F7] inline-flex items-center gap-2">
              <Video className="w-3.5 h-3.5" />
              Webcam Overlay
            </span>
            <button
              type="button"
              role="switch"
              aria-checked={settings.webcam.enabled}
              onClick={() => onUpdateWebcam({ enabled: !settings.webcam.enabled })}
              className={`w-10 h-5 rounded-full transition-colors p-0.5 cursor-pointer ${
                settings.webcam.enabled ? 'bg-[#0EA5E9]' : 'bg-slate-300 dark:bg-white/15'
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
                  className="w-full rounded-lg border border-slate-200 dark:border-[#3A3A3D] bg-slate-50 dark:bg-[#323236] px-3 py-2 text-xs text-slate-900 dark:text-[#F5F5F7]"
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
                        ? 'bg-[#2563EB] text-white'
                        : 'bg-slate-100 dark:bg-[#323236] text-slate-600 dark:text-[#9A9AA3]'
                    }`}
                  >
                    {shape}
                  </button>
                ))}
              </div>

              <div className="flex items-center justify-between">
                <span className="text-xs text-slate-500 dark:text-[#9A9AA3]">Mirror Camera</span>
                <button
                  type="button"
                  role="switch"
                  aria-checked={settings.webcam.mirror}
                  onClick={() => onUpdateWebcam({ mirror: !settings.webcam.mirror })}
                  className={`w-9 h-5 rounded-full transition-colors p-0.5 cursor-pointer ${
                    settings.webcam.mirror ? 'bg-[#2563EB]' : 'bg-slate-300 dark:bg-white/15'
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
                <div className="flex justify-between text-xs text-slate-500 dark:text-[#9A9AA3]">
                  <span>Overlay Size</span>
                  <span className="font-mono tabular-nums">{settings.webcam.sizePercent}%</span>
                </div>
                <input
                  type="range"
                  min={12}
                  max={32}
                  value={settings.webcam.sizePercent}
                  onChange={(e) => onUpdateWebcam({ sizePercent: Number(e.target.value) })}
                  className="w-full accent-[#2563EB]"
                />
              </label>

              <p className="text-xs text-slate-500 dark:text-[#9A9AA3]">
                Drag the webcam bubble in the preview before or during recording (switch Annotation tool to Pointer).
              </p>
            </div>
          )}
        </div>
      </aside>
      )}
    </div>
  );
}
