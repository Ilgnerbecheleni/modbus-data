import { CircleAlert, CircleCheck, CircleX, Info, RefreshCw, ScrollText, TriangleAlert } from 'lucide-react';
import { useEffect, useState } from 'react';
import type { CommandAuditEntry } from '../bridge/contracts';
import { Button, Empty, PageHeader, Segmented } from '../components/ui';
import { formatDateTime } from '../lib/format';
import { call, useStore } from '../store';

const LEVELS = { info: [Info, 'text-ink3', 'Informação'], warning: [TriangleAlert, 'text-warn', 'Aviso'], error: [CircleAlert, 'text-crit', 'Erro'] } as const;

export function LogsPage() {
  const logs = useStore((s) => s.logs);
  const [tab, setTab] = useState<'events' | 'audit'>('events');
  const [audit, setAudit] = useState<CommandAuditEntry[]>([]);
  const load = async () => { const response = await call('audit.list', { limit: 200 }); if (response) setAudit(response.result); };
  useEffect(() => { if (tab === 'audit') void load(); }, [tab]);

  return (
    <div className="flex h-full flex-col p-6">
      <PageHeader title="Logs" text="O que aconteceu na comunicação e o que os operadores enviaram.">
        {tab === 'audit' && <Button icon={RefreshCw} onClick={load}>Atualizar</Button>}
        <Segmented label="Tipo de registro" value={tab} onChange={(next) => setTab(next)} options={[['events', 'Eventos'], ['audit', 'Comandos enviados']]} />
      </PageHeader>
      <div className="flex min-h-0 flex-1 flex-col overflow-auto rounded-xl border border-line bg-panel select-text">
        {tab === 'events' ? (
          logs.length === 0 ? <Empty icon={ScrollText} title="Nenhum evento ainda" text="Conexões, quedas e falhas aparecem aqui." /> : (
            <ol>
              {logs.toReversed().map((entry, i) => {
                const [Icon, color, label] = LEVELS[entry.level];
                return (
                  <li key={logs.length - i} className="flex items-start gap-3 border-b border-line px-4 py-2 last:border-0">
                    <Icon size={16} className={`mt-0.5 shrink-0 ${color}`} aria-label={label} />
                    <time className="shrink-0 font-mono text-xs leading-5 text-ink3">{formatDateTime(entry.timestamp)}</time>
                    <span className="w-16 shrink-0 text-ink2">{entry.source}</span>
                    <span className="min-w-0 break-words">{entry.message}</span>
                  </li>
                );
              })}
            </ol>
          )
        ) : audit.length === 0 ? <Empty icon={ScrollText} title="Nenhum comando enviado" text="Toda escrita no dispositivo, aceita ou recusada, fica registrada aqui." /> : (
          <table className="w-full text-left">
            <thead className="sticky top-0 bg-panel text-[13px] text-ink2 shadow-[0_1px_0_var(--line)]"><tr>{['Horário', 'Tag', 'Valor', 'Resultado'].map((h) => <th key={h} className="px-4 py-2.5 font-medium">{h}</th>)}</tr></thead>
            <tbody>
              {audit.map((entry, i) => (
                <tr key={i} className="border-b border-line align-top last:border-0">
                  <td className="px-4 py-2 font-mono text-xs leading-5 whitespace-nowrap text-ink3">{formatDateTime(entry.timestamp)}</td>
                  <td className="px-4 py-2 font-medium whitespace-nowrap">{entry.tagName}</td>
                  <td className="px-4 py-2 font-mono">{entry.commandValue.toLocaleString('pt-BR')}</td>
                  <td className="w-full px-4 py-2">{entry.status === 'success'
                    ? <span className="flex items-center gap-1.5"><CircleCheck size={16} className="text-good" />Confirmado</span>
                    : <span className="flex items-start gap-1.5"><CircleX size={16} className="mt-0.5 shrink-0 text-crit" />{entry.errorMessage}</span>}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
    </div>
  );
}
