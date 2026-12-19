import { useEffect, useState } from "react";
import { Link, useNavigate, useSearchParams } from "react-router";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { FormAlert, FormField } from "@/components/common/form-field";
import { useAuth } from "@/auth/auth-context";
import { safeReturnTo } from "@/auth/return-to";
import { validateEmail } from "@/lib/validation";

/** Sign-in form. No "forgot password" link: recovery is deferred (TARGET_SPEC §9). */
export default function LoginPage() {
  const { login } = useAuth();
  const navigate = useNavigate();
  const [params] = useSearchParams();
  const [form, setForm] = useState({ email: "", password: "" });
  const [fieldErrors, setFieldErrors] = useState({});
  const [error, setError] = useState(null);
  const [submitting, setSubmitting] = useState(false);
  const [cooldown, setCooldown] = useState(0);

  useEffect(() => {
    if (cooldown <= 0) return undefined;
    const t = setTimeout(() => setCooldown((c) => c - 1), 1000);
    return () => clearTimeout(t);
  }, [cooldown]);

  const onChange = (e) => setForm((f) => ({ ...f, [e.target.name]: e.target.value }));

  const onSubmit = async (e) => {
    e.preventDefault();
    if (submitting || cooldown > 0) return;
    const errors = {};
    const emailError = validateEmail(form.email);
    if (emailError) errors.email = emailError;
    if (!form.password) errors.password = "Password is required.";
    setFieldErrors(errors);
    setError(null);
    if (Object.keys(errors).length) return;

    setSubmitting(true);
    try {
      await login({ email: form.email.trim(), password: form.password });
      navigate(safeReturnTo(params.get("returnTo")), { replace: true });
    } catch (err) {
      setError(err);
      setFieldErrors(err?.fieldErrors ?? {});
      if (err?.status === 429) setCooldown(err.retryAfter ?? 30);
      setForm((f) => ({ ...f, password: "" }));
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <Card>
      <CardHeader>
        <CardTitle>
          <h1 className="text-xl font-semibold">Sign in</h1>
        </CardTitle>
        <CardDescription>Use your creator account to continue.</CardDescription>
      </CardHeader>
      <CardContent>
        <form onSubmit={onSubmit} noValidate className="grid gap-4">
          <FormAlert error={error} />
          <FormField label="Email" error={fieldErrors.email}>
            <Input name="email" type="email" autoComplete="email" value={form.email} onChange={onChange} required />
          </FormField>
          <FormField label="Password" error={fieldErrors.password}>
            <Input
              name="password"
              type="password"
              autoComplete="current-password"
              value={form.password}
              onChange={onChange}
              required
            />
          </FormField>
          <Button type="submit" size="lg" disabled={submitting || cooldown > 0}>
            {submitting ? "Signing in…" : cooldown > 0 ? `Try again in ${cooldown}s` : "Sign in"}
          </Button>
          <p className="text-center text-sm text-muted-foreground">
            No account?{" "}
            <Link to="/register" className="font-medium text-primary underline-offset-4 hover:underline">
              Create one
            </Link>
          </p>
        </form>
      </CardContent>
    </Card>
  );
}
