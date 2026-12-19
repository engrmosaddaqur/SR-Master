import { useState } from 'react';
import JSZip from 'jszip';
import { Check, Copy, Download, FileCode2, FolderArchive, GitBranch, MonitorSmartphone } from 'lucide-react';
import { NATIVE_BLUEPRINT_FILES } from '../data/nativeBlueprints';
import type { BlueprintFile } from '../types';
import { triggerDownload } from '../utils/format';

interface BlueprintsViewProps {
  onNotice: (msg: string) => void;
  onError: (msg: string) => void;
}

const PLATFORM_LABELS: Record<BlueprintFile['platform'], string> = {
  docs: 'Documentation',
  github: 'GitHub Actions',
  android: 'Android (Kotlin)',
  windows: 'Windows (.NET)',
  shared: 'Shared Schema',
};

export function BlueprintsView({ onNotice, onError }: BlueprintsViewProps) {
  const [platformFilter, setPlatformFilter] = useState<'all' | BlueprintFile['platform']>('all');
  const [selectedPath, setSelectedPath] = useState<string>(NATIVE_BLUEPRINT_FILES[0].path);
  const [copied, setCopied] = useState(false);
  const [zipping, setZipping] = useState(false);

  const visibleFiles =
    platformFilter === 'all'
      ? NATIVE_BLUEPRINT_FILES
      : NATIVE_BLUEPRINT_FILES.filter((f) => f.platform === platformFilter);

  const activeFile =
    NATIVE_BLUEPRINT_FILES.find((f) => f.path === selectedPath) || visibleFiles[0] || NATIVE_BLUEPRINT_FILES[0];

  const handleCopy = async () => {
    try {
      await navigator.clipboard.writeText(activeFile.content);
      setCopied(true);
      onNotice(`Copied ${activeFile.path}`);
      setTimeout(() => setCopied(false), 1800);
    } catch {
      onError('Clipboard access blocked. Select and copy manually.');
    }
  };

  const handleDownloadFile = () => {
    const fileName = activeFile.path.split('/').pop() || 'file.txt';
    triggerDownload(new Blob([activeFile.content], { type: 'text/plain;charset=utf-8' }), fileName);
  };

  const handleDownloadRepoZip = async () => {
    setZipping(true);
    try {
      const zip = new JSZip();
      for (const file of NATIVE_BLUEPRINT_FILES) {
        zip.file(file.path, file.content);
      }

      // Include the generated SR Master brand icon in assets/icons/
      try {
        const res = await fetch('/src/assets/images/sr_master_app_icon_1797699405074.jpg');
        if (res.ok) {
          const iconBlob = await res.blob();
          zip.file('assets/icons/sr-master-icon.jpg', iconBlob);
        }
      } catch {
        // Proceed without icon if unavailable
      }

      const blob = await zip.generateAsync({ type: 'blob' });
      triggerDownload(blob, 'SR-Master-v1.0.0-repo.zip');
      onNotice('Downloaded SR-Master-v1.0.0-repo.zip with Android, Windows & GitHub Actions files.');
    } catch {
      onError('Failed to bundle repository ZIP archive.');
    } finally {
      setZipping(false);
    }
  };

  return (
    <div className="space-y-6">
      {/* Header Banner */}
      <section className="rounded-2xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#191D24] p-6 flex flex-col lg:flex-row lg:items-center lg:justify-between gap-5">
        <div className="flex items-start gap-4">
          <div className="w-11 h-11 rounded-xl bg-[#6C63FF]/15 text-[#6C63FF] flex items-center justify-center shrink-0">
            <MonitorSmartphone className="w-5 h-5" />
          </div>
          <div>
            <h2 className="text-xl font-bold text-slate-900 dark:text-[#F4F5F7]">
              Android, Windows & GitHub Actions Builds
            </h2>
            <p className="mt-1 text-sm text-slate-600 dark:text-[#A3AAB5] max-w-2xl">
              Inspect, copy, or export the native Kotlin (<span className="font-mono text-xs">MediaProjection</span>) Android project, C#/.NET Windows desktop project, Inno Setup EXE script, and automated GitHub Actions workflows.
            </p>
          </div>
        </div>

        <button
          type="button"
          disabled={zipping}
          onClick={handleDownloadRepoZip}
          className="inline-flex items-center justify-center gap-2 px-5 py-3 rounded-xl bg-[#6C63FF] hover:bg-[#5B52EE] text-white text-sm font-semibold transition-colors whitespace-nowrap shrink-0 cursor-pointer disabled:opacity-60"
        >
          <FolderArchive className="w-4 h-4" />
          {zipping ? 'Bundling ZIP…' : 'Download Full Repo ZIP'}
        </button>
      </section>

      {/* Platform Filter Tabs */}
      <div className="flex flex-wrap items-center gap-1.5 p-1 rounded-xl bg-slate-200/70 dark:bg-[#191D24] border border-slate-200 dark:border-white/10 w-fit">
        {(['all', 'android', 'windows', 'github', 'shared', 'docs'] as const).map((plat) => (
          <button
            key={plat}
            type="button"
            onClick={() => setPlatformFilter(plat)}
            className={`px-3.5 py-1.5 rounded-lg text-xs font-medium transition-colors whitespace-nowrap cursor-pointer ${
              platformFilter === plat
                ? 'bg-white dark:bg-[#222833] text-slate-900 dark:text-[#F4F5F7] shadow-sm'
                : 'text-slate-600 dark:text-[#A3AAB5] hover:text-slate-900 dark:hover:text-[#F4F5F7]'
            }`}
          >
            {plat === 'all' ? 'All Files' : PLATFORM_LABELS[plat]}
          </button>
        ))}
      </div>

      {/* File Explorer + Code Viewer */}
      <div className="grid grid-cols-1 lg:grid-cols-12 gap-5 items-start">
        <div className="lg:col-span-4 rounded-2xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#191D24] overflow-hidden">
          <div className="px-4 py-3 border-b border-slate-200 dark:border-white/10 text-xs font-semibold text-slate-600 dark:text-[#A3AAB5] flex items-center gap-2">
            <GitBranch className="w-3.5 h-3.5" />
            Repository Files ({visibleFiles.length})
          </div>
          <div className="divide-y divide-slate-100 dark:divide-white/5">
            {visibleFiles.map((file) => {
              const selected = activeFile.path === file.path;
              return (
                <button
                  key={file.path}
                  type="button"
                  onClick={() => setSelectedPath(file.path)}
                  className={`w-full px-4 py-3 text-left transition-colors cursor-pointer ${
                    selected
                      ? 'bg-[#6C63FF]/10 text-[#6C63FF]'
                      : 'hover:bg-slate-50 dark:hover:bg-[#222833]/70 text-slate-800 dark:text-[#F4F5F7]'
                  }`}
                >
                  <div className="flex items-center gap-2 min-w-0">
                    <FileCode2 className="w-3.5 h-3.5 shrink-0 opacity-75" />
                    <span className="font-mono text-xs truncate">{file.path}</span>
                  </div>
                  <div className="mt-1 text-[11px] text-slate-500 dark:text-[#A3AAB5] truncate">
                    {PLATFORM_LABELS[file.platform]}
                  </div>
                </button>
              );
            })}
          </div>
        </div>

        <div className="lg:col-span-8 rounded-2xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#191D24] overflow-hidden">
          <div className="px-5 py-3.5 border-b border-slate-200 dark:border-white/10 flex flex-wrap items-center justify-between gap-3">
            <div className="min-w-0">
              <div className="font-mono text-xs font-semibold text-slate-900 dark:text-[#F4F5F7] truncate">
                {activeFile.path}
              </div>
              <div className="text-[11px] text-slate-500 dark:text-[#A3AAB5] mt-0.5">
                {activeFile.description}
              </div>
            </div>
            <div className="flex items-center gap-2 shrink-0">
              <button
                type="button"
                onClick={handleCopy}
                className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg bg-slate-100 hover:bg-slate-200 dark:bg-[#222833] dark:hover:bg-[#2A3240] text-slate-800 dark:text-[#F4F5F7] text-xs font-medium cursor-pointer"
              >
                {copied ? <Check className="w-3.5 h-3.5 text-[#00C9A7]" /> : <Copy className="w-3.5 h-3.5" />}
                {copied ? 'Copied' : 'Copy'}
              </button>
              <button
                type="button"
                onClick={handleDownloadFile}
                className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg bg-[#6C63FF] hover:bg-[#5B52EE] text-white text-xs font-medium cursor-pointer"
              >
                <Download className="w-3.5 h-3.5" />
                Save File
              </button>
            </div>
          </div>
          <pre className="p-5 overflow-x-auto text-xs leading-relaxed font-mono bg-[#0D0F14] text-[#E6E9EF] max-h-[540px] overflow-y-auto">
            <code>{activeFile.content}</code>
          </pre>
        </div>
      </div>
    </div>
  );
}
