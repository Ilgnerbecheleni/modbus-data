import { BellRing, ChartLine, CircleCheck, CircleX, Database, LayoutDashboard, Mail, Moon, ScrollText, Settings2, Sun, Tags, X } from 'lucide-react';
import { useEffect, useState, type ReactNode } from 'react';
import { activeAlarms } from '../lib/catalog';
import { formatNumber, formatTagValue } from '../lib/format';
import { actions, dismissToast, toggleTheme, useStore, type Page } from '../store';
import { Button, Dialog, IconButton } from './ui';

const PAGES = [['dashboards', 'Telas', LayoutDashboard], ['history', 'Histórico', ChartLine], ['tags', 'Tags', Tags], ['alerts', 'Alertas', Mail], ['settings', 'Conexão', Settings2], ['logs', 'Logs', ScrollText]] as const;

export function Shell({ children }: { children: ReactNode }) {
  const page = useStore((s) => s.page);
  const theme = useStore((s) => s.theme);
  return (
    <div className="flex h-full">
      <nav aria-label="Principal" className="flex w-20 shrink-0 flex-col items-center gap-1 border-r border-line bg-panel py-3">
        <Logo />
        {PAGES.map(([key, label, Icon]) => (
          <button key={key} type="button" aria-current={page === key ? 'page' : undefined} onClick={() => actions.go(key as Page)}
            className={`flex w-16 flex-col items-center gap-1 rounded-lg py-2 text-xs font-medium transition ${page === key ? 'bg-raised text-accent' : 'text-ink3 hover:text-ink'}`}><Icon size={20} />{label}</button>
        ))}
        <span className="mt-auto" />
        <IconButton icon={theme === 'dark' ? Sun : Moon} label={theme === 'dark' ? 'Tema claro' : 'Tema escuro'} onClick={toggleTheme} />
      </nav>
      <div className="flex min-w-0 flex-1 flex-col"><TopBar /><main className="min-h-0 flex-1">{children}</main></div>
      <Toasts />
      <ConfirmDialog />
    </div>
  );
}

/** Um ponteiro de manômetro. */
const Logo = () => (
  <svg viewBox="0 0 32 32" className="mb-3 size-9" aria-hidden>
    <path d="M6 22a11.5 11.5 0 1 1 20 0" fill="none" stroke="var(--line)" strokeWidth="4" strokeLinecap="round" />
    <path d="M6 22A11.5 11.5 0 0 1 16 4.8" fill="none" stroke="var(--accent)" strokeWidth="4" strokeLinecap="round" />
    <path d="M16 17 22 9" stroke="var(--ink)" strokeWidth="2.5" strokeLinecap="round" /><circle cx="16" cy="17" r="2.6" fill="var(--ink)" />
  </svg>
);

const STATUS = { online: ['Online', 'var(--good)'], reconnecting: ['Reconectando', 'var(--warn)'], offline: ['Offline', 'var(--ink3)'] } as const;

function TopBar() {
  const { status, connection, historianStatus: db } = useStore();
  const [label, color] = STATUS[status.status];
  const target = connection.useSimulator ? 'CLP simulado' : `${connection.host}:${connection.port}`;
  return (
    <header className="flex h-12 shrink-0 items-center gap-3 border-b border-line bg-panel px-4">
      <button type="button" title={status.message ?? undefined} onClick={() => actions.go('settings')} className="flex min-w-0 items-center gap-2 rounded-md px-1 py-1">
        <span className={`size-2.5 shrink-0 rounded-full ${status.status === 'reconnecting' ? 'animate-pulse' : ''}`} style={{ background: color }} />
        <span className="font-semibold">{label}</span><span className="truncate font-mono text-ink3">{target}</span>
      </button>
      {status.status === 'reconnecting' && status.message && <span className="truncate text-ink2">{status.message}</span>}
      <span className="ml-auto" />
      <AlarmBell />
      <button type="button" title={db.message ?? undefined} onClick={() => actions.go('settings')} className={`flex shrink-0 items-center gap-1.5 rounded-md px-1 py-1 ${db.state === 'error' ? 'text-crit-ink' : db.state === 'recording' ? 'text-ink' : 'text-ink3'}`}>
        <Database size={16} />{db.state === 'error' ? `Banco fora (${db.pending} na fila)` : db.state === 'recording' ? 'Gravando' : 'Histórico desligado'}
      </button>
      <Clock />
    </header>
  );
}

function AlarmBell() {
  const { dashboards, tagMap, values } = useStore();
  const [open, setOpen] = useState(false);
  const alarms = activeAlarms(dashboards, tagMap, values);
  if (alarms.length === 0) return <span className="flex shrink-0 items-center gap-1.5 text-ink3"><CircleCheck size={16} />Sem alarmes</span>;
  return (
    <div className="relative shrink-0" onBlur={(e) => { if (!e.currentTarget.contains(e.relatedTarget)) setOpen(false); }}>
      <button type="button" aria-expanded={open} onClick={() => setOpen(!open)} className="flex h-8 items-center gap-2 rounded-md bg-crit px-3 font-semibold text-white"><BellRing size={16} />{alarms.length} {alarms.length === 1 ? 'alarme' : 'alarmes'}</button>
      {open && (
        <ul className="enter absolute right-0 z-50 mt-2 w-80 overflow-hidden rounded-xl border border-line bg-panel shadow-2xl">
          {alarms.map((a) => (
            <li key={a.key} className="border-b border-line last:border-0">
              <button type="button" onClick={() => { setOpen(false); void actions.openDashboard(a.dashboard.id); }} className="flex w-full items-center justify-between gap-3 px-4 py-2.5 text-left hover:bg-raised">
                <span className="min-w-0"><span className="block truncate font-medium">{a.title}</span><span className="text-xs text-ink3">{a.state === 'high' ? 'Acima de' : 'Abaixo de'} {formatNumber(a.limit, a.tag.decimalPlaces)}, na tela {a.dashboard.name}</span></span>
                <span className="shrink-0 font-mono font-medium text-crit-ink">{formatTagValue(a.tag, a.value)}</span>
              </button>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}

function Clock() {
  const [now, setNow] = useState(new Date());
  useEffect(() => { const timer = setInterval(() => setNow(new Date()), 1000); return () => clearInterval(timer); }, []);
  return <time className="shrink-0 font-mono text-ink2">{now.toLocaleTimeString('pt-BR')}</time>;
}

function Toasts() {
  const toasts = useStore((s) => s.toasts);
  return (
    <div role="status" className="fixed right-4 bottom-4 z-50 flex w-96 flex-col gap-2">
      {toasts.map((t) => (
        <div key={t.id} className="enter flex items-start gap-2.5 rounded-lg border border-line bg-raised p-3 shadow-xl">
          {t.kind === 'ok' ? <CircleCheck size={18} className="shrink-0 text-good" /> : <CircleX size={18} className="shrink-0 text-crit" />}
          <span className="min-w-0 flex-1 break-words">{t.text}</span>
          <button type="button" aria-label="Fechar aviso" onClick={() => dismissToast(t.id)} className="text-ink3 hover:text-ink"><X size={16} /></button>
        </div>
      ))}
    </div>
  );
}

function ConfirmDialog() {
  const c = useStore((s) => s.confirmation);
  if (!c) return null;
  return (
    <Dialog title={c.title} onClose={() => c.resolve(false)} footer={<><Button variant="ghost" onClick={() => c.resolve(false)}>Cancelar</Button><Button variant={c.danger ? 'danger' : 'primary'} onClick={() => c.resolve(true)}>{c.action}</Button></>}>
      <p className="text-ink2">{c.text}</p>
    </Dialog>
  );
}
