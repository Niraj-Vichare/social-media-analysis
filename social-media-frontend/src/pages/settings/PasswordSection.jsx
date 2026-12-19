import { useState } from "react";
import { useMutation, useQueryClient } from "@tanstack/react-query";
import { toast } from "sonner";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { FormAlert, FormField } from "@/components/common/form-field";
import { changePassword } from "@/api/account";
import { PASSWORD_MAX, PASSWORD_MIN, validateNewPassword } from "@/lib/validation";

const EMPTY = { currentPassword: "", newPassword: "", confirm: "" };

/** Change password (POST /me/password). The server signs out every other session. */
export function PasswordSection() {
  const queryClient = useQueryClient();
  const [form, setForm] = useState(EMPTY);
  const [errors, setErrors] = useState({});
  const mutation = useMutation({
    mutationFn: changePassword,
    onSuccess: () => {
      setForm(EMPTY);
      queryClient.invalidateQueries({ queryKey: ["sessions"] });
      toast.success("Password changed. Your other sessions were signed out.");
    },
    onError: (err) => setErrors(err?.fieldErrors ?? {}),
  });

  const onChange = (e) => setForm((f) => ({ ...f, [e.target.name]: e.target.value }));
  const onSubmit = (e) => {
    e.preventDefault();
    const next = {};
    if (!form.currentPassword) next.currentPassword = "Current password is required.";
    const pw = validateNewPassword(form.newPassword);
    if (pw) next.newPassword = pw;
    else if (form.newPassword === form.currentPassword) next.newPassword = "Choose a password different from the current one.";
    if (form.confirm !== form.newPassword) next.confirm = "Passwords do not match.";
    setErrors(next);
    if (Object.keys(next).length || mutation.isPending) return;
    mutation.mutate({ currentPassword: form.currentPassword, newPassword: form.newPassword });
  };

  const formError = mutation.error && !Object.keys(mutation.error.fieldErrors ?? {}).length ? mutation.error : null;
  return (
    <Card>
      <CardHeader>
        <CardTitle><h2>Password</h2></CardTitle>
        <CardDescription>Changing it signs out your other sessions.</CardDescription>
      </CardHeader>
      <CardContent>
        <form onSubmit={onSubmit} noValidate className="grid gap-4">
          <FormAlert error={formError} />
          <FormField label="Current password" error={errors.currentPassword}>
            <Input name="currentPassword" type="password" autoComplete="current-password" value={form.currentPassword} onChange={onChange} />
          </FormField>
          <FormField label="New password" error={errors.newPassword} hint={`${PASSWORD_MIN}–${PASSWORD_MAX} characters.`}>
            <Input name="newPassword" type="password" autoComplete="new-password" value={form.newPassword} onChange={onChange} />
          </FormField>
          <FormField label="Confirm new password" error={errors.confirm}>
            <Input name="confirm" type="password" autoComplete="new-password" value={form.confirm} onChange={onChange} />
          </FormField>
          <Button type="submit" className="w-fit" disabled={mutation.isPending}>
            {mutation.isPending ? "Changing…" : "Change password"}
          </Button>
        </form>
      </CardContent>
    </Card>
  );
}
