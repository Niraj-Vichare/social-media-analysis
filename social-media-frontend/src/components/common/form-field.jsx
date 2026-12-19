import { cloneElement, useId } from "react";
import { Label } from "@/components/ui/label";

/**
 * Label + control + hint/error wiring (`aria-invalid`, `aria-describedby`). `children` must be a single input element.
 * @param {{ label: string, error?: string|string[], hint?: string, children: import("react").ReactElement }} props
 */
export function FormField({ label, error, hint, children }) {
  const generated = useId();
  const id = children.props.id ?? generated;
  const message = Array.isArray(error) ? error[0] : error;
  const describedBy = [hint && `${id}-hint`, message && `${id}-error`].filter(Boolean).join(" ") || undefined;
  return (
    <div className="grid gap-1.5">
      <Label htmlFor={id}>{label}</Label>
      {cloneElement(children, { id, "aria-invalid": message ? true : undefined, "aria-describedby": describedBy })}
      {hint && !message && (
        <p id={`${id}-hint`} className="text-xs text-muted-foreground">
          {hint}
        </p>
      )}
      {message && (
        <p id={`${id}-error`} className="text-xs text-destructive">
          {message}
        </p>
      )}
    </div>
  );
}

/** Banner for a form-level error (non-field message), announced to screen readers. */
export function FormAlert({ error }) {
  if (!error) return null;
  return (
    <div role="alert" className="rounded-lg border border-destructive/30 bg-destructive/5 px-3 py-2 text-sm text-destructive">
      {error.message}
      {error.traceId && <span className="mt-1 block text-xs opacity-80">Trace ID: {error.traceId}</span>}
    </div>
  );
}
