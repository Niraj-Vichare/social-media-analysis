import { useId } from "react";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { lastNDays, toDateInputValue } from "@/lib/format";

const PRESETS = [7, 30, 90];

/**
 * Inclusive local date range with presets. `value` = `{ from, to }` as `yyyy-mm-dd`.
 * @param {{ value: { from: string, to: string }, onChange: (v: { from: string, to: string }) => void, error?: string }} props
 */
export function DateRangePicker({ value, onChange, error }) {
  const id = useId();
  const today = toDateInputValue(new Date());
  return (
    <fieldset className="flex flex-wrap items-end gap-3">
      <legend className="sr-only">Date range</legend>
      <div className="flex gap-1" role="group" aria-label="Quick ranges">
        {PRESETS.map((days) => {
          const preset = lastNDays(days);
          const active = preset.from === value.from && preset.to === value.to;
          return (
            <Button
              key={days}
              type="button"
              size="sm"
              variant={active ? "secondary" : "ghost"}
              aria-pressed={active}
              onClick={() => onChange(preset)}
            >
              {days}d
            </Button>
          );
        })}
      </div>
      <div className="grid gap-1">
        <Label htmlFor={`${id}-from`} className="text-xs">From</Label>
        <Input
          id={`${id}-from`}
          type="date"
          className="w-40"
          max={value.to || today}
          value={value.from}
          aria-invalid={error ? true : undefined}
          onChange={(e) => onChange({ ...value, from: e.target.value })}
        />
      </div>
      <div className="grid gap-1">
        <Label htmlFor={`${id}-to`} className="text-xs">To</Label>
        <Input
          id={`${id}-to`}
          type="date"
          className="w-40"
          min={value.from}
          max={today}
          value={value.to}
          aria-invalid={error ? true : undefined}
          onChange={(e) => onChange({ ...value, to: e.target.value })}
        />
      </div>
      {error && (
        <p role="alert" className="w-full text-xs text-destructive">
          {error}
        </p>
      )}
    </fieldset>
  );
}
