import { Check, X } from "lucide-react";
import { Button } from "@/components/ui/button";

/**
 * Approve/Reject pair. The button matching the current status is hidden; `pending` disables both.
 * @param {{ status?: string, pending: boolean, onDecide: (d: 'approve'|'reject') => void, subject: string,
 *   approveLabel?: string, rejectLabel?: string }} props
 */
export function DecisionButtons({ status, pending, onDecide, subject, approveLabel = "Approve", rejectLabel = "Reject" }) {
  return (
    <div className="flex gap-1">
      {status !== "approved" && (
        <Button
          size="sm"
          variant="outline"
          disabled={pending}
          onClick={() => onDecide("approve")}
          aria-label={`${approveLabel} ${subject}`}
        >
          <Check aria-hidden="true" /> {approveLabel}
        </Button>
      )}
      {status !== "rejected" && (
        <Button
          size="sm"
          variant="destructive"
          disabled={pending}
          onClick={() => onDecide("reject")}
          aria-label={`${rejectLabel} ${subject}`}
        >
          <X aria-hidden="true" /> {rejectLabel}
        </Button>
      )}
    </div>
  );
}
