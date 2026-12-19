import { createContext, useContext } from "react";

export const AuthContext = createContext(null);

/**
 * Access the auth state and actions provided by {@link AuthProvider}.
 * @returns {{ status: 'loading'|'authenticated'|'unauthenticated'|'error', user: object|null, restoreError: object|null,
 *   login: Function, register: Function, logout: Function, logoutAll: Function, setUser: Function, retryRestore: Function }}
 * @throws {Error} when used outside an AuthProvider.
 */
export function useAuth() {
  const ctx = useContext(AuthContext);
  if (!ctx) throw new Error("useAuth must be used within an AuthProvider");
  return ctx;
}
