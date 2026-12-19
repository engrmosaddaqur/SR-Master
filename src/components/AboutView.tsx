import { getSupportedCodecs } from '../utils/format';

const APP_ICON_SRC = '/src/assets/images/sr_master_app_icon_1797699405074.jpg';

export function AboutView() {
  const codecs = getSupportedCodecs();
  const hasDisplayMedia = typeof navigator !== 'undefined' && typeof navigator.mediaDevices?.getDisplayMedia === 'function';
  const hasUserMedia = typeof navigator !== 'undefined' && typeof navigator.mediaDevices?.getUserMedia === 'function';
  const hasMediaRecorder = typeof MediaRecorder !== 'undefined';

  return (
    <div className="max-w-4xl space-y-6">
      <section className="rounded-2xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#191D24] p-6 sm:p-8 flex flex-col sm:flex-row items-start sm:items-center gap-6">
        <img
          src={APP_ICON_SRC}
          alt="SR Master icon"
          referrerPolicy="no-referrer"
          className="w-20 h-20 rounded-2xl border border-slate-200 dark:border-white/10 shrink-0"
        />
        <div>
          <h2 className="text-2xl font-bold text-slate-900 dark:text-[#F4F5F7]">SR Master</h2>
          <p className="mt-1 text-sm text-slate-600 dark:text-[#A3AAB5]">
            Professional screen recording, audio mixing, screenshot capture, and cross-platform Android & Windows studio.
          </p>
          <div className="mt-3 flex flex-wrap items-center gap-x-2 text-xs text-slate-500 dark:text-[#A3AAB5]">
            <span>Version 1.0.0</span>
            <span aria-hidden="true">·</span>
            <span>Developer: Mosaddaq</span>
            <span aria-hidden="true">·</span>
            <span>Local-First Privacy Architecture</span>
          </div>
        </div>
      </section>

      <section className="rounded-2xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#191D24] p-6 space-y-4">
        <h3 className="text-sm font-semibold text-slate-900 dark:text-[#F4F5F7]">Detected Browser Capabilities</h3>
        <div className="grid grid-cols-1 sm:grid-cols-3 gap-4 text-xs">
          <div className="rounded-xl bg-slate-50 dark:bg-[#222833] p-4">
            <div className="text-slate-500 dark:text-[#A3AAB5]">Screen Capture API</div>
            <div className="mt-1 font-semibold text-slate-900 dark:text-[#F4F5F7]">
              {hasDisplayMedia ? 'Supported (getDisplayMedia)' : 'Unavailable in this browser'}
            </div>
          </div>
          <div className="rounded-xl bg-slate-50 dark:bg-[#222833] p-4">
            <div className="text-slate-500 dark:text-[#A3AAB5]">Mic & Camera API</div>
            <div className="mt-1 font-semibold text-slate-900 dark:text-[#F4F5F7]">
              {hasUserMedia ? 'Supported (getUserMedia)' : 'Unavailable in this browser'}
            </div>
          </div>
          <div className="rounded-xl bg-slate-50 dark:bg-[#222833] p-4">
            <div className="text-slate-500 dark:text-[#A3AAB5]">Encoder Engine</div>
            <div className="mt-1 font-semibold text-slate-900 dark:text-[#F4F5F7]">
              {hasMediaRecorder ? `${codecs.video.length} video / ${codecs.audio.length} audio codecs` : 'Unavailable'}
            </div>
          </div>
        </div>

        {codecs.video.length > 0 && (
          <div className="pt-2">
            <div className="text-xs text-slate-500 dark:text-[#A3AAB5] mb-2">Supported Video Codecs</div>
            <div className="flex flex-wrap gap-2 text-[11px] font-mono text-slate-700 dark:text-[#F4F5F7]">
              {codecs.video.map((c) => (
                <span key={c.mimeType} className="px-2.5 py-1 rounded-lg bg-slate-100 dark:bg-[#222833]">
                  {c.label}
                </span>
              ))}
            </div>
          </div>
        )}
      </section>

      <section className="rounded-2xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#191D24] p-6 space-y-3 text-xs text-slate-600 dark:text-[#A3AAB5] leading-relaxed">
        <h3 className="text-sm font-semibold text-slate-900 dark:text-[#F4F5F7]">Platform Scope & Known Limitations</h3>
        <p>
          <strong>Web Studio (this running app):</strong> Uses genuine browser capture APIs (<span className="font-mono">getDisplayMedia</span>, <span className="font-mono">getUserMedia</span>, Web Audio API mixer, Canvas webcam compositor, and <span className="font-mono">MediaRecorder</span>) with local IndexedDB storage. Recording formats depend on your browser (MP4/H.264 on Chromium/Safari where enabled, VP9/WebM everywhere).
        </p>
        <p>
          <strong>Android APK & Windows EXE:</strong> Global OS hotkeys, background foreground-service recording, arbitrary desktop pixel regions, MediaStore scoped storage, and Inno Setup installers require compiling the native Kotlin and C#/.NET projects located in the <strong>Builds</strong> tab using GitHub Actions.
        </p>
      </section>
    </div>
  );
}
