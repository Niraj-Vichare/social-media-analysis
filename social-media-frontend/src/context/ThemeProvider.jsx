import { useCallback, useEffect, useMemo, useState, useSyncExternalStore } from "react";
import { ThemeContext } from "./theme-context";

const STORAGE_KEY = "sma-theme";
const THEMES = ["light", "dark", "system"];
const DARK_QUERY = "(prefers-color-scheme: dark)";

// Storage may be unavailable (privacy mode, sandboxed iframes); theme is a non-sensitive UI preference.
function readStoredTheme() {
  try {
    const value = window.localStorage.getItem(STORAGE_KEY);
    return THEMES.includes(value) ? value : null;
  } catch {
    return null;
  }
}

function subscribeToSystem(callback) {
  const mql = window.matchMedia?.(DARK_QUERY);
  mql?.addEventListener?.("change", callback);
  return () => mql?.removeEventListener?.("change", callback);
}

const systemPrefersDark = () => Boolean(window.matchMedia?.(DARK_QUERY).matches);

/** Applies `light`/`dark` to <html>, follows the OS live when set to "system", and persists the preference. */
export function ThemeProvider({ children, defaultTheme = "system" }) {
  const [theme, setThemeState] = useState(() => readStoredTheme() ?? defaultTheme);
  const prefersDark = useSyncExternalStore(subscribeToSystem, systemPrefersDark, () => false);
  const resolvedTheme = theme === "system" ? (prefersDark ? "dark" : "light") : theme;

  useEffect(() => {
    const root = document.documentElement;
    root.classList.remove("light", "dark");
    root.classList.add(resolvedTheme);
    root.style.colorScheme = resolvedTheme;
  }, [resolvedTheme]);

  const setTheme = useCallback((next) => {
    if (!THEMES.includes(next)) return;
    try {
      window.localStorage.setItem(STORAGE_KEY, next);
    } catch {
      // Preference simply isn't persisted.
    }
    setThemeState(next);
  }, []);

  const value = useMemo(() => ({ theme, resolvedTheme, setTheme }), [theme, resolvedTheme, setTheme]);
  return <ThemeContext.Provider value={value}>{children}</ThemeContext.Provider>;
}
