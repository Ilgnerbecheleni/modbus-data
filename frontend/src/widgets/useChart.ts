import { GaugeChart, LineChart } from 'echarts/charts';
import { GridComponent, MarkLineComponent, TooltipComponent } from 'echarts/components';
import * as echarts from 'echarts/core';
import type { EChartsCoreOption } from 'echarts/core';
import { CanvasRenderer } from 'echarts/renderers';
import { useEffect, useRef } from 'react';
import { useStore } from '../store';

// Só as partes usadas do ECharts entram no pacote final.
echarts.use([GaugeChart, LineChart, GridComponent, MarkLineComponent, TooltipComponent, CanvasRenderer]);

/** O canvas não entende variáveis de CSS, então as cores do tema são lidas aqui. */
export function themeColors() {
  const style = getComputedStyle(document.documentElement);
  const read = (name: string) => style.getPropertyValue(name).trim();
  return { ink: read('--ink'), ink2: read('--ink2'), ink3: read('--ink3'), line: read('--line'), raised: read('--raised'), panel: read('--panel'), crit: read('--crit') };
}

/** `build` recebe o tamanho em pixels para adaptar fontes e margens. Gráficos do mesmo `group` mostram o cursor juntos. */
export function useChart(build: (size: { width: number; height: number }) => EChartsCoreOption, deps: unknown[], group?: string) {
  const element = useRef<HTMLDivElement>(null);
  const chart = useRef<echarts.ECharts>(undefined);
  const theme = useStore((s) => s.theme);
  const latest = useRef(build);
  latest.current = build;

  const draw = () => {
    const el = element.current;
    if (el && el.clientWidth > 0 && el.clientHeight > 0)
      chart.current?.setOption(latest.current({ width: el.clientWidth, height: el.clientHeight }));
  };

  useEffect(() => {
    chart.current = echarts.init(element.current!);
    if (group) { chart.current.group = group; echarts.connect(group); }
    const observer = new ResizeObserver(() => { chart.current?.resize(); draw(); });
    observer.observe(element.current!);
    return () => { observer.disconnect(); chart.current?.dispose(); };
  }, []);

  useEffect(draw, [...deps, theme]);
  return element;
}
