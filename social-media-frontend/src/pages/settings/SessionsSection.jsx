import { useState } from "react";
import { useNavigate } from "react-router";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { toast } from "sonner";
import { LogOut, MonitorSmartphone } from "lucide-react";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card";
import { ConfirmDialog } from "@/components/common/confirm-dialog";
import { ErrorState, ListSkeleton } from "@/components/common/states";
import { useAuth } from "@/auth/auth-context";
import { listSessions, revokeSession } from "@/api/account";
import { usePendingGuard } from "@/hooks/use-pending-guard";
import { describeUserAgent, formatDateTime } from "@/lib/format";

/** Active sessions with per-session revoke and "sign out everywhere" (POST /auth/logout-all). */
export function SessionsSection() {
  const { logoutAll, signOutLocally } = useAuth();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const guard = usePendingGuard();
  const [confirmAll, setConfirmAll] = useState(false);
  const [allPending, setAllPending] = useState(false);
  const sessions = useQuery({ queryKey: ["sessions"], queryFn: ({ signal }) => listSessions({ signal }) });

  const revoke = (session) =>
    guard.run(session.sessionId, async () => {
      try {
        await revokeSession(session.sessionId);
        if (session.current) {
          // Revoking this browser's session: the server cleared the cookie, so sign out here too.
          signOutLocally();
          navigate("/login", { replace: true });
          return;
        }
        queryClient.setQueryData(["sessions"], (list) => list?.filter((s) => s.sessionId !== session.sessionId));
        toast.success("Session revoked");
      } catch (err) {
        toast.error(err?.message ?? "Couldn't revoke the session", { description: err?.traceId && `Trace ID: ${err.traceId}` });
      }
    });

  const signOutEverywhere = async () => {
    if (allPending) return;
    setAllPending(true);
    try {
      await logoutAll();
      navigate("/login", { replace: true });
    } catch (err) {
      toast.error(err?.message ?? "Couldn't sign out everywhere", { description: err?.traceId && `Trace ID: ${err.traceId}` });
      setAllPending(false);
      setConfirmAll(false);
    }
  };

  return (
    <Card className="lg:col-span-2">
      <CardHeader>
        <CardTitle><h2>Sessions</h2></CardTitle>
        <CardDescription>Devices currently signed in to your account.</CardDescription>
      </CardHeader>
      <CardContent className="space-y-4">
        {sessions.isPending ? (
          <ListSkeleton rows={2} label="Loading sessions" />
        ) : sessions.isError ? (
          <ErrorState error={sessions.error} onRetry={sessions.refetch} title="Couldn't load sessions" />
        ) : (
          <ul className="divide-y rounded-lg border">
            {sessions.data.map((s) => (
              <li key={s.sessionId} className="flex flex-wrap items-center gap-3 p-3">
                <MonitorSmartphone className="size-5 text-muted-foreground" aria-hidden="true" />
                <div className="min-w-0 flex-1">
                  <p className="flex items-center gap-2 text-sm font-medium">
                    {describeUserAgent(s.userAgent)}
                    {s.current && <Badge variant="secondary">This device</Badge>}
                  </p>
                  <p className="text-xs text-muted-foreground">
                    Signed in {formatDateTime(s.createdAt)} · Last active {formatDateTime(s.lastUsedAt)}
                  </p>
                </div>
                <Button
                  variant="outline"
                  size="sm"
                  disabled={guard.isPending(s.sessionId)}
                  onClick={() => revoke(s)}
                  aria-label={s.current ? "Sign out this device" : `Revoke session ${describeUserAgent(s.userAgent)}, last active ${formatDateTime(s.lastUsedAt)}`}
                >
                  {s.current ? "Sign out" : "Revoke"}
                </Button>
              </li>
            ))}
          </ul>
        )}
        <Button variant="destructive" onClick={() => setConfirmAll(true)}>
          <LogOut aria-hidden="true" /> Sign out everywhere
        </Button>
        <ConfirmDialog
          open={confirmAll}
          onOpenChange={setConfirmAll}
          title="Sign out everywhere?"
          description="Every session, including this one, will be signed out."
          confirmLabel="Sign out everywhere"
          pending={allPending}
          onConfirm={signOutEverywhere}
        />
      </CardContent>
    </Card>
  );
}
