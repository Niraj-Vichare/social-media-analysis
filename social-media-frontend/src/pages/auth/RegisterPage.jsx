import { useState } from "react";
import { Link, useNavigate } from "react-router";
import { toast } from "sonner";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { FormAlert, FormField } from "@/components/common/form-field";
import { useAuth } from "@/auth/auth-context";
import { PASSWORD_MAX, PASSWORD_MIN, validateDisplayName, validateEmail, validateNewPassword } from "@/lib/validation";

/** Registration form. Registering does not sign in (TARGET_SPEC §3), so success leads to /login. */
export default function RegisterPage() {
  const { register } = useAuth();
  const navigate = useNavigate();
  const [form, setForm] = useState({ displayName: "", email: "", password: "", confirm: "" });
  const [fieldErrors, setFieldErrors] = useState({});
  const [error, setError] = useState(null);
  const [submitting, setSubmitting] = useState(false);

  const onChange = (e) => setForm((f) => ({ ...f, [e.target.name]: e.target.value }));

  const onSubmit = async (e) => {
    e.preventDefault();
    if (submitting) return;
    const errors = {};
    const checks = {
      displayName: validateDisplayName(form.displayName),
      email: validateEmail(form.email),
      password: validateNewPassword(form.password),
      confirm: form.confirm !== form.password ? "Passwords do not match." : undefined,
    };
    for (const [k, v] of Object.entries(checks)) if (v) errors[k] = v;
    setFieldErrors(errors);
    setError(null);
    if (Object.keys(errors).length) return;

    setSubmitting(true);
    try {
      await register({ email: form.email.trim(), password: form.password, displayName: form.displayName.trim() });
      toast.success("Account created. Please sign in.");
      navigate("/login", { replace: true });
    } catch (err) {
      setError(err);
      setFieldErrors(err?.fieldErrors ?? {});
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <Card>
      <CardHeader>
        <CardTitle>
          <h1 className="text-xl font-semibold">Create account</h1>
        </CardTitle>
        <CardDescription>Start analysing your comments.</CardDescription>
      </CardHeader>
      <CardContent>
        <form onSubmit={onSubmit} noValidate className="grid gap-4">
          <FormAlert error={error} />
          <FormField label="Display name" error={fieldErrors.displayName}>
            <Input name="displayName" autoComplete="nickname" maxLength={100} value={form.displayName} onChange={onChange} />
          </FormField>
          <FormField label="Email" error={fieldErrors.email}>
            <Input name="email" type="email" autoComplete="email" value={form.email} onChange={onChange} />
          </FormField>
          <FormField
            label="Password"
            error={fieldErrors.password}
            hint={`${PASSWORD_MIN}–${PASSWORD_MAX} characters. Avoid common passwords.`}
          >
            <Input name="password" type="password" autoComplete="new-password" value={form.password} onChange={onChange} />
          </FormField>
          <FormField label="Confirm password" error={fieldErrors.confirm}>
            <Input name="confirm" type="password" autoComplete="new-password" value={form.confirm} onChange={onChange} />
          </FormField>
          <Button type="submit" size="lg" disabled={submitting}>
            {submitting ? "Creating account…" : "Create account"}
          </Button>
          <p className="text-center text-sm text-muted-foreground">
            Already registered?{" "}
            <Link to="/login" className="font-medium text-primary underline-offset-4 hover:underline">
              Sign in
            </Link>
          </p>
        </form>
      </CardContent>
    </Card>
  );
}
