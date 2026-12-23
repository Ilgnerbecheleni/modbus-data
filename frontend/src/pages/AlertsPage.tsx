import { CircleCheck, CircleX, Mail, MailCheck, MailWarning, MailX, Pencil, Plus, Save, Send, Trash2 } from 'lucide-react';
import { useState } from 'react';
import { BridgeFailure, request } from '../bridge/bridge';
import type { AlertCondition, AlertRule, EmailConfigInput, EmailConfigView, EmailTestResult, ModbusValue, SmtpSecurity, TagConfig } from '../bridge/contracts';
import { Button, Card, Dialog, Empty, Field, IconButton, NumberField, PageHeader, Segmented, SelectField, Switch, TextField } from '../components/ui';
import { formatDateTime, formatTagValue } from '../lib/format';
import { actions, call, confirm, toast, useStore } from '../store';

type Tab = 'rules' | 'email';

export function AlertsPage() {
  const { tags, alerts } = useStore();
  const [tab, setTab] = useState<Tab>('rules');
  const [editing, setEditing] = useState<AlertRule | null>(null);
  const add = () => setEditing(newRule(tags[0]));

  return (
    <div className="flex h-full flex-col p-6">
      <PageHeader title="Alertas" text="E-mails enviados quando uma tag sai do normal.">
        <Segmented label="Seção" value={tab} onChange={(next) => setTab(next)} options={[['rules', 'Regras'], ['email', 'Servidor SMTP']]} />
        {tab === 'rules' && <Button variant="primary" icon={Plus} disabled={tags.length === 0} title={tags.length === 0 ? 'Cadastre uma tag primeiro' : undefined} onClick={add}>Novo alerta</Button>}
      </PageHeader>
      {tab === 'rules'
        ? <>
            <DeliveryStatus onConfigure={() => setTab('email')} />
            {alerts.rules.length === 0
              ? <Empty icon={Mail} title="Nenhum alerta criado" text="Escolha uma tag e a condição que deve avisar a equipe, como temperatura acima de 160 °C ou bomba desligada." />
              : <RuleTable onEdit={setEditing} />}
          </>
        : <div className="min-h-0 flex-1 overflow-y-auto"><div className="max-w-3xl"><EmailCard /></div></div>}
      {editing && <RuleEditor initial={editing} onClose={() => setEditing(null)} />}
    </div>
  );
}

/** Responde à pergunta que importa: se algo acontecer agora, o e-mail sai? */
function DeliveryStatus({ onConfigure }: { onConfigure(): void }) {
  const { email, status } = useStore((s) => s.alerts);
  const [Icon, color, title, text] = !email.enabled
    ? [MailX, 'text-warn', 'O envio está desligado', 'Nenhum e-mail sai até você configurar e ligar o servidor SMTP.'] as const
    : status.lastError
      ? [MailWarning, 'text-crit', `Falha no envio${status.pending ? `, ${status.pending} na fila` : ''}`, `${status.lastError} O programa continua tentando.`] as const
      : [MailCheck, 'text-good', `Envio ligado para ${email.recipients.length} ${email.recipients.length === 1 ? 'destinatário' : 'destinatários'}`, status.lastSentAt ? `Último e-mail em ${formatDateTime(status.lastSentAt)}.` : 'Nenhum alerta enviado desde que o programa abriu.'] as const;
  return (
    <section role="status" className="mb-4 flex items-center gap-3 rounded-xl border border-line bg-panel px-4 py-3">
      <Icon size={22} className={`shrink-0 ${color}`} />
      <div className="min-w-0 flex-1"><p className="font-semibold">{title}</p><p className="text-ink2">{text}</p></div>
      {(!email.enabled || status.lastError) && <Button onClick={onConfigure}>Configurar</Button>}
    </section>
  );
}

// ---------- Regras ----------

const NUMERIC = [['above', 'Acima de'], ['below', 'Abaixo de']] as const;
const DIGITAL = [['on', 'Ligar (1)'], ['off', 'Desligar (0)']] as const;
const isBool = (tag?: TagConfig) => tag?.dataType === 'bool';

function newRule(tag: TagConfig): AlertRule {
  return {
    id: crypto.randomUUID(), name: '', tagId: tag.id, condition: isBool(tag) ? 'on' : 'above',
    limit: 0, hysteresis: 0, delaySeconds: 5, repeatMinutes: 0, notifyOnReturn: true, enabled: true,
  };
}

function describe(rule: AlertRule, tag: TagConfig) {
  if (rule.condition === 'on') return 'Ligada (1)';
  if (rule.condition === 'off') return 'Desligada (0)';
  return `${rule.condition === 'above' ? 'Acima de' : 'Abaixo de'} ${formatTagValue(tag, rule.limit)}`;
}

function ruleState(rule: AlertRule, tag: TagConfig | undefined, value: ModbusValue | undefined, emailOn: boolean, active: boolean): [text: string, className: string] {
  if (!tag) return ['Tag excluída', 'text-warn'];
  if (!rule.enabled) return ['Desativado', 'text-ink3'];
  if (!tag.enabled) return ['Tag desativada', 'text-warn'];
  if (isBool(tag) !== (rule.condition === 'on' || rule.condition === 'off')) return ['Tag mudou de tipo', 'text-warn'];
  if (!emailOn) return ['Envio desligado', 'text-ink3'];
  if (value?.quality !== 'good') return ['Sem leitura', 'text-warn'];
  return active ? ['Em alerta', 'rounded bg-crit px-1.5 py-0.5 font-semibold text-white'] : ['Normal', 'text-good'];
}

function RuleTable({ onEdit }: { onEdit(rule: AlertRule): void }) {
  const { alerts: { rules, email, status }, tagMap, values } = useStore();

  async function remove(rule: AlertRule) {
    if (!(await confirm({ title: 'Excluir alerta?', text: `O alerta "${rule.name}" deixará de enviar e-mails.`, action: 'Excluir', danger: true }))) return;
    if (await call('alert.deleteRule', { id: rule.id })) actions.setAlerts({ rules: useStore.getState().alerts.rules.filter((r) => r.id !== rule.id) });
  }

  return (
    <div className="min-h-0 flex-1 overflow-auto rounded-xl border border-line bg-panel">
      <table className="w-full text-left">
        <thead className="sticky top-0 z-10 bg-panel text-[13px] text-ink2 shadow-[0_1px_0_var(--line)]">
          <tr>{['Alerta', 'Tag', 'Condição', 'Valor atual', 'Situação', ''].map((h) => <th key={h} className="px-4 py-2.5 font-medium">{h}</th>)}</tr>
        </thead>
        <tbody>
          {rules.map((rule) => {
            const tag = tagMap.get(rule.tagId);
            const value = values[rule.tagId];
            const [state, className] = ruleState(rule, tag, value, email.enabled, status.activeRules.includes(rule.id));
            const timing = [rule.delaySeconds > 0 && `após ${rule.delaySeconds} s`, rule.repeatMinutes > 0 && `repete a cada ${rule.repeatMinutes} min`].filter(Boolean).join(', ');
            return (
              <tr key={rule.id} className={`border-b border-line last:border-0 hover:bg-raised ${rule.enabled ? '' : 'opacity-60'}`}>
                <td className="px-4 py-2 font-medium">{rule.name}</td>
                <td className="px-4 text-ink2">{tag?.name ?? '—'}</td>
                <td className="px-4 py-2">{tag ? describe(rule, tag) : '—'}{timing && <span className="block text-xs text-ink3">{timing}</span>}</td>
                <td className="px-4 font-mono whitespace-nowrap">{tag ? formatTagValue(tag, value?.scaledValue) : '—'}</td>
                <td className="px-4 text-[13px] whitespace-nowrap"><span className={className}>{state}</span></td>
                <td className="px-2"><div className="flex justify-end">
                  <IconButton icon={Pencil} label={`Editar ${rule.name}`} onClick={() => onEdit(rule)} />
                  <IconButton icon={Trash2} label={`Excluir ${rule.name}`} onClick={() => remove(rule)} />
                </div></td>
              </tr>
            );
          })}
        </tbody>
      </table>
    </div>
  );
}

/** O C# devolve o nome da propriedade com inicial maiúscula. */
function fieldErrors(error: unknown): Record<string, string> | null {
  const fields = error instanceof BridgeFailure ? error.error.fields : null;
  return fields && Object.fromEntries(fields.map((f) => [f.field[0].toLowerCase() + f.field.slice(1), f.message]));
}

function RuleEditor({ initial, onClose }: { initial: AlertRule; onClose(): void }) {
  const { tags, tagMap } = useStore();
  const isNew = !useStore((s) => s.alerts.rules.some((r) => r.id === initial.id));
  const [rule, setRule] = useState(initial);
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const patch = (changes: Partial<AlertRule>) => { setRule((r) => ({ ...r, ...changes })); setErrors({}); };
  const tag = tagMap.get(rule.tagId);
  const unit = tag?.unit ? ` (${tag.unit})` : '';
  const conditions: readonly (readonly [AlertCondition, string])[] = isBool(tag) ? DIGITAL : NUMERIC;

  function chooseTag(tagId: string) {
    const bool = isBool(tagMap.get(tagId));
    const fits = bool === (rule.condition === 'on' || rule.condition === 'off');
    patch({ tagId, condition: fits ? rule.condition : bool ? 'on' : 'above' });
  }

  async function save() {
    setBusy(true);
    try {
      const saved = await request('alert.saveRule', rule);
      const { rules } = useStore.getState().alerts;
      actions.setAlerts({ rules: isNew ? [...rules, saved] : rules.map((r) => (r.id === saved.id ? saved : r)) });
      toast('ok', `Alerta "${saved.name}" salvo.`);
      onClose();
    } catch (error) {
      const fields = fieldErrors(error);
      if (fields) setErrors(fields);
      else toast('error', (error as Error).message);
    } finally { setBusy(false); }
  }

  return (
    <Dialog wide title={isNew ? 'Novo alerta' : 'Editar alerta'} onClose={onClose} footer={<><Button variant="ghost" onClick={onClose}>Cancelar</Button><Button variant="primary" busy={busy} onClick={save}>Salvar alerta</Button></>}>
      <div className="grid grid-cols-6 gap-4">
        <TextField className="col-span-6" autoFocus label="Nome" hint="Vai no assunto do e-mail" placeholder="Temperatura alta na caldeira" maxLength={100} value={rule.name} error={errors.name} onChange={(name) => patch({ name })} />
        <SelectField className="col-span-6 sm:col-span-3" label="Tag" value={tag ? rule.tagId : ''} error={errors.tagId} onChange={chooseTag} options={[...(tag ? [] : [['', 'Escolha uma tag'] as const]), ...tags.map((t) => [t.id, t.name] as const)]} />
        <SelectField className={isBool(tag) ? 'col-span-6 sm:col-span-3' : 'col-span-3 sm:col-span-1'} label={isBool(tag) ? 'Avisar quando' : 'Condição'} value={rule.condition} error={errors.condition} onChange={(condition) => patch({ condition })} options={conditions} />
        {!isBool(tag) && <>
          <NumberField className="col-span-3 sm:col-span-2" label={`Limite${unit}`} value={rule.limit} error={errors.limit} onChange={(limit) => patch({ limit })} />
          <NumberField className="col-span-6 sm:col-span-2" label={`Histerese${unit}`} hint="Quanto deve voltar além do limite para normalizar" value={rule.hysteresis} error={errors.hysteresis} onChange={(hysteresis) => patch({ hysteresis })} />
        </>}
        <NumberField className="col-span-3 sm:col-span-2" label="Esperar (s)" hint="Ignora picos mais curtos que isto" value={rule.delaySeconds} error={errors.delaySeconds} onChange={(v) => patch({ delaySeconds: Math.round(v) })} />
        <NumberField className="col-span-3 sm:col-span-2" label="Repetir a cada (min)" hint="0 envia uma vez só" value={rule.repeatMinutes} error={errors.repeatMinutes} onChange={(v) => patch({ repeatMinutes: Math.round(v) })} />
        <div className="col-span-6 flex flex-col gap-3 pt-1">
          <Switch label="Avisar também quando voltar ao normal" checked={rule.notifyOnReturn} onChange={(notifyOnReturn) => patch({ notifyOnReturn })} />
          <Switch label="Alerta ativado" checked={rule.enabled} onChange={(enabled) => patch({ enabled })} />
        </div>
      </div>
    </Dialog>
  );
}

// ---------- Servidor SMTP ----------

const SECURITY = [['startTls', 'STARTTLS (587)'], ['tls', 'TLS direto (465)'], ['none', 'Sem criptografia (25)']] as const;
const PORTS: Record<SmtpSecurity, number> = { startTls: 587, tls: 465, none: 25 };
const same = (a: unknown, b: unknown) => JSON.stringify(a) === JSON.stringify(b);

function toForm({ hasPassword: _, ...email }: EmailConfigView): EmailConfigInput {
  return { ...email, password: null };
}

function EmailCard() {
  const saved = useStore((s) => s.alerts.email);
  const [form, setForm] = useState(() => toForm(saved));
  const [recipients, setRecipients] = useState(() => saved.recipients.join('\n'));
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [test, setTest] = useState<EmailTestResult | null>(null);
  const [busy, setBusy] = useState<'test' | 'save' | null>(null);
  const patch = (changes: Partial<EmailConfigInput>) => { setForm((f) => ({ ...f, ...changes })); setErrors({}); setTest(null); };

  const chooseSecurity = (security: SmtpSecurity) =>
    patch({ security, port: Object.values(PORTS).includes(form.port) ? PORTS[security] : form.port });
  const changeRecipients = (text: string) => {
    setRecipients(text);
    patch({ recipients: text.split(/[\s,;]+/).filter(Boolean) });
  };

  async function run(kind: 'test' | 'save', action: () => Promise<void>) {
    setBusy(kind); setErrors({}); setTest(null);
    try { await action(); }
    catch (error) {
      const fields = fieldErrors(error);
      if (fields) setErrors(fields);
      else toast('error', (error as Error).message);
    } finally { setBusy(null); }
  }
  const save = () => run('save', async () => {
    const email = await request('alert.saveEmail', form);
    actions.setAlerts({ email });
    setForm(toForm(email));
    setRecipients(email.recipients.join('\n'));
    toast('ok', email.enabled ? 'Envio de alertas ligado.' : 'Configuração salva. O envio está desligado.');
  });

  return (
    <Card title="Servidor de e-mail (SMTP)" text="Conta que envia os alertas e quem recebe." footer={
      <>
        <Button icon={Send} busy={busy === 'test'} disabled={busy !== null} onClick={() => run('test', async () => setTest(await request('alert.testEmail', form)))}>{busy === 'test' ? 'Enviando…' : 'Enviar e-mail de teste'}</Button>
        <Button variant="primary" icon={Save} busy={busy === 'save'} disabled={busy !== null || same(form, toForm(saved))} onClick={save}>Salvar</Button>
      </>
    }>
      <Switch label="Enviar alertas por e-mail" hint="Desligado, nenhuma regra é avaliada" checked={form.enabled} onChange={(enabled) => patch({ enabled })} />
      <div className="grid grid-cols-6 gap-4">
        <TextField className="col-span-6 sm:col-span-3" label="Servidor" placeholder="smtp.gmail.com" value={form.host} error={errors.host} onChange={(host) => patch({ host })} />
        <SelectField className="col-span-4 sm:col-span-2" label="Criptografia" value={form.security} onChange={chooseSecurity} options={SECURITY} />
        <NumberField className="col-span-2 sm:col-span-1" label="Porta" value={form.port} error={errors.port} onChange={(v) => patch({ port: Math.round(v) })} />
        {form.security === 'none' && <p className="col-span-6 text-xs text-warn">Sem criptografia, a senha e as mensagens passam abertas pela rede. Use só com um servidor interno.</p>}
        <TextField className="col-span-6 sm:col-span-3" label="Usuário" hint="Deixe vazio se o servidor não pede login" value={form.username} onChange={(username) => patch({ username })} />
        <TextField className="col-span-6 sm:col-span-3" label="Senha" type="password" hint="No Gmail, use uma senha de app, não a senha da conta" value={form.password ?? ''} onChange={(p) => patch({ password: p || null })} placeholder={saved.hasPassword ? 'Mantém a atual' : ''} />
        <TextField className="col-span-6 sm:col-span-3" label="E-mail do remetente" placeholder="alertas@empresa.com.br" value={form.fromAddress} error={errors.fromAddress} onChange={(fromAddress) => patch({ fromAddress })} />
        <TextField className="col-span-6 sm:col-span-3" label="Nome do remetente" value={form.fromName} onChange={(fromName) => patch({ fromName })} />
        <Field className="col-span-6" label="Destinatários" hint="Um por linha, ou separados por vírgula" error={errors.recipients}>
          {(id) => <textarea id={id} rows={3} spellCheck={false} aria-invalid={!!errors.recipients} className="field !h-auto resize-y py-2" value={recipients} onChange={(e) => changeRecipients(e.target.value)} />}
        </Field>
      </div>
      {test && (
        <div role="status" className={`enter flex gap-3 rounded-lg border p-3 ${test.success ? 'border-good' : 'border-crit'}`}>
          {test.success ? <CircleCheck className="shrink-0 text-good" size={20} /> : <CircleX className="shrink-0 text-crit" size={20} />}
          <div className="min-w-0 select-text">
            {test.success
              ? <><p className="font-semibold">O servidor aceitou a mensagem</p><p className="text-ink2">Confira a caixa de entrada e o spam dos destinatários.</p></>
              : <><p className="font-semibold">{test.hint}</p><p className="mt-1 font-mono text-xs break-words text-ink2">{test.errorMessage}</p></>}
          </div>
        </div>
      )}
    </Card>
  );
}
