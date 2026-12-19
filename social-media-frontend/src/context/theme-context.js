import { createContext, useContext } from "react";

export const ThemeContext = createContext(null);

/**
 * Current theme preference and the resolved mode.
 * @returns {{ theme: 'light'|'dark'|'system', resolvedTheme: 'light'|'dark', setTheme: (t: string) => void }}
 */
export function useTheme() {
  const ctx = useContext(ThemeContext);
  if (!ctx) throw new Error("useTheme must be used within a ThemeProvider");
  return ctx;
}
