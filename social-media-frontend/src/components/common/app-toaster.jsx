import { Toaster } from "sonner";
import { useTheme } from "@/context/theme-context";

/** Sonner toaster themed to the resolved light/dark mode. */
export function AppToaster() {
  const { resolvedTheme } = useTheme();
  return <Toaster position="top-center" richColors closeButton theme={resolvedTheme} />;
}
