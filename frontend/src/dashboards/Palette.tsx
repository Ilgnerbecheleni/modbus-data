import { GridStack } from 'gridstack';
import { useEffect } from 'react';
import { CATALOG, type WidgetType } from '../lib/catalog';

export function Palette({ onAdd }: { onAdd(type: WidgetType): void }) {
  useEffect(() => {
    GridStack.setupDragIn('.palette-item', {
      appendTo: 'body',
      helper: (el: HTMLElement) => {
        const ghost = el.cloneNode(true) as HTMLElement;
        ghost.classList.add('palette-ghost');
        ghost.style.width = `${el.offsetWidth}px`;
        return ghost;
      },
    });
  }, []);

  return (
    <aside className="w-52 shrink-0 overflow-y-auto border-r border-line bg-panel p-3" aria-label="Paleta de componentes">
      {(['Visualização', 'Controle'] as const).map((group) => (
        <section key={group} className="mb-4">
          <h2 className="mb-2 px-1 text-[13px] font-semibold text-ink2">{group}</h2>
          <div className="flex flex-col gap-1.5">
            {CATALOG.filter((entry) => entry.group === group).map(({ type, name, hint, icon: Icon, w, h }) => (
              <div key={type} role="button" tabIndex={0} data-type={type} {...{ 'gs-w': w, 'gs-h': h }} onClick={() => onAdd(type)} onKeyDown={(e) => { if (e.key === 'Enter') onAdd(type); }}
                className="palette-item grid-stack-item flex !cursor-grab items-center gap-2.5 rounded-lg border border-line bg-raised p-2 hover:border-edit">
                <Icon size={18} className="shrink-0 text-edit" />
                <span className="min-w-0"><span className="block font-medium">{name}</span><span className="block truncate text-xs text-ink3">{hint}</span></span>
              </div>
            ))}
          </div>
        </section>
      ))}
      <p className="px-1 text-xs text-ink3">Arraste para a tela ou clique para adicionar.</p>
    </aside>
  );
}
