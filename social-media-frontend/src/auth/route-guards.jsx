import { Navigate, Outlet, useLocation, useSearchParams } from "react-router";
import { useAuth } from "./auth-context";
import { loginPathFor, safeReturnTo } from "./return-to";
import { FullPageSpinner, FullPageError } from "@/components/common/states";

/** Gate for signed-in pages: waits for session restore, then redirects anonymous users to /login with a safe returnTo. */
export function ProtectedRoute() {
  const { status, restoreError, retryRestore } = useAuth();
  const location = useLocation();
  if (status === "loading") return <FullPageSpinner label="Restoring your session" />;
  if (status === "error") return <FullPageError error={restoreError} onRetry={retryRestore} />;
  if (status !== "authenticated") return <Navigate to={loginPathFor(location.pathname, location.search)} replace />;
  return <Outlet />;
}

/** Gate for /login and /register: signed-in users are sent to their (validated) returnTo, or the dashboard. */
export function PublicOnlyRoute() {
  const { status } = useAuth();
  const [params] = useSearchParams();
  if (status === "loading") return <FullPageSpinner label="Restoring your session" />;
  if (status === "authenticated") return <Navigate to={safeReturnTo(params.get("returnTo"))} replace />;
  return <Outlet />;
}
