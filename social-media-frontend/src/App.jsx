import "./App.css";
import { BrowserRouter as Router, Routes, Route, Navigate } from "react-router-dom";
import { useAuth } from "./context/useAuthContext";
import { ThemeProvider } from "./context/ThemeContext";
import { Toaster } from "sonner";

import Login from "./pages/auth/login";
import PlainLayout from "./components/layout/PlainLayout";
import SidenavLayout from "./components/layout/SidenavLayout";
import Dashboard from "./pages/dashboard/dashboard";
import Comment from "./pages/comments/comment";
import Spam from "./pages/spam/spam";
import Moderation from "./pages/moderation/moderation";
import Analysis from "./pages/analytics/analytics";

function App() {
  const { isAuthenticated, loading } = useAuth();

  return (
    <Router>
      <ThemeProvider defaultTheme="light" storageKey="vite-ui-theme">
        <Toaster position="top-center" richColors />
        <InnerApp isAuthenticated={isAuthenticated} loading={loading} />
      </ThemeProvider>
    </Router>
  );
}

function InnerApp({ isAuthenticated, loading }) {
  if (loading) {
    return (
      <div className="flex min-h-screen items-center justify-center">
        <div className="size-6 rounded-full border-2 border-primary border-t-transparent animate-spin" />
      </div>
    );
  }

  if (!isAuthenticated) {
    return (
      <Routes>
        <Route element={<PlainLayout />}>
          <Route path="/auth/signin" element={<Login />} />
          <Route path="*" element={<Navigate to="/auth/signin" replace />} />
        </Route>
      </Routes>
    );
  }

  return (
    <Routes>
      <Route element={<SidenavLayout />}>
        <Route path="/" element={<Dashboard />} />
        <Route path="/comments" element={<Comment />} />
        <Route path="/spam" element={<Spam />} />
        <Route path="/moderation" element={<Moderation />} />
        <Route path="/analysis" element={<Analysis />} />
        <Route path="*" element={<Navigate to="/" replace />} />
      </Route>
    </Routes>
  );
}

export default App;
