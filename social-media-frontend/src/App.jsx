import { lazy } from "react";
import { Navigate, Route, Routes } from "react-router";
import { ProtectedRoute, PublicOnlyRoute } from "./auth/route-guards";
import SidenavLayout from "./components/layout/SidenavLayout";
import AuthLayout from "./components/layout/AuthLayout";

// Route-level code splitting: each page (and recharts) loads on demand.
const Login = lazy(() => import("./pages/auth/LoginPage"));
const Register = lazy(() => import("./pages/auth/RegisterPage"));
const Dashboard = lazy(() => import("./pages/dashboard/DashboardPage"));
const Comments = lazy(() => import("./pages/comments/CommentsPage"));
const Moderation = lazy(() => import("./pages/moderation/ModerationPage"));
const Spam = lazy(() => import("./pages/spam/SpamPage"));
const Analytics = lazy(() => import("./pages/analytics/AnalyticsPage"));
const Settings = lazy(() => import("./pages/settings/SettingsPage"));
const NotFound = lazy(() => import("./pages/NotFoundPage"));

/** Route table: public-only auth pages and the protected app shell. */
export function AppRoutes() {
  return (
    <Routes>
      <Route element={<PublicOnlyRoute />}>
        <Route element={<AuthLayout />}>
          <Route path="/login" element={<Login />} />
          <Route path="/register" element={<Register />} />
        </Route>
      </Route>
      <Route element={<ProtectedRoute />}>
        <Route element={<SidenavLayout />}>
          <Route index element={<Dashboard />} />
          <Route path="/comments" element={<Comments />} />
          <Route path="/moderation" element={<Moderation />} />
          <Route path="/spam" element={<Spam />} />
          <Route path="/analytics" element={<Analytics />} />
          <Route path="/settings" element={<Settings />} />
          <Route path="/analysis" element={<Navigate to="/analytics" replace />} />
          <Route path="*" element={<NotFound />} />
        </Route>
      </Route>
    </Routes>
  );
}

export default AppRoutes;
