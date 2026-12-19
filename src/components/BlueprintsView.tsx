import { useEffect, useState } from 'react';
import JSZip from 'jszip';
import {
  Check,
  Copy,
  Download,
  ExternalLink,
  FileCode2,
  FolderArchive,
  GitBranch,
  Monitor,
  MonitorSmartphone,
  PackageCheck,
  RefreshCw,
  Smartphone,
} from 'lucide-react';
import { NATIVE_BLUEPRINT_FILES } from '../data/nativeBlueprints';
import type { BlueprintFile } from '../types';
import { formatBytes, triggerDownload } from '../utils/format';

interface GitHubReleaseAsset {
  id: number;
  name: string;
  size: number;
  download_count: number;
  browser_download_url: string;
}

interface GitHubReleaseInfo {
  tag_name: string;
  html_url: string;
  published_at: string;
  assets: GitHubReleaseAsset[];
}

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

const REPO_STORAGE_KEY = 'sr_master_github_repo';

function normalizeRepoSlug(raw: string): string {
  return raw
    .trim()
    .replace(/^https?:\/\/github\.com\//i, '')
    .replace(/\.git$/i, '')
    .replace(/^\/+|\/+$/g, '');
}

export function BlueprintsView({ onNotice, onError }: BlueprintsViewProps) {
  const [platformFilter, setPlatformFilter] = useState<'all' | BlueprintFile['platform']>('all');
  const [selectedPath, setSelectedPath] = useState<string>(NATIVE_BLUEPRINT_FILES[0].path);
  const [copied, setCopied] = useState(false);
  const [zipping, setZipping] = useState(false);
  const [checkingRelease, setCheckingRelease] = useState(false);
  const [releaseInfo, setReleaseInfo] = useState<GitHubReleaseInfo | null>(null);
  const [releaseError, setReleaseError] = useState<string | null>(null);
  const [repoInput, setRepoInput] = useState<string>(() => {
    try {
      return localStorage.getItem(REPO_STORAGE_KEY) || '';
    } catch {
      return '';
    }
  });

  useEffect(() => {
    try {
      localStorage.setItem(REPO_STORAGE_KEY, repoInput);
    } catch {
      // ignore storage restrictions
    }
  }, [repoInput]);

  const repoSlug = normalizeRepoSlug(repoInput);
  const isValidRepo = /^[A-Za-z0-9_.-]+\/[A-Za-z0-9_.-]+$/.test(repoSlug);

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
      onNotice('Downloaded complete SR-Master-v1.0.0-repo.zip ready for GitHub Actions.');
    } catch {
      onError('Failed to bundle repository ZIP archive.');
    } finally {
      setZipping(false);
    }
  };

  const copyTagCommand = async () => {
    try {
      await navigator.clipboard.writeText('git tag v1.0.0 && git push origin v1.0.0');
      onNotice('Copied release tag command.');
    } catch {
      onError('Could not copy command.');
    }
  };

  const handleCheckLatestRelease = async () => {
    if (!isValidRepo) return;
    setCheckingRelease(true);
    setReleaseError(null);
    try {
      const res = await fetch(`https://api.github.com/repos/${repoSlug}/releases/latest`, {
        headers: { Accept: 'application/vnd.github+json' },
      });
      if (res.status === 404) {
        setReleaseInfo(null);
        setReleaseError('No published release found yet. Run the "Release APK & EXE" workflow in GitHub Actions first.');
        return;
      }
      if (!res.ok) {
        setReleaseInfo(null);
        setReleaseError(`GitHub returned status ${res.status}. Private repos must be downloaded directly from GitHub Actions.`);
        return;
      }
      const data = (await res.json()) as GitHubReleaseInfo;
      setReleaseInfo(data);
      const count = data.assets?.length || 0;
      onNotice(`Loaded release ${data.tag_name} with ${count} downloadable file${count === 1 ? '' : 's'}.`);
    } catch {
      setReleaseInfo(null);
      setReleaseError('Could not reach GitHub API. Check your internet connection or repository name.');
    } finally {
      setCheckingRelease(false);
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
              Downloadable APK & EXE Builds (GitHub Actions)
            </h2>
            <p className="mt-1 text-sm text-slate-600 dark:text-[#A3AAB5] max-w-2xl">
              The complete native Android Kotlin project, Windows .NET 8 WPF project, Inno Setup installer, and three GitHub Actions workflows live directly in this repository—ready to compile downloadable <span className="font-mono text-xs">.apk</span> and <span className="font-mono text-xs">.exe</span> installers.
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

      {/* Build Targets Overview Cards */}
      <section className="grid grid-cols-1 md:grid-cols-3 gap-4">
        <div className="rounded-2xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#191D24] p-5 space-y-2.5">
          <div className="flex items-center justify-between">
            <div className="w-9 h-9 rounded-lg bg-[#00C9A7]/15 text-[#008C74] dark:text-[#00C9A7] flex items-center justify-center">
              <Smartphone className="w-4 h-4" />
            </div>
            <span className="text-[11px] font-mono text-slate-500 dark:text-[#A3AAB5]">ubuntu-latest</span>
          </div>
          <h3 className="text-sm font-semibold text-slate-900 dark:text-[#F4F5F7]">Android APK</h3>
          <p className="text-xs text-slate-600 dark:text-[#A3AAB5]">
            Builds with Gradle 8.9, JDK 17, and Android API 35 with optional keystore signing and SHA-256 checksums.
          </p>
          <div className="pt-1 font-mono text-[11px] text-[#008C74] dark:text-[#00C9A7] truncate">
            SR-Master-v1.0.0-android-*.apk
          </div>
        </div>

        <div className="rounded-2xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#191D24] p-5 space-y-2.5">
          <div className="flex items-center justify-between">
            <div className="w-9 h-9 rounded-lg bg-[#6C63FF]/15 text-[#6C63FF] flex items-center justify-center">
              <Monitor className="w-4 h-4" />
            </div>
            <span className="text-[11px] font-mono text-slate-500 dark:text-[#A3AAB5]">windows-latest</span>
          </div>
          <h3 className="text-sm font-semibold text-slate-900 dark:text-[#F4F5F7]">Windows Setup & Portable EXE</h3>
          <p className="text-xs text-slate-600 dark:text-[#A3AAB5]">
            Publishes self-contained .NET 8 x64 binaries, compiles the Inno Setup 6 installer, and packages a standalone single-file EXE.
          </p>
          <div className="pt-1 font-mono text-[11px] text-[#6C63FF] truncate">
            SRMaster-Setup-1.0.0.exe · Portable
          </div>
        </div>

        <div className="rounded-2xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#191D24] p-5 space-y-2.5">
          <div className="flex items-center justify-between">
            <div className="w-9 h-9 rounded-lg bg-[#FF4545]/15 text-[#FF4545] flex items-center justify-center">
              <PackageCheck className="w-4 h-4" />
            </div>
            <span className="text-[11px] font-mono text-slate-500 dark:text-[#A3AAB5]">release.yml</span>
          </div>
          <h3 className="text-sm font-semibold text-slate-900 dark:text-[#F4F5F7]">All-in-One GitHub Release</h3>
          <p className="text-xs text-slate-600 dark:text-[#A3AAB5]">
            Runs Android and Windows builds in parallel and publishes direct downloadable APK & EXE links on your Releases page.
          </p>
          <button
            type="button"
            onClick={copyTagCommand}
            className="pt-1 inline-flex items-center gap-1.5 font-mono text-[11px] text-slate-700 dark:text-[#F4F5F7] hover:text-[#6C63FF] cursor-pointer"
          >
            <Copy className="w-3 h-3" />
            git tag v1.0.0 && git push origin v1.0.0
          </button>
        </div>
      </section>

      {/* Quick GitHub Links Helper + Live Release Downloads */}
      <section className="rounded-2xl border border-slate-200 dark:border-white/10 bg-white dark:bg-[#191D24] p-5 space-y-4">
        <div className="flex flex-col lg:flex-row lg:items-center justify-between gap-4">
          <div className="flex-1 min-w-0">
            <label className="block text-xs font-semibold text-slate-900 dark:text-[#F4F5F7] mb-1.5">
              Direct GitHub Actions & APK / EXE Downloads
            </label>
            <input
              type="text"
              value={repoInput}
              onChange={(e) => setRepoInput(e.target.value)}
              placeholder="owner/repository (e.g. mosaddaq/sr-master)"
              className="w-full max-w-md rounded-xl border border-slate-200 dark:border-white/10 bg-slate-50 dark:bg-[#222833] px-3.5 py-2 text-xs font-mono text-slate-900 dark:text-[#F4F5F7] focus:outline-none focus:ring-2 focus:ring-[#6C63FF]"
            />
          </div>

          <div className="flex flex-wrap items-center gap-2">
            {isValidRepo ? (
              <>
                <button
                  type="button"
                  disabled={checkingRelease}
                  onClick={() => void handleCheckLatestRelease()}
                  className="inline-flex items-center gap-1.5 px-3.5 py-2 rounded-xl bg-[#00C9A7] hover:bg-[#00B395] text-[#111318] text-xs font-semibold whitespace-nowrap cursor-pointer disabled:opacity-60"
                >
                  <RefreshCw className={`w-3.5 h-3.5 ${checkingRelease ? 'animate-spin' : ''}`} />
                  {checkingRelease ? 'Checking…' : 'Fetch APK & EXE'}
                </button>
                <a
                  href={`https://github.com/${repoSlug}/actions/workflows/release.yml`}
                  target="_blank"
                  rel="noopener noreferrer"
                  className="inline-flex items-center gap-1.5 px-3.5 py-2 rounded-xl bg-[#6C63FF] hover:bg-[#5B52EE] text-white text-xs font-semibold whitespace-nowrap"
                >
                  Run Release Build
                  <ExternalLink className="w-3.5 h-3.5" />
                </a>
                <a
                  href={`https://github.com/${repoSlug}/actions/workflows/android-build.yml`}
                  target="_blank"
                  rel="noopener noreferrer"
                  className="inline-flex items-center gap-1.5 px-3 py-2 rounded-xl bg-slate-100 hover:bg-slate-200 dark:bg-[#222833] dark:hover:bg-[#2A3240] text-slate-800 dark:text-[#F4F5F7] text-xs font-medium whitespace-nowrap"
                >
                  APK Workflow
                  <ExternalLink className="w-3 h-3" />
                </a>
                <a
                  href={`https://github.com/${repoSlug}/actions/workflows/windows-build.yml`}
                  target="_blank"
                  rel="noopener noreferrer"
                  className="inline-flex items-center gap-1.5 px-3 py-2 rounded-xl bg-slate-100 hover:bg-slate-200 dark:bg-[#222833] dark:hover:bg-[#2A3240] text-slate-800 dark:text-[#F4F5F7] text-xs font-medium whitespace-nowrap"
                >
                  EXE Workflow
                  <ExternalLink className="w-3 h-3" />
                </a>
              </>
            ) : (
              <span className="text-xs text-slate-500 dark:text-[#A3AAB5]">
                Enter your GitHub <span className="font-mono">owner/repo</span> to trigger Actions and fetch direct APK & EXE download links.
              </span>
            )}
          </div>
        </div>

        {releaseError && (
          <div className="rounded-xl border border-amber-500/30 bg-amber-500/10 px-4 py-2.5 text-xs text-amber-800 dark:text-amber-200 flex flex-wrap items-center justify-between gap-2">
            <span>{releaseError}</span>
            {isValidRepo && (
              <a
                href={`https://github.com/${repoSlug}/actions`}
                target="_blank"
                rel="noopener noreferrer"
                className="inline-flex items-center gap-1 font-semibold underline underline-offset-2 whitespace-nowrap"
              >
                Open Actions Runs
                <ExternalLink className="w-3 h-3" />
              </a>
            )}
          </div>
        )}

        {releaseInfo && (
          <div className="border-t border-slate-200 dark:border-white/10 pt-4 space-y-3">
            <div className="flex flex-wrap items-center justify-between gap-2 text-xs">
              <div className="font-semibold text-slate-900 dark:text-[#F4F5F7]">
                Latest Release: <span className="font-mono text-[#6C63FF]">{releaseInfo.tag_name}</span>
              </div>
              <a
                href={releaseInfo.html_url}
                target="_blank"
                rel="noopener noreferrer"
                className="inline-flex items-center gap-1 text-slate-500 dark:text-[#A3AAB5] hover:text-[#6C63FF]"
              >
                Open on GitHub
                <ExternalLink className="w-3 h-3" />
              </a>
            </div>
            <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-3 gap-2.5">
              {releaseInfo.assets.map((asset) => {
                const isApk = asset.name.toLowerCase().endsWith('.apk');
                const isExe = asset.name.toLowerCase().endsWith('.exe');
                return (
                  <a
                    key={asset.id}
                    href={asset.browser_download_url}
                    target="_blank"
                    rel="noopener noreferrer"
                    className="flex items-center justify-between gap-3 rounded-xl border border-slate-200 dark:border-white/10 bg-slate-50 dark:bg-[#222833] hover:border-[#6C63FF] px-3.5 py-2.5 transition-colors"
                  >
                    <div className="min-w-0">
                      <div className="flex items-center gap-1.5 text-xs font-semibold text-slate-900 dark:text-[#F4F5F7] truncate">
                        {isApk ? (
                          <Smartphone className="w-3.5 h-3.5 text-[#00C9A7] shrink-0" />
                        ) : isExe ? (
                          <Monitor className="w-3.5 h-3.5 text-[#6C63FF] shrink-0" />
                        ) : (
                          <FileCode2 className="w-3.5 h-3.5 text-slate-400 shrink-0" />
                        )}
                        <span className="truncate font-mono">{asset.name}</span>
                      </div>
                      <div className="mt-0.5 text-[11px] font-mono tabular-nums text-slate-500 dark:text-[#A3AAB5]">
                        {formatBytes(asset.size)} · {asset.download_count} downloads
                      </div>
                    </div>
                    <Download className="w-4 h-4 text-[#6C63FF] shrink-0" />
                  </a>
                );
              })}
            </div>
          </div>
        )}
      </section>

      {/* Platform Filter Tabs */}
      <div className="flex flex-wrap items-center gap-1.5 p-1 rounded-xl bg-slate-200/70 dark:bg-[#191D24] border border-slate-200 dark:border-white/10 w-fit">
        {(['all', 'github', 'android', 'windows', 'shared', 'docs'] as const).map((plat) => (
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
          <div className="divide-y divide-slate-100 dark:divide-white/5 max-h-[540px] overflow-y-auto">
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
