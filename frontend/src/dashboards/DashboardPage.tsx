import { FlaskConical, LayoutDashboard, Pencil, Plus, Save, Settings2, Tags, Trash2, WandSparkles, X } from 'lucide-react';
import { useEffect, useState } from 'react';
import type { GridPosition, WidgetConfig } from '../bridge/contracts';
import { Button, Dialog, Empty, IconButton, TextField } from '../components/ui';
import { autoLayout, catalogEntry, COLORS, createWidget, isCompatible, type WidgetType } from '../lib/catalog';
import { actions, toast, useStore } from '../store';
import { DashboardGrid } from './DashboardGrid';
import { Inspector, InspectorHint } from './Inspector';
import { Palette } from './Palette';

const bottomOf = (widgets: WidgetConfig[]) => Math.max(0, ...widgets.map((w) => w.position.y + w.position.h));

/** Primeiro espaço livre da grade, da esquerda para a direita e de cima para baixo. */
function findSpace(widgets: WidgetConfig[], columns: number, w: number, h: number): GridPosition {
  for (let y = 0; ; y++)
    for (let x = 0; x + w <= columns; x++)
      if (!widgets.some(({ position: p }) => x < p.x + p.w && x + w > p.x && y < p.y + p.h && y + h > p.y)) return { x, y, w, h };
}

export function DashboardPage() {
  const { dashboards, dashboardId, draft, tags } = useStore();
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [naming, setNaming] = useState(false);
  const [saving, setSaving] = useState(false);
  const saved = dashboards.find((d) => d.id === dashboardId);
  const dashboard = draft ?? saved;
  const editing = draft !== null;
  const selected = draft?.widgets.find((w) => w.id === selectedId);

  useEffect(() => { if (!editing) setSelectedId(null); }, [editing]);
  useEffect(() => {
    if (!editing) return;
    const onKey = (e: KeyboardEvent) => {
      if ((e.key === 'Delete' || e.key === 'Backspace') && selectedId && !(e.target as HTMLElement).closest('input, select, textarea')) remove(selectedId);
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  });

  const setWidgets = (change: (widgets: WidgetConfig[]) => WidgetConfig[]) => actions.updateDraft((d) => ({ ...d, widgets: change(d.widgets) }));
  const remove = (id: string) => { setWidgets((list) => list.filter((w) => w.id !== id)); setSelectedId(null); };

  function add(type: WidgetType, position?: GridPosition) {
    if (!draft) return;
    const { w, h } = catalogEntry(type);
    const used = new Set(draft.widgets.map((widget) => widget.tagId));
    const matches = tags.filter((tag) => isCompatible(type, tag));
    // Sugere uma tag que ainda não está na tela.
    const tag = matches.find((t) => !used.has(t.id)) ?? matches[0];
    const color = COLORS[Math.max(0, tag ? tags.indexOf(tag) : 0) % COLORS.length];
    const widget = createWidget(type, position ?? findSpace(draft.widgets, draft.columns, w, h), tag, color);
    setWidgets((list) => [...list, widget]);
    setSelectedId(widget.id);
  }

  function fillAutomatically() {
    if (!draft) return;
    const used = new Set(draft.widgets.map((w) => w.tagId));
    const missing = tags.filter((t) => t.enabled && !used.has(t.id));
    if (!missing.length) return toast('ok', 'Todas as tags já estão nesta tela.');
    const top = bottomOf(draft.widgets);
    setWidgets((list) => [...list, ...autoLayout(missing).map((w) => ({ ...w, position: { ...w.position, y: w.position.y + top } }))]);
  }

  async function finish() {
    if (!draft) return;
    setSaving(true);
    if (await actions.saveDashboard({ ...draft, name: draft.name.trim() })) {
      useStore.setState({ draft: null });
      toast('ok', 'Tela salva.');
    }
    setSaving(false);
  }

  return (
    <div className="flex h-full flex-col">
      {dashboard && <div className={`flex h-13 shrink-0 items-center gap-2 border-b px-4 ${editing ? 'border-b-edit' : 'border-b-line'}`}>
        {editing ? (
          <>
            <span className="flex items-center gap-2 font-semibold text-edit"><Pencil size={16} />Edição</span>
            <input aria-label="Nome da tela" className="field !w-64" value={draft.name} maxLength={60} onChange={(e) => actions.updateDraft((d) => ({ ...d, name: e.target.value }))} />
            <IconButton icon={Trash2} label="Excluir tela" onClick={() => actions.deleteDashboard(draft)} />
            <span className="ml-auto" />
            <Button variant="ghost" icon={X} onClick={() => actions.discard()}>Descartar</Button>
            <Button variant="primary" icon={Save} busy={saving} disabled={!draft.name.trim()} onClick={finish}>Salvar e operar</Button>
          </>
        ) : (
          <>
            <nav aria-label="Telas" className="flex min-w-0 items-center gap-1 overflow-x-auto">
              {dashboards.map((d) => (
                <button key={d.id} type="button" aria-current={d.id === dashboardId ? 'page' : undefined} onClick={() => actions.openDashboard(d.id)}
                  className={`h-9 rounded-md px-3 font-medium whitespace-nowrap transition ${d.id === dashboardId ? 'bg-raised text-ink' : 'text-ink3 hover:text-ink'}`}>{d.name}</button>
              ))}
            </nav>
            <IconButton icon={Plus} label="Nova tela" onClick={() => setNaming(true)} />
            <span className="ml-auto" />
            <Button icon={Pencil} onClick={actions.edit}>Editar tela</Button>
          </>
        )}
      </div>}

      <div className="flex min-h-0 flex-1">
        {editing && <Palette onAdd={add} />}
        <div className="flex min-w-0 flex-1 flex-col overflow-y-auto p-2.5">
          {dashboard && (editing || dashboard.widgets.length > 0) ? (
            <DashboardGrid key={dashboard.id} dashboard={dashboard} editing={editing} selectedId={selectedId} onSelect={setSelectedId} onDrop={add}
              onMove={(positions) => setWidgets((list) => list.map((w) => ({ ...w, position: positions.get(w.id) ?? w.position })))}
              onDuplicate={(widget) => {
                const { w, h } = widget.position;
                const copy = { ...structuredClone(widget), id: crypto.randomUUID(), position: findSpace(draft!.widgets, draft!.columns, w, h) };
                setWidgets((list) => [...list, copy]);
                setSelectedId(copy.id);
              }}
              onDelete={(widget) => remove(widget.id)} />
          ) : dashboard ? (
            <Empty icon={LayoutDashboard} title="Esta tela está vazia" text="Entre no modo de edição para adicionar os widgets."><Button variant="primary" icon={Pencil} onClick={actions.edit}>Editar tela</Button></Empty>
          ) : tags.length > 0 ? (
            <Empty icon={WandSparkles} title="Crie a primeira tela" text={`Você tem ${tags.length} tags cadastradas. A tela pode ser montada a partir delas e depois ajustada.`}>
              <Button variant="primary" icon={WandSparkles} onClick={() => actions.createDashboard('Visão geral', autoLayout(tags))}>Montar automaticamente</Button>
              <Button icon={Plus} onClick={() => setNaming(true)}>Começar do zero</Button>
            </Empty>
          ) : (
            <Empty icon={LayoutDashboard} title="Comece por aqui" text="Conecte o seu CLP e cadastre as tags, ou carregue uma caldeira simulada para conhecer o sistema sem equipamento.">
              <Button variant="primary" icon={FlaskConical} onClick={actions.loadDemo}>Carregar demonstração</Button>
              <Button icon={Settings2} onClick={() => actions.go('settings')}>Configurar conexão</Button>
              <Button icon={Tags} onClick={() => actions.go('tags')}>Cadastrar tags</Button>
            </Empty>
          )}
        </div>
        {editing && (selected
          ? <Inspector key={selected.id} widget={selected} tags={tags} onChange={(next) => setWidgets((list) => list.map((w) => (w.id === next.id ? next : w)))} />
          : <InspectorHint canAuto={tags.length > 0} onAuto={fillAutomatically} />)}
      </div>
      {naming && <NewDashboard onClose={() => setNaming(false)} />}
    </div>
  );
}

function NewDashboard({ onClose }: { onClose(): void }) {
  const [name, setName] = useState('');
  const create = async () => { if (name.trim()) { onClose(); await actions.createDashboard(name.trim()); } };
  return (
    <Dialog title="Nova tela" onClose={onClose} footer={<><Button variant="ghost" onClick={onClose}>Cancelar</Button><Button variant="primary" disabled={!name.trim()} onClick={create}>Criar tela</Button></>}>
      <form onSubmit={(e) => { e.preventDefault(); void create(); }}><TextField label="Nome" value={name} onChange={setName} maxLength={60} autoFocus placeholder="Ex.: Linha 1" /></form>
    </Dialog>
  );
}
