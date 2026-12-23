import { Activity, CircleDot, Cylinder, Gauge, Hash, MousePointerClick, SlidersHorizontal, ToggleRight, type LucideIcon } from 'lucide-react';
import type { AlarmLimits, DashboardLayout, GridPosition, ModbusValue, TagConfig, WidgetConfig } from '../bridge/contracts';
import { suggestIcon } from './processIcons';

export type WidgetType = WidgetConfig['type'];

export const COLORS = ['#338ced', '#e76624', '#00a888', '#d28e05', '#e24d8b', '#0aac23', '#9887ef', '#eb6263'];

interface CatalogEntry { type: WidgetType; name: string; hint: string; icon: LucideIcon; group: 'Visualização' | 'Controle'; w: number; h: number }

export const CATALOG: CatalogEntry[] = [
  { type: 'numericCard', name: 'Card numérico', hint: 'Valor, tendência e alarme', icon: Hash, group: 'Visualização', w: 3, h: 2 },
  { type: 'gauge', name: 'Manômetro', hint: 'Mostrador com faixas', icon: Gauge, group: 'Visualização', w: 3, h: 4 },
  { type: 'tank', name: 'Tanque', hint: 'Nível com alarme', icon: Cylinder, group: 'Visualização', w: 3, h: 3 },
  { type: 'statusLed', name: 'Sinaleiro', hint: 'Ligado ou desligado', icon: CircleDot, group: 'Visualização', w: 3, h: 2 },
  { type: 'trend', name: 'Tendência', hint: 'Linha em tempo real', icon: Activity, group: 'Visualização', w: 6, h: 3 },
  { type: 'commandButton', name: 'Botão', hint: 'Pulso ou retentivo', icon: MousePointerClick, group: 'Controle', w: 3, h: 2 },
  { type: 'toggleSwitch', name: 'Chave', hint: 'Liga e desliga', icon: ToggleRight, group: 'Controle', w: 3, h: 2 },
  { type: 'setpoint', name: 'Setpoint', hint: 'Digitar ou deslizar', icon: SlidersHorizontal, group: 'Controle', w: 3, h: 2 },
];
export const catalogEntry = (type: WidgetType) => CATALOG.find((entry) => entry.type === type)!;

/** As mesmas regras de CheckTag no C#, para a tela só oferecer tags que servem. */
export function isCompatible(type: WidgetType, tag: TagConfig) {
  const bool = tag.dataType === 'bool';
  const writable = tag.access === 'readWrite';
  switch (type) {
    case 'statusLed': return bool;
    case 'commandButton': return writable;
    case 'toggleSwitch': return writable && bool;
    case 'setpoint': return writable && !bool;
    case 'gauge': case 'tank': case 'trend': case 'numericCard': return !bool;
  }
}

export function createWidget(type: WidgetType, position: GridPosition, tag?: TagConfig, color = COLORS[0]): WidgetConfig {
  const base = { id: crypto.randomUUID(), title: tag?.name ?? '', color, tagId: tag?.id ?? null, position };
  const min = tag?.writeMin ?? 0;
  const max = tag?.writeMax ?? (tag?.unit === '%' ? 100 : 100);
  switch (type) {
    case 'numericCard': return { ...base, type, icon: suggestIcon(tag), alarm: null, showTimestamp: true };
    case 'gauge': return { ...base, type, min, max, bands: suggestBands(min, max), alarm: null };
    case 'tank': return { ...base, type, min, max, alarm: null };
    case 'statusLed': return { ...base, type, onText: 'Ligado', offText: 'Parado', onColor: '#0aac23', offColor: '#6f7a80' };
    case 'trend': return { ...base, type, maxPoints: 240, alarm: null };
    case 'commandButton': return { ...base, type, mode: 'pulse', onValue: 1, offValue: 0, pulseMs: 500, requireConfirmation: false };
    case 'toggleSwitch': return { ...base, type, onText: 'Ligado', offText: 'Desligado', requireConfirmation: false };
    case 'setpoint': return { ...base, type, input: 'numeric', min, max, step: tag?.decimalPlaces ? 0.1 : 1, requireConfirmation: true };
  }
}

export const suggestBands = (min: number, max: number) => {
  const at = (ratio: number) => Number((min + (max - min) * ratio).toPrecision(6));
  return [
    { from: min, to: at(0.7), color: '#0aac23' },
    { from: at(0.7), to: at(0.85), color: '#fbb315' },
    { from: at(0.85), to: max, color: '#dc3c3d' },
  ];
};

/** Monta uma tela a partir do cadastro: escolhe o widget pelo tipo e pela permissão de cada tag. */
export function autoLayout(tags: TagConfig[]): WidgetConfig[] {
  const picks: { type: WidgetType; tag: TagConfig }[] = [];
  const numeric = tags.filter((t) => t.enabled && t.dataType !== 'bool');
  const readings = numeric.filter((t) => t.access === 'readOnly');
  readings.slice(0, 2).forEach((tag) => picks.push({ type: 'gauge', tag }));
  if (readings[0]) picks.push({ type: 'trend', tag: readings[0] });
  readings.slice(2).forEach((tag) => picks.push({ type: 'numericCard', tag }));
  tags.filter((t) => t.enabled && t.dataType === 'bool').forEach((tag) =>
    picks.push({ type: tag.access === 'readWrite' ? 'toggleSwitch' : 'statusLed', tag }));
  numeric.filter((t) => t.access === 'readWrite').forEach((tag) => picks.push({ type: 'setpoint', tag }));

  const colorOf = new Map(tags.map((tag, i) => [tag.id, COLORS[i % COLORS.length]]));
  let x = 0, y = 0, rowHeight = 0;
  return picks.map(({ type, tag }) => {
    const { w, h } = catalogEntry(type);
    if (x + w > 12) { x = 0; y += rowHeight; rowHeight = 0; }
    const widget = createWidget(type, { x, y, w, h }, tag, colorOf.get(tag.id));
    x += w;
    rowHeight = Math.max(rowHeight, h);
    return widget;
  });
}

// ---------- Alarmes ----------

export type AlarmState = 'high' | 'low' | null;

export function alarmState(limits: AlarmLimits | null, value: ModbusValue | undefined): AlarmState {
  if (!limits || value?.quality !== 'good' || value.scaledValue === null) return null;
  if (limits.high !== null && value.scaledValue > limits.high) return 'high';
  if (limits.low !== null && value.scaledValue < limits.low) return 'low';
  return null;
}

export interface ActiveAlarm { key: string; title: string; dashboard: DashboardLayout; state: 'high' | 'low'; value: number; limit: number; tag: TagConfig }

/** Alarmes de todas as telas, inclusive das que não estão abertas. Uma tag com o mesmo limite conta uma vez. */
export function activeAlarms(dashboards: DashboardLayout[], tags: Map<string, TagConfig>, values: Record<string, ModbusValue>): ActiveAlarm[] {
  const found = new Map<string, ActiveAlarm>();
  for (const dashboard of dashboards)
    for (const widget of dashboard.widgets) {
      if (!('alarm' in widget) || !widget.tagId) continue;
      const tag = tags.get(widget.tagId);
      const state = alarmState(widget.alarm, values[widget.tagId]);
      if (!tag || !state) continue;
      const limit = widget.alarm![state]!;
      const key = `${tag.id}:${state}:${limit}`;
      if (!found.has(key)) found.set(key, { key, title: widget.title || tag.name, dashboard, state, value: values[tag.id].scaledValue!, limit, tag });
    }
  return [...found.values()];
}
