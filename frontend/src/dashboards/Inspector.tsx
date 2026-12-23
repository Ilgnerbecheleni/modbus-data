import { Plus, Trash2, WandSparkles } from 'lucide-react';
import type { AlarmLimits, TagConfig, WidgetConfig } from '../bridge/contracts';
import { Button, ColorPicker, IconButton, NumberField, NumberInput, OptionalNumberField, Segmented, SelectField, Switch, TextField } from '../components/ui';
import { catalogEntry, COLORS, isCompatible, suggestBands } from '../lib/catalog';

/** Propriedades do widget selecionado. Mostra só os campos que o tipo usa. */
export function Inspector({ widget, tags, onChange }: { widget: WidgetConfig; tags: TagConfig[]; onChange(widget: WidgetConfig): void }) {
  // O espalhamento perde a ligação entre "type" e os demais campos; o tipo do widget nunca muda aqui.
  const patch = (changes: object) => onChange({ ...widget, ...changes } as WidgetConfig);
  const entry = catalogEntry(widget.type);
  const options = tags.filter((tag) => isCompatible(widget.type, tag));
  const tag = tags.find((t) => t.id === widget.tagId);

  return (
    <aside className="flex w-72 shrink-0 flex-col gap-4 overflow-y-auto border-l border-line bg-panel p-4" aria-label="Propriedades do widget">
      <h2 className="flex items-center gap-2 font-semibold"><entry.icon size={18} className="text-edit" />{entry.name}</h2>
      <SelectField label="Tag" value={widget.tagId ?? ''} hint={options.length ? undefined : 'Nenhuma tag cadastrada serve para este widget.'}
        onChange={(id) => { const next = tags.find((t) => t.id === id); patch({ tagId: id || null, ...(!widget.title || widget.title === tag?.name ? { title: next?.name ?? '' } : {}) }); }}
        options={[['', 'Escolha uma tag'], ...options.map((t) => [t.id, t.unit ? `${t.name} (${t.unit})` : t.name] as const)]} />
      <TextField label="Título" value={widget.title} onChange={(title) => patch({ title })} />
      <ColorPicker label="Cor" value={widget.color} colors={COLORS} onChange={(color) => patch({ color })} />

      {'min' in widget && (
        <div className="grid grid-cols-2 gap-3">
          <NumberField label={widget.type === 'tank' ? 'Vazio' : 'Mínimo'} value={widget.min} onChange={(min) => patch({ min })} />
          <NumberField label={widget.type === 'tank' ? 'Cheio' : 'Máximo'} value={widget.max} onChange={(max) => patch({ max })} error={widget.max <= widget.min ? (widget.type === 'tank' ? 'Deve ser maior que o vazio' : 'Menor que o mínimo') : undefined} />
        </div>
      )}

      {widget.type === 'gauge' && (
        <fieldset className="flex flex-col gap-2">
          <div className="flex items-center justify-between"><legend className="text-[13px] font-medium text-ink2">Faixas de cor</legend>
            <span className="flex">
              <IconButton icon={WandSparkles} label="Sugerir faixas pelos limites" onClick={() => patch({ bands: suggestBands(widget.min, widget.max) })} />
              <IconButton icon={Plus} label="Adicionar faixa" onClick={() => patch({ bands: [...widget.bands, { from: widget.bands.at(-1)?.to ?? widget.min, to: widget.max, color: COLORS[0] }] })} />
            </span>
          </div>
          {widget.bands.map((band, i) => {
            const update = (changes: object) => patch({ bands: widget.bands.map((b, j) => (i === j ? { ...b, ...changes } : b)) });
            return (
              <div key={i} className="flex items-center gap-1.5">
                <input type="color" aria-label="Cor da faixa" value={band.color} onChange={(e) => update({ color: e.target.value })} className="h-9 w-9 shrink-0 rounded border border-line bg-bg" />
                <NumberInput aria-label="Início da faixa" value={band.from} onChange={(from) => update({ from })} />
                <NumberInput aria-label="Fim da faixa" value={band.to} onChange={(to) => update({ to })} />
                <IconButton icon={Trash2} label="Remover faixa" onClick={() => patch({ bands: widget.bands.filter((_, j) => j !== i) })} />
              </div>
            );
          })}
        </fieldset>
      )}

      {widget.type === 'trend' && <NumberField label="Pontos na tela" hint="De 10 a 5000 leituras" value={widget.maxPoints} onChange={(v) => patch({ maxPoints: Math.round(v) })} />}
      {'alarm' in widget && <AlarmFields value={widget.alarm} onChange={(alarm) => patch({ alarm })} />}
      {widget.type === 'numericCard' && <Switch label="Mostrar horário da leitura" checked={widget.showTimestamp} onChange={(showTimestamp) => patch({ showTimestamp })} />}

      {(widget.type === 'statusLed' || widget.type === 'toggleSwitch') && (
        <div className="grid grid-cols-2 gap-3">
          <TextField label="Texto ligado" value={widget.onText} onChange={(onText) => patch({ onText })} />
          <TextField label="Texto desligado" value={widget.offText} onChange={(offText) => patch({ offText })} />
        </div>
      )}
      {widget.type === 'statusLed' && (
        <>
          <ColorPicker label="Cor ligado" value={widget.onColor} colors={['#0aac23', '#fbb315', '#dc3c3d', '#338ced']} onChange={(onColor) => patch({ onColor })} />
          <ColorPicker label="Cor desligado" value={widget.offColor} colors={['#6f7a80', '#0aac23', '#dc3c3d']} onChange={(offColor) => patch({ offColor })} />
        </>
      )}

      {widget.type === 'commandButton' && (
        <>
          <Segmented label="Modo do botão" value={widget.mode} onChange={(mode) => patch({ mode })} options={[['pulse', 'Pulso'], ['latched', 'Retentivo']]} />
          <div className="grid grid-cols-2 gap-3">
            <NumberField label="Valor enviado" value={widget.onValue} onChange={(onValue) => patch({ onValue })} />
            {widget.mode === 'pulse' && <NumberField label="Valor de retorno" value={widget.offValue} onChange={(offValue) => patch({ offValue })} />}
          </div>
          {widget.mode === 'pulse' && <NumberField label="Duração (ms)" hint="De 50 a 10000 ms" value={widget.pulseMs} onChange={(v) => patch({ pulseMs: Math.round(v) })} />}
        </>
      )}
      {widget.type === 'setpoint' && (
        <>
          <Segmented label="Forma de entrada" value={widget.input} onChange={(input) => patch({ input })} options={[['numeric', 'Digitar'], ['slider', 'Deslizar']]} />
          <NumberField label="Passo" value={widget.step} onChange={(step) => patch({ step })} />
        </>
      )}
      {'requireConfirmation' in widget && <Switch label="Pedir confirmação" hint="Pergunta antes de enviar ao CLP" checked={widget.requireConfirmation} onChange={(requireConfirmation) => patch({ requireConfirmation })} />}
    </aside>
  );
}

function AlarmFields({ value, onChange }: { value: AlarmLimits | null; onChange(value: AlarmLimits | null): void }) {
  const limits = value ?? { low: null, high: null };
  const update = (next: AlarmLimits) => onChange(next.low === null && next.high === null ? null : next);
  return (
    <div className="grid grid-cols-2 gap-3">
      <OptionalNumberField label="Alarme Lo" placeholder="Sem limite" value={limits.low} onChange={(low) => update({ ...limits, low })} />
      <OptionalNumberField label="Alarme Hi" placeholder="Sem limite" value={limits.high} onChange={(high) => update({ ...limits, high })} />
    </div>
  );
}

export function InspectorHint({ onAuto, canAuto }: { onAuto(): void; canAuto: boolean }) {
  return (
    <aside className="flex w-72 shrink-0 flex-col gap-3 border-l border-line bg-panel p-4">
      <h2 className="font-semibold">Propriedades</h2>
      <p className="text-ink2">Selecione um widget para configurar a tag, as cores e os alarmes.</p>
      {canAuto && <Button icon={WandSparkles} onClick={onAuto}>Montar automaticamente</Button>}
      {canAuto && <p className="text-xs text-ink3">Escolhe um widget adequado para cada tag que ainda não está nesta tela.</p>}
    </aside>
  );
}
