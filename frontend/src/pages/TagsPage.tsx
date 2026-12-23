import { Copy, Pencil, Plus, Search, Tags, Trash2 } from 'lucide-react';
import { useState } from 'react';
import { BridgeFailure, request } from '../bridge/bridge';
import type { ReadFunction, TagConfig, WriteFunction } from '../bridge/contracts';
import { Button, Dialog, Empty, IconButton, NumberField, OptionalNumberField, PageHeader, SelectField, Switch, TextField } from '../components/ui';
import { formatTagValue, formatTime } from '../lib/format';
import { actions, call, confirm, toast, useStore } from '../store';

const AREAS = [['coil', 'Coil (01)'], ['discreteInput', 'Discrete Input (02)'], ['holdingRegister', 'Holding Register (03)'], ['inputRegister', 'Input Register (04)']] as const;
const TYPES = [['bool', 'Bool'], ['int16', 'Int16'], ['uInt16', 'UInt16'], ['int32', 'Int32'], ['float32', 'Float32']] as const;
const ORDERS = [['none', 'ABCD (padrão)'], ['wordSwap', 'CDAB (word swap)'], ['byteSwap', 'BADC (byte swap)'], ['wordAndByteSwap', 'DCBA (ambos)']] as const;
const WRITES: Record<WriteFunction, string> = { writeSingleCoil: 'Write Single Coil (05)', writeSingleRegister: 'Write Single Register (06)', writeMultipleRegisters: 'Write Multiple Registers (16)' };

const PREFIX: Record<ReadFunction, number> = { coil: 0, discreteInput: 1, inputRegister: 3, holdingRegister: 4 };
const reference = (tag: TagConfig) => `${PREFIX[tag.readFunction]}${String(tag.address + 1).padStart(5, '0')}`;
const isBits = (area: ReadFunction) => area === 'coil' || area === 'discreteInput';
const is32 = (tag: TagConfig) => tag.dataType === 'int32' || tag.dataType === 'float32';

function newTag(tags: TagConfig[]): TagConfig {
  const last = tags.filter((t) => t.readFunction === 'holdingRegister').sort((a, b) => a.address - b.address).at(-1);
  return {
    id: crypto.randomUUID(), name: '', description: null, address: last ? Math.min(65535, last.address + (is32(last) ? 2 : 1)) : 0, readFunction: 'holdingRegister', writeFunction: null,
    dataType: 'int16', byteOrder: 'none', bitIndex: null, gain: 1, offset: 0, unit: '', decimalPlaces: 1, access: 'readOnly', writeMin: null, writeMax: null, enabled: true, historize: true, deadband: null,
  };
}

/** Ajusta os campos dependentes, para o formulário nunca mostrar uma combinação impossível. */
function normalize(tag: TagConfig): TagConfig {
  const next = { ...tag };
  if (isBits(next.readFunction)) next.dataType = 'bool';
  const bitOfRegister = next.dataType === 'bool' && !isBits(next.readFunction);
  next.bitIndex = bitOfRegister ? next.bitIndex ?? 0 : null;
  if (bitOfRegister || next.readFunction === 'discreteInput' || next.readFunction === 'inputRegister') next.access = 'readOnly';
  if (next.access === 'readOnly') next.writeFunction = null;
  else if (next.readFunction === 'coil') next.writeFunction = 'writeSingleCoil';
  else if (is32(next)) next.writeFunction = 'writeMultipleRegisters';
  else if (!next.writeFunction || next.writeFunction === 'writeSingleCoil') next.writeFunction = 'writeSingleRegister';
  if (next.access === 'readOnly' || next.dataType === 'bool') next.writeMin = next.writeMax = null;
  if (isBits(next.readFunction)) next.byteOrder = 'none';
  return next;
}

export function TagsPage() {
  const { tags, values } = useStore();
  const [editing, setEditing] = useState<TagConfig | null>(null);
  const [filter, setFilter] = useState('');
  const shown = tags.filter((t) => `${t.name} ${t.description ?? ''} ${reference(t)}`.toLowerCase().includes(filter.toLowerCase()));

  async function remove(tag: TagConfig) {
    if (!(await confirm({ title: 'Excluir tag?', text: `Os widgets que usam "${tag.name}" ficarão sem valor, e os alertas dela deixarão de funcionar. O histórico gravado continua no banco.`, action: 'Excluir', danger: true }))) return;
    if (await call('tag.delete', { id: tag.id })) actions.setTags(tags.filter((t) => t.id !== tag.id));
  }

  return (
    <div className="flex h-full flex-col p-6">
      <PageHeader title="Tags" text="Variáveis lidas e escritas no dispositivo.">
        {tags.length > 0 && <label className="relative"><Search size={16} className="absolute top-2.5 left-2.5 text-ink3" /><input className="field !w-60 !pl-8" placeholder="Buscar" aria-label="Buscar tags" value={filter} onChange={(e) => setFilter(e.target.value)} /></label>}
        <Button variant="primary" icon={Plus} onClick={() => setEditing(newTag(tags))}>Nova tag</Button>
      </PageHeader>
      {tags.length === 0 ? <Empty icon={Tags} title="Nenhuma tag cadastrada" text="Cadastre o endereço, o tipo e a escala de cada variável do CLP." /> : (
        <div className="min-h-0 flex-1 overflow-auto rounded-xl border border-line bg-panel">
          <table className="w-full text-left">
            <thead className="sticky top-0 z-10 bg-panel text-[13px] text-ink2 shadow-[0_1px_0_var(--line)]">
              <tr>{['Nome', 'Endereço', 'Função', 'Tipo', 'Acesso', 'Valor atual', 'Leitura', ''].map((h) => <th key={h} className="px-4 py-2.5 font-medium">{h}</th>)}</tr>
            </thead>
            <tbody>
              {shown.map((tag) => {
                const value = values[tag.id];
                return (
                  <tr key={tag.id} className={`border-b border-line last:border-0 hover:bg-raised ${tag.enabled ? '' : 'opacity-50'}`}>
                    <td className="px-4 py-2"><span className="font-medium">{tag.name}</span>{tag.description && <span className="block text-xs text-ink3">{tag.description}</span>}</td>
                    <td className="px-4 font-mono">{reference(tag)}{tag.bitIndex !== null && `.${tag.bitIndex}`}</td>
                    <td className="px-4 whitespace-nowrap text-ink2">{AREAS.find(([k]) => k === tag.readFunction)![1]}</td>
                    <td className="px-4 whitespace-nowrap text-ink2">{TYPES.find(([k]) => k === tag.dataType)![1]}{tag.byteOrder !== 'none' && ` ${ORDERS.find(([k]) => k === tag.byteOrder)![1].slice(0, 4)}`}</td>
                    <td className="px-4"><span className={`rounded px-1.5 py-0.5 text-xs font-semibold ${tag.access === 'readWrite' ? 'bg-accent/20 text-accent' : 'bg-raised text-ink2'}`}>{tag.access === 'readWrite' ? 'RW' : 'RO'}</span></td>
                    <td className="px-4 font-mono whitespace-nowrap">{formatTagValue(tag, value?.scaledValue)}</td>
                    <td className="px-4 text-xs whitespace-nowrap">
                      {!tag.enabled ? 'Desativada' : !value ? <span className="text-ink3">Sem leitura</span>
                        : value.quality === 'good' ? <span className="font-mono text-ink3">{formatTime(value.timestamp)}</span>
                        : <span title={value.error ?? ''} className="text-warn">{value.quality === 'stale' ? `Parou às ${formatTime(value.timestamp)}` : value.error}</span>}
                    </td>
                    <td className="px-2"><div className="flex justify-end">
                      <IconButton icon={Pencil} label={`Editar ${tag.name}`} onClick={() => setEditing(tag)} />
                      <IconButton icon={Copy} label={`Duplicar ${tag.name}`} onClick={() => setEditing({ ...tag, id: crypto.randomUUID(), name: `${tag.name} (cópia)` })} />
                      <IconButton icon={Trash2} label={`Excluir ${tag.name}`} onClick={() => remove(tag)} />
                    </div></td>
                  </tr>
                );
              })}
            </tbody>
          </table>
          {shown.length === 0 && <p className="p-8 text-center text-ink3">Nenhuma tag encontrada para "{filter}".</p>}
        </div>
      )}
      {editing && <TagEditor initial={editing} onClose={() => setEditing(null)} />}
    </div>
  );
}

function TagEditor({ initial, onClose }: { initial: TagConfig; onClose(): void }) {
  const tags = useStore((s) => s.tags);
  const isNew = !tags.some((t) => t.id === initial.id);
  const [tag, setTag] = useState(() => normalize(initial));
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const patch = (changes: Partial<TagConfig>) => { setTag((t) => normalize({ ...t, ...changes })); setErrors({}); };

  const registers = !isBits(tag.readFunction);
  const numeric = tag.dataType !== 'bool';
  const canWrite = tag.readFunction === 'coil' || (tag.readFunction === 'holdingRegister' && numeric);

  async function save() {
    setBusy(true);
    try {
      const saved = await request('tag.save', tag);
      const list = useStore.getState().tags;
      actions.setTags(isNew ? [...list, saved] : list.map((t) => (t.id === saved.id ? saved : t)));
      toast('ok', `Tag "${saved.name}" salva.`);
      onClose();
    } catch (error) {
      const fields = error instanceof BridgeFailure ? error.error.fields : null;
      // O C# devolve o nome da propriedade com inicial maiúscula.
      if (fields) setErrors(Object.fromEntries(fields.map((f) => [f.field[0].toLowerCase() + f.field.slice(1), f.message])));
      else toast('error', (error as Error).message);
    } finally { setBusy(false); }
  }

  return (
    <Dialog wide title={isNew ? 'Nova tag' : `Editar ${initial.name}`} onClose={onClose}
      footer={<><Button variant="ghost" onClick={onClose}>Cancelar</Button><Button variant="primary" busy={busy} onClick={save}>Salvar tag</Button></>}>
      <form className="grid grid-cols-6 gap-4" onSubmit={(e) => { e.preventDefault(); void save(); }}>
        <TextField className="col-span-3" label="Nome" value={tag.name} onChange={(name) => patch({ name })} error={errors.name} maxLength={100} autoFocus />
        <TextField className="col-span-3" label="Descrição" value={tag.description ?? ''} onChange={(d) => patch({ description: d || null })} />
        <SelectField className="col-span-2" label="Área de memória" value={tag.readFunction} onChange={(readFunction) => patch({ readFunction })} options={AREAS} />
        <NumberField className="col-span-2" label="Endereço" value={tag.address} onChange={(v) => patch({ address: Math.min(65535, Math.max(0, Math.round(v))) })} error={errors.address} hint={`No manual do CLP: ${reference(tag)}`} />
        <SelectField className="col-span-2" label="Tipo de dado" value={tag.dataType} onChange={(dataType) => patch({ dataType })} options={TYPES} disabled={!registers} error={errors.dataType} />
        {registers && <SelectField className="col-span-3" label="Ordem dos bytes" value={tag.byteOrder} onChange={(byteOrder) => patch({ byteOrder })} options={ORDERS} hint="Se o valor lido parecer absurdo, tente CDAB." />}
        {tag.bitIndex !== null && <NumberField className="col-span-3" label="Bit" value={tag.bitIndex} onChange={(v) => patch({ bitIndex: Math.round(v) })} error={errors.bitIndex} hint="De 0 a 15" />}
        {numeric && (
          <>
            <hr className="col-span-6 border-line" />
            <NumberField className="col-span-2" label="Ganho" value={tag.gain} onChange={(gain) => patch({ gain })} error={errors.gain} hint="Valor = bruto × ganho + offset" />
            <NumberField className="col-span-2" label="Offset" value={tag.offset} onChange={(offset) => patch({ offset })} error={errors.offset} />
            <TextField className="col-span-1" label="Unidade" value={tag.unit} onChange={(unit) => patch({ unit })} placeholder="°C" />
            <NumberField className="col-span-1" label="Casas" value={tag.decimalPlaces} onChange={(v) => patch({ decimalPlaces: Math.min(10, Math.max(0, Math.round(v))) })} error={errors.decimalPlaces} />
          </>
        )}
        <hr className="col-span-6 border-line" />
        <SelectField className="col-span-2" label="Permissão" value={tag.access} onChange={(access) => patch({ access })} disabled={!canWrite} error={errors.access}
          options={[['readOnly', 'Somente leitura (RO)'], ['readWrite', 'Leitura e escrita (RW)']]} hint={canWrite ? undefined : 'Esta área só permite leitura.'} />
        {tag.access === 'readWrite' && (
          <>
            <SelectField className="col-span-2" label="Função de escrita" value={tag.writeFunction!} onChange={(writeFunction) => patch({ writeFunction })} error={errors.writeFunction}
              disabled={tag.readFunction === 'coil' || is32(tag)}
              options={(tag.readFunction === 'coil' ? ['writeSingleCoil'] as const : is32(tag) ? ['writeMultipleRegisters'] as const : ['writeSingleRegister', 'writeMultipleRegisters'] as const).map((k) => [k, WRITES[k]] as const)} />
            {numeric && <OptionalNumberField className="col-span-1" label="Mínimo" value={tag.writeMin} onChange={(writeMin) => patch({ writeMin })} error={errors.writeMin} placeholder="Livre" />}
            {numeric && <OptionalNumberField className="col-span-1" label="Máximo" value={tag.writeMax} onChange={(writeMax) => patch({ writeMax })} placeholder="Livre" />}
          </>
        )}
        <hr className="col-span-6 border-line" />
        <div className="col-span-2"><Switch label="Ativa" hint="Participa da leitura" checked={tag.enabled} onChange={(enabled) => patch({ enabled })} /></div>
        <div className="col-span-2"><Switch label="Gravar histórico" checked={tag.historize} onChange={(historize) => patch({ historize })} /></div>
        {tag.historize && numeric && <OptionalNumberField className="col-span-2" label="Deadband própria" value={tag.deadband} onChange={(deadband) => patch({ deadband })} error={errors.deadband} placeholder="Usa o padrão" />}
        <button type="submit" hidden />
      </form>
    </Dialog>
  );
}
