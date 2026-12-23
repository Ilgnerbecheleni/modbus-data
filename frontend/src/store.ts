import { create } from 'zustand';
import { BridgeFailure, onEvent, request } from './bridge/bridge';
import type { AlertsView, AppState, DashboardLayout, LogEntry, ModbusValue, RequestMap, TagConfig } from './bridge/contracts';
import { history } from './lib/history';

export type Page = 'dashboards' | 'history' | 'tags' | 'alerts' | 'settings' | 'logs';
export interface Toast { id: number; kind: 'ok' | 'error'; text: string }
export interface Confirmation { title: string; text: string; action: string; danger?: boolean; resolve(answer: boolean): void }

const MAX_LOGS = 500;

interface Store extends Omit<AppState, 'values'> {
  ready: boolean;
  fatal: string | null;
  values: Record<string, ModbusValue>;
  tagMap: Map<string, TagConfig>;
  page: Page;
  dashboardId: string | null;
  /** Cópia em edição da tela atual; nulo no modo Operação. */
  draft: DashboardLayout | null;
  toasts: Toast[];
  confirmation: Confirmation | null;
  theme: 'dark' | 'light';
}

const initial: Store = {
  ready: false,
  fatal: null,
  connection: { host: '', port: 502, unitId: 1, timeoutMs: 2000, pollingIntervalMs: 1000, autoConnect: true, useSimulator: false },
  status: { status: 'offline', message: null, since: new Date().toISOString() },
  tags: [],
  tagMap: new Map(),
  values: {},
  dashboards: [],
  database: { provider: 'sqlite', sqlite: { filePath: '' }, external: { host: '', port: 1433, database: '', username: '', hasPassword: false, trustServerCertificate: false } },
  historian: { enabled: false, mode: 'interval', intervalMs: 5000, defaultDeadband: 0 },
  historianStatus: { state: 'disabled', message: null, pending: 0 },
  logs: [],
  page: 'dashboards',
  alerts: {
    email: { enabled: false, host: '', port: 587, security: 'startTls', username: '', hasPassword: false, fromAddress: '', fromName: '', recipients: [] },
    rules: [],
    status: { activeRules: [], pending: 0, lastSentAt: null, lastError: null },
  },
  dashboardId: null,
  draft: null,
  toasts: [],
  confirmation: null,
  theme: localStorage.getItem('theme') === 'light' ? 'light' : 'dark',
};

export const useStore = create<Store>(() => initial);
const { setState: set, getState: get } = useStore;

const toTagMap = (tags: TagConfig[]) => new Map(tags.map((tag) => [tag.id, tag]));
const byOrder = (list: DashboardLayout[]) => [...list].sort((a, b) => a.order - b.order);

function applyState({ values, ...state }: AppState) {
  values.forEach(history.push);
  const dashboards = byOrder(state.dashboards);
  set({
    ...state,
    dashboards,
    tagMap: toTagMap(state.tags),
    values: Object.fromEntries(values.map((v) => [v.tagId, v])),
    dashboardId: dashboards.find((d) => d.id === get().dashboardId)?.id ?? dashboards[0]?.id ?? null,
    ready: true,
  });
}

export async function start() {
  document.documentElement.dataset.theme = get().theme;
  onEvent((event) => {
    switch (event.type) {
      case 'tag.values':
        event.payload.values.forEach(history.push);
        set((s) => ({ values: { ...s.values, ...Object.fromEntries(event.payload.values.map((v) => [v.tagId, v])) } }));
        break;
      case 'connection.status': set({ status: event.payload }); break;
      case 'historian.status': set({ historianStatus: event.payload }); break;
      case 'alert.status': actions.setAlerts({ status: event.payload }); break;
      case 'log.entry': set((s) => ({ logs: [...s.logs.slice(1 - MAX_LOGS), event.payload] as LogEntry[] })); break;
    }
  });
  try { applyState(await request('app.getState', null)); }
  catch (error) { set({ fatal: (error as Error).message }); }
}

let toastId = 0;
export function toast(kind: Toast['kind'], text: string) {
  const id = ++toastId;
  set((s) => ({ toasts: [...s.toasts.slice(-3), { id, kind, text }] }));
  setTimeout(() => dismissToast(id), kind === 'error' ? 8000 : 3000);
}
export const dismissToast = (id: number) => set((s) => ({ toasts: s.toasts.filter((t) => t.id !== id) }));

/** Pedido com aviso automático em caso de erro. Devolve undefined quando falhou. */
export async function call<K extends keyof RequestMap>(type: K, payload: RequestMap[K]['payload']) {
  try { return { result: await request(type, payload) }; }
  catch (error) {
    toast('error', error instanceof BridgeFailure ? error.message : String(error));
    return undefined;
  }
}

export function confirm(options: Omit<Confirmation, 'resolve'>) {
  return new Promise<boolean>((resolve) =>
    set({ confirmation: { ...options, resolve: (answer) => { set({ confirmation: null }); resolve(answer); } } }));
}

export function toggleTheme() {
  const theme = get().theme === 'dark' ? 'light' : 'dark';
  localStorage.setItem('theme', theme);
  document.documentElement.dataset.theme = theme;
  set({ theme });
}

/** Sair da edição com alterações exige confirmação. Devolve falso se o usuário desistiu. */
async function leaveDraft() {
  const { draft, dashboards } = get();
  if (!draft) return true;
  const saved = dashboards.find((d) => d.id === draft.id);
  const changed = JSON.stringify(saved) !== JSON.stringify(draft);
  if (changed && !(await confirm({ title: 'Descartar alterações?', text: `As mudanças na tela "${draft.name}" não foram salvas.`, action: 'Descartar', danger: true }))) return false;
  set({ draft: null });
  return true;
}

export const actions = {
  async go(page: Page) { if (page === get().page || (await leaveDraft())) set({ page }); },
  async openDashboard(id: string) { if (await leaveDraft()) set({ page: 'dashboards', dashboardId: id }); },
  edit() {
    const current = get().dashboards.find((d) => d.id === get().dashboardId);
    if (current) set({ draft: structuredClone(current) });
  },
  updateDraft(change: (draft: DashboardLayout) => DashboardLayout) { set((s) => ({ draft: s.draft && change(s.draft) })); },
  discard: leaveDraft,

  async saveDashboard(dashboard: DashboardLayout) {
    const saved = await call('dashboard.save', dashboard);
    if (!saved) return false;
    set((s) => ({
      dashboards: byOrder([...s.dashboards.filter((d) => d.id !== dashboard.id), saved.result]),
      dashboardId: dashboard.id,
    }));
    return true;
  },
  async createDashboard(name: string, widgets: DashboardLayout['widgets'] = []) {
    const order = Math.max(-1, ...get().dashboards.map((d) => d.order)) + 1;
    const dashboard = { schemaVersion: 1, id: crypto.randomUUID(), name, order, columns: 12, cellHeightPx: 80, widgets };
    if (await actions.saveDashboard(dashboard)) actions.edit();
  },
  async deleteDashboard(dashboard: DashboardLayout) {
    if (!(await confirm({ title: 'Excluir tela?', text: `A tela "${dashboard.name}" e seus ${dashboard.widgets.length} widgets serão excluídos.`, action: 'Excluir', danger: true }))) return;
    if (!(await call('dashboard.delete', { id: dashboard.id }))) return;
    set((s) => {
      const dashboards = s.dashboards.filter((d) => d.id !== dashboard.id);
      return { dashboards, draft: null, dashboardId: dashboards[0]?.id ?? null };
    });
  },
  setTags(tags: TagConfig[]) { set({ tags, tagMap: toTagMap(tags) }); },
  setAlerts(changes: Partial<AlertsView>) { set((s) => ({ alerts: { ...s.alerts, ...changes } })); },
  async loadDemo() {
    const demo = await call('demo.load', null);
    if (demo) { applyState(demo.result); set({ page: 'dashboards' }); }
  },
};
