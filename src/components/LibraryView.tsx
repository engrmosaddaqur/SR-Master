import { useMemo, useRef, useState } from 'react';
import {
  ArrowUpDown,
  CheckSquare,
  Download,
  Film,
  FolderArchive,
  Image as ImageIcon,
  Mic,
  Pencil,
  Play,
  Scissors,
  Search,
  Share2,
  Square,
  Trash2,
  Upload,
} from 'lucide-react';
import type { MediaRecordMeta, SortField, SortOrder } from '../types';
import { formatBytes, formatDate, formatDuration } from '../utils/format';

interface LibraryViewProps {
  records: MediaRecordMeta[];
  onOpenRecord: (record: MediaRecordMeta) => void;
  onDownloadRecord: (record: MediaRecordMeta) => void;
  onShareRecord: (record: MediaRecordMeta) => void;
  onRenameRecord: (id: string, newName: string) => Promise<void>;
  onDeleteRecord: (record: MediaRecordMeta) => void;
  onBatchDelete: (ids: string[]) => Promise<void>;
  onBatchExportZip: (ids: string[]) => Promise<void>;
  onEditInTools: (record: MediaRecordMeta) => void;
  onImportFiles: (files: FileList) => Promise<void>;
  onGoRecord: () => void;
}

export function LibraryView({
  records,
  onOpenRecord,
  onDownloadRecord,
  onShareRecord,
  onRenameRecord,
  onDeleteRecord,
  onBatchDelete,
  onBatchExportZip,
  onEditInTools,
  onImportFiles,
  onGoRecord,
}: LibraryViewProps) {
  const [query, setQuery] = useState('');
  const [filterKind, setFilterKind] = useState<'all' | 'video' | 'audio' | 'screenshot'>('all');
  const [sortField, setSortField] = useState<SortField>('date');
  const [sortOrder, setSortOrder] = useState<SortOrder>('desc');
  const [renamingId, setRenamingId] = useState<string | null>(null);
  const [renameDraft, setRenameDraft] = useState('');
  const [selectMode, setSelectMode] = useState(false);
  const [selectedIds, setSelectedIds] = useState<Set<string>>(new Set());
  const [batchBusy, setBatchBusy] = useState(false);
  const fileInputRef = useRef<HTMLInputElement | null>(null);

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    return records
      .filter((r) => (filterKind === 'all' ? true : r.kind === filterKind))
      .filter((r) => (!q ? true : r.name.toLowerCase().includes(q) || r.extension.toLowerCase().includes(q)))
      .sort((a, b) => {
        let diff = 0;
        if (sortField === 'date') diff = a.createdAt - b.createdAt;
        else if (sortField === 'name') diff = a.name.localeCompare(b.name);
        else if (sortField === 'size') diff = a.size - b.size;
        else if (sortField === 'duration') diff = a.duration - b.duration;
        return sortOrder === 'asc' ? diff : -diff;
      });
  }, [records, query, filterKind, sortField, sortOrder]);

  const toggleSelect = (id: string) => {
    setSelectedIds((prev) => {
      const next = new Set(prev);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      return next;
    });
  };

  const toggleSelectAll = () => {
    if (selectedIds.size === filtered.length) {
      setSelectedIds(new Set());
    } else {
      setSelectedIds(new Set(filtered.map((r) => r.id)));
    }
  };

  const handleBatchZip = async () => {
    if (selectedIds.size === 0) return;
    setBatchBusy(true);
    try {
      await onBatchExportZip(Array.from(selectedIds));
    } finally {
      setBatchBusy(false);
    }
  };

  const handleBatchDelete = async () => {
    if (selectedIds.size === 0) return;
    setBatchBusy(true);
    try {
      await onBatchDelete(Array.from(selectedIds));
      setSelectedIds(new Set());
      setSelectMode(false);
    } finally {
      setBatchBusy(false);
    }
  };

  const startRename = (r: MediaRecordMeta) => {
    setRenamingId(r.id);
    setRenameDraft(r.name);
  };

  const commitRename = async () => {
    if (renamingId && renameDraft.trim()) {
      await onRenameRecord(renamingId, renameDraft.trim());
    }
    setRenamingId(null);
  };

  return (
    <div className="space-y-6">
      <input
        ref={fileInputRef}
        type="file"
        multiple
        accept="video/*,audio/*,image/*"
        className="hidden"
        onChange={(e) => {
          if (e.target.files && e.target.files.length > 0) {
            void onImportFiles(e.target.files);
          }
          e.target.value = '';
        }}
      />

      {/* Toolbar */}
      <div className="flex flex-col lg:flex-row lg:items-center lg:justify-between gap-4">
        <div className="flex flex-wrap items-center gap-2.5">
          <div className="inline-flex items-center gap-1 p-1 rounded-xl bg-slate-200/70 dark:bg-[#262629] border border-slate-200 dark:border-[#3A3A3D] w-fit">
            {([
              ['all', 'All'],
              ['video', 'Videos'],
              ['audio', 'Audio'],
              ['screenshot', 'Screenshots'],
            ] as const).map(([key, label]) => (
              <button
                key={key}
                type="button"
                onClick={() => setFilterKind(key)}
                className={`px-3.5 py-1.5 rounded-lg text-xs font-medium transition-colors whitespace-nowrap cursor-pointer ${
                  filterKind === key
                    ? 'bg-white dark:bg-[#323236] text-slate-900 dark:text-[#F5F5F7] shadow-sm'
                    : 'text-slate-600 dark:text-[#9A9AA3] hover:text-slate-900 dark:hover:text-[#F5F5F7]'
                }`}
              >
                {label}
              </button>
            ))}
          </div>

          <button
            type="button"
            onClick={() => fileInputRef.current?.click()}
            className="inline-flex items-center gap-1.5 px-3.5 py-2 rounded-xl border border-slate-200 dark:border-[#3A3A3D] bg-white dark:bg-[#262629] hover:bg-slate-50 dark:hover:bg-[#323236] text-xs font-medium text-slate-800 dark:text-[#F5F5F7] whitespace-nowrap cursor-pointer"
          >
            <Upload className="w-3.5 h-3.5 text-[#2563EB]" />
            Import
          </button>

          {records.length > 0 && (
            <button
              type="button"
              onClick={() => {
                setSelectMode((v) => !v);
                setSelectedIds(new Set());
              }}
              className={`inline-flex items-center gap-1.5 px-3.5 py-2 rounded-xl border text-xs font-medium whitespace-nowrap cursor-pointer ${
                selectMode
                  ? 'border-[#2563EB] bg-[#2563EB]/10 text-[#2563EB]'
                  : 'border-slate-200 dark:border-[#3A3A3D] bg-white dark:bg-[#262629] text-slate-700 dark:text-[#9A9AA3]'
              }`}
            >
              <CheckSquare className="w-3.5 h-3.5" />
              {selectMode ? 'Done' : 'Select'}
            </button>
          )}
        </div>

        <div className="flex flex-wrap items-center gap-2.5">
          <div className="relative flex-1 sm:flex-initial sm:w-64">
            <Search className="w-4 h-4 absolute left-3 top-1/2 -translate-y-1/2 text-slate-400" />
            <input
              type="text"
              value={query}
              onChange={(e) => setQuery(e.target.value)}
              placeholder="Search recordings…"
              className="w-full rounded-xl border border-slate-200 dark:border-[#3A3A3D] bg-white dark:bg-[#262629] pl-9 pr-3 py-2 text-xs text-slate-900 dark:text-[#F5F5F7] focus:outline-none focus:ring-2 focus:ring-[#2563EB]"
            />
          </div>

          <select
            value={sortField}
            onChange={(e) => setSortField(e.target.value as SortField)}
            className="rounded-xl border border-slate-200 dark:border-[#3A3A3D] bg-white dark:bg-[#262629] px-3 py-2 text-xs text-slate-900 dark:text-[#F5F5F7]"
          >
            <option value="date">Date</option>
            <option value="name">Name</option>
            <option value="size">File Size</option>
            <option value="duration">Duration</option>
          </select>

          <button
            type="button"
            onClick={() => setSortOrder((o) => (o === 'desc' ? 'asc' : 'desc'))}
            aria-label="Toggle sort order"
            className="p-2 rounded-xl border border-slate-200 dark:border-[#3A3A3D] bg-white dark:bg-[#262629] text-slate-600 dark:text-[#9A9AA3] hover:text-slate-900 dark:hover:text-[#F5F5F7] cursor-pointer"
          >
            <ArrowUpDown className="w-4 h-4" />
          </button>
        </div>
      </div>

      {/* Batch Action Bar */}
      {selectMode && (
        <div className="rounded-xl border border-slate-200 dark:border-[#3A3A3D] bg-white dark:bg-[#262629] px-4 py-3 flex flex-wrap items-center justify-between gap-3">
          <div className="flex items-center gap-3 text-xs">
            <button
              type="button"
              onClick={toggleSelectAll}
              className="font-medium text-[#2563EB] hover:underline cursor-pointer"
            >
              {selectedIds.size === filtered.length && filtered.length > 0 ? 'Deselect All' : 'Select All'}
            </button>
            <span className="text-slate-500 dark:text-[#9A9AA3] tabular-nums">
              {selectedIds.size} selected
            </span>
          </div>
          <div className="flex items-center gap-2">
            <button
              type="button"
              disabled={selectedIds.size === 0 || batchBusy}
              onClick={() => void handleBatchZip()}
              className="inline-flex items-center gap-1.5 px-3.5 py-1.5 rounded-lg bg-[#2563EB] hover:bg-[#1D4ED8] text-white text-xs font-medium cursor-pointer disabled:opacity-45"
            >
              <FolderArchive className="w-3.5 h-3.5" />
              {batchBusy ? 'Zipping…' : 'Export ZIP'}
            </button>
            <button
              type="button"
              disabled={selectedIds.size === 0 || batchBusy}
              onClick={() => void handleBatchDelete()}
              className="inline-flex items-center gap-1.5 px-3.5 py-1.5 rounded-lg bg-[#E1364A]/15 hover:bg-[#E1364A]/25 text-[#E1364A] text-xs font-medium cursor-pointer disabled:opacity-45"
            >
              <Trash2 className="w-3.5 h-3.5" />
              Delete Selected
            </button>
          </div>
        </div>
      )}

      {/* Empty State */}
      {filtered.length === 0 ? (
        <div className="rounded-2xl border border-dashed border-slate-300 dark:border-white/15 bg-white dark:bg-[#262629] py-16 px-6 text-center">
          <Film className="w-9 h-9 mx-auto text-slate-400 dark:text-[#9A9AA3]" />
          <h3 className="mt-3 text-base font-semibold text-slate-900 dark:text-[#F5F5F7]">
            {records.length === 0 ? 'Your library is empty' : 'No matching items found'}
          </h3>
          <p className="mt-1 text-xs text-slate-500 dark:text-[#9A9AA3] max-w-sm mx-auto">
            {records.length === 0
              ? 'Recorded videos, audio sessions, and screenshots are saved privately to your device browser storage.'
              : 'Try adjusting your search or switching the category filter.'}
          </p>
          {records.length === 0 && (
            <div className="mt-5 flex flex-wrap items-center justify-center gap-2.5">
              <button
                type="button"
                onClick={onGoRecord}
                className="px-5 py-2.5 rounded-xl bg-[#2563EB] hover:bg-[#1D4ED8] text-white text-xs font-semibold cursor-pointer"
              >
                Record Your First Video
              </button>
              <button
                type="button"
                onClick={() => fileInputRef.current?.click()}
                className="px-5 py-2.5 rounded-xl bg-slate-100 hover:bg-slate-200 dark:bg-[#323236] text-slate-800 dark:text-[#F5F5F7] text-xs font-medium cursor-pointer"
              >
                Import Existing File
              </button>
            </div>
          )}
        </div>
      ) : (
        <div className="grid grid-cols-1 md:grid-cols-2 xl:grid-cols-3 gap-5">
          {filtered.map((item) => {
            const checked = selectedIds.has(item.id);
            return (
              <article
                key={item.id}
                className={`rounded-2xl border bg-white dark:bg-[#262629] overflow-hidden flex flex-col transition-colors ${
                  checked ? 'border-[#2563EB]' : 'border-slate-200 dark:border-[#3A3A3D]'
                }`}
              >
                <button
                  type="button"
                  onClick={() => (selectMode ? toggleSelect(item.id) : onOpenRecord(item))}
                  className="relative aspect-video bg-slate-900 overflow-hidden group cursor-pointer"
                >
                  {item.thumbnailDataUrl ? (
                    <img
                      src={item.thumbnailDataUrl}
                      alt={item.name}
                      className="w-full h-full object-cover group-hover:scale-[1.02] transition-transform"
                    />
                  ) : (
                    <div className="w-full h-full flex items-center justify-center bg-[#2A2A2C] text-[#9A9AA3]">
                      {item.kind === 'audio' ? (
                        <Mic className="w-8 h-8" />
                      ) : item.kind === 'screenshot' ? (
                        <ImageIcon className="w-8 h-8" />
                      ) : (
                        <Film className="w-8 h-8" />
                      )}
                    </div>
                  )}

                  {selectMode && (
                    <div className="absolute top-2.5 left-2.5 p-1 rounded-md bg-black/70 text-white">
                      {checked ? (
                        <CheckSquare className="w-4 h-4 text-[#0EA5E9]" />
                      ) : (
                        <Square className="w-4 h-4 text-white/80" />
                      )}
                    </div>
                  )}

                  {!selectMode && item.kind !== 'screenshot' && (
                    <div className="absolute inset-0 bg-black/20 group-hover:bg-black/40 transition-colors flex items-center justify-center">
                      <div className="w-10 h-10 rounded-full bg-white/90 text-slate-900 flex items-center justify-center">
                        <Play className="w-4 h-4 ml-0.5" />
                      </div>
                    </div>
                  )}
                  {item.kind !== 'screenshot' && (
                    <span className="absolute bottom-2 right-2 px-2 py-0.5 rounded bg-black/75 text-white font-mono text-[11px] tabular-nums">
                      {formatDuration(item.duration)}
                    </span>
                  )}
                </button>

                <div className="p-4 flex-1 flex flex-col justify-between gap-3">
                  <div className="min-w-0">
                    {renamingId === item.id ? (
                      <form
                        onSubmit={(e) => {
                          e.preventDefault();
                          void commitRename();
                        }}
                        className="flex gap-1.5"
                      >
                        <input
                          autoFocus
                          type="text"
                          value={renameDraft}
                          onChange={(e) => setRenameDraft(e.target.value)}
                          onBlur={() => void commitRename()}
                          className="flex-1 min-w-0 rounded border border-[#2563EB] bg-slate-50 dark:bg-[#323236] px-2 py-1 text-xs text-slate-900 dark:text-[#F5F5F7] focus:outline-none"
                        />
                      </form>
                    ) : (
                      <h3 className="text-sm font-semibold text-slate-900 dark:text-[#F5F5F7] truncate">
                        {item.name}
                      </h3>
                    )}

                    <div className="mt-1 flex flex-wrap items-center gap-x-1.5 text-xs text-slate-500 dark:text-[#9A9AA3] tabular-nums">
                      <span>{item.kind === 'video' ? 'Video' : item.kind === 'audio' ? 'Audio' : 'Image'}</span>
                      <span aria-hidden="true">·</span>
                      <span>{item.extension.toUpperCase()}</span>
                      <span aria-hidden="true">·</span>
                      <span className="font-mono">{formatBytes(item.size)}</span>
                    </div>
                    <div className="mt-0.5 text-[11px] text-slate-400 dark:text-[#9A9AA3]/75">
                      {formatDate(item.createdAt)}
                    </div>
                  </div>

                  <div className="flex items-center justify-between pt-2 border-t border-slate-100 dark:border-white/5">
                    <div className="flex items-center gap-1">
                      <button
                        type="button"
                        onClick={() => onDownloadRecord(item)}
                        title="Download file"
                        className="p-2 rounded-lg text-slate-600 dark:text-[#9A9AA3] hover:bg-slate-100 dark:hover:bg-[#323236] cursor-pointer"
                      >
                        <Download className="w-3.5 h-3.5" />
                      </button>
                      <button
                        type="button"
                        onClick={() => onShareRecord(item)}
                        title="Share file"
                        className="p-2 rounded-lg text-slate-600 dark:text-[#9A9AA3] hover:bg-slate-100 dark:hover:bg-[#323236] cursor-pointer"
                      >
                        <Share2 className="w-3.5 h-3.5" />
                      </button>
                      <button
                        type="button"
                        onClick={() => startRename(item)}
                        title="Rename"
                        className="p-2 rounded-lg text-slate-600 dark:text-[#9A9AA3] hover:bg-slate-100 dark:hover:bg-[#323236] cursor-pointer"
                      >
                        <Pencil className="w-3.5 h-3.5" />
                      </button>
                      {item.kind === 'video' && (
                        <button
                          type="button"
                          onClick={() => onEditInTools(item)}
                          title="Trim or extract audio"
                          className="p-2 rounded-lg text-slate-600 dark:text-[#9A9AA3] hover:bg-slate-100 dark:hover:bg-[#323236] cursor-pointer"
                        >
                          <Scissors className="w-3.5 h-3.5" />
                        </button>
                      )}
                    </div>
                    <button
                      type="button"
                      onClick={() => onDeleteRecord(item)}
                      title="Delete"
                      className="p-2 rounded-lg text-slate-500 hover:text-[#E1364A] hover:bg-red-500/10 cursor-pointer"
                    >
                      <Trash2 className="w-3.5 h-3.5" />
                    </button>
                  </div>
                </div>
              </article>
            );
          })}
        </div>
      )}
    </div>
  );
}
