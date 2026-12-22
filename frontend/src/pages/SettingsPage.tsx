import { CircleCheck, CircleX, FolderOpen, PlugZap, Power, PowerOff, Save } from 'lucide-react';
import { useState, type ReactNode } from 'react';
import type { ConnectionTestResult, DbConfigInput, DbProvider, HistorianConfig, ModbusConnectionConfig } from '../bridge/contracts';
import { Button, NumberField, PageHeader, Segmented, SelectField, Switch, TextField } from '../components/ui';
import { formatNumber } from '../lib/format';
import { call, toast, useStore } from '../store';

const same = (a: unknown, b: unknown) => JSON.stringify(a) === JSON.stringify(b);

function Card({ title, text, children, footer }: { title: string; text: string; children: ReactNode; footer: ReactNode }) {
  return (
    <section className="rounded-xl border border-line bg-panel">
      <header className="px-5 pt-4"><h2 className="text-base font-semibold">{title}</h2><p className="text-ink2">{text}</p></header>
      <div className="flex flex-col gap-4 p-5">{children}</div>
      <footer className="flex flex-wrap items-center justify-end gap-2 border-t border-line px-5 py-3">{footer}</footer>
    </section>
  );
}

export function SettingsPage() {
  return (
    <div className="h-full overflow-y-auto p-6">
      <PageHeader title="Configurações" text="Comunicação com o CLP e gravação do histórico." />
      <div className="grid items-start gap-5 xl:grid-cols-2">
        <ConnectionCard />
        <div className="flex flex-col gap-5"><DatabaseCard /><HistorianCard /></div>
      </div>
    </div>
  );
}

function ConnectionCard() {
  const saved = useStore((s) => s.connection);
  const status = useStore((s) => s.status.status);
  const [form, setForm] = useState<ModbusConnectionConfig>(saved);
  const [busy, setBusy] = useState(false);
  const patch = (changes: Partial<ModbusConnectionConfig>) => setForm((f) => ({ ...f, ...changes }));
  const dirty = !same(form, saved);

  async function save() {
    const response = await call('connection.save', form);
    if (response) { useStore.setState({ connection: response.result }); setForm(response.result); toast('ok', 'Conexão salva.'); }
    return response !== undefined;
  }
  const run = async (action: () => Promise<unknown>) => { setBusy(true); try { await action(); } finally { setBusy(false); } };

  return (
    <Card title="Modbus TCP" text="Dispositivo que será lido e comandado." footer={
      <>
        {status === 'offline'
          ? <Button icon={Power} busy={busy} onClick={() => run(async () => { if (!dirty || (await save())) await call('connection.start', null); })}>Conectar</Button>
          : <Button icon={PowerOff} busy={busy} onClick={() => run(() => call('connection.stop', null))}>Desconectar</Button>}
        <Button variant="primary" icon={Save} busy={busy} disabled={!dirty} onClick={() => run(save)}>Salvar</Button>
      </>
    }>
      <Switch label="Usar o CLP simulado" hint="Uma caldeira de exemplo, sem precisar de equipamento" checked={form.useSimulator} onChange={(useSimulator) => patch({ useSimulator })} />
      {!form.useSimulator && (
        <div className="grid grid-cols-4 gap-4">
          <TextField className="col-span-2" label="IP do dispositivo" value={form.host} onChange={(host) => patch({ host })} placeholder="192.168.0.10" />
          <NumberField label="Porta" value={form.port} onChange={(v) => patch({ port: Math.round(v) })} />
          <NumberField label="Unit ID" value={form.unitId} onChange={(v) => patch({ unitId: Math.min(255, Math.max(0, Math.round(v))) })} />
        </div>
      )}
      <div className="grid grid-cols-2 gap-4">
        <NumberField label="Intervalo de leitura (ms)" value={form.pollingIntervalMs} onChange={(v) => patch({ pollingIntervalMs: Math.round(v) })} hint="Mínimo de 50 ms" />
        <NumberField label="Timeout (ms)" value={form.timeoutMs} onChange={(v) => patch({ timeoutMs: Math.round(v) })} hint="Espera máxima por resposta" />
      </div>
      <Switch label="Conectar ao abrir o programa" checked={form.autoConnect} onChange={(autoConnect) => patch({ autoConnect })} />
    </Card>
  );
}

const ENGINES = [['sqlServer', 'SQL Server'], ['mySql', 'MySQL / MariaDB'], ['postgreSql', 'PostgreSQL']] as const;
const PORTS: Record<Exclude<DbProvider, 'sqlite'>, number> = { sqlServer: 1433, mySql: 3306, postgreSql: 5432 };

function DatabaseCard() {
  const saved = useStore((s) => s.database);
  const toForm = (d: typeof saved): DbConfigInput => {
    const { hasPassword: _, ...external } = d.external;
    return { provider: d.provider, sqlite: d.sqlite, external: { ...external, password: null } };
  };
  const [form, setForm] = useState<DbConfigInput>(() => toForm(saved));
  const [engine, setEngine] = useState<Exclude<DbProvider, 'sqlite'>>(saved.provider === 'sqlite' ? 'sqlServer' : saved.provider);
  const [test, setTest] = useState<ConnectionTestResult | null>(null);
  const [busy, setBusy] = useState<'test' | 'save' | null>(null);
  const local = form.provider === 'sqlite';
  const change = (next: DbConfigInput) => { setForm(next); setTest(null); };
  const external = (changes: Partial<DbConfigInput['external']>) => change({ ...form, external: { ...form.external, ...changes } });

  function chooseEngine(next: Exclude<DbProvider, 'sqlite'>) {
    const isDefaultPort = Object.values(PORTS).includes(form.external.port);
    setEngine(next);
    change({ ...form, provider: next, external: { ...form.external, port: isDefaultPort ? PORTS[next] : form.external.port } });
  }
  async function runTest() {
    setBusy('test'); setTest(null);
    setTest((await call('db.test', form))?.result ?? null);
    setBusy(null);
  }
  async function save() {
    setBusy('save');
    const response = await call('db.save', form);
    if (response) { useStore.setState({ database: response.result }); setForm(toForm(response.result)); toast('ok', 'Banco de dados salvo.'); }
    setBusy(null);
  }

  return (
    <Card title="Banco de dados" text="Onde ficam o histórico e a auditoria de comandos." footer={
      <>
        <Button icon={PlugZap} busy={busy === 'test'} disabled={busy !== null} onClick={runTest}>{busy === 'test' ? 'Testando…' : 'Testar conexão'}</Button>
        <Button variant="primary" icon={Save} busy={busy === 'save'} disabled={busy !== null || same(form, toForm(saved))} onClick={save}>Salvar</Button>
      </>
    }>
      <Segmented label="Local do banco" value={local ? 'local' : 'external'} options={[['local', 'SQLite local'], ['external', 'Banco externo']]} onChange={(v) => change({ ...form, provider: v === 'local' ? 'sqlite' : engine })} />
      {local ? (
        <div className="flex items-end gap-2">
          <TextField className="flex-1" label="Arquivo" value={form.sqlite.filePath} onChange={(filePath) => change({ ...form, sqlite: { filePath } })} />
          <Button icon={FolderOpen} onClick={async () => { const picked = (await call('db.pickSqliteFile', null))?.result.filePath; if (picked) change({ ...form, sqlite: { filePath: picked } }); }}>Escolher</Button>
        </div>
      ) : (
        <>
          <div className="grid grid-cols-6 gap-4">
            <SelectField className="col-span-6 sm:col-span-2" label="Servidor" value={engine} onChange={chooseEngine} options={ENGINES} />
            <TextField className="col-span-4 sm:col-span-3" label="Host" value={form.external.host} onChange={(host) => external({ host })} placeholder="192.168.0.20" />
            <NumberField className="col-span-2 sm:col-span-1" label="Porta" value={form.external.port} onChange={(v) => external({ port: Math.round(v) })} />
            <TextField className="col-span-2" label="Banco" value={form.external.database} onChange={(database) => external({ database })} />
            <TextField className="col-span-2" label="Usuário" value={form.external.username} onChange={(username) => external({ username })} />
            <TextField className="col-span-2" label="Senha" type="password" value={form.external.password ?? ''} onChange={(p) => external({ password: p || null })} placeholder={saved.external.hasPassword ? 'Mantém a atual' : ''} />
          </div>
          <Switch label="Confiar no servidor" hint="Aceita certificado não verificado. Use só em rede confiável: no MySQL e no PostgreSQL, a conexão pode ficar sem criptografia." checked={form.external.trustServerCertificate} onChange={(trustServerCertificate) => external({ trustServerCertificate })} />
        </>
      )}
      {test && (
        <div role="status" className={`enter flex gap-3 rounded-lg border p-3 ${test.success ? 'border-good' : 'border-crit'}`}>
          {test.success ? <CircleCheck className="shrink-0 text-good" size={20} /> : <CircleX className="shrink-0 text-crit" size={20} />}
          <div className="min-w-0 select-text">
            {test.success
              ? <><p className="font-semibold">Conexão bem-sucedida em {formatNumber(test.latencyMs, 1)} ms</p><p className="text-ink2">{test.serverVersion}</p></>
              : <><p className="font-semibold">{test.hint}</p><p className="mt-1 font-mono text-xs break-words text-ink2">{test.errorMessage}</p></>}
          </div>
        </div>
      )}
    </Card>
  );
}

function HistorianCard() {
  const saved = useStore((s) => s.historian);
  const [form, setForm] = useState<HistorianConfig>(saved);
  const [busy, setBusy] = useState(false);
  const patch = (changes: Partial<HistorianConfig>) => setForm((f) => ({ ...f, ...changes }));
  async function save() {
    setBusy(true);
    const response = await call('historian.save', form);
    if (response) { useStore.setState({ historian: response.result }); toast('ok', 'Gravação configurada.'); }
    setBusy(false);
  }
  return (
    <Card title="Gravação do histórico" text="Os comandos dos operadores são sempre registrados." footer={<Button variant="primary" icon={Save} busy={busy} disabled={same(form, saved)} onClick={save}>Salvar</Button>}>
      <Switch label="Gravar leituras no banco" checked={form.enabled} onChange={(enabled) => patch({ enabled })} />
      {form.enabled && (
        <>
          <Segmented label="Quando gravar" value={form.mode} onChange={(mode) => patch({ mode })} options={[['interval', 'Por intervalo'], ['onChange', 'Por mudança de valor']]} />
          {form.mode === 'interval'
            ? <NumberField label="Intervalo (ms)" value={form.intervalMs} onChange={(v) => patch({ intervalMs: Math.round(v) })} hint="Grava todas as tags a cada intervalo" />
            : <NumberField label="Deadband padrão" value={form.defaultDeadband} onChange={(defaultDeadband) => patch({ defaultDeadband })} hint="Só grava quando o valor variar mais que isto. Cada tag pode ter a sua." />}
        </>
      )}
    </Card>
  );
}
