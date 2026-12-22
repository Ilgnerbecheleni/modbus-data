import { GridStack, type GridStackNode } from 'gridstack';
import { Copy, Trash2 } from 'lucide-react';
import { useEffect, useLayoutEffect, useRef, useState } from 'react';
import type { DashboardLayout, GridPosition, WidgetConfig } from '../bridge/contracts';
import { IconButton } from '../components/ui';
import { catalogEntry, type WidgetType } from '../lib/catalog';
import { WidgetView } from '../widgets/WidgetView';

interface Props {
  dashboard: DashboardLayout;
  editing: boolean;
  selectedId: string | null;
  onSelect(id: string | null): void;
  onMove(positions: Map<string, GridPosition>): void;
  onDrop(type: WidgetType, position: GridPosition): void;
  onDuplicate(widget: WidgetConfig): void;
  onDelete(widget: WidgetConfig): void;
}

const toPosition = (n: GridStackNode): GridPosition => ({ x: n.x ?? 0, y: n.y ?? 0, w: n.w ?? 1, h: n.h ?? 1 });

/**
 * O React cria e remove os elementos; o GridStack só os posiciona. Quando algo é arrastado,
 * ele avisa a nova posição e o estado do React é atualizado.
 */
export function DashboardGrid(props: Props) {
  const { dashboard, editing, selectedId, onSelect } = props;
  const element = useRef<HTMLDivElement>(null);
  const [grid, setGrid] = useState<GridStack | null>(null);
  const latest = useRef(props);
  latest.current = props;

  useLayoutEffect(() => {
    const instance = GridStack.init({ column: dashboard.columns, cellHeight: dashboard.cellHeightPx, margin: 6, mode: 'float', staticGrid: true, acceptWidgets: '.palette-item', animate: true }, element.current!)!;
    instance.on('change', (_event: Event, nodes: GridStackNode[]) => {
      const moved = nodes?.filter((n) => n.id).map((n) => [n.id!, toPosition(n)] as const) ?? [];
      if (moved.length) latest.current.onMove(new Map(moved));
    });
    instance.on('dropped', (_event: Event, _previous: GridStackNode | undefined, node: GridStackNode) => {
      const type = node.el?.dataset.type as WidgetType | undefined;
      const position = toPosition(node);
      // Tira a cópia solta pelo GridStack; o React desenha o widget de verdade no mesmo lugar.
      if (node.el) instance.removeWidget(node.el, true, false);
      if (type) latest.current.onDrop(type, position);
    });
    setGrid(instance);
    return () => { instance.destroy(false); setGrid(null); };
  }, [dashboard.id, dashboard.columns, dashboard.cellHeightPx]);

  useEffect(() => { grid?.setStatic(!editing); }, [grid, editing]);

  return (
    <div className={editing ? 'editing min-h-full pb-40' : 'pb-4'} onPointerDown={(e) => { if (e.target === e.currentTarget || e.target === element.current) onSelect(null); }}>
      <div ref={element} className="grid-stack" style={{ minHeight: editing ? 640 : undefined }}>
        {grid && dashboard.widgets.map((widget) => (
          <GridItem key={widget.id} grid={grid} widget={widget} editing={editing}>
            <div className={`relative h-full rounded-xl ${editing && selectedId === widget.id ? 'ring-2 ring-edit' : ''}`} onPointerDown={() => editing && onSelect(widget.id)}>
              <WidgetView widget={widget} editing={editing} />
              {editing && selectedId === widget.id && (
                <div className="absolute -top-3 right-2 z-10 flex rounded-md border border-line bg-raised shadow-lg" onPointerDown={(e) => e.stopPropagation()} onMouseDown={(e) => e.stopPropagation()}>
                  <IconButton icon={Copy} label="Duplicar" onClick={() => props.onDuplicate(widget)} />
                  <IconButton icon={Trash2} label="Excluir widget" onClick={() => props.onDelete(widget)} />
                </div>
              )}
            </div>
          </GridItem>
        ))}
      </div>
    </div>
  );
}

function GridItem({ grid, widget, children }: { grid: GridStack; widget: WidgetConfig; editing: boolean; children: React.ReactNode }) {
  const element = useRef<HTMLDivElement>(null);
  const { x, y, w, h } = widget.position;

  useLayoutEffect(() => {
    const el = element.current!;
    grid.makeWidget(el, { id: widget.id, x, y, w, h, minW: 2, minH: catalogEntry(widget.type).h > 3 ? 3 : 2 });
    return () => { if (grid.engine) grid.removeWidget(el, false, false); };
  }, [grid]);

  // Posição alterada fora do arraste, como ao descartar a edição.
  useLayoutEffect(() => {
    const node = (element.current as (HTMLDivElement & { gridstackNode?: GridStackNode }) | null)?.gridstackNode;
    if (node && (node.x !== x || node.y !== y || node.w !== w || node.h !== h)) grid.update(element.current!, { x, y, w, h });
  }, [grid, x, y, w, h]);

  return <div ref={element} className="grid-stack-item"><div className="grid-stack-item-content">{children}</div></div>;
}
