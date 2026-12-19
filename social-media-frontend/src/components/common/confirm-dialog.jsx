import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";

/**
 * Controlled confirmation dialog (focus is trapped and returned to the opener by Base UI).
 * @param {{ open: boolean, onOpenChange: (open: boolean) => void, title: string, description?: string,
 *   confirmLabel?: string, pending?: boolean, onConfirm: () => void }} props
 */
export function ConfirmDialog({ open, onOpenChange, title, description, confirmLabel = "Confirm", pending, onConfirm }) {
  return (
    <Dialog open={open} onOpenChange={(next) => !pending && onOpenChange(next)}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>{title}</DialogTitle>
          {description && <DialogDescription>{description}</DialogDescription>}
        </DialogHeader>
        <DialogFooter>
          <Button variant="outline" onClick={() => onOpenChange(false)} disabled={pending}>
            Cancel
          </Button>
          <Button variant="destructive" onClick={onConfirm} disabled={pending}>
            {pending ? "Working…" : confirmLabel}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}
