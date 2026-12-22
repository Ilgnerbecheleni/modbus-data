import type { ModbusValue } from '../bridge/contracts';

/** v nulo abre um intervalo no gráfico: ligar os pontos por cima de uma queda inventaria leituras. */
export interface Point { t: number; v: number | null }

const MAX_POINTS = 5000;
const buffers = new Map<string, Point[]>();
const EMPTY: Point[] = [];

/** Últimas leituras por tag. Fica fora do estado do React porque só cresce e é grande. */
export const history = {
  push(value: ModbusValue) {
    let buffer = buffers.get(value.tagId);
    if (!buffer) buffers.set(value.tagId, (buffer = []));
    const last = buffer.at(-1);
    if (value.quality === 'good') {
      const t = Date.parse(value.timestamp);
      if (last?.t !== t) buffer.push({ t, v: value.scaledValue });
    } else if (last && last.v !== null) {
      buffer.push({ t: Date.now(), v: null });
    }
    // Corta em blocos, para não deslocar a lista inteira a cada leitura.
    if (buffer.length > MAX_POINTS * 1.2) buffer.splice(0, buffer.length - MAX_POINTS);
  },
  get: (tagId: string | null, count: number) => (tagId ? (buffers.get(tagId) ?? EMPTY).slice(-count) : EMPTY),
};

/** Compara a média do início e do fim da janela; variação menor que 2% da amplitude vista é estável. */
export function tendency(points: Point[]): 'up' | 'down' | 'flat' {
  const values = points.flatMap((p) => (p.v === null ? [] : [p.v]));
  if (values.length < 12) return 'flat';
  const third = Math.floor(values.length / 3);
  const mean = (list: number[]) => list.reduce((a, b) => a + b, 0) / list.length;
  const delta = mean(values.slice(-third)) - mean(values.slice(0, third));
  const scale = Math.max(...values.map(Math.abs), 1e-9);
  return Math.abs(delta) < scale * 0.01 ? 'flat' : delta > 0 ? 'up' : 'down';
}
