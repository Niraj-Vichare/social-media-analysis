import { Monitor, Moon, Sun } from "lucide-react";
import { Button } from "@/components/ui/button";
import { useTheme } from "@/context/theme-context";

const NEXT = { light: "dark", dark: "system", system: "light" };
const ICONS = { light: Sun, dark: Moon, system: Monitor };

/** Cycles light → dark → system. The accessible name states the current and next theme. */
export function ThemeToggle() {
  const { theme, setTheme } = useTheme();
  const Icon = ICONS[theme] ?? Monitor;
  return (
    <Button
      variant="ghost"
      size="icon-sm"
      onClick={() => setTheme(NEXT[theme] ?? "light")}
      aria-label={`Theme: ${theme}. Switch to ${NEXT[theme] ?? "light"}`}
      title={`Theme: ${theme}`}
    >
      <Icon aria-hidden="true" />
    </Button>
  );
}
