import { useCallback, useEffect, useRef, useState } from 'react';

interface DocumentPiPAPI {
  requestWindow: (options?: { width?: number; height?: number }) => Promise<Window>;
  window?: Window | null;
}

function getDocumentPiP(): DocumentPiPAPI | null {
  if (typeof window === 'undefined') return null;
  const api = (window as Window & { documentPictureInPicture?: DocumentPiPAPI }).documentPictureInPicture;
  return api && typeof api.requestWindow === 'function' ? api : null;
}

function copyStylesToWindow(targetWin: Window): void {
  const targetDoc = targetWin.document;
  targetDoc.head.innerHTML = '';
  for (const sheet of Array.from(document.styleSheets)) {
    try {
      const rules = Array.from(sheet.cssRules)
        .map((r) => r.cssText)
        .join('\n');
      const style = targetDoc.createElement('style');
      style.textContent = rules;
      targetDoc.head.appendChild(style);
    } catch {
      if (sheet.href) {
        const link = targetDoc.createElement('link');
        link.rel = 'stylesheet';
        link.href = sheet.href;
        targetDoc.head.appendChild(link);
      }
    }
  }
  if (document.documentElement.classList.contains('dark')) {
    targetDoc.documentElement.classList.add('dark');
  } else {
    targetDoc.documentElement.classList.remove('dark');
  }
  targetDoc.title = 'SR Master Controls';
  targetDoc.body.style.margin = '0';
  targetDoc.body.style.background = '#111318';
  targetDoc.body.style.color = '#F4F5F7';
  targetDoc.body.style.overflow = 'hidden';
}

/**
 * Manages a real Document Picture-in-Picture always-on-top mini control bar
 * so teachers can pause, stop, zoom, and switch tools from another tab or app
 * without keeping SR Master inside the recorded display surface.
 */
export function useFloatingPip() {
  const pipWindowRef = useRef<Window | null>(null);
  const [pipContainer, setPipContainer] = useState<HTMLElement | null>(null);
  const isSupported = Boolean(getDocumentPiP());

  const closePip = useCallback(() => {
    if (pipWindowRef.current && !pipWindowRef.current.closed) {
      try {
        pipWindowRef.current.close();
      } catch {
        // ignore
      }
    }
    pipWindowRef.current = null;
    setPipContainer(null);
  }, []);

  const openPip = useCallback(async (): Promise<boolean> => {
    const api = getDocumentPiP();
    if (!api) return false;
    if (pipWindowRef.current && !pipWindowRef.current.closed) {
      pipWindowRef.current.focus();
      return true;
    }
    try {
      const pipWin = await api.requestWindow({ width: 420, height: 146 });
      copyStylesToWindow(pipWin);
      const mount = pipWin.document.createElement('div');
      mount.id = 'sr-master-pip-root';
      pipWin.document.body.innerHTML = '';
      pipWin.document.body.appendChild(mount);

      pipWin.addEventListener('pagehide', () => {
        pipWindowRef.current = null;
        setPipContainer(null);
      });

      pipWindowRef.current = pipWin;
      setPipContainer(mount);
      return true;
    } catch {
      return false;
    }
  }, []);

  useEffect(() => {
    return () => {
      closePip();
    };
  }, [closePip]);

  return {
    isSupported,
    isOpen: Boolean(pipContainer),
    pipContainer,
    openPip,
    closePip,
  };
}
