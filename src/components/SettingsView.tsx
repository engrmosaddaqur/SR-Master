import { Moon, RotateCcw, Sun } from 'lucide-react';
import type { AppSettings, CountdownOption, FrameRatePreset, OrientationPreset, ResolutionPreset, VideoQualityPreset } from '../types';

interface SettingsViewProps {
  settings: AppSettings;
  onUpdateSettings: (patch: Partial<AppSettings>) => void;
  onUpdateHotkeys: (patch: Partial<AppSettings['hotkeys']>) => void;
  onResetDefaults: () => void;
}

export function SettingsView({
  settings,
  onUpdateSettings,
  onUpdateHotkeys,
  onResetDefaults,
}: SettingsViewProps) {
  return (
    <div className="max-w-4xl space-y-6">
      {/* Appearance & Language */}
      <section className="rounded-2xl border border-slate-200 dark:border-[#3A3A3D] bg-white dark:bg-[#262629] p-6 space-y-5">
        <h2 className="text-base font-semibold text-slate-900 dark:text-[#F5F5F7]">Appearance & Preferences</h2>
        <div className="grid grid-cols-1 sm:grid-cols-2 gap-5">
          <div className="space-y-2">
            <span className="text-xs font-medium text-slate-600 dark:text-[#9A9AA3]">Interface Theme</span>
            <div className="grid grid-cols-2 gap-2">
              <button
                type="button"
                onClick={() => onUpdateSettings({ theme: 'dark' })}
                className={`inline-flex items-center justify-center gap-2 py-2.5 rounded-xl border text-xs font-medium transition-colors cursor-pointer ${
                  settings.theme === 'dark'
                    ? 'border-[#2563EB] bg-[#2563EB]/10 text-[#2563EB]'
                    : 'border-slate-200 dark:border-[#3A3A3D] text-slate-600 dark:text-[#9A9AA3]'
                }`}
              >
                <Moon className="w-3.5 h-3.5" />
                Dark Mode
              </button>
              <button
                type="button"
                onClick={() => onUpdateSettings({ theme: 'light' })}
                className={`inline-flex items-center justify-center gap-2 py-2.5 rounded-xl border text-xs font-medium transition-colors cursor-pointer ${
                  settings.theme === 'light'
                    ? 'border-[#2563EB] bg-[#2563EB]/10 text-[#2563EB]'
                    : 'border-slate-200 dark:border-[#3A3A3D] text-slate-600 dark:text-[#9A9AA3]'
                }`}
              >
                <Sun className="w-3.5 h-3.5" />
                Light Mode
              </button>
            </div>
          </div>

          <label className="block space-y-2">
            <span className="text-xs font-medium text-slate-600 dark:text-[#9A9AA3]">Language</span>
            <select
              value={settings.language}
              onChange={(e) => onUpdateSettings({ language: e.target.value })}
              className="w-full rounded-xl border border-slate-200 dark:border-[#3A3A3D] bg-slate-50 dark:bg-[#323236] px-3 py-2.5 text-xs text-slate-900 dark:text-[#F5F5F7]"
            >
              <option>English (US)</option>
              <option>English (UK)</option>
              <option>Urdu (UR)</option>
              <option>Arabic (AR)</option>
              <option>Spanish (ES)</option>
              <option>German (DE)</option>
            </select>
          </label>
        </div>
      </section>

      {/* Default Video Settings */}
      <section className="rounded-2xl border border-slate-200 dark:border-[#3A3A3D] bg-white dark:bg-[#262629] p-6 space-y-5">
        <h2 className="text-base font-semibold text-slate-900 dark:text-[#F5F5F7]">Video Defaults</h2>
        <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-3 gap-4">
          <label className="block space-y-1.5">
            <span className="text-xs text-slate-500 dark:text-[#9A9AA3]">Default Resolution</span>
            <select
              value={settings.resolution}
              onChange={(e) => onUpdateSettings({ resolution: e.target.value as ResolutionPreset })}
              className="w-full rounded-lg border border-slate-200 dark:border-[#3A3A3D] bg-slate-50 dark:bg-[#323236] px-3 py-2 text-xs text-slate-900 dark:text-[#F5F5F7]"
            >
              <option value="480p">480p</option>
              <option value="720p">720p</option>
              <option value="1080p">1080p</option>
              <option value="1440p">1440p</option>
              <option value="4k">4K UHD</option>
            </select>
          </label>

          <label className="block space-y-1.5">
            <span className="text-xs text-slate-500 dark:text-[#9A9AA3]">Frame Rate</span>
            <select
              value={settings.frameRate}
              onChange={(e) => onUpdateSettings({ frameRate: Number(e.target.value) as FrameRatePreset })}
              className="w-full rounded-lg border border-slate-200 dark:border-[#3A3A3D] bg-slate-50 dark:bg-[#323236] px-3 py-2 text-xs text-slate-900 dark:text-[#F5F5F7]"
            >
              <option value={15}>15 FPS</option>
              <option value={24}>24 FPS</option>
              <option value={30}>30 FPS</option>
              <option value={60}>60 FPS</option>
            </select>
          </label>

          <label className="block space-y-1.5">
            <span className="text-xs text-slate-500 dark:text-[#9A9AA3]">Video Quality</span>
            <select
              value={settings.videoQuality}
              onChange={(e) => onUpdateSettings({ videoQuality: e.target.value as VideoQualityPreset })}
              className="w-full rounded-lg border border-slate-200 dark:border-[#3A3A3D] bg-slate-50 dark:bg-[#323236] px-3 py-2 text-xs text-slate-900 dark:text-[#F5F5F7]"
            >
              <option value="low">Small (~1.2 Mbps · Tiny files)</option>
              <option value="medium">Balanced (~2.5 Mbps · Sharp & small)</option>
              <option value="high">High (~4 Mbps · Crisp studio)</option>
              <option value="ultra">Ultra (~7.5 Mbps · Max detail)</option>
            </select>
          </label>

          <label className="block space-y-1.5">
            <span className="text-xs text-slate-500 dark:text-[#9A9AA3]">Container Preference</span>
            <select
              value={settings.preferredFormat}
              onChange={(e) => onUpdateSettings({ preferredFormat: e.target.value as AppSettings['preferredFormat'] })}
              className="w-full rounded-lg border border-slate-200 dark:border-[#3A3A3D] bg-slate-50 dark:bg-[#323236] px-3 py-2 text-xs text-slate-900 dark:text-[#F5F5F7]"
            >
              <option value="auto">Auto (AV1 / VP9 Smallest)</option>
              <option value="mp4">Prefer MP4 (HEVC / H.264)</option>
              <option value="webm">Prefer WebM (AV1 / VP9)</option>
            </select>
          </label>

          <label className="block space-y-1.5">
            <span className="text-xs text-slate-500 dark:text-[#9A9AA3]">Orientation</span>
            <select
              value={settings.orientation}
              onChange={(e) => onUpdateSettings({ orientation: e.target.value as OrientationPreset })}
              className="w-full rounded-lg border border-slate-200 dark:border-[#3A3A3D] bg-slate-50 dark:bg-[#323236] px-3 py-2 text-xs text-slate-900 dark:text-[#F5F5F7]"
            >
              <option value="auto">Auto</option>
              <option value="landscape">Landscape</option>
              <option value="portrait">Portrait</option>
            </select>
          </label>

          <label className="block space-y-1.5">
            <span className="text-xs text-slate-500 dark:text-[#9A9AA3]">Countdown</span>
            <select
              value={settings.countdown}
              onChange={(e) => onUpdateSettings({ countdown: Number(e.target.value) as CountdownOption })}
              className="w-full rounded-lg border border-slate-200 dark:border-[#3A3A3D] bg-slate-50 dark:bg-[#323236] px-3 py-2 text-xs text-slate-900 dark:text-[#F5F5F7]"
            >
              <option value={0}>Off</option>
              <option value={3}>3 seconds</option>
              <option value={5}>5 seconds</option>
              <option value={10}>10 seconds</option>
            </select>
          </label>

          <label className="block space-y-1.5">
            <span className="text-xs text-slate-500 dark:text-[#9A9AA3]">Auto-Stop Recording</span>
            <select
              value={settings.autoStopMinutes}
              onChange={(e) => onUpdateSettings({ autoStopMinutes: Number(e.target.value) })}
              className="w-full rounded-lg border border-slate-200 dark:border-[#3A3A3D] bg-slate-50 dark:bg-[#323236] px-3 py-2 text-xs text-slate-900 dark:text-[#F5F5F7]"
            >
              <option value={0}>Off</option>
              <option value={5}>5 minutes</option>
              <option value={15}>15 minutes</option>
              <option value={30}>30 minutes</option>
              <option value={60}>60 minutes</option>
            </select>
          </label>

          <label className="block space-y-1.5">
            <span className="text-xs text-slate-500 dark:text-[#9A9AA3]">Auto-Delete Old Captures</span>
            <select
              value={settings.autoCleanupDays}
              onChange={(e) => onUpdateSettings({ autoCleanupDays: Number(e.target.value) })}
              className="w-full rounded-lg border border-slate-200 dark:border-[#3A3A3D] bg-slate-50 dark:bg-[#323236] px-3 py-2 text-xs text-slate-900 dark:text-[#F5F5F7]"
            >
              <option value={0}>Off</option>
              <option value={7}>Older than 7 days</option>
              <option value={14}>Older than 14 days</option>
              <option value={30}>Older than 30 days</option>
            </select>
          </label>
        </div>

        <div className="pt-2 space-y-3 border-t border-slate-100 dark:border-white/5">
          {[
            {
              key: 'showCursor' as const,
              label: 'Show mouse cursor during screen capture',
              hint: 'Supported on desktop browsers and native Windows build.',
            },
            {
              key: 'noiseSuppression' as const,
              label: 'Audio noise suppression & loudness balancing',
              hint: 'Applies browser noise suppression, echo cancellation, and auto gain.',
            },
            {
              key: 'autoSave' as const,
              label: 'Auto-save recordings to local library',
              hint: 'Stores files privately inside your browser IndexedDB.',
            },
            {
              key: 'autoDownload' as const,
              label: 'Also trigger automatic file download when stopped',
              hint: 'Saves a copy directly to your system Downloads folder.',
            },
          ].map((opt) => (
            <div key={opt.key} className="flex items-center justify-between gap-4">
              <div>
                <div className="text-xs font-medium text-slate-900 dark:text-[#F5F5F7]">{opt.label}</div>
                <div className="text-[11px] text-slate-500 dark:text-[#9A9AA3]">{opt.hint}</div>
              </div>
              <button
                type="button"
                role="switch"
                aria-checked={settings[opt.key]}
                onClick={() => onUpdateSettings({ [opt.key]: !settings[opt.key] })}
                className={`w-10 h-5 rounded-full transition-colors p-0.5 shrink-0 cursor-pointer ${
                  settings[opt.key] ? 'bg-[#2563EB]' : 'bg-slate-300 dark:bg-white/15'
                }`}
              >
                <span
                  className={`block w-4 h-4 rounded-full bg-white transition-transform ${
                    settings[opt.key] ? 'translate-x-5' : 'translate-x-0'
                  }`}
                />
              </button>
            </div>
          ))}
        </div>

        <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
          <label className="block space-y-1.5">
            <span className="text-xs text-slate-500 dark:text-[#9A9AA3]">Default Filename Prefix</span>
            <input
              type="text"
              value={settings.fileNamePrefix}
              onChange={(e) => onUpdateSettings({ fileNamePrefix: e.target.value })}
              className="w-full rounded-lg border border-slate-200 dark:border-[#3A3A3D] bg-slate-50 dark:bg-[#323236] px-3 py-2 text-xs font-mono text-slate-900 dark:text-[#F5F5F7]"
            />
          </label>

          <label className="block space-y-1.5">
            <span className="text-xs text-slate-500 dark:text-[#9A9AA3]">Corner Watermark Text (Optional)</span>
            <input
              type="text"
              value={settings.watermarkText}
              placeholder="e.g. SR Master · Mosaddaq"
              onChange={(e) => onUpdateSettings({ watermarkText: e.target.value })}
              className="w-full rounded-lg border border-slate-200 dark:border-[#3A3A3D] bg-slate-50 dark:bg-[#323236] px-3 py-2 text-xs text-slate-900 dark:text-[#F5F5F7]"
            />
          </label>
        </div>
      </section>

      {/* Hotkeys */}
      <section className="rounded-2xl border border-slate-200 dark:border-[#3A3A3D] bg-white dark:bg-[#262629] p-6 space-y-4">
        <div>
          <h2 className="text-base font-semibold text-slate-900 dark:text-[#F5F5F7]">Keyboard Shortcuts</h2>
          <p className="text-xs text-slate-500 dark:text-[#9A9AA3] mt-0.5">
            Active while SR Master Web Studio is focused. Native Windows build registers these globally OS-wide.
          </p>
        </div>
        <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
          {([
            ['startStop', 'Start / Stop Recording'],
            ['pauseResume', 'Pause / Resume'],
            ['screenshot', 'Capture Screenshot'],
            ['muteMic', 'Mute / Unmute Mic'],
          ] as const).map(([key, label]) => (
            <label key={key} className="block space-y-1">
              <span className="text-xs text-slate-500 dark:text-[#9A9AA3]">{label}</span>
              <input
                type="text"
                value={settings.hotkeys[key]}
                onChange={(e) => onUpdateHotkeys({ [key]: e.target.value })}
                className="w-full rounded-lg border border-slate-200 dark:border-[#3A3A3D] bg-slate-50 dark:bg-[#323236] px-3 py-2 text-xs font-mono text-slate-900 dark:text-[#F5F5F7]"
              />
            </label>
          ))}
        </div>
      </section>

      {/* Privacy & Reset */}
      <section className="rounded-2xl border border-slate-200 dark:border-[#3A3A3D] bg-white dark:bg-[#262629] p-6 flex flex-col sm:flex-row sm:items-center sm:justify-between gap-4">
        <div>
          <h2 className="text-sm font-semibold text-slate-900 dark:text-[#F5F5F7]">Privacy & Local Storage</h2>
          <p className="text-xs text-slate-500 dark:text-[#9A9AA3] mt-1 max-w-lg">
            All recordings, audio tracks, and screenshots stay strictly on your device. SR Master never uploads media to external servers.
          </p>
        </div>
        <button
          type="button"
          onClick={onResetDefaults}
          className="inline-flex items-center justify-center gap-2 px-4 py-2.5 rounded-xl border border-slate-200 dark:border-[#3A3A3D] hover:bg-slate-100 dark:hover:bg-[#323236] text-xs font-medium text-slate-800 dark:text-[#F5F5F7] whitespace-nowrap cursor-pointer shrink-0"
        >
          <RotateCcw className="w-3.5 h-3.5" />
          Reset to Defaults
        </button>
      </section>
    </div>
  );
}
