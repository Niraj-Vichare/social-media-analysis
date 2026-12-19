import { Suspense } from "react";
import { Outlet } from "react-router";
import { MessagesSquare } from "lucide-react";
import { ThemeToggle } from "../common/theme-toggle";
import { FullPageSpinner } from "../common/states";

/** Centered card layout for /login and /register. */
function AuthLayout() {
  return (
    <div className="relative flex min-h-svh flex-col items-center justify-center gap-6 bg-muted/40 p-6">
      <div className="absolute top-4 right-4">
        <ThemeToggle />
      </div>
      <div className="flex items-center gap-2 font-semibold">
        <span className="flex size-8 items-center justify-center rounded-lg bg-primary text-primary-foreground">
          <MessagesSquare className="size-4" aria-hidden="true" />
        </span>
        Comment Insights
      </div>
      <main className="w-full max-w-sm">
        <Suspense fallback={<FullPageSpinner />}>
          <Outlet />
        </Suspense>
      </main>
    </div>
  );
}

export default AuthLayout;
