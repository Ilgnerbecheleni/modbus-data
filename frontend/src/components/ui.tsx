import { Check, X, type LucideIcon } from 'lucide-react';
import { useEffect, useId, useRef, useState, type ButtonHTMLAttributes, type ReactNode } from 'react';
import { formatNumber, parseNumber } from '../lib/format';

const variants = {
  primary: 'bg-accent text-on-accent hover:brightness-110',
  secondary: 'bg-raised text-ink border border-line hover:border-ink3',
  ghost: 'text-ink2 hover:bg-raised hover:text-ink',
  danger: 'bg-crit text-white hover:brightness-110',
};

interface ButtonProps extends ButtonHTMLAttributes<HTMLButtonElement> { variant?: keyof typeof variants; icon?: LucideIcon; busy?: boolean }

export function Button({ variant = 'secondary', icon: Icon, busy, children, className = '', disabled, ...props }: ButtonProps) {
  return (
    <button type="button" disabled={disabled || busy} {...props}
      className={`inline-flex h-9 shrink-0 items-center justify-center gap-2 rounded-md px-3 font-medium whitespace-nowrap transition disabled:opacity-45 ${variants[variant]} ${className}`}>
      {Icon && <Icon size={16} className={busy ? 'animate-pulse' : ''} aria-hidden />}
      {children}
    </button>
  );
}

export function IconButton({ icon: Icon, label, className = '', ...props }: { icon: LucideIcon; label: string } & ButtonHTMLAttributes<HTMLButtonElement>) {
  return (
    <button type="button" aria-label={label} title={label} {...props}
      className={`grid size-8 shrink-0 place-items-center rounded-md text-ink2 transition hover:bg-raised hover:text-ink disabled:opacity-40 ${className}`}>
      <Icon size={16} aria-hidden />
    </button>
  );
}

export function Field({ label, hint, error, children, className = '' }: { label: string; hint?: string; error?: string; children(id: string): ReactNode; className?: string }) {
  const id = useId();
  return (
    <div className={`flex flex-col gap-1.5 ${className}`}>
      <label htmlFor={id} className="text-[13px] font-medium text-ink2">{label}</label>
      {children(id)}
      {error ? <p role="alert" className="text-xs text-crit-ink">{error}</p> : hint && <p className="text-xs text-ink3">{hint}</p>}
    </div>
  );
}

interface FieldProps<T> { label: string; value: T; onChange(value: T): void; hint?: string; error?: string; className?: string; disabled?: boolean }

export function TextField({ label, value, onChange, hint, error, className, type = 'text', ...rest }: FieldProps<string> & { type?: string; placeholder?: string; autoFocus?: boolean; maxLength?: number }) {
  return (
    <Field {...{ label, hint, error, className }}>
      {(id) => <input id={id} type={type} className="field" value={value} aria-invalid={!!error} onChange={(e) => onChange(e.target.value)} spellCheck={false} {...rest} />}
    </Field>
  );
}

/** Guarda o texto enquanto se digita, para "1," e "-" não serem apagados antes de virarem número. */
export function NumberInput({ id, value, onChange, nullable, className = '', invalid, ...rest }: { id?: string; value: number | null; onChange(value: number | null): void; nullable?: boolean; className?: string; invalid?: boolean; placeholder?: string; disabled?: boolean; 'aria-label'?: string }) {
  const show = (v: number | null) => (v === null ? '' : String(v).replace('.', ','));
  const [text, setText] = useState(show(value));
  const focused = useRef(false);
  useEffect(() => { if (!focused.current) setText(show(value)); }, [value]);
  const bad = text.trim() ? parseNumber(text) === null : !nullable;
  return (
    <input id={id} inputMode="decimal" className={`field font-mono ${className}`} value={text} aria-invalid={bad || invalid} {...rest}
      onFocus={() => { focused.current = true; }}
      onBlur={() => { focused.current = false; setText(show(value)); }}
      onChange={(e) => {
        setText(e.target.value);
        const parsed = parseNumber(e.target.value);
        if (parsed !== null || (nullable && !e.target.value.trim())) onChange(parsed);
      }} />
  );
}

export function NumberField({ label, hint, error, className, value, onChange, ...rest }: FieldProps<number> & { placeholder?: string }) {
  return <Field {...{ label, hint, error, className }}>{(id) => <NumberInput id={id} value={value} invalid={!!error} onChange={(v) => onChange(v!)} {...rest} />}</Field>;
}
export function OptionalNumberField({ label, hint, error, className, value, onChange, ...rest }: FieldProps<number | null> & { placeholder?: string }) {
  return <Field {...{ label, hint, error, className }}>{(id) => <NumberInput id={id} nullable value={value} invalid={!!error} onChange={onChange} {...rest} />}</Field>;
}

export function SelectField<T extends string>({ label, hint, error, className, value, onChange, options, disabled }: FieldProps<T> & { options: readonly (readonly [T, string])[] }) {
  return (
    <Field {...{ label, hint, error, className }}>
      {(id) => (
        <select id={id} className="field" value={value} disabled={disabled} aria-invalid={!!error} onChange={(e) => onChange(e.target.value as T)}>
          {options.map(([key, text]) => <option key={key} value={key}>{text}</option>)}
        </select>
      )}
    </Field>
  );
}

export function Switch({ checked, onChange, label, hint }: { checked: boolean; onChange(value: boolean): void; label: string; hint?: string }) {
  return (
    <button type="button" role="switch" aria-checked={checked} onClick={() => onChange(!checked)} className="flex w-full items-start gap-3 text-left">
      <span className={`mt-0.5 flex h-5 w-9 shrink-0 items-center rounded-full p-0.5 transition ${checked ? 'bg-accent' : 'bg-line'}`}>
        <span className={`size-4 rounded-full bg-white shadow transition ${checked ? 'translate-x-4' : ''}`} />
      </span>
      <span><span className="font-medium">{label}</span>{hint && <span className="block text-xs text-ink3">{hint}</span>}</span>
    </button>
  );
}

export function Segmented<T extends string>({ value, onChange, options, label }: { value: T; onChange(value: T): void; options: readonly (readonly [T, string])[]; label: string }) {
  return (
    <div role="radiogroup" aria-label={label} className="flex rounded-md border border-line bg-bg p-0.5">
      {options.map(([key, text]) => (
        <button key={key} type="button" role="radio" aria-checked={value === key} onClick={() => onChange(key)}
          className={`h-8 flex-1 rounded px-3 font-medium whitespace-nowrap transition ${value === key ? 'bg-raised text-ink shadow-sm' : 'text-ink3 hover:text-ink'}`}>{text}</button>
      ))}
    </div>
  );
}

export function ColorPicker({ value, onChange, colors, label }: { value: string; onChange(value: string): void; colors: string[]; label: string }) {
  return (
    <div>
      <p className="mb-1.5 text-[13px] font-medium text-ink2">{label}</p>
      <div className="flex flex-wrap items-center gap-1.5">
        {colors.map((color) => (
          <button key={color} type="button" aria-label={`Cor ${color}`} aria-pressed={value === color} onClick={() => onChange(color)} style={{ background: color }} className="grid size-7 place-items-center rounded-md">
            {value === color && <Check size={16} color="#fff" strokeWidth={3} />}
          </button>
        ))}
        <input type="color" aria-label="Outra cor" title="Outra cor" value={value} onChange={(e) => onChange(e.target.value)} className="h-7 w-9 rounded border border-line bg-bg" />
      </div>
    </div>
  );
}

/** Usa o elemento dialog do navegador, que já cuida do foco e da tecla Esc. */
export function Dialog({ title, onClose, children, footer, wide }: { title: string; onClose(): void; children: ReactNode; footer: ReactNode; wide?: boolean }) {
  const ref = useRef<HTMLDialogElement>(null);
  useEffect(() => { ref.current?.showModal(); }, []);
  return (
    <dialog ref={ref} aria-label={title} onCancel={(e) => { e.preventDefault(); onClose(); }}
      className={`enter m-auto max-h-[90vh] w-full flex-col rounded-xl border border-line bg-panel p-0 text-ink shadow-2xl backdrop:bg-black/60 open:flex ${wide ? 'max-w-3xl' : 'max-w-md'}`}>
      <header className="flex items-center justify-between border-b border-line py-3 pr-3 pl-5"><h2 className="text-base font-semibold">{title}</h2><IconButton icon={X} label="Fechar" onClick={onClose} /></header>
      <div className="overflow-y-auto p-5">{children}</div>
      <footer className="flex justify-end gap-2 border-t border-line px-5 py-3">{footer}</footer>
    </dialog>
  );
}

export function Card({ title, text, children, footer }: { title: string; text: string; children: ReactNode; footer: ReactNode }) {
  return (
    <section className="rounded-xl border border-line bg-panel">
      <header className="px-5 pt-4"><h2 className="text-base font-semibold">{title}</h2><p className="text-ink2">{text}</p></header>
      <div className="flex flex-col gap-4 p-5">{children}</div>
      <footer className="flex flex-wrap items-center justify-end gap-2 border-t border-line px-5 py-3">{footer}</footer>
    </section>
  );
}

export function PageHeader({ title, text, children }: { title: string; text: string; children?: ReactNode }) {
  return (
    <header className="flex flex-wrap items-end justify-between gap-4 pb-5">
      <div><h1 className="text-xl font-semibold tracking-tight">{title}</h1><p className="mt-1 text-ink2">{text}</p></div>
      <div className="flex gap-2">{children}</div>
    </header>
  );
}

export function Empty({ icon: Icon, title, text, children }: { icon: LucideIcon; title: string; text: string; children?: ReactNode }) {
  return (
    <div className="m-auto flex max-w-2xl flex-col items-center gap-3 p-10 text-center">
      <span className="grid size-14 place-items-center rounded-2xl border border-line bg-panel text-accent"><Icon size={26} /></span>
      <h2 className="text-lg font-semibold">{title}</h2>
      <p className="max-w-md text-ink2">{text}</p>
      <div className="mt-2 flex flex-wrap justify-center gap-2">{children}</div>
    </div>
  );
}

export const range = (min: number, max: number, decimals = 0) => `${formatNumber(min, decimals)} a ${formatNumber(max, decimals)}`;
