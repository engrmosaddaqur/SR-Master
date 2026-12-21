interface AudioMeterProps {
  label: string;
  level: number; // 0..1
  muted?: boolean;
  accent?: 'indigo' | 'teal';
}

export function AudioMeter({ label, level, muted = false, accent = 'teal' }: AudioMeterProps) {
  const pct = muted ? 0 : Math.min(100, Math.max(0, Math.round(level * 100)));
  const isHot = pct > 84;
  const barColor = muted
    ? 'bg-slate-400/40 dark:bg-slate-600/50'
    : isHot
      ? 'bg-[#E1364A]'
      : accent === 'indigo'
        ? 'bg-[#2563EB]'
        : 'bg-[#0EA5E9]';

  return (
    <div className="space-y-1.5">
      <div className="flex items-center justify-between text-xs">
        <span className="text-slate-600 dark:text-[#9A9AA3] truncate">{label}</span>
        <span className="font-mono tabular-nums text-slate-500 dark:text-[#9A9AA3]">
          {muted ? 'Muted' : `${pct}%`}
        </span>
      </div>
      <div className="h-1.5 w-full rounded-full bg-slate-200 dark:bg-white/10 overflow-hidden">
        <div
          className={`h-full rounded-full transition-[width] duration-75 ${barColor}`}
          style={{ width: `${pct}%` }}
        />
      </div>
    </div>
  );
}
