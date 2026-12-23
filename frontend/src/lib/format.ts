import type { TagConfig } from '../bridge/contracts';

const formatters = new Map<number, Intl.NumberFormat>();

export function formatNumber(value: number | null | undefined, decimals = 2) {
  if (value === null || value === undefined) return '—';
  let formatter = formatters.get(decimals);
  if (!formatter) {
    formatter = new Intl.NumberFormat('pt-BR', { minimumFractionDigits: decimals, maximumFractionDigits: decimals });
    formatters.set(decimals, formatter);
  }
  return formatter.format(value);
}

export function formatTagValue(tag: TagConfig, value: number | null | undefined) {
  if (value === null || value === undefined) return '—';
  if (tag.dataType === 'bool') return value ? '1' : '0';
  return `${formatNumber(value, tag.decimalPlaces)}${tag.unit ? ` ${tag.unit}` : ''}`;
}

const time = new Intl.DateTimeFormat('pt-BR', { hour: '2-digit', minute: '2-digit', second: '2-digit' });
const dateTime = new Intl.DateTimeFormat('pt-BR', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit', second: '2-digit' });
export const formatTime = (value: string | number) => time.format(new Date(value));
const shortDateTime = new Intl.DateTimeFormat('pt-BR', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' });
export const formatShortDateTime = (value: number) => shortDateTime.format(value).replace(',', '');
export const formatDateTime = (value: string) => dateTime.format(new Date(value));

/** Aceita vírgula ou ponto decimal; nulo quando não é número. */
export function parseNumber(text: string): number | null {
  const clean = text.trim();
  if (!clean) return null;
  const value = Number(clean.includes(',') ? clean.replaceAll('.', '').replace(',', '.') : clean);
  return Number.isFinite(value) ? value : null;
}
