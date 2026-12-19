import { useCallback, useEffect, useMemo, useState } from "react";
import { useQueryClient } from "@tanstack/react-query";
import { toast } from "sonner";
import * as authApi from "@/api/auth";
import { onSessionExpired, refreshSession, setAccessToken } from "@/api/client";
import { AuthContext } from "./auth-context";

/**
 * Owns the session. On mount it restores the session with `POST /auth/refresh` (the access token lives in memory
 * only). When a later refresh returns 401 the user is signed out locally and the protected routes redirect to /login.
 * Signing out clears the React Query cache so no data from one account is shown to the next.
 */
export function AuthProvider({ children }) {
  const queryClient = useQueryClient();
  const [state, setState] = useState({ status: "loading", user: null, restoreError: null });

  const signOutLocally = useCallback(() => {
    setAccessToken(null);
    queryClient.clear();
    setState({ status: "unauthenticated", user: null, restoreError: null });
  }, [queryClient]);

  const restore = useCallback(async () => {
    try {
      const data = await refreshSession();
      setState({ status: "authenticated", user: data?.creator ?? null, restoreError: null });
    } catch (error) {
      if (error?.status === 401) setState({ status: "unauthenticated", user: null, restoreError: null });
      else setState({ status: "error", user: null, restoreError: error });
    }
  }, []);

  useEffect(() => {
    // refreshSession is single-flight, so StrictMode's double effect shares one request.
    // eslint-disable-next-line react-hooks/set-state-in-effect -- async restore sets state after the request settles
    restore();
  }, [restore]);

  useEffect(
    () =>
      onSessionExpired(() => {
        signOutLocally();
        toast.info("Your session expired. Please sign in again.");
      }),
    [signOutLocally],
  );

  const login = useCallback(async (credentials) => {
    const data = await authApi.login(credentials);
    setState({ status: "authenticated", user: data?.creator ?? null, restoreError: null });
    return data;
  }, []);

  const logout = useCallback(async () => {
    try {
      await authApi.logout();
    } catch {
      // The local session is cleared regardless; the server cookie expires on its own.
    } finally {
      signOutLocally();
    }
  }, [signOutLocally]);

  const logoutAll = useCallback(async () => {
    await authApi.logoutAll();
    signOutLocally();
  }, [signOutLocally]);

  const setUser = useCallback((user) => setState((s) => ({ ...s, user })), []);

  const value = useMemo(
    () => ({
      ...state,
      login,
      register: authApi.register,
      logout,
      logoutAll,
      signOutLocally,
      setUser,
      retryRestore: () => {
        setState({ status: "loading", user: null, restoreError: null });
        restore();
      },
    }),
    [state, login, logout, logoutAll, signOutLocally, setUser, restore],
  );

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}
