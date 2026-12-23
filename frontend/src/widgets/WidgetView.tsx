import { ArrowDownRight, ArrowRight, ArrowUpRight, Link2Off, Send, TriangleAlert, WifiOff, Zap } from 'lucide-react';
import { useEffect, useState, type ReactNode } from 'react';
import type { ModbusValue, TagConfig, WidgetConfig } from '../bridge/contracts';
import { alarmState, catalogEntry, isCompatible, type AlarmState } from '../lib/catalog';
import { formatNumber, formatTagValue, formatTime } from '../lib/format';
import { history, tendency } from '../lib/history';
import { PROCESS_ICONS } from '../lib/processIcons';
import { NumberInput } from '../components/ui';
import { call, confirm, useStore } from '../store';
import { themeColors, useChart } from './useChart';

type Of<T extends WidgetConfig['type']> = Extract<WidgetConfig, { type: T }>;
interface Props<T extends WidgetConfig['type']> { widget: Of<T>; tag: TagConfig; value: ModbusValue | undefined; alarm: AlarmState }

export function WidgetView({ widget, editing }: { widget: WidgetConfig; editing: boolean }) {
  const tag = useStore((s) => (widget.tagId ? s.tagMap.get(widget.tagId) : undefined));
  const value = useStore((s) => (widget.tagId ? s.values[widget.tagId] : undefined));
  const alarm = 'alarm' in widget ? alarmState(widget.alarm, value) : null;

  let body: ReactNode;
  if (!tag) body = <Notice text={widget.tagId ? 'A tag foi excluída' : 'Escolha uma tag'} />;
  else if (!isCompatible(widget.type, tag)) body = <Notice text={`"${tag.name}" não serve para este widget`} />;
  else {
    const props = { tag, value, alarm };
    switch (widget.type) {
      case 'numericCard': body = <NumericCard widget={widget} {...props} />; break;
      case 'gauge': body = <GaugeDial widget={widget} {...props} />; break;
      case 'tank': body = <Tank widget={widget} {...props} />; break;
      case 'statusLed': body = <StatusLed widget={widget} {...props} />; break;
      case 'trend': body = <Trend widget={widget} {...props} />; break;
      case 'commandButton': body = <CommandButton widget={widget} {...props} />; break;
      case 'toggleSwitch': body = <ToggleSwitch widget={widget} {...props} />; break;
      case 'setpoint': body = <Setpoint widget={widget} {...props} />; break;
    }
  }

  const stale = !editing && tag && value?.quality !== 'good';
  return (
    <article className={`flex h-full flex-col overflow-hidden rounded-xl border bg-panel ${alarm ? 'alarm' : 'border-line'}`}>
      <header className="flex h-8 shrink-0 items-center gap-2 px-3 pt-1.5 text-[13px]">
        <span className="h-3 w-1 shrink-0 rounded-full" style={{ background: widget.color }} />
        <h3 className="truncate font-medium text-ink2">{widget.title || tag?.name || catalogEntry(widget.type).name}</h3>
        <span className="ml-auto flex shrink-0 items-center gap-1 text-xs">
          {alarm && <span className="flex items-center gap-1 font-semibold text-crit-ink"><TriangleAlert size={13} />{alarm === 'high' ? 'Alto' : 'Baixo'}</span>}
          {stale && <span title={value?.error ?? 'Ainda sem leitura'} className="flex items-center gap-1 text-warn"><WifiOff size={13} />{value?.quality === 'stale' ? formatTime(value.timestamp) : 'Sem leitura'}</span>}
        </span>
      </header>
      <div className={`widget-body widget min-h-0 flex-1 px-3 pb-2.5 ${stale ? 'opacity-50' : ''}`}>{body}</div>
    </article>
  );
}

const Notice = ({ text }: { text: string }) => (
  <div className="flex h-full items-center justify-center gap-2 text-center text-ink3"><Link2Off size={16} className="shrink-0" />{text}</div>
);

// ---------- Leitura ----------

const TREND_ICON = { up: [ArrowUpRight, 'Subindo'], down: [ArrowDownRight, 'Caindo'], flat: [ArrowRight, 'Estável'] } as const;

function NumericCard({ widget, tag, value, alarm }: Props<'numericCard'>) {
  const [Icon, label] = TREND_ICON[tendency(history.get(tag.id, 60))];
  const process = widget.icon === 'none' ? null : PROCESS_ICONS[widget.icon];
  const color = alarm ? 'var(--crit)' : widget.color;
  return (
    <div className={`flex h-full flex-col justify-between ${process ? 'with-icon' : ''}`}>
      <div className={`flex min-h-0 flex-1 items-center gap-[min(0.875rem,4cqw)] ${alarm ? 'text-crit-ink' : ''}`}>
        {process && (
          <span className="process-icon" role="img" aria-label={process.label} title={process.label} style={{ color, background: `color-mix(in srgb, ${color} 16%, transparent)` }}>
            <process.icon />
          </span>
        )}
        <p className="flex items-baseline gap-2">
          <span className="widget-value font-mono font-medium tracking-tight">{formatNumber(value?.scaledValue, tag.decimalPlaces)}</span>
          <span className="text-base text-ink2">{tag.unit}</span>
        </p>
      </div>
      <div className="flex items-center gap-1.5 text-xs text-ink3">
        <Icon size={14} />{label}
        {widget.showTimestamp && value && <span className="wide-only ml-auto font-mono">{formatTime(value.timestamp)}</span>}
      </div>
    </div>
  );
}

function GaugeDial({ widget, tag, value, alarm }: Props<'gauge'>) {
  const element = useChart(({ width, height }) => {
    const c = themeColors();
    const { min, max } = widget;
    // Arco de 240° com o valor logo abaixo: o conjunto ocupa 1,85 raio de altura.
    const radius = Math.max(20, Math.min(width / 2, height / 1.85) - 3);
    const top = (height - radius * 1.85) / 2 + radius;
    const ring = Math.max(6, radius * 0.09);
    const stops = [...widget.bands].sort((a, b) => a.from - b.from).flatMap((band) => {
      const at = (v: number) => Math.min(1, Math.max(0, (v - min) / (max - min)));
      return [[at(band.from), c.line], [at(band.to), band.color]] as [number, string][];
    });
    return {
      animationDurationUpdate: 300,
      series: [{
        type: 'gauge', min, max, startAngle: 210, endAngle: -30, radius, center: ['50%', top], splitNumber: 5,
        axisLine: { lineStyle: { width: ring, color: [...stops, [1, c.line]] } },
        progress: { show: false },
        pointer: { length: '62%', width: Math.max(3, radius * 0.045), itemStyle: { color: c.ink } },
        anchor: { show: true, size: radius * 0.13, itemStyle: { color: c.panel, borderColor: c.ink, borderWidth: Math.max(2, radius * 0.03) } },
        axisTick: { distance: 3, length: 4, lineStyle: { color: c.ink3 } },
        splitLine: { distance: 3, length: 8, lineStyle: { color: c.ink2, width: 1.5 } },
        axisLabel: { show: radius > 70, distance: ring + 6, color: c.ink2, fontSize: 11, fontFamily: 'IBM Plex Mono', formatter: (v: number) => formatNumber(v, Number.isInteger(Number(v.toFixed(6))) ? 0 : 1) },
        title: { show: false },
        detail: {
          offsetCenter: [0, '70%'], fontFamily: 'IBM Plex Mono', fontWeight: 500, fontSize: Math.max(14, radius * 0.22), color: alarm ? c.crit : c.ink,
          formatter: () => formatTagValue(tag, value?.scaledValue),
        },
        data: [{ value: Math.min(max, Math.max(min, value?.scaledValue ?? min)) }],
      }],
    };
  }, [value, widget, tag, alarm]);
  return <div ref={element} className="h-full w-full" role="img" aria-label={`${tag.name}: ${formatTagValue(tag, value?.scaledValue)}`} />;
}

function Tank({ widget, tag, value, alarm }: Props<'tank'>) {
  const { min, max } = widget;
  const reading = value?.scaledValue ?? null;
  const percent = (v: number) => ((v - min) / (max - min)) * 100;
  const clamp = (v: number) => Math.min(100, Math.max(0, v));
  const [Icon, label] = TREND_ICON[tendency(history.get(tag.id, 60))];
  const color = alarm ? 'var(--crit)' : widget.color;
  const limits = [['Hi', widget.alarm?.high], ['Lo', widget.alarm?.low]] as const;
  return (
    <div className="tank" role="img" aria-label={`${tag.name}: ${formatTagValue(tag, reading)}`}>
      <div className="tank-drawing">
        <div className="tank-vessel">
          {reading !== null && (
            <div className="tank-liquid" style={{ height: `${clamp(percent(reading))}%`, background: color }}>
              {percent(reading) > 0 && <span className="tank-surface" style={{ background: `color-mix(in srgb, ${color} 65%, white)` }} />}
            </div>
          )}
          <span className="tank-shine" />
          {limits.map(([name, limit]) => limit !== null && limit !== undefined && limit >= min && limit <= max && (
            <span key={name} className={`tank-limit tank-${name.toLowerCase()}`} style={{ bottom: `${percent(limit)}%` }}><b>{name}</b></span>
          ))}
        </div>
        <div className="tank-scale">
          {[0, 25, 50, 75, 100].map((mark) => {
            const at = min + ((max - min) * mark) / 100;
            return <span key={mark} className={mark % 50 ? 'tank-minor' : ''} style={{ bottom: `${mark}%` }}>{formatNumber(at, Number.isInteger(Number(at.toFixed(6))) ? 0 : 1)}</span>;
          })}
        </div>
      </div>
      <div className="tank-readout">
        <p className={`flex items-baseline gap-1.5 ${alarm ? 'text-crit-ink' : ''}`}>
          <span className="tank-value font-mono font-medium tracking-tight">{formatNumber(reading, tag.decimalPlaces)}</span>
          <span className="text-ink2">{tag.unit}</span>
        </p>
        <p className="flex items-center gap-1.5 text-xs whitespace-nowrap text-ink3">
          <Icon size={14} />{label}
          {tag.unit !== '%' && reading !== null && max > min && <span className="font-mono text-ink2">{formatNumber(percent(reading), 0)} %</span>}
        </p>
      </div>
    </div>
  );
}

function StatusLed({ widget, value }: Props<'statusLed'>) {
  const known = value?.rawValue !== null && value !== undefined;
  const on = value?.rawValue === 1;
  const color = on ? widget.onColor : widget.offColor;
  return (
    <div className="flex h-full items-center gap-[min(1rem,6cqw)]">
      <span className="grid aspect-square h-[min(62cqh,26cqw)] shrink-0 place-items-center rounded-full border-2" style={{ borderColor: known ? color : 'var(--line)' }}>
        <span className="size-[68%] rounded-full transition" style={{ background: known ? color : 'var(--line)', boxShadow: on ? `0 0 18px ${color}` : 'none' }} />
      </span>
      <span className="min-w-0 text-[clamp(0.8rem,min(26cqh,9cqw),2rem)] leading-tight font-semibold">{!known ? '—' : on ? widget.onText : widget.offText}</span>
    </div>
  );
}

function Trend({ widget, tag, value }: Props<'trend'>) {
  const points = history.get(tag.id, widget.maxPoints);
  const element = useChart(({ width, height }) => {
    const c = themeColors();
    const limits = [['Hi', widget.alarm?.high], ['Lo', widget.alarm?.low]].filter(([, v]) => v !== null && v !== undefined);
    return {
      animation: false,
      grid: { left: 6, right: 14, top: 14, bottom: 2, containLabel: true },
      xAxis: { type: 'time', axisLine: { lineStyle: { color: c.line } }, axisTick: { show: false }, splitNumber: Math.max(2, Math.floor(width / 130)), axisLabel: { color: c.ink3, fontSize: 11, hideOverlap: true, formatter: (t: number) => formatTime(t) } },
      yAxis: { type: 'value', scale: true, splitNumber: Math.max(1, Math.floor(height / 45)), minInterval: 10 ** -tag.decimalPlaces, axisLabel: { color: c.ink3, fontSize: 11, formatter: (v: number) => v.toLocaleString('pt-BR') }, splitLine: { lineStyle: { color: c.line } } },
      tooltip: {
        trigger: 'axis', backgroundColor: c.raised, borderColor: c.line, textStyle: { color: c.ink, fontSize: 12 }, axisPointer: { lineStyle: { color: c.ink3 } }, confine: true,
        formatter: (items: { value: [number, number | null] }[]) => `${formatTime(items[0].value[0])}<br><b>${formatTagValue(tag, items[0].value[1])}</b>`,
      },
      series: [{
        type: 'line', showSymbol: false, connectNulls: false, lineStyle: { width: 2, color: widget.color }, itemStyle: { color: widget.color },
        data: points.map((p) => [p.t, p.v]),
        markLine: {
          silent: true, symbol: 'none', lineStyle: { color: c.crit, type: 'dashed', width: 1 }, label: { position: 'insideEndTop', color: c.ink2, fontSize: 11, formatter: '{b}' },
          data: limits.map(([name, v]) => ({ name: `${name} ${formatNumber(v as number, tag.decimalPlaces)}`, yAxis: v })),
        },
      }],
    };
  }, [value, widget, tag]);
  return (
    <div className="flex h-full flex-col">
      <p className="font-mono text-base font-medium">{formatTagValue(tag, value?.scaledValue)}</p>
      <div ref={element} className="min-h-0 w-full flex-1" role="img" aria-label={`Tendência de ${tag.name}`} />
    </div>
  );
}

// ---------- Escrita ----------

/** Só libera o comando com conexão, e pede confirmação quando o widget exige. */
function useCommand(widget: Of<'commandButton'> | Of<'toggleSwitch'> | Of<'setpoint'>, tag: TagConfig) {
  const online = useStore((s) => s.status.status === 'online');
  const [busy, setBusy] = useState(false);
  async function run(shown: string, send: () => Promise<unknown>) {
    if (widget.requireConfirmation && !(await confirm({ title: 'Confirmar comando', text: `Deseja realmente enviar ${shown} para a tag "${tag.name}"?`, action: 'Enviar' }))) return false;
    setBusy(true);
    try { return (await send()) !== undefined; }
    finally { setBusy(false); }
  }
  return { online, busy, run };
}

function CommandButton({ widget, tag, value }: Props<'commandButton'>) {
  const { online, busy, run } = useCommand(widget, tag);
  const pulse = widget.mode === 'pulse';
  const active = value?.scaledValue === widget.onValue;
  const press = () => run(pulse ? `um pulso (${formatTagValue(tag, widget.onValue)})` : formatTagValue(tag, widget.onValue), () =>
    pulse
      ? call('command.pulse', { tagId: tag.id, onValue: widget.onValue, offValue: widget.offValue, durationMs: widget.pulseMs })
      : call('command.write', { tagId: tag.id, value: widget.onValue }));
  return (
    <button type="button" disabled={!online || busy} onClick={press}
      style={{ borderColor: widget.color, background: `color-mix(in srgb, ${widget.color} ${active ? 45 : 16}%, var(--panel))` }}
      className="flex h-full w-full items-center justify-center gap-2 rounded-lg border-2 px-3 text-base font-semibold transition hover:brightness-110 active:scale-[0.98] disabled:opacity-45">
      <Zap size={18} style={{ color: widget.color }} />
      <span className="line-clamp-2 min-w-0 text-left leading-tight">{widget.title || tag.name}</span>
    </button>
  );
}

function ToggleSwitch({ widget, tag, value }: Props<'toggleSwitch'>) {
  const { online, busy, run } = useCommand(widget, tag);
  // A posição é sempre o valor lido do CLP; o clique não a muda até a leitura confirmar.
  const on = value?.rawValue === 1;
  const known = value?.rawValue !== null && value !== undefined;
  const flip = () => run(on ? `"${widget.offText}"` : `"${widget.onText}"`, () => call('command.write', { tagId: tag.id, value: on ? 0 : 1 }));
  return (
    <button type="button" role="switch" aria-checked={on} aria-label={widget.title || tag.name} disabled={!online || busy || !known} onClick={flip} className="flex h-full w-full items-center gap-[min(1rem,6cqw)] text-left disabled:opacity-60">
      <span className={`flex h-9 w-16 shrink-0 items-center rounded-full border border-line p-1 transition ${busy ? 'animate-pulse' : ''}`} style={{ background: on ? widget.color : 'var(--raised)' }}>
        <span className={`size-7 rounded-full bg-white shadow-md transition ${on ? 'translate-x-6' : ''}`} />
      </span>
      <span className="min-w-0 text-[clamp(0.8rem,min(26cqh,9cqw),1.75rem)] leading-tight font-semibold">{!known ? '—' : on ? widget.onText : widget.offText}</span>
    </button>
  );
}

function Setpoint({ widget, tag, value }: Props<'setpoint'>) {
  const { online, busy, run } = useCommand(widget, tag);
  const [draft, setDraft] = useState<number | null>(null);
  const current = value?.scaledValue ?? null;
  const min = Math.max(widget.min, tag.writeMin ?? -Infinity);
  const max = Math.min(widget.max, tag.writeMax ?? Infinity);
  const invalid = draft !== null && (draft < min || draft > max);

  // Quando o CLP confirma o valor enviado, o controle volta a acompanhar a leitura.
  const tolerance = Math.max(Math.abs(tag.gain) / 2, 1e-6);
  useEffect(() => { if (sent !== null && current !== null && Math.abs(current - sent) <= tolerance) { setDraft(null); setSent(null); } });
  const [sent, setSent] = useState<number | null>(null);

  async function submit() {
    if (draft === null || invalid) return;
    if (await run(formatTagValue(tag, draft), () => call('command.write', { tagId: tag.id, value: draft }))) setSent(draft);
  }
  const canSend = online && !busy && draft !== null && !invalid && sent !== draft;
  const change = (next: number | null) => { setDraft(next); setSent(null); };

  return (
    <form className="flex h-full flex-col justify-center gap-2" onSubmit={(e) => { e.preventDefault(); void submit(); }}>
      <p className="flex items-baseline justify-between gap-2 text-xs text-ink3">
        <span>Atual <b className="font-mono text-sm font-medium text-ink">{formatTagValue(tag, current)}</b></span>
        <span className={invalid ? 'font-medium text-crit-ink' : ''}>{formatNumber(min, 0)} a {formatNumber(max, 0)} {tag.unit}</span>
      </p>
      <div className="flex items-center gap-2">
        {widget.input === 'slider' ? (
          <>
            <input type="range" aria-label={widget.title || tag.name} min={min} max={max} step={widget.step} disabled={!online} value={draft ?? current ?? min}
              style={{ '--slider': widget.color } as React.CSSProperties} onChange={(e) => change(Number(e.target.value))} className="min-w-0 flex-1" />
            <span className="w-12 text-right font-mono">{formatNumber(draft ?? current, tag.decimalPlaces)}</span>
          </>
        ) : (
          <NumberInput nullable aria-label={widget.title || tag.name} value={draft} onChange={change} invalid={invalid} disabled={!online} placeholder={current === null ? '' : formatNumber(current, tag.decimalPlaces)} className="min-w-0 flex-1" />
        )}
        <button type="submit" disabled={!canSend} aria-label="Enviar" title="Enviar" className="grid size-9 shrink-0 place-items-center rounded-md bg-accent text-on-accent transition hover:brightness-110 disabled:bg-raised disabled:text-ink3"><Send size={16} /></button>
      </div>
    </form>
  );
}
