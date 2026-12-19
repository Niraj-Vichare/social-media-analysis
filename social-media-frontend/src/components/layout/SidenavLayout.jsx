import { Suspense } from "react";
import { Outlet, useLocation } from "react-router";
import { SidebarInset, SidebarProvider, SidebarTrigger } from "@/components/ui/sidebar";
import { Separator } from "../ui/separator";
import AppSidebar from "../nav/app-sidebar";
import { NAV_ITEMS } from "../nav/nav-items";
import { ThemeToggle } from "../common/theme-toggle";
import { ListSkeleton } from "../common/states";

/** Signed-in shell: sidebar (sheet on mobile), sticky header with section title and theme toggle, page outlet. SidebarInset is the <main> landmark. */
function SidenavLayout() {
  const { pathname } = useLocation();
  const current = NAV_ITEMS.find((i) => (i.url === "/" ? pathname === "/" : pathname.startsWith(i.url)));

  return (
    <SidebarProvider>
      <a
        href="#main-content"
        className="sr-only z-50 rounded-md bg-background px-3 py-2 focus:not-sr-only focus:fixed focus:top-2 focus:left-2"
      >
        Skip to content
      </a>
      <AppSidebar />
      <SidebarInset>
        <header className="sticky top-0 z-10 flex h-14 shrink-0 items-center gap-2 border-b bg-background/90 px-4 backdrop-blur">
          <SidebarTrigger className="-ml-1" aria-label="Toggle navigation" />
          <Separator orientation="vertical" className="mr-2 data-[orientation=vertical]:h-4" />
          <span className="text-sm font-medium text-muted-foreground">{current?.title ?? "Comment Insights"}</span>
          <div className="ml-auto">
            <ThemeToggle />
          </div>
        </header>
        <div id="main-content" tabIndex={-1} className="mx-auto flex w-full max-w-7xl flex-1 flex-col gap-6 p-4 outline-none md:p-6">
          <Suspense fallback={<ListSkeleton label="Loading page" />}>
            <Outlet />
          </Suspense>
        </div>
      </SidebarInset>
    </SidebarProvider>
  );
}

export default SidenavLayout;
