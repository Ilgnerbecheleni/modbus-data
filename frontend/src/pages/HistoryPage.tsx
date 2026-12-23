import { ChartLine, FileDown, RefreshCw, Search, Settings2, Tags } from 'lucide-react';
import { useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { BridgeFailure, request } from '../bridge/bridge';
import type { CsvFormat, CsvLayout, HistoryQuery, HistoryReading, HistorySeries, TagConfig } from '../bridge/contracts';
import { Button, Dialog, Empty, PageHeader, Segmented, SelectField } from '../components/ui';
import { COLORS } from '../lib/catalog';
import { formatDateTime, formatNumber, formatShortDateTime, formatTagValue, formatTime } from '../lib/format';
import { actions, call, toast, useStore } from '../store';
import { themeColors, useChart } from '../widgets/useChart';

const HOUR = 3_600_000;
const PERIODS = [['1', '1 h'], ['8', '8 h'], ['24', '24 h'], ['168', '7 dias'], ['720', '30 dias'], ['custom', 'Personalizado']] as const;
type Period = (typeof PERIODS)[number][0];
const QUALITY = { good: 'Boa', stale: 'Desatualizada', bad: 'Ruim' } as const;
const EXCEL_ROWS = 1_048_576;

/** Formato do input datetime-local, no horário do computador. */
const toInput = (ms: number) => new Date(ms - new Date(ms).getTimezoneOffset() * 60_000).toISOString().slice(0, 16);

interface Filter { tagIds: string[]; period: Period; from: string; to: string }
/** Fora do componente para a escolha continuar ao trocar de página. */
let remembered: Filter | null = null;

const firstFilter = (tags: TagConfig[]): Filter => ({
  tagIds: tags.filter((t) => t.historize && t.dataType !== 'bool').slice(0, 3).map((t) => t.id),
  period: '1', from: toInput(Date.now() - HOUR), to: toInput(Date.now()),
});

/** Nulo quando o período personalizado está incompleto ou invertido. */
function toQuery({ tagIds, period, from, to }: Filter): HistoryQuery | null {
  const end = period === 'custom' ? Date.parse(to) : Date.now();
  const start = period === 'custom' ? Date.parse(from) : end - Number(period) * HOUR;
  return start < end ? { tagIds, from: new Date(start).toISOString(), to: new Date(end).toISOString() } : null;
}

/** Um gráfico por unidade, porque °C e bar não cabem na mesma escala. Cada tag Bool ganha uma faixa própria. */
interface Panel { key: string; unit: string; bool: boolean; tags: TagConfig[] }
function toPanels(tags: TagConfig[]): { panels: Panel[]; colors: Map<string, string> } {
  const panels = new Map<string, Panel>();
  const colors = new Map<string, string>();
  const used = new Map<string, number>();
  for (const tag of tags) {
    const bool = tag.dataType === 'bool';
    // A posição vem do cadastro, e não da seleção: marcar outra tag não muda a cor das que já estão na tela.
    const index = used.get(bool ? 'bool' : tag.unit) ?? 0;
    used.set(bool ? 'bool' : tag.unit, index + 1);
    colors.set(tag.id, COLORS[index % COLORS.length]);
    const key = bool ? tag.id : `${tag.unit}:${Math.floor(index / COLORS.length)}`;
    if (!panels.has(key)) panels.set(key, { key, unit: tag.unit, bool, tags: [] });
    panels.get(key)!.tags.push(tag);
  }
  return { panels: [...panels.values()].sort((a, b) => Number(a.bool) - Number(b.bool)), colors };
}

type Data = { view: 'chart'; query: HistoryQuery; series: HistorySeries[] } | { view: 'table'; query: HistoryQuery; readings: HistoryReading[] };

export function HistoryPage() {
  const tags = useStore((s) => s.tags);
  const [filter, setFilter] = useState<Filter>(() => remembered ?? firstFilter(tags));
  const [view, setView] = useState<Data['view']>('chart');
  const [data, setData] = useState<Data | null>(null);
  const [loading, setLoading] = useState(false);
  const [exporting, setExporting] = useState(false);
  const sequence = useRef(0);

  const change = (next: Partial<Filter>) => setFilter((f) => (remembered = { ...f, ...next }));
  const selected = useMemo(() => tags.filter((t) => filter.tagIds.includes(t.id)), [tags, filter.tagIds]);
  const { panels, colors } = useMemo(() => toPanels(tags), [tags]);
  const invalid = toQuery(filter) === null;

  async function load() {
    const ticket = ++sequence.current;
    const query = toQuery(filter);
    if (!query || selected.length === 0) { setData(null); setLoading(false); return; }
    setLoading(true);
    try {
      const next: Data = view === 'chart'
        ? { view, query, series: await request('history.query', query) }
        : { view, query, readings: await request('history.list', query) };
      if (ticket === sequence.current) setData(next);
    } catch (error) {
      // Resposta de uma consulta já substituída não interessa mais.
      if (ticket !== sequence.current) return;
      setData(null);
      toast('error', error instanceof BridgeFailure ? error.message : String(error));
    } finally {
      if (ticket === sequence.current) setLoading(false);
    }
  }
  useEffect(() => {
    // Espera a pessoa terminar de marcar as tags ou de digitar a data.
    const timer = setTimeout(load, 250);
    return () => clearTimeout(timer);
  }, [filter, view]);
  useEffect(() => () => { sequence.current++; }, []);

  const empty = data && (data.view === 'chart' ? data.series.every((s) => s.points.length === 0) : data.readings.length === 0);

  if (tags.length === 0) return <div className="flex h-full p-6"><Empty icon={Tags} title="Nenhuma tag cadastrada" text="Cadastre as variáveis do CLP para gravar e consultar o histórico."><Button variant="primary" onClick={() => actions.go('tags')}>Ir para Tags</Button></Empty></div>;
  return (
    <div className="flex h-full flex-col p-6">
      <PageHeader title="Histórico" text="Leituras gravadas no banco, por tag e período.">
        <Button icon={RefreshCw} busy={loading} disabled={selected.length === 0 || invalid} onClick={load}>Atualizar</Button>
        <Button variant="primary" icon={FileDown} disabled={selected.length === 0 || invalid} onClick={() => setExporting(true)}>Exportar CSV</Button>
      </PageHeader>
      <div className="flex min-h-0 flex-1 gap-4">
        <TagPicker tags={tags} colors={colors} selected={filter.tagIds} onChange={(tagIds) => change({ tagIds })} />
        <section className="flex min-w-0 flex-1 flex-col gap-3">
          <div className="flex flex-wrap items-center gap-3">
            <Segmented label="Período" value={filter.period} options={PERIODS}
              onChange={(period) => {
                const current = toQuery(filter);
                change(period === 'custom' && current ? { period, from: toInput(Date.parse(current.from)), to: toInput(Date.parse(current.to)) } : { period });
              }} />
            {filter.period === 'custom' && (
              <div className="flex items-center gap-2 text-ink2">
                <input type="datetime-local" aria-label="Início" aria-invalid={invalid} className="field !w-48 font-mono" value={filter.from} onChange={(e) => change({ from: e.target.value })} />
                até
                <input type="datetime-local" aria-label="Fim" aria-invalid={invalid} className="field !w-48 font-mono" value={filter.to} onChange={(e) => change({ to: e.target.value })} />
              </div>
            )}
            <span className="ml-auto" />
            <Segmented label="Visualização" value={view} onChange={(next) => setView(next)} options={[['chart', 'Gráfico'], ['table', 'Leituras']]} />
          </div>
          {invalid ? <p role="alert" className="text-crit-ink">O início do período deve ser antes do fim.</p>
            : selected.length === 0 ? <Frame><Empty icon={ChartLine} title="Escolha as tags" text="Marque na lista ao lado o que você quer consultar." /></Frame>
            : !data ? <Frame>{loading && <p className="m-auto text-ink3">Consultando o banco…</p>}</Frame>
            : empty ? <NoReadings />
            : data.view === 'chart' ? <Charts data={data} panels={panels} colors={colors} loading={loading} />
            : <Readings readings={data.readings} loading={loading} />}
        </section>
      </div>
      {exporting && <ExportDialog count={selected.length} query={() => toQuery(filter)} onClose={() => setExporting(false)} />}
    </div>
  );
}

const Frame = ({ children }: { children: ReactNode }) => <div className="flex min-h-0 flex-1 rounded-xl border border-line bg-panel">{children}</div>;

function NoReadings() {
  const recording = useStore((s) => s.historian.enabled);
  return (
    <Frame>
      {recording
        ? <Empty icon={ChartLine} title="Nenhuma leitura neste período" text="Escolha um período maior ou confira se a tag está marcada para gravar no histórico." />
        : <Empty icon={ChartLine} title="Nenhuma leitura neste período" text="A gravação está desligada. Ligue “Gravar leituras no banco” na página Conexão para o histórico começar."><Button variant="primary" icon={Settings2} onClick={() => actions.go('settings')}>Ir para Conexão</Button></Empty>}
    </Frame>
  );
}

function TagPicker({ tags, colors, selected, onChange }: { tags: TagConfig[]; colors: Map<string, string>; selected: string[]; onChange(ids: string[]): void }) {
  const [search, setSearch] = useState('');
  const shown = tags.filter((t) => `${t.name} ${t.description ?? ''}`.toLowerCase().includes(search.toLowerCase()));
  const all = shown.length > 0 && shown.every((t) => selected.includes(t.id));
  const toggleAll = () => {
    const ids = shown.map((t) => t.id);
    onChange(all ? selected.filter((id) => !ids.includes(id)) : [...new Set([...selected, ...ids])]);
  };
  return (
    <aside aria-label="Tags" className="flex w-64 shrink-0 flex-col rounded-xl border border-line bg-panel">
      <div className="border-b border-line p-3">
        <label className="relative block"><Search size={16} className="absolute top-2.5 left-2.5 text-ink3" /><input className="field !pl-8" placeholder="Buscar tag" aria-label="Buscar tag" value={search} onChange={(e) => setSearch(e.target.value)} /></label>
        <div className="mt-2 flex items-center justify-between text-xs text-ink3">
          <span>{selected.length} de {tags.length} marcadas</span>
          <button type="button" disabled={shown.length === 0} onClick={toggleAll} className="font-medium text-accent hover:underline">{all ? 'Desmarcar todas' : 'Marcar todas'}</button>
        </div>
      </div>
      <ul className="min-h-0 flex-1 overflow-y-auto p-1.5">
        {shown.map((tag) => {
          const checked = selected.includes(tag.id);
          return (
            <li key={tag.id}>
              <label className="flex cursor-pointer items-center gap-2.5 rounded-md px-2 py-1.5 hover:bg-raised">
                <input type="checkbox" className="size-4 shrink-0" style={{ accentColor: 'var(--accent)' }} checked={checked} onChange={() => onChange(checked ? selected.filter((id) => id !== tag.id) : [...selected, tag.id])} />
                <span className="min-w-0 flex-1 truncate" title={tag.description ?? tag.name}>{tag.name}</span>
                {!tag.historize && <span className="text-xs text-ink3" title="Esta tag não está marcada para gravar">Não grava</span>}
                <span className="shrink-0 text-xs text-ink3">{tag.unit}</span>
                <span className="h-3 w-1 shrink-0 rounded-full" style={{ background: checked ? colors.get(tag.id) : 'transparent' }} />
              </label>
            </li>
          );
        })}
      </ul>
    </aside>
  );
}

// ---------- Gráfico ----------

function Charts({ data, panels, colors, loading }: { data: Extract<Data, { view: 'chart' }>; panels: Panel[]; colors: Map<string, string>; loading: boolean }) {
  const byTag = new Map(data.series.map((s) => [s.tagId, s]));
  const shown = panels.map((p) => ({ ...p, tags: p.tags.filter((t) => byTag.has(t.id)) })).filter((p) => p.tags.length > 0);
  const rows = shown.flatMap((p) => p.tags);
  return (
    <div className={`flex min-h-0 flex-1 flex-col gap-3 overflow-y-auto transition-opacity ${loading ? 'opacity-60' : ''}`}>
      {shown.map((panel) => <PanelChart key={panel.key} panel={panel} series={byTag} colors={colors} query={data.query} />)}
      <div className="shrink-0 overflow-x-auto rounded-xl border border-line bg-panel select-text">
        <table className="w-full text-right">
          <thead className="text-[13px] text-ink2"><tr className="border-b border-line">{['Tag', 'Leituras', 'Mínimo', 'Média', 'Máximo'].map((h) => <th key={h} className="px-4 py-2 font-medium first:text-left">{h}</th>)}</tr></thead>
          <tbody>
            {rows.map((tag) => {
              const stats = byTag.get(tag.id)!.stats;
              const bool = tag.dataType === 'bool';
              return (
                <tr key={tag.id} className="border-b border-line font-mono last:border-0">
                  <td className="px-4 py-2 text-left font-sans font-medium"><span className="mr-2 inline-block h-3 w-1 rounded-full align-middle" style={{ background: colors.get(tag.id) }} />{tag.name}</td>
                  <td className="px-4">{(stats?.count ?? 0).toLocaleString('pt-BR')}</td>
                  <td className="px-4">{formatTagValue(tag, stats?.min)}</td>
                  <td className="px-4">{bool && stats ? `${formatNumber(stats.average * 100, 1)} % em 1` : formatTagValue(tag, stats?.average)}</td>
                  <td className="px-4">{formatTagValue(tag, stats?.max)}</td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>
    </div>
  );
}

/** Ponto mais próximo do cursor, por busca binária. */
function nearest(points: HistorySeries['points'], t: number) {
  let low = 0, high = points.length - 1;
  while (low < high) {
    const middle = (low + high) >> 1;
    if (points[middle].t < t) low = middle + 1; else high = middle;
  }
  const before = points[low - 1];
  return before && t - before.t < points[low].t - t ? before : points[low];
}

const escapeHtml = (text: string) => text.replace(/[&<>"]/g, (c) => `&#${c.charCodeAt(0)};`);

function PanelChart({ panel, series, colors, query }: { panel: Panel; series: Map<string, HistorySeries>; colors: Map<string, string>; query: HistoryQuery }) {
  const onChange = useStore((s) => s.historian.mode === 'onChange');
  // Uma série vazia atrapalha o cursor sincronizado do ECharts, então fica só na legenda.
  const drawn = panel.tags.filter((t) => series.get(t.id)!.points.length > 0);
  const from = Date.parse(query.from);
  const to = Date.parse(query.to);
  const element = useChart(({ width, height }) => {
    const c = themeColors();
    const long = to - from > 20 * HOUR;
    const decimals = Math.max(...panel.tags.map((t) => t.decimalPlaces));
    return {
      animation: false,
      // Margens fixas alinham o tempo entre os gráficos empilhados.
      grid: { left: 64, right: 20, top: 8, bottom: panel.bool ? 6 : 24 },
      xAxis: {
        type: 'time', min: from, max: to, axisLine: { lineStyle: { color: c.line } }, axisTick: { show: false }, splitNumber: Math.max(2, Math.floor(width / 160)),
        axisLabel: { show: !panel.bool, color: c.ink3, fontSize: 11, hideOverlap: true, formatter: (t: number) => (long ? formatShortDateTime(t) : formatTime(t)) },
        axisPointer: { label: { show: false } },
      },
      yAxis: {
        type: 'value', scale: true, ...(panel.bool ? { min: 0, max: 1, interval: 1 } : { splitNumber: Math.max(2, Math.floor(height / 45)), minInterval: 10 ** -decimals }),
        axisLabel: { color: c.ink3, fontSize: 11, formatter: (v: number) => v.toLocaleString('pt-BR') }, splitLine: { lineStyle: { color: c.line } },
      },
      tooltip: {
        trigger: 'axis', backgroundColor: c.raised, borderColor: c.line, textStyle: { color: c.ink, fontSize: 12 }, axisPointer: { lineStyle: { color: c.ink3 } }, confine: true,
        formatter: (items: { axisValue: number }[]) => {
          const t = items[0].axisValue;
          const lines = drawn.map((tag) => {
            const point = nearest(series.get(tag.id)!.points, t);
            return `<span style="color:${colors.get(tag.id)}">━</span> ${escapeHtml(tag.name)} <b>${point && point.v !== null ? escapeHtml(formatTagValue(tag, point.v)) : 'sem leitura'}</b>`;
          });
          return [formatDateTime(new Date(t).toISOString()), ...lines].join('<br>');
        },
      },
      series: drawn.map((tag) => {
        const points = series.get(tag.id)!.points;
        const color = colors.get(tag.id);
        return {
          id: tag.id, name: tag.name, type: 'line', connectNulls: false,
          // Uma leitura sozinha não forma linha, então precisa do marcador para aparecer.
          showSymbol: points.length < 3, symbolSize: 8,
          // Gravado por mudança, o valor se manteve até a leitura seguinte: degrau, e não rampa.
          step: panel.bool || onChange ? 'end' : false,
          lineStyle: { width: 2, color }, itemStyle: { color }, areaStyle: panel.bool ? { color, opacity: 0.25 } : undefined,
          data: points.map((p) => [p.t, p.v]),
        };
      }),
    };
  }, [panel.tags.map((t) => t.id).join(), series, onChange], 'history');

  return (
    <figure className={`flex shrink-0 flex-col rounded-xl border border-line bg-panel ${panel.bool ? 'h-24' : 'min-h-56 flex-1'}`}>
      <figcaption className="flex flex-wrap items-center gap-x-4 gap-y-1 px-4 pt-2.5 pb-1 text-[13px]">
        {panel.tags.map((tag) => <span key={tag.id} className="flex items-center gap-1.5 font-medium text-ink2"><span className="h-0.5 w-3.5 rounded-full" style={{ background: colors.get(tag.id) }} />{tag.name}{!drawn.includes(tag) && <span className="font-normal text-ink3">sem leituras</span>}</span>)}
        {panel.unit && <span className="ml-auto font-mono text-xs text-ink3">{panel.unit}</span>}
      </figcaption>
      <div ref={element} className="min-h-0 w-full flex-1" role="img" aria-label={`Histórico de ${panel.tags.map((t) => t.name).join(', ')}`} />
    </figure>
  );
}

// ---------- Leituras ----------

function Readings({ readings, loading }: { readings: HistoryReading[]; loading: boolean }) {
  const tagMap = useStore((s) => s.tagMap);
  return (
    <>
      <div className={`min-h-0 flex-1 overflow-auto rounded-xl border border-line bg-panel transition-opacity select-text ${loading ? 'opacity-60' : ''}`}>
        <table className="w-full text-left">
          <thead className="sticky top-0 bg-panel text-[13px] text-ink2 shadow-[0_1px_0_var(--line)]"><tr>{['Horário', 'Tag', 'Valor', 'Qualidade'].map((h) => <th key={h} className="px-4 py-2.5 font-medium">{h}</th>)}</tr></thead>
          <tbody>
            {readings.map((reading, i) => {
              const tag = tagMap.get(reading.tagId);
              return tag && (
                <tr key={i} className="border-b border-line last:border-0">
                  <td className="px-4 py-1.5 font-mono text-xs whitespace-nowrap text-ink3">{formatDateTime(reading.timestamp)}</td>
                  <td className="px-4 font-medium whitespace-nowrap">{tag.name}</td>
                  <td className="px-4 font-mono whitespace-nowrap">{formatTagValue(tag, reading.value)}</td>
                  <td className={`w-full px-4 ${reading.quality === 'good' ? 'text-ink2' : 'text-warn'}`}>{QUALITY[reading.quality]}</td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>
      {readings.length >= 500 && <p className="text-xs text-ink3">Mostrando as 500 leituras mais recentes do período. O CSV traz todas.</p>}
    </>
  );
}

// ---------- Exportação ----------

function ExportDialog({ count, query, onClose }: { count: number; query(): HistoryQuery | null; onClose(): void }) {
  const [layout, setLayout] = useState<CsvLayout>('tagPerColumn');
  const [format, setFormat] = useState<CsvFormat>('brazilian');
  const [busy, setBusy] = useState(false);

  async function save() {
    const period = query();
    if (!period) return;
    setBusy(true);
    const response = await call('history.export', { ...period, layout, format });
    setBusy(false);
    if (!response?.result.filePath) return; // cancelou ou falhou: a janela continua aberta para tentar de novo
    const { filePath, rows } = response.result;
    toast('ok', `${rows.toLocaleString('pt-BR')} linhas salvas em ${filePath}.${rows >= EXCEL_ROWS ? ' O Excel só abre as primeiras 1.048.576; divida o período para ver tudo nele.' : ''}`);
    onClose();
  }

  return (
    <Dialog title="Exportar CSV" onClose={() => { if (!busy) onClose(); }} footer={<><Button variant="ghost" disabled={busy} onClick={onClose}>Cancelar</Button><Button variant="primary" icon={FileDown} busy={busy} onClick={save}>{busy ? 'Exportando…' : 'Escolher arquivo'}</Button></>}>
      <div className="flex flex-col gap-4">
        <p className="text-ink2">{count === 1 ? 'Todas as leituras da tag marcada' : `Todas as leituras das ${count} tags marcadas`}, no período escolhido.</p>
        <SelectField label="Organização" value={layout} onChange={(next) => setLayout(next)} options={[['tagPerColumn', 'Uma coluna por tag'], ['readingPerRow', 'Uma linha por leitura']]}
          hint={layout === 'tagPerColumn' ? 'Boa para gráficos no Excel. Célula vazia significa sem leitura válida.' : 'Inclui o endereço e a qualidade de cada leitura.'} />
        <SelectField label="Formato" value={format} onChange={(next) => setFormat(next)} options={[['brazilian', 'Excel em português'], ['international', 'Internacional']]}
          hint={format === 'brazilian' ? 'Colunas separadas por ponto e vírgula, decimal com vírgula.' : 'Colunas separadas por vírgula, decimal com ponto, data ISO 8601.'} />
      </div>
    </Dialog>
  );
}
