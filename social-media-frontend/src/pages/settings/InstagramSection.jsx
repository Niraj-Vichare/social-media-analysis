import { useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { toast } from "sonner";
import { Camera } from "lucide-react";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { ConfirmDialog } from "@/components/common/confirm-dialog";
import { FormAlert, FormField } from "@/components/common/form-field";
import { ErrorState, ListSkeleton } from "@/components/common/states";
import { useAuth } from "@/auth/auth-context";
import { connectInstagram, disconnectInstagram, getProfile } from "@/api/account";
import { validateInstagramConnect } from "@/lib/validation";

const EMPTY = { instagramUserId: "", username: "", accessToken: "", expiresAt: "" };
const TOKEN_STATUS = {
  valid: { label: "Token valid", variant: "secondary" },
  expired: { label: "Token expired", variant: "destructive" },
  revoked: { label: "Token revoked", variant: "destructive" },
  refresh_failed: { label: "Token refresh failed", variant: "destructive" },
};

/** `yyyy-MM-ddTHH:mm` (datetime-local) for now + `days`. */
function localDateTimeIn(days) {
  const d = new Date(Date.now() + days * 86_400_000);
  d.setSeconds(0, 0);
  return new Date(d.getTime() - d.getTimezoneOffset() * 60_000).toISOString().slice(0, 16);
}

/** Random demo values (no real Meta credentials; real OAuth is out of scope). */
function demoValues() {
  const digits = Array.from(crypto.getRandomValues(new Uint8Array(17)), (b) => b % 10).join("").replace(/^0/, "1");
  const token = Array.from(crypto.getRandomValues(new Uint8Array(24)), (b) => b.toString(16).padStart(2, "0")).join("");
  return { instagramUserId: digits, username: "demo_creator", accessToken: `demo_${token}`, expiresAt: localDateTimeIn(60) };
}

/** Instagram connection status, manual/demo connect (POST /creator/instagram) and disconnect. */
export function InstagramSection() {
  const { setUser } = useAuth();
  const queryClient = useQueryClient();
  const profile = useQuery({ queryKey: ["me"], queryFn: ({ signal }) => getProfile({ signal }) });
  const [form, setForm] = useState(EMPTY);
  const [errors, setErrors] = useState({});
  const [confirmOpen, setConfirmOpen] = useState(false);

  const applyProfile = (p) => {
    queryClient.setQueryData(["me"], p);
    setUser(p);
  };

  const connect = useMutation({
    mutationFn: connectInstagram,
    onSuccess: (p) => {
      applyProfile(p);
      setForm(EMPTY);
      toast.success("Instagram account connected");
    },
    onError: (err) => setErrors(err?.fieldErrors ?? {}),
  });

  const disconnect = useMutation({
    mutationFn: disconnectInstagram,
    onSuccess: async () => {
      setConfirmOpen(false);
      const p = await queryClient.fetchQuery({ queryKey: ["me"], queryFn: () => getProfile() });
      setUser(p);
      toast.success("Instagram account disconnected");
    },
    onError: (err) => {
      setConfirmOpen(false);
      toast.error(err?.message ?? "Couldn't disconnect", { description: err?.traceId && `Trace ID: ${err.traceId}` });
    },
  });

  const onChange = (e) => setForm((f) => ({ ...f, [e.target.name]: e.target.value }));
  const onSubmit = (e) => {
    e.preventDefault();
    const next = validateInstagramConnect(form);
    setErrors(next);
    if (Object.keys(next).length || connect.isPending) return;
    connect.mutate({
      instagramUserId: form.instagramUserId.trim(),
      username: form.username.trim(),
      accessToken: form.accessToken,
      expiresAt: new Date(form.expiresAt).toISOString(),
    });
  };

  const ig = profile.data?.instagram;
  const status = TOKEN_STATUS[ig?.tokenStatus];
  const formError = connect.error && !Object.keys(connect.error.fieldErrors ?? {}).length ? connect.error : null;

  return (
    <Card>
      <CardHeader>
        <CardTitle><h2>Instagram</h2></CardTitle>
        <CardDescription>The account whose comments are analysed.</CardDescription>
      </CardHeader>
      <CardContent className="space-y-4">
        {profile.isPending ? (
          <ListSkeleton rows={1} label="Loading connection status" />
        ) : profile.isError ? (
          <ErrorState error={profile.error} onRetry={profile.refetch} title="Couldn't load connection status" />
        ) : ig?.connected ? (
          <div className="flex flex-wrap items-center gap-3 rounded-lg border p-3">
            <Camera className="size-5 text-muted-foreground" aria-hidden="true" />
            <div className="flex-1">
              <p className="text-sm font-medium">Connected as @{ig.username}</p>
              {status && <Badge variant={status.variant}>{status.label}</Badge>}
            </div>
            <Button variant="outline" size="sm" onClick={() => setConfirmOpen(true)}>
              Disconnect
            </Button>
          </div>
        ) : (
          <form onSubmit={onSubmit} noValidate className="grid gap-4">
            <p className="text-sm text-muted-foreground">
              Not connected. Meta OAuth isn't available in this build, so connect manually with values from the Meta
              developer tools, or fill demo values.
            </p>
            <FormAlert error={formError} />
            <FormField label="Instagram user id" error={errors.instagramUserId}>
              <Input name="instagramUserId" inputMode="numeric" maxLength={32} value={form.instagramUserId} onChange={onChange} />
            </FormField>
            <FormField label="Username" error={errors.username}>
              <Input name="username" maxLength={30} autoComplete="off" value={form.username} onChange={onChange} />
            </FormField>
            <FormField label="Access token" error={errors.accessToken} hint="Stored encrypted; never shown again.">
              <Input name="accessToken" type="password" autoComplete="off" maxLength={2048} value={form.accessToken} onChange={onChange} />
            </FormField>
            <FormField label="Token expires at" error={errors.expiresAt}>
              <Input name="expiresAt" type="datetime-local" value={form.expiresAt} onChange={onChange} />
            </FormField>
            <div className="flex flex-wrap gap-2">
              <Button type="submit" disabled={connect.isPending}>
                {connect.isPending ? "Connecting…" : "Connect"}
              </Button>
              <Button type="button" variant="outline" onClick={() => { setErrors({}); setForm(demoValues()); }}>
                Fill demo values
              </Button>
            </div>
          </form>
        )}
        <ConfirmDialog
          open={confirmOpen}
          onOpenChange={setConfirmOpen}
          title="Disconnect Instagram?"
          description="This removes the Instagram connection from your account. You can reconnect at any time."
          confirmLabel="Disconnect"
          pending={disconnect.isPending}
          onConfirm={() => disconnect.mutate()}
        />
      </CardContent>
    </Card>
  );
}
