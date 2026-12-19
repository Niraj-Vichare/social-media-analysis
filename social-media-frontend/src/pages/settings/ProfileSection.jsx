import { useState } from "react";
import { useMutation, useQueryClient } from "@tanstack/react-query";
import { toast } from "sonner";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { FormAlert, FormField } from "@/components/common/form-field";
import { useAuth } from "@/auth/auth-context";
import { updateProfile } from "@/api/account";
import { DISPLAY_NAME_MAX, validateDisplayName } from "@/lib/validation";

/** Display name (PATCH /me). The email is shown read-only. */
export function ProfileSection() {
  const { user, setUser } = useAuth();
  const queryClient = useQueryClient();
  const [name, setName] = useState(user?.displayName ?? "");
  const [fieldError, setFieldError] = useState();
  const mutation = useMutation({
    mutationFn: updateProfile,
    onSuccess: (profile) => {
      setUser(profile);
      queryClient.setQueryData(["me"], profile);
      toast.success("Profile updated");
    },
    onError: (err) => setFieldError(err?.fieldErrors?.displayName),
  });

  const onSubmit = (e) => {
    e.preventDefault();
    const error = validateDisplayName(name);
    setFieldError(error);
    if (!error && !mutation.isPending) mutation.mutate(name.trim());
  };

  return (
    <Card>
      <CardHeader>
        <CardTitle><h2>Profile</h2></CardTitle>
        <CardDescription>How you appear in the app.</CardDescription>
      </CardHeader>
      <CardContent>
        <form onSubmit={onSubmit} noValidate className="grid gap-4">
          <FormAlert error={mutation.error && !mutation.error.fieldErrors?.displayName ? mutation.error : null} />
          <FormField label="Email" hint="Email can't be changed.">
            <Input value={user?.email ?? ""} readOnly disabled />
          </FormField>
          <FormField label="Display name" error={fieldError}>
            <Input value={name} maxLength={DISPLAY_NAME_MAX} autoComplete="nickname" onChange={(e) => setName(e.target.value)} />
          </FormField>
          <Button type="submit" className="w-fit" disabled={mutation.isPending || name.trim() === user?.displayName}>
            {mutation.isPending ? "Saving…" : "Save"}
          </Button>
        </form>
      </CardContent>
    </Card>
  );
}
